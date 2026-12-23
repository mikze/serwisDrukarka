using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;

namespace PrintShare;

/// <summary>Sesje w pamięci (ważne 12 godzin). Token niesie login i rolę.</summary>
public sealed class SessionStore
{
    private readonly ConcurrentDictionary<string, Session> _sessions = new();

    public string Create(string username, bool isAdmin)
    {
        Prune();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _sessions[token] = new Session(username, isAdmin, DateTime.UtcNow.AddHours(12));
        return token;
    }

    public Session? Get(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        if (!_sessions.TryGetValue(token, out var session)) return null;
        if (session.Expires >= DateTime.UtcNow) return session;
        _sessions.TryRemove(token, out _);
        return null;
    }

    private void Prune()
    {
        var now = DateTime.UtcNow;
        foreach (var kv in _sessions)
            if (kv.Value.Expires < now) _sessions.TryRemove(kv.Key, out _);
    }
}

/// <summary>Pliki na dysku + indeks index.json.</summary>
public sealed class FileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _lock = new();
    private readonly Dictionary<string, StoredFile> _files;
    private readonly string _indexPath;

    public FileStore(AppSettings settings, IWebHostEnvironment env)
    {
        RootDir = Path.GetFullPath(Path.Combine(env.ContentRootPath, settings.DataDirectory));
        UploadsDir = Path.Combine(RootDir, "uploads");
        _indexPath = Path.Combine(RootDir, "index.json");
        Directory.CreateDirectory(UploadsDir);

        var adminName = settings.AdminUsername.ToLowerInvariant();
        _files = File.Exists(_indexPath)
            ? (JsonSerializer.Deserialize<List<StoredFile>>(File.ReadAllText(_indexPath)) ?? [])
                .Select(f => f with { Owner = f.Owner ?? adminName })
                .ToDictionary(f => f.Id)
            : new Dictionary<string, StoredFile>();
    }

    public string RootDir { get; }
    public string UploadsDir { get; }

    public string PathOf(StoredFile file) => Path.Combine(UploadsDir, file.Id + file.Extension);

    /// <summary>Wszystkie pliki (owner = null) albo pliki jednego konta.</summary>
    public IReadOnlyList<StoredFile> List(string? owner)
    {
        lock (_lock)
            return _files.Values
                .Where(f => owner is null || f.Owner == owner)
                .OrderByDescending(f => f.UploadedAt)
                .ToList();
    }

    public int CountFor(string owner)
    {
        lock (_lock)
            return _files.Values.Count(f => f.Owner == owner);
    }

    public StoredFile? Get(string id)
    {
        lock (_lock)
            return _files.GetValueOrDefault(id);
    }

    public void Add(StoredFile file)
    {
        lock (_lock)
        {
            _files[file.Id] = file;
            Save();
        }
    }

    public bool Remove(string id)
    {
        lock (_lock)
        {
            if (!_files.Remove(id, out var file)) return false;
            DeleteFromDisk(file);
            Save();
            return true;
        }
    }

    public int RemoveAllOwnedBy(string owner)
    {
        lock (_lock)
        {
            var owned = _files.Values.Where(f => f.Owner == owner).ToList();
            foreach (var file in owned)
            {
                _files.Remove(file.Id);
                DeleteFromDisk(file);
            }
            if (owned.Count > 0) Save();
            return owned.Count;
        }
    }

    private void DeleteFromDisk(StoredFile file)
    {
        try { File.Delete(PathOf(file)); } catch (IOException) { /* plik już nie istnieje */ }
    }

    private void Save() =>
        File.WriteAllText(_indexPath, JsonSerializer.Serialize(_files.Values.ToList(), JsonOptions));
}
