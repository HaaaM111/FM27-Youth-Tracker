using System.Globalization;
using System.Text;
using Fm27YouthTracker.Core;
using UnityEngine;

namespace Fm27YouthTracker.Plugin;

internal static partial class Overlay
{
    private static PlayerSearch _search = new();
    private static bool _filtersExpanded;
    private static bool _searchFocused;
    private static Rect _searchRect;
    private static int _searchCaret;
    private static int _searchSelectAnchor = -1;
    private static float _searchScrollX;
    private static string? _fallbackClipboard;
    private static GUIStyle? _searchStyle;
    private static GUIStyle? _searchBoxStyle;
    private static GUIStyle? _searchBoxFocusedStyle;
    private static GUIStyle? _rowStyle;
    private static GUIStyle? _rowHoverStyle;
    private static GUIStyle? _rowSelectedStyle;
    private static GUIStyle? _rowDisabledStyle;
    private static readonly List<long> _compareIds = new();
    private static PanelView _compareReturnView = PanelView.Ranking;
    private static int _toolGeneration = -1;
    private static int _selectionRevision;
    private static string? _notice;
    private static float _noticeUntil;
    private static object? _compareReading;
    private static int _compareRevision = -1;
    private static int _compareSelectionRevision = -1;
    private static PlayerRecord? _compareA;
    private static PlayerRecord? _compareB;
    private static GrowthRow? _compareGrowthA;
    private static GrowthRow? _compareGrowthB;
    private static IReadOnlyList<string> _compareAttributes = Array.Empty<string>();

    private static void UpdateToolGeneration()
    {
        var generation = _service?.ProfileGeneration ?? -1;
        if (_toolGeneration != generation)
        {
            _toolGeneration = generation;
            _compareIds.Clear();
            _selectionRevision++;
            _search = new PlayerSearch();
            _filtersExpanded = false;
            _notice = null;
            if (_view == PanelView.Compare || _view == PanelView.History) _view = PanelView.Ranking;
            ReleaseSearch();
        }
        if (_rowStyle is not null) return;
        _searchStyle = MakeLabelStyle(15, FontStyle.Normal, TextColor, TextAnchor.MiddleLeft);
        _searchBoxStyle = MakeBoxStyle(MakeBorderedRoundedTexture(SurfaceColor, DividerColor));
        _searchBoxStyle.border = new RectOffset { left = ScaledPx(6), right = ScaledPx(6), top = ScaledPx(6), bottom = ScaledPx(6) };
        _searchBoxFocusedStyle = MakeBoxStyle(MakeBorderedRoundedTexture(SurfaceColor, AccentColor));
        _searchBoxFocusedStyle.border = new RectOffset { left = ScaledPx(6), right = ScaledPx(6), top = ScaledPx(6), bottom = ScaledPx(6) };
        _rowStyle = RowStyle(SurfaceColor, RaisedColor, PanelColor, TextColor, DividerColor, AccentColor);
        _rowHoverStyle = RowStyle(RaisedColor, RaisedColor, SurfaceColor, AccentTextColor, AccentColor, AccentTextColor);
        _rowSelectedStyle = RowStyle(new Color(0.32f, 0.18f, 0.56f, 1f), RaisedColor, SurfaceColor, AccentTextColor,
            AccentColor, AccentTextColor);
        _rowDisabledStyle = RowStyle(SurfaceColor, SurfaceColor, SurfaceColor, new Color(0.40f, 0.46f, 0.54f, 1f), DividerColor);
    }

    private static GUIStyle RowStyle(Color normal, Color hover, Color active, Color text,
        Color? borderNormal = null, Color? borderHover = null)
    {
        var style = MakeButtonStyle(normal, hover, active, text, borderNormal, borderHover, fontSize: 12);
        style.padding = new RectOffset { left = 1, right = 1, top = 1, bottom = 1 };
        return style;
    }

    private static void ReleaseSearch()
    {
        _searchFocused = false;
        _searchSelectAnchor = -1;
        _searchScrollX = 0f;
    }

    private static void CancelSearchFocus()
    {
        _searchFocused = false;
        _searchSelectAnchor = -1;
        _searchScrollX = 0f;
    }

    private static void ReleaseSearchOnOutsideClick()
    {
        var e = Event.current;
        if (_searchFocused && (!Application.isFocused ||
            (e?.type == EventType.MouseDown && !_searchRect.Contains(MousePos(e)))))
            ReleaseSearch();
    }

    private static float DrawSearchToolbar(float x, float y, float width)
    {
        const float filterW = 64f;
        const float compareW = 80f;
        var fieldW = Mathf.Max(30f, width - filterW - compareW - 12f);
        _searchRect = new Rect(x, y, fieldW, 30f);
        var e = Event.current;
        if (_searchFocused && e?.type == EventType.KeyDown)
        {
            if (e.keyCode is KeyCode.Return or KeyCode.KeypadEnter or KeyCode.Escape)
            {
                ReleaseSearch();
                e.Use();
            }
            else
            {
                HandleSearchKey(e);
            }
        }
        var clicked = e?.type == EventType.MouseDown && e.button == 0 && _searchRect.Contains(MousePos(e));
        if (clicked)
        {
            _searchFocused = true;
            if (e.clickCount >= 2)
            {
                _searchSelectAnchor = 0;
                _searchCaret = _search.Query.Length;
            }
            else
            {
                _searchSelectAnchor = -1;
                _searchCaret = SearchCaretIndexAt(_search.Query, MousePos(e).x - (_searchRect.x + 9f) + _searchScrollX);
            }
            e.Use();
        }
        var query = _search.Query;
        if (_searchCaret > query.Length) _searchCaret = query.Length;
        if (_searchCaret < 0) _searchCaret = 0;
        if (_searchSelectAnchor > query.Length) _searchSelectAnchor = -1;
        DrawSearchField();
        DrawViewTab("filters", x + fieldW + 6f, y, filterW, "筛选", _filtersExpanded,
            () => { _filtersExpanded = !_filtersExpanded; });
        DrawViewTab("compare", x + fieldW + filterW + 12f, y, compareW, $"对比 {_compareIds.Count}/2",
            _compareIds.Count == 2, OpenComparison);
        y += 38f;
        if (!_filtersExpanded) return y;

        var labels = new[]
        {
            "位置 " + (_search.Position switch
            {
                PositionFilter.Goalkeeper => "门将", PositionFilter.Defender => "后卫",
                PositionFilter.Midfielder => "中场", PositionFilter.Attacker => "前场", _ => "全部",
            }),
            "年龄 " + (_search.Age switch
            {
                AgeFilter.Under17 => "≤16", AgeFilter.Under19 => "≤18", AgeFilter.Age18Plus => "≥18", _ => "全部",
            }),
            _search.MinCa == 0 ? "CA 全部" : $"CA ≥{_search.MinCa}",
            _search.MinPa == 0 ? "PA 全部" : $"PA ≥{_search.MinPa}",
        };
        var columns = width >= 480f ? 4 : 2;
        var chipW = (width - (columns - 1) * 6f) / columns;
        for (var i = 0; i < 4; i++)
        {
            var index = i;
            var selected = i switch
            {
                0 => _search.Position != PositionFilter.Any, 1 => _search.Age != AgeFilter.Any,
                2 => _search.MinCa != 0, _ => _search.MinPa != 0,
            };
            DrawViewTab("filter-" + i, x + (i % columns) * (chipW + 6f), y + (i / columns) * 34f,
                chipW, labels[i], selected, () =>
                {
                    _search = index switch
                    {
                        0 => _search with { Position = (PositionFilter)(((int)_search.Position + 1) % 5) },
                        1 => _search with { Age = (AgeFilter)(((int)_search.Age + 1) % 4) },
                        2 => _search with { MinCa = PlayerSearch.NextThreshold(_search.MinCa, 0, 80, 100, 120, 140) },
                        _ => _search with { MinPa = PlayerSearch.NextThreshold(_search.MinPa, 0, 120, 140, 160, 180) },
                    };
                });
        }
        y += (columns == 4 ? 34f : 68f);
        Gui.Label(new Rect(x, y, width - 64f, 26f), $"再次点击切换 · 显示 {_rows.Count} / {_totalRows}", _mutedStyle);
        DrawViewTab("filter-reset", x + width - 58f, y, 58f, "重置", false, () => _search = new PlayerSearch());
        return y + 32f;
    }

    private static void DrawSearchField()
    {
        Gui.Box(_searchRect, GUIContent.none, _searchFocused ? _searchBoxFocusedStyle : _searchBoxStyle);
        var query = _search.Query;
        if (query.Length == 0 && !_searchFocused)
        {
            Gui.Label(new Rect(_searchRect.x + 9f, _searchRect.y, _searchRect.width - 12f, _searchRect.height),
                "搜索姓名 / ID / 位置", _mutedStyle);
            return;
        }
        var content = new Rect(_searchRect.x + 9f, _searchRect.y + 3f,
            Mathf.Max(1f, _searchRect.width - 18f), _searchRect.height - 6f);
        _searchStyle.normal.textColor = _searchFocused ? Color.white : TextColor;
        var composition = "";
        if (_searchFocused)
        {
            try { composition = GUIUtility.compositionString ?? ""; } catch { composition = ""; }
        }
        var caret = _searchFocused ? Mathf.Clamp(_searchCaret, 0, query.Length) : query.Length;
        var shown = query.Insert(caret, composition);
        var textW = MeasureSearchText(shown);
        var caretW = MeasureSearchText(shown[..(caret + composition.Length)]);
        var scroll = 0f;
        if (_searchFocused)
        {
            if (caretW > content.width - 2f) scroll = caretW - content.width + 2f;
            else if (textW <= content.width) scroll = 0f;
            else scroll = Mathf.Min(_searchScrollX, textW - content.width + 2f);
        }
        _searchScrollX = scroll;
        Gui.BeginClip(content);
        try
        {
            if (_searchFocused && _searchSelectAnchor >= 0 && _searchSelectAnchor != caret)
            {
                var selStart = Mathf.Min(_searchSelectAnchor, caret);
                var selEnd = Mathf.Max(_searchSelectAnchor, caret);
                var sx = MeasureSearchText(query[..selStart]) - scroll;
                var ex = MeasureSearchText(query[..selEnd]) - scroll;
                DrawRect(new Rect(sx, content.height * 0.5f - 9f, Mathf.Max(1f, ex - sx), 18f),
                    new Color(0.545f, 0.239f, 1f, 0.38f));
            }
            Gui.Label(new Rect(-scroll, 0f, Mathf.Max(content.width, textW + 4f), content.height), shown, _searchStyle);
            if (_searchFocused)
                DrawRect(new Rect(caretW - scroll, content.height * 0.5f - 8f, 1.5f, 16f), new Color(1f, 1f, 1f, 0.9f));
        }
        finally { Gui.EndClip(); }
    }

    private static float MeasureSearchText(string text)
    {
        if (string.IsNullOrEmpty(text) || _searchStyle is null) return 0f;
        try { return _searchStyle.CalcSize(new GUIContent(text)).x / _uiScale; }
        catch { return text.Length * 8f; }
    }

    private static int SearchCaretIndexAt(string text, float localX)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var best = 0;
        var bestDelta = Mathf.Abs(localX);
        for (var i = 1; i <= text.Length; i++)
        {
            var delta = Mathf.Abs(localX - MeasureSearchText(text[..i]));
            if (delta <= bestDelta) { bestDelta = delta; best = i; }
        }
        return best;
    }

    private static void HandleSearchKey(Event e)
    {
        var query = _search.Query;
        var caret = Mathf.Clamp(_searchCaret, 0, query.Length);
        var anchor = _searchSelectAnchor >= 0 ? Mathf.Clamp(_searchSelectAnchor, 0, query.Length) : -1;
        var hasSelection = anchor >= 0 && anchor != caret;
        var start = hasSelection ? Mathf.Min(anchor, caret) : caret;
        var end = hasSelection ? Mathf.Max(anchor, caret) : caret;
        var ctrl = e.control || e.command;
        if (ctrl)
        {
            switch (e.keyCode)
            {
                case KeyCode.A:
                    _searchSelectAnchor = 0;
                    _searchCaret = query.Length;
                    e.Use();
                    return;
                case KeyCode.C:
                    if (hasSelection) SetClipboard(query[start..end]);
                    e.Use();
                    return;
                case KeyCode.X:
                    if (hasSelection)
                    {
                        SetClipboard(query[start..end]);
                        ApplySearchEdit(query, start, end, "");
                    }
                    e.Use();
                    return;
                case KeyCode.V:
                    var pasted = SanitizeSearchText(GetClipboard());
                    if (pasted.Length > 0) ApplySearchEdit(query, start, end, pasted);
                    e.Use();
                    return;
            }
        }
        switch (e.keyCode)
        {
            case KeyCode.LeftArrow:
                if (!e.control && !e.command)
                {
                    if (e.shift)
                    {
                        if (anchor < 0) _searchSelectAnchor = caret;
                        _searchCaret = Mathf.Max(0, (hasSelection ? start : caret) - 1);
                    }
                    else
                    {
                        _searchSelectAnchor = -1;
                        _searchCaret = hasSelection ? start : Mathf.Max(0, caret - 1);
                    }
                    e.Use();
                    return;
                }
                break;
            case KeyCode.RightArrow:
                if (!e.control && !e.command)
                {
                    if (e.shift)
                    {
                        if (anchor < 0) _searchSelectAnchor = caret;
                        _searchCaret = Mathf.Min(query.Length, (hasSelection ? end : caret) + 1);
                    }
                    else
                    {
                        _searchSelectAnchor = -1;
                        _searchCaret = hasSelection ? end : Mathf.Min(query.Length, caret + 1);
                    }
                    e.Use();
                    return;
                }
                break;
            case KeyCode.Home:
                if (e.shift) { if (anchor < 0) _searchSelectAnchor = caret; }
                else _searchSelectAnchor = -1;
                _searchCaret = 0;
                e.Use();
                return;
            case KeyCode.End:
                if (e.shift) { if (anchor < 0) _searchSelectAnchor = caret; }
                else _searchSelectAnchor = -1;
                _searchCaret = query.Length;
                e.Use();
                return;
            case KeyCode.Backspace:
                if (hasSelection) ApplySearchEdit(query, start, end, "");
                else if (caret > 0) ApplySearchEdit(query, caret - 1, caret, "");
                e.Use();
                return;
            case KeyCode.Delete:
                if (hasSelection) ApplySearchEdit(query, start, end, "");
                else if (caret < query.Length) ApplySearchEdit(query, caret, caret + 1, "");
                e.Use();
                return;
        }
        if (ctrl) return;
        var ch = e.character;
        if (ch >= ' ' && !char.IsControl(ch))
        {
            ApplySearchEdit(query, start, end, ch.ToString());
            e.Use();
        }
    }

    private static void ApplySearchEdit(string query, int start, int end, string insert)
    {
        start = Mathf.Clamp(start, 0, query.Length);
        end = Mathf.Clamp(end, start, query.Length);
        var next = SanitizeSearchText(query[..start] + insert + query[end..]);
        if (next.Length > 80) next = next[..80];
        _search = _search with { Query = next };
        _scroll = default;
        _searchCaret = Mathf.Min(next.Length, start + insert.Length);
        _searchSelectAnchor = -1;
    }

    private static string SanitizeSearchText(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            if (c >= ' ' && !char.IsControl(c)) sb.Append(c);
        return sb.ToString();
    }

    private static string GetClipboard()
    {
        try { return GUIUtility.systemCopyBuffer ?? ""; }
        catch { return _fallbackClipboard ?? ""; }
    }

    private static void SetClipboard(string text)
    {
        _fallbackClipboard = text;
        try { GUIUtility.systemCopyBuffer = text; }
        catch { }
    }

    private static void ToggleComparison(long uid)
    {
        if (_compareIds.Remove(uid)) _notice = "已移出对比";
        else if (_compareIds.Count < 2) { _compareIds.Add(uid); _notice = $"已选择 {_compareIds.Count} / 2 名球员"; }
        else _notice = "最多选择两人，请先取消一名球员";
        _selectionRevision++;
        _noticeUntil = Time.realtimeSinceStartup + 3f;
    }

    private static void OpenComparison()
    {
        _compareReturnView = _view;
        _view = PanelView.Compare;
        _scroll = default;
        ReleaseSearch();
    }

    private static void RefreshComparison(YouthSquadReading? reading)
    {
        var development = _service?.Development;
        if (ReferenceEquals(_compareReading, reading) && _compareRevision == (development?.Revision ?? -1) &&
            _compareSelectionRevision == _selectionRevision) return;
        _compareReading = reading;
        _compareRevision = development?.Revision ?? -1;
        _compareSelectionRevision = _selectionRevision;
        _compareA = reading?.Players.FirstOrDefault(p => _compareIds.Count > 0 && p.Uid == _compareIds[0]);
        _compareB = reading?.Players.FirstOrDefault(p => _compareIds.Count > 1 && p.Uid == _compareIds[1]);
        _compareGrowthA = reading is not null && _compareA is not null ? development?.CompareWindow(_compareA, reading.GameDate, 6, PreferPredicted) : null;
        _compareGrowthB = reading is not null && _compareB is not null ? development?.CompareWindow(_compareB, reading.GameDate, 6, PreferPredicted) : null;
        _compareAttributes = (_compareA?.Attributes.Keys ?? Enumerable.Empty<string>())
            .Concat(_compareB?.Attributes.Keys ?? Enumerable.Empty<string>()).Distinct(StringComparer.Ordinal)
            .OrderByDescending(key => _compareA?.Attributes.ContainsKey(key) == true && _compareB?.Attributes.ContainsKey(key) == true)
            .ThenBy(key => key, StringComparer.Ordinal).ToList();
    }

    private static void DrawComparison(float x, float y, float width, float footerY, YouthSquadReading? reading)
    {
        RefreshComparison(reading);
        DrawViewTab("compare-back", x, y, 72f, "返回列表", false, () => _view = _compareReturnView);
        DrawViewTab("compare-clear", x + 78f, y, 58f, "清空", false, () =>
        {
            _compareIds.Clear(); _selectionRevision++;
        });
        y += 40f;
        var labelW = Mathf.Min(96f, width * 0.28f);
        var colW = (width - labelW) / 2f;
        DrawBorderedRect(new Rect(x, y, width, 34f), RaisedColor, DividerColor);
        Gui.Label(new Rect(x + 6f, y, labelW - 8f, 34f), "球员", _headerStyle);
        if (_compareA is { } ca)
            Clickable("compare-open-a", new Rect(x + labelW, y, colW, 34f), ca.Name, _playerNameStyle,
                () => _pendingPlayerUid = ca.Uid, _playerNameHoverStyle);
        else
            Gui.Label(new Rect(x + labelW, y, colW, 34f), "选择球员 A", _headerCenterStyle);
        if (_compareB is { } cb)
            Clickable("compare-open-b", new Rect(x + labelW + colW, y, colW, 34f), cb.Name, _playerNameStyle,
                () => _pendingPlayerUid = cb.Uid, _playerNameHoverStyle);
        else
            Gui.Label(new Rect(x + labelW + colW, y, colW, 34f), "选择球员 B", _headerCenterStyle);
        y += 38f;
        if (_compareA is null || _compareB is null)
        {
            Gui.Label(new Rect(x, y + 12f, width, 30f), "返回列表，在两名球员旁点击「对比」", _cellCenterStyle);
            if (_compareIds.Count > 0)
                DrawViewTab("compare-remove-a", x, y + 48f, 90f, "移除 A", false, () => ToggleComparison(_compareIds[0]));
            if (_compareIds.Count > 1)
                DrawViewTab("compare-remove-b", x + 96f, y + 48f, 90f, "移除 B", false, () => ToggleComparison(_compareIds[1]));
            return;
        }
        var a = _compareA;
        var b = _compareB;
        DrawCompareLine(x, ref y, width, labelW, colW, "年龄", a.Age.ToString(CultureInfo.InvariantCulture), b.Age.ToString(CultureInfo.InvariantCulture));
        DrawCompareLine(x, ref y, width, labelW, colW, "位置", a.Position, b.Position);
        DrawCompareLine(x, ref y, width, labelW, colW, "CA", CaText(a), CaText(b));
        DrawCompareLine(x, ref y, width, labelW, colW, "PA", PaText(a), PaText(b));
        DrawCompareLine(x, ref y, width, labelW, colW, "CA 星级", StarRangeText(a), StarRangeText(b));
        DrawCompareLine(x, ref y, width, labelW, colW, "潜力余量", GapText(a), GapText(b));
        DrawCompareLine(x, ref y, width, labelW, colW, "兑现度", SquadAnalytics.FormatCompletion(a, PreferPredicted), SquadAnalytics.FormatCompletion(b, PreferPredicted));
        DrawCompareLine(x, ref y, width, labelW, colW, "近 6 月", GrowthText(_compareGrowthA), GrowthText(_compareGrowthB));
        DrawBorderedRect(new Rect(x, y + 3f, width, 28f), RaisedColor, DividerColor);
        Gui.Label(new Rect(x + 6f, y + 3f, labelW - 8f, 28f), "属性", _headerStyle);
        Gui.Label(new Rect(x + labelW, y + 3f, width - labelW, 28f), "高值以紫色标示", _hintStyle);
        y += 34f;
        var list = new Rect(x, y, width, Mathf.Max(1f, footerY - y - 4f));
        var maxScroll = Mathf.Max(0f, _compareAttributes.Count * RowHeight - list.height);
        var e = Event.current;
        if (e?.type == EventType.ScrollWheel && list.Contains(MousePos(e)))
        {
            _scroll.y = Mathf.Clamp(_scroll.y + e.delta.y * RowHeight, 0f, maxScroll);
            e.Use();
        }
        _scroll.y = Mathf.Clamp(_scroll.y, 0f, maxScroll);
        DrawListScrollbar(list, maxScroll);
        Gui.BeginClip(list);
        try
        {
            for (var i = 0; i < _compareAttributes.Count; i++)
            {
                var rowY = i * RowHeight - _scroll.y;
                if (rowY + RowHeight <= 0 || rowY >= list.height) continue;
                var key = _compareAttributes[i];
                var hasA = a.Attributes.TryGetValue(key, out var av);
                var hasB = b.Attributes.TryGetValue(key, out var bv);
                DrawRect(new Rect(0, rowY + RowHeight - 1f, width - 14f, 1f), RowLineColor);
                Gui.Label(new Rect(6f, rowY, labelW - 8f, RowHeight), AttributeNames.GetValueOrDefault(key, key), _cellStyle);
                Gui.Label(new Rect(labelW, rowY, colW, RowHeight), hasA ? av.ToString() : "—",
                    hasA && hasB && av > bv ? _accentStyle : _cellCenterStyle);
                Gui.Label(new Rect(labelW + colW, rowY, colW, RowHeight), hasB ? bv.ToString() : "—",
                    hasA && hasB && bv > av ? _accentStyle : _cellCenterStyle);
            }
        }
        finally { Gui.EndClip(); }
    }

    private static string GapText(PlayerRecord p) =>
        SquadAnalytics.FormatGap(p, PreferPredicted, ShowEstimateMarker);

    private static string GrowthText(GrowthRow? row) => row is null ? "—" :
        (row.Delta > 0 ? "+" : "") + row.Delta.ToString(CultureInfo.InvariantCulture) +
        (row.Kind == AbilityKind.Predicted ? " (预测)" : " (CA)");

    private static void DrawCompareLine(float x, ref float y, float width, float labelW, float colW,
        string label, string a, string b)
    {
        Gui.Label(new Rect(x + 6f, y, labelW - 8f, 28f), label, _cellStyle);
        Gui.Label(new Rect(x + labelW, y, colW, 28f), a, _valueStyle);
        Gui.Label(new Rect(x + labelW + colW, y, colW, 28f), b, _valueStyle);
        DrawRect(new Rect(x, y + 27f, width, 1f), DividerColor);
        y += 28f;
    }
}
