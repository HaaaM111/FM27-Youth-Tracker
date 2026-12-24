using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Fm27YouthTracker.Core;

/// <summary>Stores one replaceable frame per game date and a profile-specific watchlist.</summary>
public sealed class DevelopmentStore
{
    private const string FrameHeader = "player_uid,name,birth_date,age,position,ca,ca_predicted,pa,pa_source,attributes";
    private const string FavoritesHeader = "player_uid,name";
    // Parsed frames are cached per monthly file and reused while the file's size/timestamp is unchanged.
    private const int MaxFrameCacheEntries = 512;
    private sealed record CachedFrame(long Length, DateTime WriteUtc, DevelopmentFrame Frame);
    private static readonly object FrameCacheLock = new();
    private static readonly Dictionary<string, CachedFrame> FrameCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _historyDir;
    private readonly string _favoritesPath;

    public DevelopmentStore(string outputDir, string profile)
    {
        if (string.IsNullOrWhiteSpace(profile) || profile.Length > 64 ||
            profile.Any(c => !(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_')))
            throw new ArgumentException("Profile must contain 1–64 ASCII letters, digits, hyphens or underscores.", nameof(profile));

        var root = Path.Combine(outputDir, "development", "profile-" + profile.ToLowerInvariant());
        _historyDir = Path.Combine(root, "history");
        _favoritesPath = Path.Combine(root, "favorites.csv");
    }

    public IReadOnlyList<DevelopmentFrame> LoadFrames()
    {
        if (!Directory.Exists(_historyDir))
            return Array.Empty<DevelopmentFrame>();

        var frames = new List<DevelopmentFrame>();
        foreach (var path in Directory.EnumerateFiles(_historyDir, "*.csv"))
        {
            if (!DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                continue;
            try
            {
                var file = new FileInfo(path);
                CachedFrame? cached = null;
                lock (FrameCacheLock)
                    FrameCache.TryGetValue(path, out cached);
                if (cached is not null && cached.Length == file.Length && cached.WriteUtc == file.LastWriteTimeUtc)
                {
                    frames.Add(cached.Frame);
                    continue;
                }
                using var lines = CsvCodec.ReadLines(path).GetEnumerator();
                if (!lines.MoveNext() || lines.Current != FrameHeader)
                    throw new FormatException("Invalid header");
                var players = new List<PlayerRecord>();
                var seen = new HashSet<long>();
                while (lines.MoveNext())
                {
                    var f = CsvCodec.ParseLine(lines.Current);
                    if (f.Count != 10)
                        throw new FormatException("Invalid column count");
                    var uid = long.Parse(f[0], CultureInfo.InvariantCulture);
                    if (uid <= 0 || !seen.Add(uid) || f[8] is not ("real" or "perceived" or "none"))
                        throw new FormatException("Invalid player or PA source");
                    var attributes = JsonSerializer.Deserialize<Dictionary<string, int>>(f[9])
                        ?? throw new FormatException("Invalid attributes");
                    if (attributes.Any(a => a.Value is < 1 or > 20))
                        throw new FormatException("Invalid attribute value");
                    players.Add(new PlayerRecord
                    {
                        Uid = uid, Name = f[1], BirthDate = f[2],
                        Age = int.Parse(f[3], CultureInfo.InvariantCulture), Position = f[4],
                        Ca = int.Parse(f[5], CultureInfo.InvariantCulture),
                        PredictedCa = int.Parse(f[6], CultureInfo.InvariantCulture),
                        Pa = int.Parse(f[7], CultureInfo.InvariantCulture),
                        PaIsReal = f[8] == "real", Attributes = attributes,
                    });
                }
                if (players.Count == 0)
                    throw new FormatException("Empty frame");
                var frame = new DevelopmentFrame(date, players);
                lock (FrameCacheLock)
                {
                    if (FrameCache.Count >= MaxFrameCacheEntries)
                        FrameCache.Clear();
                    FrameCache[path] = new CachedFrame(file.Length, file.LastWriteTimeUtc, frame);
                }
                frames.Add(frame);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or JsonException)
            {
                throw new InvalidDataException($"Invalid development history file: {path}", ex);
            }
        }
        return frames.OrderBy(f => f.Date).ToList();
    }

    public void SaveFrame(DateOnly date, IReadOnlyList<PlayerRecord> players)
    {
        if (players.Count == 0 || players.Any(p => p.Uid <= 0) || players.Select(p => p.Uid).Distinct().Count() != players.Count)
            throw new ArgumentException("A frame requires unique positive player IDs.", nameof(players));

        var sb = new StringBuilder().Append(FrameHeader).Append("\r\n");
        foreach (var p in players.OrderBy(p => p.Uid))
        {
            static string SingleLine(string s) => s.Replace('\r', ' ').Replace('\n', ' ');
            sb.Append(CsvCodec.Join(new[]
            {
                p.Uid.ToString(CultureInfo.InvariantCulture), SingleLine(p.Name), SingleLine(p.BirthDate),
                p.Age.ToString(CultureInfo.InvariantCulture), SingleLine(p.Position),
                p.Ca.ToString(CultureInfo.InvariantCulture), p.PredictedCa.ToString(CultureInfo.InvariantCulture),
                p.Pa.ToString(CultureInfo.InvariantCulture), p.Pa <= 0 ? "none" : p.PaIsReal ? "real" : "perceived",
                JsonSerializer.Serialize(p.Attributes),
            })).Append("\r\n");
        }
        var path = Path.Combine(_historyDir, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv");
        AtomicFile.WriteAllText(path, sb.ToString());
        lock (FrameCacheLock)
            FrameCache.Remove(path);
    }

    public Dictionary<long, string> LoadFavorites()
    {
        var result = new Dictionary<long, string>();
        if (!File.Exists(_favoritesPath))
            return result;
        using var lines = CsvCodec.ReadLines(_favoritesPath).GetEnumerator();
        if (!lines.MoveNext() || lines.Current != FavoritesHeader)
            throw new InvalidDataException($"Invalid favorites file: {_favoritesPath}");
        while (lines.MoveNext())
        {
            var fields = CsvCodec.ParseLine(lines.Current);
            if (fields.Count != 2 || !long.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var uid) ||
                uid <= 0 || !result.TryAdd(uid, fields[1]))
                throw new InvalidDataException($"Invalid favorite ID in {_favoritesPath}");
        }
        return result;
    }

    public void SaveFavorites(IReadOnlyDictionary<long, string> favorites)
    {
        if (favorites.Keys.Any(id => id <= 0))
            throw new ArgumentException("Favorite IDs must be positive.", nameof(favorites));
        var sb = new StringBuilder().Append(FavoritesHeader).Append("\r\n");
        foreach (var (id, name) in favorites.OrderBy(pair => pair.Key))
            sb.Append(CsvCodec.Join(new[] { id.ToString(CultureInfo.InvariantCulture), name.Replace('\r', ' ').Replace('\n', ' ') }))
                .Append("\r\n");
        AtomicFile.WriteAllText(_favoritesPath, sb.ToString());
    }
}
