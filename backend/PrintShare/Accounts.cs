using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrintShare;

/// <summary>Konta użytkowników w data/accounts.json. Konto admina jest w konfiguracji, nie tutaj.</summary>
public sealed class AccountStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _lock = new();
    private readonly Dictionary<string, Account> _accounts;
    private readonly string _path;

    public AccountStore(FileStore files)
    {
        _path = Path.Combine(files.RootDir, "accounts.json");
        _accounts = File.Exists(_path)
            ? (JsonSerializer.Deserialize<List<Account>>(File.ReadAllText(_path)) ?? [])
                .ToDictionary(a => a.Username)
            : new Dictionary<string, Account>();
    }

    public IReadOnlyList<Account> List()
    {
        lock (_lock)
            return _accounts.Values.OrderBy(a => a.Username).ToList();
    }

    public Account? Get(string username)
    {
        lock (_lock)
            return _accounts.GetValueOrDefault(username.ToLowerInvariant());
    }

    public bool Create(Account account)
    {
        lock (_lock)
        {
            if (_accounts.ContainsKey(account.Username)) return false;
            _accounts[account.Username] = account;
            Save();
            return true;
        }
    }

    public void Update(Account account)
    {
        lock (_lock)
        {
            _accounts[account.Username] = account;
            Save();
        }
    }

    public bool Delete(string username)
    {
        lock (_lock)
        {
            var removed = _accounts.Remove(username.ToLowerInvariant());
            if (removed) Save();
            return removed;
        }
    }

    private void Save() =>
        File.WriteAllText(_path, JsonSerializer.Serialize(_accounts.Values.ToList(), JsonOptions));
}

public static class PasswordHasher
{
    private const int Iterations = 100_000;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2") return false;

        var iterations = int.Parse(parts[1]);
        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

/// <summary>Walidacja danych konta z panelu admina.</summary>
public static class AccountRules
{
    public static string? Validate(AccountRequest body, AppSettings settings, bool isNew, out DateOnly? validUntil)
    {
        validUntil = null;

        if (isNew)
        {
            var name = (body.Username ?? string.Empty).Trim().ToLowerInvariant();
            if (!Regex.IsMatch(name, "^[a-z0-9_.-]{3,32}$"))
                return "Login: 3–32 znaki (małe litery, cyfry, _ . -).";
            if (name == settings.AdminUsername.ToLowerInvariant())
                return "Ta nazwa jest zarezerwowana.";
            if (string.IsNullOrEmpty(body.Password))
                return "Podaj hasło.";
        }

        if (!string.IsNullOrEmpty(body.Password) && body.Password.Length < 4)
            return "Hasło: minimum 4 znaki.";

        if (body.MaxFiles is null || body.MaxFiles < 1 || body.MaxFiles > 1000)
            return "Limit liczby plików: 1–1000.";

        if (body.MaxFileSizeMb is null || body.MaxFileSizeMb < 1 || body.MaxFileSizeMb > settings.MaxUploadMb)
            return $"Limit rozmiaru pliku: 1–{settings.MaxUploadMb} MB.";

        if (!string.IsNullOrWhiteSpace(body.ValidUntil))
        {
            if (!DateOnly.TryParseExact(body.ValidUntil, "yyyy-MM-dd", out var date))
                return "Data ważności w formacie RRRR-MM-DD.";
            validUntil = date;
        }

        return null;
    }
}
