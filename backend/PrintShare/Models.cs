namespace PrintShare;

public sealed class AppSettings
{
    public string AdminUsername { get; set; } = "admin";
    // Ustawiane poza repozytorium: zmienna PrintShare__AdminPassword (na serwerze w ~/apps/zdalne-drukowanie/secrets.env)
    public string AdminPassword { get; set; } = string.Empty;
    public string PrinterHost { get; set; } = "192.168.100.37";
    public int PrinterPort { get; set; } = 9100;
    public string DataDirectory { get; set; } = "data";
    public int MaxUploadMb { get; set; } = 50;
    public int MaxCopies { get; set; } = 10;
}

/// <summary>Plik na dysku. Owner to login konta (stare pliki dostają konto admina).</summary>
public sealed record StoredFile(
    string Id,
    string OriginalName,
    string Extension,
    long Size,
    DateTime UploadedAt,
    string? Owner);

/// <summary>Konto użytkownika zapisane w accounts.json. Hasło tylko jako hash PBKDF2.</summary>
public sealed record Account(
    string Username,
    string PasswordHash,
    int MaxFiles,
    int MaxFileSizeMb,
    DateOnly? ValidUntil);

/// <summary>Widok konta dla panelu admina (bez hasła).</summary>
public sealed record AccountView(
    string Username,
    int MaxFiles,
    int MaxFileSizeMb,
    DateOnly? ValidUntil,
    int FileCount,
    bool Expired);

public sealed record Session(string Username, bool IsAdmin, DateTime Expires);

public sealed record Rejected(string Name, string Reason);

public sealed record LoginRequest(string? Username, string? Password);

public sealed record PrintRequest(int? Copies);

public sealed record AccountRequest(
    string? Username,
    string? Password,
    int? MaxFiles,
    int? MaxFileSizeMb,
    string? ValidUntil);

public static class FileTypes
{
    public static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".doc", ".docx", ".odt", ".rtf", ".txt",
        ".png", ".jpg", ".jpeg",
        ".xls", ".xlsx", ".ods",
        ".ppt", ".pptx", ".odp"
    };
}
