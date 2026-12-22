using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Fm27YouthTracker.Core;

/// <summary>Maps observed save-file identifiers to isolated local career directories.</summary>
public sealed class CareerCatalog
{
    private sealed class Index
    {
        public Index() { }
        public Dictionary<string, string> Files { get; set; } = new();
        public Dictionary<string, string> LatestDates { get; set; } = new();
        public Dictionary<string, string> LegacyClaims { get; set; } = new();
    }

    private readonly string _root;
    private readonly string _indexPath;
    private Index _index;

    public CareerCatalog(string root)
    {
        _root = root;
        _indexPath = Path.Combine(root, "careers", "index.json");
        _index = File.Exists(_indexPath)
            ? JsonSerializer.Deserialize<Index>(File.ReadAllText(_indexPath))
                ?? throw new InvalidDataException("Invalid career index.")
            : new Index();
        if (_index.Files is null || _index.LatestDates is null || _index.LegacyClaims is null ||
            _index.Files.Values.Any(id => !ValidId(id) || !_index.LatestDates.ContainsKey(id)) ||
            _index.LegacyClaims.Values.Any(id => !ValidId(id) || !_index.LatestDates.ContainsKey(id)) ||
            _index.LatestDates.Any(p => !ValidId(p.Key) || !TryDate(p.Value, out _)))
            throw new InvalidDataException("Invalid career index.");
    }

    public string DirectoryFor(string id) => ValidId(id)
        ? Path.Combine(_root, "careers", id)
        : throw new ArgumentException("Invalid career ID.", nameof(id));

    public bool Contains(string id) => _index.LatestDates.ContainsKey(id);

    public string NewCareer(DateOnly date)
    {
        var id = NewId();
        Update(next => next.LatestDates.Add(id, Format(date)));
        return id;
    }

    public string OpenFile(string fileIdentifier, DateOnly date)
    {
        var key = FileKey(fileIdentifier);
        if (!_index.Files.TryGetValue(key, out var id))
        {
            id = NewId();
            Update(next => { next.Files[key] = id; next.LatestDates[id] = Format(date); });
            return id;
        }
        if (TryDate(_index.LatestDates[id], out var latest) && date < latest)
        {
            var branch = Fork(id, date);
            Update(next => next.Files[key] = branch);
            return branch;
        }
        Observe(id, date);
        return id;
    }

    public string Fork(string source, DateOnly date)
    {
        var sourceDir = DirectoryFor(source);
        var id = NewId();
        var from = new DevelopmentStore(sourceDir, "default");
        var to = new DevelopmentStore(DirectoryFor(id), "default");
        foreach (var frame in from.LoadFrames().Where(f => f.Date <= date))
            to.SaveFrame(frame.Date, frame.Players);
        to.SaveFavorites(from.LoadFavorites());
        Update(next => next.LatestDates.Add(id, Format(date)));
        return id;
    }

    public void BindFile(string id, string fileIdentifier)
    {
        if (!_index.LatestDates.ContainsKey(id))
            throw new ArgumentException("Unknown career.", nameof(id));
        var key = FileKey(fileIdentifier);
        if (_index.Files.TryGetValue(key, out var existing) && existing == id)
            return;
        Update(next => next.Files[key] = id);
    }

    public void ImportLegacy(string id, string profile, DateOnly through)
    {
        if (!_index.LatestDates.ContainsKey(id))
            throw new ArgumentException("Unknown career.", nameof(id));
        var source = new DevelopmentStore(_root, profile);
        var key = profile.ToLowerInvariant();
        if (_index.LegacyClaims.TryGetValue(key, out var owner) && owner != id)
            throw new InvalidOperationException("Legacy profile has already been assigned to another career.");
        var frames = source.LoadFrames().Where(f => f.Date <= through).ToList();
        var favorites = source.LoadFavorites();
        if (frames.Count == 0 && favorites.Count == 0)
            throw new InvalidOperationException("No eligible legacy history or favorites found.");
        if (!_index.LegacyClaims.ContainsKey(key))
            Update(next => next.LegacyClaims[key] = id);
        var target = new DevelopmentStore(DirectoryFor(id), "default");
        var existing = target.LoadFrames().Select(f => f.Date).ToHashSet();
        foreach (var frame in frames.Where(f => !existing.Contains(f.Date)))
            target.SaveFrame(frame.Date, frame.Players);
        var merged = target.LoadFavorites();
        foreach (var (uid, name) in favorites) merged.TryAdd(uid, name);
        target.SaveFavorites(merged);
    }

    public void Observe(string id, DateOnly date)
    {
        if (!_index.LatestDates.TryGetValue(id, out var value))
            throw new ArgumentException("Unknown career.", nameof(id));
        if (TryDate(value, out var latest) && date <= latest)
            return;
        Update(next => next.LatestDates[id] = Format(date));
    }

    public static string FileKey(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier))
            throw new ArgumentException("A save identifier is required.", nameof(identifier));
        var normalized = identifier.Trim().Replace('\\', '/').ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
    }

    private void Update(Action<Index> change)
    {
        var next = new Index
        {
            Files = new Dictionary<string, string>(_index.Files),
            LatestDates = new Dictionary<string, string>(_index.LatestDates),
            LegacyClaims = new Dictionary<string, string>(_index.LegacyClaims),
        };
        change(next);
        AtomicFile.WriteAllText(_indexPath, JsonSerializer.Serialize(next, new JsonSerializerOptions { WriteIndented = true }));
        _index = next;
    }

    private static string NewId() => Guid.NewGuid().ToString("N");
    private static bool ValidId(string id) => id is not null && id.Length == 32 && id.All(Uri.IsHexDigit);
    private static string Format(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static bool TryDate(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
