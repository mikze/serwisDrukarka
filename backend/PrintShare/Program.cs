using Microsoft.AspNetCore.Http.Features;
using PrintShare;

var builder = WebApplication.CreateBuilder(args);

var settings = builder.Configuration.GetSection("PrintShare").Get<AppSettings>() ?? new AppSettings();
if (string.IsNullOrEmpty(settings.AdminPassword))
    throw new InvalidOperationException("Brak hasła administratora. Ustaw zmienną PrintShare__AdminPassword.");
var maxBytes = settings.MaxUploadMb * 1024L * 1024L;

builder.Services.AddSingleton(settings);
builder.Services.AddSingleton<FileStore>();
builder.Services.AddSingleton<AccountStore>();
builder.Services.AddSingleton<SessionStore>();
builder.Services.AddSingleton<PrintService>();
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = maxBytes);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = maxBytes);

var app = builder.Build();

// Każdy /api poza logowaniem i health wymaga ważnej sesji. Konto musi istnieć i nie być wygasłe.
// /api/accounts jest tylko dla administratora.
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path.Value ?? string.Empty;
    var isApi = path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);
    if (isApi && path is not ("/api/login" or "/api/health"))
    {
        var session = ctx.RequestServices.GetRequiredService<SessionStore>().Get(Auth.TokenFrom(ctx.Request));
        if (session is null)
        {
            await Deny(ctx, StatusCodes.Status401Unauthorized, "Sesja wygasła. Zaloguj się ponownie.");
            return;
        }

        if (!session.IsAdmin)
        {
            var account = ctx.RequestServices.GetRequiredService<AccountStore>().Get(session.Username);
            if (account is null)
            {
                await Deny(ctx, StatusCodes.Status401Unauthorized, "Konto zostało usunięte.");
                return;
            }
            if (Auth.IsExpired(account))
            {
                await Deny(ctx, StatusCodes.Status401Unauthorized, "Konto wygasło.");
                return;
            }
            if (path.StartsWith("/api/accounts", StringComparison.OrdinalIgnoreCase))
            {
                await Deny(ctx, StatusCodes.Status403Forbidden, "Tylko administrator.");
                return;
            }
        }

        ctx.Items["session"] = session;
    }
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/health", () => Results.Ok(new { ok = true }));

app.MapPost("/api/login", async (LoginRequest body, AppSettings s, AccountStore accounts, SessionStore sessions) =>
{
    var username = (body.Username ?? string.Empty).Trim().ToLowerInvariant();
    var password = body.Password ?? string.Empty;
    var isAdmin = username == s.AdminUsername.ToLowerInvariant();
    var account = isAdmin ? null : accounts.Get(username);
    var ok = isAdmin
        ? Auth.FixedEquals(password, s.AdminPassword)
        : account is not null && PasswordHasher.Verify(password, account.PasswordHash);

    if (!ok)
    {
        await Task.Delay(800); // utrudnia zgadywanie haseł
        return Results.Json(new { error = "Nieprawidłowy login lub hasło." }, statusCode: StatusCodes.Status401Unauthorized);
    }

    if (account is not null && Auth.IsExpired(account))
        return Results.Json(new { error = "Konto wygasło." }, statusCode: StatusCodes.Status401Unauthorized);

    var token = sessions.Create(username, isAdmin);
    return Results.Ok(new { token, username, isAdmin });
});

app.MapGet("/api/me", (HttpContext ctx, AccountStore accounts, FileStore files) =>
{
    var s = Auth.CurrentSession(ctx);
    if (s.IsAdmin)
        return Results.Ok(new { username = s.Username, isAdmin = true, fileCount = files.CountFor(s.Username) });

    var a = accounts.Get(s.Username)!;
    return Results.Ok(new
    {
        username = a.Username,
        isAdmin = false,
        maxFiles = a.MaxFiles,
        maxFileSizeMb = a.MaxFileSizeMb,
        validUntil = a.ValidUntil,
        fileCount = files.CountFor(a.Username),
    });
});

app.MapGet("/api/files", (HttpContext ctx, FileStore files) =>
{
    var s = Auth.CurrentSession(ctx);
    return Results.Ok(files.List(s.IsAdmin ? null : s.Username));
});

app.MapPost("/api/files", async (HttpContext ctx, FileStore files, AccountStore accounts, AppSettings s, ILogger<Program> log) =>
{
    if (!ctx.Request.HasFormContentType)
        return Results.BadRequest(new { error = "Oczekiwano formularza z plikami." });

    var session = Auth.CurrentSession(ctx);
    var (maxFiles, maxBytesPerFile) = Auth.Limits(session, accounts, s);
    var current = files.CountFor(session.Username);

    var form = await ctx.Request.ReadFormAsync();
    var added = new List<StoredFile>();
    var rejected = new List<Rejected>();

    foreach (var file in form.Files)
    {
        var name = Path.GetFileName(file.FileName);
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();

        string? reason =
            !FileTypes.Allowed.Contains(ext) ? "niedozwolony typ pliku"
            : file.Length == 0 ? "pusty plik"
            : file.Length > maxBytesPerFile ? $"przekracza limit {maxBytesPerFile / 1024 / 1024} MB"
            : current + added.Count >= maxFiles ? $"osiągnięto limit {maxFiles} plików"
            : null;

        if (reason is not null)
        {
            rejected.Add(new Rejected(name, reason));
            continue;
        }

        var record = new StoredFile(
            Guid.NewGuid().ToString("N"), name, ext, file.Length, DateTime.UtcNow, session.Username);

        await using (var fs = File.Create(files.PathOf(record)))
            await file.CopyToAsync(fs);

        files.Add(record);
        added.Add(record);
        log.LogInformation("Dodano plik {Name} ({Size} B) dla {Owner}", record.OriginalName, record.Size, session.Username);
    }

    return Results.Ok(new { added, rejected });
});

app.MapDelete("/api/files/{id}", (string id, HttpContext ctx, FileStore files) =>
{
    var session = Auth.CurrentSession(ctx);
    var file = files.Get(id);
    if (file is null || (!session.IsAdmin && file.Owner != session.Username))
        return Results.NotFound(new { error = "Nie znaleziono pliku." });

    files.Remove(id);
    return Results.NoContent();
});

app.MapPost("/api/files/{id}/print", async (
    string id, PrintRequest body, HttpContext ctx, FileStore files, PrintService printer, AppSettings s, CancellationToken ct) =>
{
    var copies = body.Copies ?? 1;
    if (copies < 1 || copies > s.MaxCopies)
        return Results.BadRequest(new { error = $"Liczba kopii: 1–{s.MaxCopies}." });

    var session = Auth.CurrentSession(ctx);
    var file = files.Get(id);
    if (file is null || (!session.IsAdmin && file.Owner != session.Username))
        return Results.NotFound(new { error = "Nie znaleziono pliku." });

    try
    {
        await printer.PrintAsync(file, copies, ct);
        return Results.Ok(new { message = $"wysłano do drukarki ({copies} szt.)." });
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status502BadGateway);
    }
});

app.MapGet("/api/accounts", (AccountStore accounts, FileStore files) =>
    Results.Ok(accounts.List().Select(a => Auth.ToView(a, files))));

app.MapPost("/api/accounts", (AccountRequest body, AccountStore accounts, FileStore files, AppSettings s) =>
{
    var error = AccountRules.Validate(body, s, isNew: true, out var validUntil);
    if (error is not null)
        return Results.BadRequest(new { error });

    var account = new Account(
        body.Username!.Trim().ToLowerInvariant(),
        PasswordHasher.Hash(body.Password!),
        body.MaxFiles!.Value,
        body.MaxFileSizeMb!.Value,
        validUntil);

    if (!accounts.Create(account))
        return Results.Conflict(new { error = "Taki login już istnieje." });

    return Results.Ok(Auth.ToView(account, files));
});

app.MapPut("/api/accounts/{username}", (string username, AccountRequest body, AccountStore accounts, FileStore files, AppSettings s) =>
{
    var existing = accounts.Get(username);
    if (existing is null)
        return Results.NotFound(new { error = "Nie znaleziono konta." });

    var error = AccountRules.Validate(body, s, isNew: false, out var validUntil);
    if (error is not null)
        return Results.BadRequest(new { error });

    var updated = existing with
    {
        MaxFiles = body.MaxFiles!.Value,
        MaxFileSizeMb = body.MaxFileSizeMb!.Value,
        ValidUntil = validUntil,
        PasswordHash = string.IsNullOrEmpty(body.Password) ? existing.PasswordHash : PasswordHasher.Hash(body.Password),
    };
    accounts.Update(updated);
    return Results.Ok(Auth.ToView(updated, files));
});

app.MapDelete("/api/accounts/{username}", (string username, AccountStore accounts, FileStore files) =>
{
    var name = username.Trim().ToLowerInvariant();
    if (!accounts.Delete(name))
        return Results.NotFound(new { error = "Nie znaleziono konta." });

    // Konto usuwa też jego pliki.
    return Results.Ok(new { removedFiles = files.RemoveAllOwnedBy(name) });
});

app.MapGet("/api/printer", async (PrintService printer, CancellationToken ct) =>
    Results.Ok(new { reachable = await printer.IsPrinterReachableAsync(ct) }));

app.MapFallbackToFile("index.html");

app.Run();

static async Task Deny(HttpContext ctx, int status, string message)
{
    ctx.Response.StatusCode = status;
    await ctx.Response.WriteAsJsonAsync(new { error = message });
}
