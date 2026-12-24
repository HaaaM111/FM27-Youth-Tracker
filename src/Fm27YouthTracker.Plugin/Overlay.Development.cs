using System.Globalization;
using Fm27YouthTracker.Core;
using UnityEngine;

namespace Fm27YouthTracker.Plugin;

internal static partial class Overlay
{
    private enum PanelView { Ranking, Growth, Favorites, Overview, History, Compare }
    private enum HistoryMetric { Ca, Pa, Attributes }
    private enum RowAction { Open, Favorite, History, Compare }
    private readonly record struct RowTarget(long Uid, RowAction Action);
    private sealed record PanelRow(PlayerRecord Player, int Rank, string First, string Second, bool Active, int Delta = 0);

    private static PanelView _view = PanelView.Ranking;
    private static PanelView _returnView = PanelView.Ranking;
    private static GrowthPeriod _growthPeriod = GrowthPeriod.Month;
    private static HistoryMetric _historyMetric;
    private static int _historyMonths = 12;
    private static long _detailUid;
    private static string _detailName = "";
    private static RowTarget? _pressedRow;
    private static object? _rowsReading;
    private static int _rowsRevision = -1;
    private static PanelView _rowsView;
    private static GrowthPeriod _rowsPeriod;
    private static bool _rowsSort;
    private static bool _rowsWide;
    private static bool _rowsPreferPredicted;
    private static bool _rowsShowEstimate;
    private static IReadOnlyList<PanelRow> _rows = Array.Empty<PanelRow>();
    private static PlayerSearch _rowsFilter = new();
    private static int _totalRows;
    private static string? _hoveredPosition;
    private static string? _hoveredStarRange;
    private static int _pointsRevision = -1;
    private static long _pointsUid;
    private static DateOnly _pointsThrough;
    private static int _pointsMonths;
    private static IReadOnlyList<DevelopmentPoint> _points = Array.Empty<DevelopmentPoint>();
    private static readonly Color EstimateColor = new(0.58f, 0.68f, 0.96f, 1f);
    private static readonly Color NegativeColor = new(0.96f, 0.60f, 0.54f, 1f);

    private static void OpenHistory(PlayerRecord player)
    {
        if (_view != PanelView.History)
            _returnView = _view;
        _detailUid = player.Uid;
        _detailName = player.Name;
        _historyMetric = HistoryMetric.Ca;
        _historyMonths = 12;
        _selectedAttribute = null;
        _pressedAttribute = null;
        _view = PanelView.History;
        _scroll = default;
        _pressedRow = null;
    }

    private static void DrawPanel()
    {
        _hoveredPosition = null;
        _hoveredStarRange = null;
        UpdateToolGeneration();
        ReleaseSearchOnOutsideClick();
        var panel = PanelRect();
        var compact = panel.width < CompactWidth;
        var dense = panel.height < 420f;
        var pad = panel.width < 420f ? 10f : 18f;
        var headerH = compact ? (dense ? 92f : 110f) : (dense ? 62f : 76f);
        DrawRounded(new Rect(panel.x - 3f, panel.y + 5f, panel.width + 6f, panel.height + 2f), new Color(0f, 0f, 0f, 0.22f));
        DrawBorderedRect(panel, PanelColor, DividerColor);
        DrawRect(new Rect(panel.x + 2f, panel.y + 2f, panel.width - 4f, headerH - 2f), SurfaceColor);

        var reading = _service?.CurrentReading;
        var titleY = panel.y + (dense ? 7f : 12f);
        Gui.Label(new Rect(panel.x + pad, titleY, compact ? panel.width - pad * 2f : panel.width - 240f, 30f),
            "青训成长追踪器", _titleStyle);
        var info = reading is null ? "载入青训数据后可查看排名" : compact
            ? $"{_service?.ProfileLabel}  ·  {reading.GameDate:yyyy-MM-dd}  ·  {reading.Players.Count} 名球员"
            : string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd}  ·  {1} 赛季  ·  {2} 名球员  ·  {3}",
                reading.GameDate, reading.Season, reading.Players.Count, _service?.ProfileLabel);
        Gui.Label(new Rect(panel.x + pad, titleY + 32f, panel.width - pad * 2f, 20f), info, _infoStyle);

        var buttonY = compact ? panel.y + (dense ? 55f : 70f) : panel.y + (dense ? 15f : 22f);
        var right = panel.xMax - pad;
        var close = new Rect(right - 50f, buttonY, 50f, 30f);
        var save = new Rect(close.x - 88f, buttonY, 82f, 30f);
        var refresh = new Rect(save.x - 60f, buttonY, 54f, 30f);
        Clickable("close", close, "关闭", _buttonStyle, () =>
        {
            _open = false;
            _pressedRow = null;
            ReleaseSearch();
        }, _buttonHoverStyle);
        Clickable("snapshot", save, "保存快照", _buttonAccentStyle, () =>
        {
            _pendingSnapshot = true;
            _pendingRefresh = false;
        }, _buttonAccentHoverStyle);
        Clickable("refresh", refresh, "刷新", _buttonStyle, () =>
        {
            _pendingRefresh = true;
            _pendingSnapshot = false;
        }, _buttonHoverStyle);

        var dividerY = panel.y + headerH;
        DrawRect(new Rect(panel.x + 1f, dividerY, panel.width - 2f, 1f), DividerColor);
        DrawRect(new Rect(panel.x + pad, dividerY - 1f, 64f, 2f), AccentColor);
        var bodyX = panel.x + pad;
        var bodyW = panel.width - pad * 2f;
        var navY = dividerY + 10f;
        var footerY = panel.yMax - 46f;

        if (_view == PanelView.History)
            DrawHistory(bodyX, navY, bodyW, footerY, reading);
        else if (_view == PanelView.Compare)
            DrawComparison(bodyX, navY, bodyW, footerY, reading);
        else
        {
            var tabW = Mathf.Min(84f, (bodyW - 24f) / 5f);
            DrawViewTab("pa", bodyX, navY, tabW, "PA 潜力", _view == PanelView.Ranking && !_sortByCa,
                () => { _view = PanelView.Ranking; _sortByCa = false; });
            DrawViewTab("ca", bodyX + tabW + 6f, navY, tabW, "CA 能力", _view == PanelView.Ranking && _sortByCa,
                () => { _view = PanelView.Ranking; _sortByCa = true; });
            DrawViewTab("growth", bodyX + (tabW + 6f) * 2f, navY, tabW, "成长榜", _view == PanelView.Growth,
                () => _view = PanelView.Growth);
            DrawViewTab("favorites", bodyX + (tabW + 6f) * 3f, navY, tabW, "收藏", _view == PanelView.Favorites,
                () => _view = PanelView.Favorites);
            DrawViewTab("overview", bodyX + (tabW + 6f) * 4f, navY, tabW, "总览", _view == PanelView.Overview,
                () => _view = PanelView.Overview);

            var tableY = navY + 39f;
            if (_view == PanelView.Overview)
            {
                DrawOverview(bodyX, tableY, bodyW, footerY, reading);
            }
            else
            {
                tableY = DrawSearchToolbar(bodyX, tableY, bodyW);
                if (_view == PanelView.Growth)
                {
                    DrawViewTab("month", bodyX, tableY, 58f, "本月", _growthPeriod == GrowthPeriod.Month,
                        () => _growthPeriod = GrowthPeriod.Month);
                    DrawViewTab("season", bodyX + 64f, tableY, 72f, "本赛季", _growthPeriod == GrowthPeriod.Season,
                        () => _growthPeriod = GrowthPeriod.Season);
                    var growth = reading is null ? null : _service?.Development.Growth(reading.GameDate, reading.Players, _growthPeriod, PreferPredicted);
                    var range = growth?.BaselineDate is { } start
                        ? $"{start:yyyy-MM-dd} 至 {growth.CurrentDate:yyyy-MM-dd}" : "等待历史快照";
                    Gui.Label(new Rect(bodyX + 144f, tableY, bodyW - 144f, 30f), range, _hintStyle);
                    tableY += 38f;
                }
                DrawDevelopmentList(bodyX, tableY, bodyW, footerY, reading);
            }
        }

        DrawRect(new Rect(bodyX, footerY, bodyW, 1f), DividerColor);
        var development = _service?.Development;
        var status = _view == PanelView.Favorites ? development?.FavoritesError :
            _view is PanelView.Growth or PanelView.History ? development?.HistoryError : null;
        status ??= _service?.LastStatus ?? "就绪";
        if (_noticeUntil > Time.realtimeSinceStartup && _notice is not null)
            status = _notice;
        Gui.Label(new Rect(bodyX, footerY + 3f, bodyW, 20f), status, _footerStyle);
        var estimateHint = ShowEstimateMarker ? "" : " · 已隐藏 ~ 估算标记";
        var note = _view switch
        {
            PanelView.Growth => (ShowEstimateMarker ? "同源 CA 或预测 CA 比较 · ~ 表示预测 · 缺少基线者不参与" : "同源 CA 或预测 CA 比较 · 缺少基线者不参与") + (PreferPredicted ? " · 统一按预测 CA" : ""),
            PanelView.Favorites => "收藏保存在本地，名单外球员仍可查看历史",
            PanelView.Overview => "点击位置可跳转筛选 · 点击潜力余量榜姓名可进入球员页面",
            PanelView.History => "历史来自已保存的快照",
            PanelView.Compare => "属性仅比较可见值 · 点击表头姓名可进入球员页面" +
                (ShowEstimateMarker ? " · ~ 表示预测或感知" : "") + estimateHint,
            _ => (ShowEstimateMarker ? "~ 表示预测 CA 或感知 PA · 点击姓名进入球员页面" : "点击姓名进入球员页面") +
                (PreferPredicted ? " · 统一按预测 CA 排名" : ""),
        };
        if (!string.IsNullOrEmpty(_hoveredPosition))
            note = "位置 " + _hoveredPosition + (_hoveredStarRange is not null ? "  ·  星级 " + _hoveredStarRange : "") + "  ·  " + note;
        Gui.Label(new Rect(bodyX, footerY + 23f, bodyW, 19f), note, _mutedStyle);

        var e = Event.current;
        if (e is not null && (e.type == EventType.MouseDown || e.type == EventType.MouseUp ||
            e.type == EventType.MouseDrag || e.type == EventType.ScrollWheel) && panel.Contains(MousePos(e)))
            e.Use();
    }

    private static void DrawViewTab(string id, float x, float y, float width, string label, bool selected, Action action)
    {
        Clickable(id, new Rect(x, y, width, 30f), label, selected ? _tabActiveStyle : _tabStyle,
            () => { _scroll = default; _pressedRow = null; action(); }, selected ? _buttonAccentHoverStyle : _buttonHoverStyle);
    }

    private static string CaText(PlayerRecord p)
    {
        if (PreferPredicted)
        {
            if (p.PredictedCa > 0)
                return MarkEstimate(p.PredictedCa.ToString(CultureInfo.InvariantCulture), true);
            return p.Ca > 0 ? p.Ca.ToString(CultureInfo.InvariantCulture) : "—";
        }
        if (p.Ca > 0)
            return p.Ca.ToString(CultureInfo.InvariantCulture);
        return p.PredictedCa > 0
            ? MarkEstimate(p.PredictedCa.ToString(CultureInfo.InvariantCulture), true)
            : "—";
    }

    private static string PaText(PlayerRecord p) => p.Pa > 0
        ? MarkEstimate(p.Pa.ToString(CultureInfo.InvariantCulture), !p.PaIsReal) : "—";

    private static string StarRangeText(PlayerRecord p)
    {
        if (p.CaStarMin is not { } min || p.CaStarMax is not { } max || min < 0 || max < 0)
            return "—";
        return (min / 4f).ToString("0.#", CultureInfo.InvariantCulture) + "–" +
            (max / 4f).ToString("0.#", CultureInfo.InvariantCulture) + " 星";
    }

    private static IReadOnlyList<PanelRow> GetPanelRows(YouthSquadReading? reading, bool wide)
    {
        var development = _service?.Development;
        var preferPredicted = PreferPredicted;
        var showEstimate = ShowEstimateMarker;
        if (_rowsRevision == (development?.Revision ?? 0) && ReferenceEquals(_rowsReading, reading) &&
            _rowsView == _view && _rowsPeriod == _growthPeriod && _rowsSort == _sortByCa && _rowsWide == wide &&
            _rowsFilter == _search && _rowsPreferPredicted == preferPredicted && _rowsShowEstimate == showEstimate)
            return _rows;
        _rowsReading = reading;
        _rowsRevision = development?.Revision ?? 0;
        _rowsView = _view;
        _rowsPeriod = _growthPeriod;
        _rowsSort = _sortByCa;
        _rowsWide = wide;
        _rowsFilter = _search;
        _rowsPreferPredicted = preferPredicted;
        _rowsShowEstimate = showEstimate;
        var players = reading?.Players ?? Array.Empty<PlayerRecord>();
        if (_view == PanelView.Growth && reading is not null && development is not null)
        {
            _rows = development.Growth(reading.GameDate, players, _growthPeriod, preferPredicted).Rows.Select((r, i) =>
                new PanelRow(r.Player, i + 1, (!wide && r.Kind == AbilityKind.Predicted && showEstimate ? "~" : "") +
                    (r.Delta > 0 ? "+" : "") + r.Delta.ToString(CultureInfo.InvariantCulture),
                    r.Kind == AbilityKind.Real ? "真实 CA" : "预测 CA", true, r.Delta)).ToList();
        }
        else if (_view == PanelView.Favorites && development is not null)
        {
            _rows = development.Favorites(players, reading?.GameDate).Select((f, i) => new PanelRow(f.Player, i + 1,
                wide ? CaText(f.Player) : PaText(f.Player), PaText(f.Player), f.InCurrentSquad)).ToList();
        }
        else if (_view == PanelView.Ranking && reading is not null)
        {
            var byId = players.ToDictionary(p => p.Uid);
            _rows = GetRanking(reading).Select(r =>
            {
                var p = byId[r.PlayerUid];
                return new PanelRow(p, _sortByCa ? r.CaRank : r.PaRank,
                    wide || _sortByCa ? CaText(p) : PaText(p), PaText(p), true);
            }).ToList();
        }
        else
            _rows = Array.Empty<PanelRow>();
        _totalRows = _rows.Count;
        _rows = _rows.Where(row => _search.Matches(row.Player, preferPredicted)).ToList();
        return _rows;
    }

    private static void DrawDevelopmentList(float x, float y, float width, float footerY, YouthSquadReading? reading)
    {
        const float headerH = 30f;
        var compact = width < 590f;
        var wide = width >= 390f;
        var showAge = width >= 590f && _view != PanelView.Growth;
        var showPosition = width >= 730f && _view != PanelView.Growth;
        var showRank = width >= 450f;
        var contentW = width - 14f;
        var actionW = width < 450f ? 38f : 46f;
        var historyX = contentW - actionW - 2f;
        var favoriteX = historyX - actionW - 4f;
        var compareX = favoriteX - actionW - 4f;
        var secondW = compact ? 62f : 76f;
        var firstW = compact ? 58f : 76f;
        var secondX = compareX - 4f - secondW;
        var firstX = (wide ? secondX : compareX) - 4f - firstW;
        const float rankX = 2f;
        var rankW = compact ? 36f : 44f;
        var nameX = showRank ? rankX + rankW + 4f : 2f;
        var ageW = showAge ? 42f : 0f;
        var posW = showPosition ? 58f : 0f;
        var nameW = Mathf.Max(1f, firstX - nameX - ageW - posW - 4f);
        var ageX = nameX + nameW;
        var posX = ageX + ageW;
        var rows = GetPanelRows(reading, wide);

        DrawBorderedRect(new Rect(x, y, width, headerH), RaisedColor, DividerColor);
        if (showRank)
            Gui.Label(new Rect(x + rankX, y, rankW, headerH), _view == PanelView.Favorites ? "序号" : "排名", _headerCenterStyle);
        Gui.Label(new Rect(x + nameX, y, nameW, headerH), "姓名", _headerStyle);
        if (showAge) Gui.Label(new Rect(x + ageX, y, ageW, headerH), "年龄", _headerCenterStyle);
        if (showPosition) Gui.Label(new Rect(x + posX, y, posW, headerH), "位置", _headerCenterStyle);
        var firstLabel = _view == PanelView.Growth ? "增长" : wide || _sortByCa && _view == PanelView.Ranking ? "CA" : "PA";
        Gui.Label(new Rect(x + firstX, y, firstW, headerH), firstLabel, _headerCenterStyle);
        if (wide)
            Gui.Label(new Rect(x + secondX, y, secondW, headerH), _view == PanelView.Growth ? "来源" : "PA", _headerCenterStyle);
        Gui.Label(new Rect(x + compareX, y, actionW * 3f + 8f, headerH), "操作", _headerCenterStyle);

        var list = new Rect(x, y + headerH + 2f, width, Mathf.Max(1f, footerY - y - headerH - 6f));
        if (rows.Count == 0)
        {
            var message = _view switch
            {
                PanelView.Favorites => "暂无收藏，点击球员旁的「收藏」即可添加",
                _ when _search != new PlayerSearch() => "没有符合筛选条件的球员，请调整条件",
                PanelView.Growth => "暂无可比较的成长数据，请先保存至少两期快照",
                _ => "暂无青训数据，请载入存档后刷新",
            };
            Gui.Label(new Rect(list.x + 6f, list.y + Mathf.Min(20f, list.height / 4f), list.width - 12f, 28f),
                message, _cellCenterStyle);
            return;
        }

        var maxScroll = Mathf.Max(0f, rows.Count * RowHeight - list.height);
        var e = Event.current;
        if (e is not null && e.type == EventType.ScrollWheel && list.Contains(MousePos(e)))
        {
            _scroll.y = Mathf.Clamp(_scroll.y + e.delta.y * RowHeight, 0f, maxScroll);
            e.Use();
        }
        _scroll.y = Mathf.Clamp(_scroll.y, 0f, maxScroll);
        DrawListScrollbar(list, maxScroll);
        var hover = HandleDevelopmentRows(list, rows, nameX, nameW, compareX, favoriteX, historyX, actionW, contentW);
        Gui.BeginClip(list);
        try
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var rowY = i * RowHeight - _scroll.y;
                if (rowY + RowHeight <= 0f || rowY >= list.height) continue;
                var row = rows[i];
                var hovered = hover?.Uid == row.Player.Uid;
                if (hovered && _view != PanelView.Growth)
                {
                    _hoveredPosition = row.Player.Position;
                    var stars = StarRangeText(row.Player);
                    _hoveredStarRange = stars == "—" ? null : stars;
                }
                if (hovered)
                {
                    DrawRect(new Rect(0f, rowY, contentW, RowHeight), RowHoverColor);
                    DrawRect(new Rect(0f, rowY, 3f, RowHeight), AccentColor);
                }
                DrawRect(new Rect(0f, rowY + RowHeight - 1f, contentW, 1f), RowLineColor);
                var rank = row.Rank > 0 ? row.Rank.ToString(CultureInfo.InvariantCulture) : "—";
                if (showRank)
                    Gui.Label(new Rect(rankX, rowY, rankW, RowHeight), rank, row.Rank is > 0 and <= 3 ? _accentStyle : _cellCenterStyle);
                Gui.Label(new Rect(nameX, rowY, nameW, RowHeight), row.Active ? row.Player.Name : row.Player.Name + " · 名单外",
                    !row.Active ? _mutedStyle : hover is { Action: RowAction.Open } && hovered ? _playerNameHoverStyle : _playerNameStyle);
                if (showAge)
                    Gui.Label(new Rect(ageX, rowY, ageW, RowHeight), row.Player.Age > 0 ? row.Player.Age.ToString(CultureInfo.InvariantCulture) : "—", _cellDimStyle);
                if (showPosition)
                    Gui.Label(new Rect(posX, rowY, posW, RowHeight), row.Player.Position, _cellDimStyle);
                Gui.Label(new Rect(firstX, rowY, firstW, RowHeight), row.First,
                    _view == PanelView.Growth && row.Delta > 0 ? _accentStyle : _valueStyle);
                if (wide)
                    Gui.Label(new Rect(secondX, rowY, secondW, RowHeight), row.Second, _cellDimStyle);
                var favorite = _service?.Development.IsFavorite(row.Player.Uid) == true;
                var selected = _compareIds.Contains(row.Player.Uid);
                DrawRowButton(new Rect(compareX, rowY + 3f, actionW, 28f), selected ? "已选" : "对比", selected,
                    hovered && hover?.Action == RowAction.Compare, row.Active);
                DrawRowButton(new Rect(favoriteX, rowY + 3f, actionW, 28f),
                    favorite ? (hovered && hover?.Action == RowAction.Favorite ? "取消" : "已藏") : "收藏", favorite,
                    hovered && hover?.Action == RowAction.Favorite);
                DrawRowButton(new Rect(historyX, rowY + 3f, actionW, 28f), "走势", false,
                    hovered && hover?.Action == RowAction.History);
            }
        }
        finally { Gui.EndClip(); }
    }

    private static void DrawRowButton(Rect rect, string label, bool selected, bool hover, bool enabled = true)
    {
        if (Event.current is not null && Event.current.type != EventType.Repaint) return;
        Gui.backgroundColor = Color.white;
        Gui.Box(rect, label, !enabled ? _rowDisabledStyle : hover ? _rowHoverStyle : selected ? _rowSelectedStyle : _rowStyle);
    }

    private static RowTarget? HandleDevelopmentRows(Rect list, IReadOnlyList<PanelRow> rows,
        float nameX, float nameW, float compareX, float favoriteX, float historyX, float actionW, float contentW)
    {
        var e = Event.current;
        if (e is null) return null;
        RowTarget? target = null;
        PanelRow? row = null;
        if (list.Contains(MousePos(e)))
        {
            var localX = MousePos(e).x - list.x;
            var index = Mathf.FloorToInt((MousePos(e).y - list.y + _scroll.y) / RowHeight);
            if (index >= 0 && index < rows.Count && localX < contentW)
            {
                row = rows[index];
                if (localX >= nameX && localX < nameX + nameW && row.Active)
                    target = new RowTarget(row.Player.Uid, RowAction.Open);
                else if (localX >= compareX && localX < compareX + actionW && row.Active)
                    target = new RowTarget(row.Player.Uid, RowAction.Compare);
                else if (localX >= favoriteX && localX < favoriteX + actionW)
                    target = new RowTarget(row.Player.Uid, RowAction.Favorite);
                else if (localX >= historyX && localX < historyX + actionW)
                    target = new RowTarget(row.Player.Uid, RowAction.History);
                else
                    return HandleRowRelease(e, null, null);
            }
        }
        return HandleRowRelease(e, target, row);
    }

    private static RowTarget? HandleRowRelease(Event e, RowTarget? target, PanelRow? row)
    {
        if (e.type == EventType.MouseDown && e.button == 0)
        {
            _pressedRow = target;
            if (target.HasValue) e.Use();
        }
        else if (e.type == EventType.MouseUp && e.button == 0)
        {
            if (_pressedRow.HasValue)
            {
                if (_pressedRow == target && row is not null && target is { } hit)
                {
                    if (hit.Action == RowAction.Open) _pendingPlayerUid = hit.Uid;
                    else if (hit.Action == RowAction.Favorite) _pendingFavorite = row.Player;
                    else if (hit.Action == RowAction.Compare) ToggleComparison(hit.Uid);
                    else _pendingHistory = row.Player;
                }
                e.Use();
            }
            _pressedRow = null;
        }
        else if (e.type == EventType.MouseLeaveWindow) _pressedRow = null;
        return target;
    }

    private static void DrawListScrollbar(Rect list, float maxScroll)
    {
        var x = list.xMax - 7f;
        var track = new Rect(x, list.y + 3f, 4f, Mathf.Max(1f, list.height - 6f));
        if (maxScroll <= 0f) { _scrollDragging = false; return; }
        var thumbH = Mathf.Min(track.height, Mathf.Max(24f, track.height * list.height / (list.height + maxScroll)));
        var travel = Mathf.Max(1f, track.height - thumbH);
        var thumbY = track.y + _scroll.y / maxScroll * travel;
        var e = Event.current;
        if (e is not null)
        {
            if (e.type == EventType.MouseDown && e.button == 0 &&
                new Rect(x - 4f, track.y, 12f, track.height).Contains(MousePos(e)))
            {
                _scrollDragging = true;
                _scrollDragOffset = new Rect(x - 4f, thumbY, 12f, thumbH).Contains(MousePos(e))
                    ? MousePos(e).y - thumbY : thumbH * 0.5f;
                _scroll.y = Mathf.Clamp01((MousePos(e).y - _scrollDragOffset - track.y) / travel) * maxScroll;
                e.Use();
            }
            else if (_scrollDragging && e.type == EventType.MouseDrag)
            {
                _scroll.y = Mathf.Clamp01((MousePos(e).y - _scrollDragOffset - track.y) / travel) * maxScroll;
                e.Use();
            }
            else if (_scrollDragging && e.type is EventType.MouseUp or EventType.MouseLeaveWindow)
                _scrollDragging = false;
        }
        DrawRounded(track, RowLineColor);
        DrawRounded(new Rect(x, track.y + _scroll.y / maxScroll * travel, 4f, thumbH), AccentColor);
    }
}
