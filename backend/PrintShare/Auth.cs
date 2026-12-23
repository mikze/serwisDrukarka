using System.Security.Cryptography;
using System.Text;

namespace PrintShare;

public static class Auth
{
    private const long Mb = 1024L * 1024L;

    public static string? TokenFrom(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.Ordinal) ? header["Bearer ".Length..] : null;
    }

    /// <summary>Sesja ustawiona przez middleware dla każdego chronionego żądania.</summary>
    public static Session CurrentSession(HttpContext ctx) => (Session)ctx.Items["session"]!;

    /// <summary>Konto wygasa po końcu dnia ValidUntil (włącznie).</summary>
    public static bool IsExpired(Account account) =>
        account.ValidUntil is { } until && until < DateOnly.FromDateTime(DateTime.Now);

    public static (int MaxFiles, long MaxFileBytes) Limits(Session session, AccountStore accounts, AppSettings settings)
    {
        if (session.IsAdmin) return (int.MaxValue, settings.MaxUploadMb * Mb);
        var account = accounts.Get(session.Username)!;
        return (account.MaxFiles, account.MaxFileSizeMb * Mb);
    }

    public static AccountView ToView(Account account, FileStore files) =>
        new(account.Username, account.MaxFiles, account.MaxFileSizeMb, account.ValidUntil,
            files.CountFor(account.Username), IsExpired(account));

    public static bool FixedEquals(string given, string expected) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));
}
