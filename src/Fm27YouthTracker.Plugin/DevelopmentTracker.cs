using Fm27YouthTracker.Core;

namespace Fm27YouthTracker.Plugin;

internal sealed record FavoritePlayer(PlayerRecord Player, bool InCurrentSquad);

/// <summary>Owns the in-memory view of one profile and persists changes before updating it.</summary>
internal sealed class DevelopmentTracker
{
    private readonly DevelopmentStore? _store;
    private bool _historyReadable;
    private bool _favoritesReadable;
    private IReadOnlyList<DevelopmentFrame> _frames = Array.Empty<DevelopmentFrame>();
    private Dictionary<long, string> _favorites = new();
    private object? _growthPlayers;
    private DateOnly _growthDate;
    private GrowthPeriod _growthPeriod;
    private bool _growthPreferPredicted;
    private GrowthResult? _growth;
    private object? _favoritePlayers;
    private DateOnly? _favoriteThrough;
    private IReadOnlyList<FavoritePlayer>? _favoriteList;

    public int Revision { get; private set; }
    public string? HistoryError { get; private set; }
    public string? FavoritesError { get; private set; }
    public IReadOnlyList<DevelopmentFrame> Frames => _frames;
    public DateOnly? LastDate => _frames.Count == 0 ? null : _frames[^1].Date;
    public bool HistoryReadable => _historyReadable;
    public bool IsFavorite(long uid) => _favorites.ContainsKey(uid);

    public SnapshotMeta? LastSnapshotAtOrBefore(DateOnly date)
    {
        for (var i = _frames.Count - 1; i >= 0; i--)
        {
            var frameDate = _frames[i].Date;
            if (frameDate <= date)
                return new SnapshotMeta(SnapshotPolicy.FormatSnapshotDate(frameDate), SnapshotPolicy.FormatSeason(frameDate));
        }
        return null;
    }

    public DevelopmentTracker(string outputDir, string profile)
    {
        try
        {
            _store = new DevelopmentStore(outputDir, profile.Trim());
        }
        catch (Exception ex)
        {
            HistoryError = FavoritesError = "成长档案名称无效，请检查 Development.Profile";
            PluginLog.Error("成长档案配置无效", ex);
            return;
        }

        try
        {
            _frames = _store.LoadFrames();
            _historyReadable = true;
        }
        catch (Exception ex)
        {
            HistoryError = "成长历史读取失败，请查看 plugin.log";
            PluginLog.Error("成长历史读取失败", ex);
        }
        try
        {
            _favorites = _store.LoadFavorites();
            _favoritesReadable = true;
        }
        catch (Exception ex)
        {
            FavoritesError = "收藏读取失败，请查看 plugin.log";
            PluginLog.Error("收藏读取失败", ex);
        }
    }

    public bool Record(DateOnly date, IReadOnlyList<PlayerRecord> players)
    {
        if (!_historyReadable || _store is null)
            return false;
        try
        {
            _store.SaveFrame(date, players);
            _frames = _frames.Where(f => f.Date != date)
                .Append(new DevelopmentFrame(date, players)).OrderBy(f => f.Date).ToList();
            HistoryError = null;
            Invalidate();
            return true;
        }
        catch (Exception ex)
        {
            HistoryError = "成长历史保存失败，请查看 plugin.log";
            PluginLog.Error("成长历史保存失败", ex);
            return false;
        }
    }

    public bool ToggleFavorite(PlayerRecord player)
    {
        if (!_favoritesReadable || _store is null)
            return false;
        try
        {
            var next = new Dictionary<long, string>(_favorites);
            if (!next.Remove(player.Uid))
                next.Add(player.Uid, player.Name);
            _store.SaveFavorites(next);
            _favorites = next;
            FavoritesError = null;
            Invalidate();
            return true;
        }
        catch (Exception ex)
        {
            FavoritesError = "收藏保存失败，请查看 plugin.log";
            PluginLog.Error("收藏保存失败", ex);
            return false;
        }
    }

    public GrowthResult Growth(DateOnly date, IReadOnlyList<PlayerRecord> players, GrowthPeriod period, bool preferPredicted = false)
    {
        if (_growth is null || !ReferenceEquals(_growthPlayers, players) || _growthDate != date ||
            _growthPeriod != period || _growthPreferPredicted != preferPredicted)
        {
            _growthPlayers = players;
            _growthDate = date;
            _growthPeriod = period;
            _growthPreferPredicted = preferPredicted;
            _growth = DevelopmentHistory.Compare(_frames, date, players, period, preferPredicted);
        }
        return _growth;
    }

    public IReadOnlyList<FavoritePlayer> Favorites(IReadOnlyList<PlayerRecord>? players, DateOnly? through)
    {
        if (_favoriteList is not null && ReferenceEquals(_favoritePlayers, players) && _favoriteThrough == through)
            return _favoriteList;
        var current = (players ?? Array.Empty<PlayerRecord>()).ToDictionary(p => p.Uid);
        var latest = new Dictionary<long, PlayerRecord>();
        for (var i = _frames.Count - 1; through.HasValue && i >= 0 && latest.Count < _favorites.Count; i--)
        {
            if (_frames[i].Date > through.Value)
                continue;
            foreach (var p in _frames[i].Players)
                if (_favorites.ContainsKey(p.Uid))
                    latest.TryAdd(p.Uid, p);
        }
        _favoriteList = _favorites.Select(pair =>
        {
            var active = current.TryGetValue(pair.Key, out var player);
            player ??= latest.GetValueOrDefault(pair.Key) ?? new PlayerRecord { Uid = pair.Key, Name = pair.Value };
            return new FavoritePlayer(player, active);
        }).OrderBy(f => f.Player.Name, StringComparer.Ordinal).ToList();
        _favoritePlayers = players;
        _favoriteThrough = through;
        return _favoriteList;
    }

    public IReadOnlyList<DevelopmentPoint> Points(long uid, DateOnly through, int months) =>
        DevelopmentHistory.PlayerPoints(_frames, uid, through, months);

    public GrowthRow? CompareWindow(PlayerRecord player, DateOnly date, int months, bool preferPredicted = false) =>
        DevelopmentHistory.CompareWindow(_frames, player, date, months, preferPredicted);

    private void Invalidate()
    {
        Revision++;
        _growth = null;
        _favoriteList = null;
    }
}
