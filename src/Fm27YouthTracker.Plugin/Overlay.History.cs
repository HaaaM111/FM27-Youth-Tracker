using System.Globalization;
using Fm27YouthTracker.Core;
using UnityEngine;

namespace Fm27YouthTracker.Plugin;

internal static partial class Overlay
{
    private static IReadOnlyList<DevelopmentPoint>? _plotPoints;
    private static HistoryMetric _plotMetric;
    private static string? _plotAttribute;
    private static AbilityPlotModel? _plot;
    private static IReadOnlyList<DevelopmentPoint>? _changePoints;
    private static IReadOnlyList<AttributeChange> _changes = Array.Empty<AttributeChange>();
    private static string? _selectedAttribute;
    private static string? _pressedAttribute;

    private static readonly Dictionary<string, string> AttributeNames = new(StringComparer.Ordinal)
    {
        ["Acceleration"] = "爆发力", ["AerialReach"] = "制空能力", ["Agility"] = "灵活",
        ["Anticipation"] = "预判", ["Bravery"] = "勇敢", ["CommandOfArea"] = "统率禁区",
        ["Communication"] = "沟通交流", ["Composure"] = "镇定", ["Concentration"] = "集中",
        ["Crossing"] = "传中", ["Decisions"] = "决断", ["Dribbling"] = "盘带",
        ["Finishing"] = "射门", ["FirstTouch"] = "停球", ["Handling"] = "手控球",
        ["Heading"] = "头球", ["JumpingReach"] = "弹跳", ["Kicking"] = "开大脚",
        ["LongShots"] = "远射", ["Marking"] = "盯人", ["Movement"] = "无球跑动",
        ["OneOnOnes"] = "一对一", ["Pace"] = "速度", ["Passing"] = "传球",
        ["Positioning"] = "防守站位", ["Reflexes"] = "反应", ["Stamina"] = "耐力",
        ["Strength"] = "强壮", ["Tackling"] = "抢断", ["Technique"] = "技术",
        ["Throwing"] = "手抛球", ["Vision"] = "视野", ["WorkRate"] = "工作投入",
    };

    private static void DrawHistory(float x, float y, float width, float footerY, YouthSquadReading? reading)
    {
        DrawViewTab("history-back", x, y, 72f, "返回列表", false, () => _view = _returnView);
        DrawViewTab("history-ca", x + 82f, y, 48f, "CA", _historyMetric == HistoryMetric.Ca,
            () => { _historyMetric = HistoryMetric.Ca; _selectedAttribute = null; });
        DrawViewTab("history-pa", x + 136f, y, 48f, "PA", _historyMetric == HistoryMetric.Pa,
            () => { _historyMetric = HistoryMetric.Pa; _selectedAttribute = null; });
        DrawViewTab("history-attributes", x + 190f, y, 58f, "属性", _historyMetric == HistoryMetric.Attributes,
            () => { _historyMetric = HistoryMetric.Attributes; _selectedAttribute = null; });
        y += 39f;
        Gui.Label(new Rect(x, y, 64f, 28f), "时间范围", _headerStyle);
        DrawViewTab("history-3", x + 70f, y, 60f, "3 个月", _historyMonths == 3, () => _historyMonths = 3);
        DrawViewTab("history-6", x + 136f, y, 60f, "6 个月", _historyMonths == 6, () => _historyMonths = 6);
        DrawViewTab("history-12", x + 202f, y, 70f, "12 个月", _historyMonths == 12, () => _historyMonths = 12);
        y += 40f;
        Gui.Label(new Rect(x, y, width, 24f), _detailName + "  ·  成长记录", _headerStyle);
        y += 28f;

        if (reading is null || _service is null)
        {
            Gui.Label(new Rect(x, y, width, 28f), "等待游戏数据载入", _cellCenterStyle);
            return;
        }
        var development = _service.Development;
        if (_pointsRevision != development.Revision || _pointsUid != _detailUid ||
            _pointsThrough != reading.GameDate || _pointsMonths != _historyMonths)
        {
            _points = development.Points(_detailUid, reading.GameDate, _historyMonths);
            _pointsRevision = development.Revision;
            _pointsUid = _detailUid;
            _pointsThrough = reading.GameDate;
            _pointsMonths = _historyMonths;
        }
        if (_points.Count < 2)
        {
            Gui.Label(new Rect(x, y + 8f, width, 28f), "此范围内至少需要两期球员快照", _cellCenterStyle);
            Gui.Label(new Rect(x, y + 38f, width, 24f), "保存快照后，后续记录会出现在这里", _cellDimStyle);
            return;
        }
        if (_historyMetric == HistoryMetric.Attributes && _selectedAttribute is { } attribute)
        {
            DrawViewTab("attribute-back", x, y, 84f, "属性列表", false, () => _selectedAttribute = null);
            Gui.Label(new Rect(x + 94f, y, width - 94f, 30f),
                AttributeNames.GetValueOrDefault(attribute, attribute), _headerStyle);
            DrawAbilityHistory(x, y + 36f, width, footerY, _points, _historyMetric, attribute);
        }
        else if (_historyMetric == HistoryMetric.Attributes)
            DrawAttributeHistory(x, y, width, footerY, _points);
        else
            DrawAbilityHistory(x, y, width, footerY, _points, _historyMetric);
    }

    private static void DrawAbilityHistory(float x, float y, float width, float footerY,
        IReadOnlyList<DevelopmentPoint> points, HistoryMetric metric, string? attribute = null)
    {
        if (!ReferenceEquals(_plotPoints, points) || _plotMetric != metric || _plotAttribute != attribute)
        {
            _plotPoints = points;
            _plotMetric = metric;
            _plotAttribute = attribute;
            var coreMetric = attribute is not null ? AbilityPlotMetric.Attribute
                : metric == HistoryMetric.Ca ? AbilityPlotMetric.Ca : AbilityPlotMetric.Pa;
            _plot = DevelopmentPlot.Build(points, coreMetric, attribute);
        }
        if (_plot is not { HasValues: true } plotModel)
        {
            Gui.Label(new Rect(x, y, width, 28f), attribute is null ? "这些快照没有可用的能力值" : "这些快照没有该属性数据", _cellCenterStyle);
            return;
        }
        var source = attribute is not null ? "可见属性 · 1–20" : plotModel.UniformKind is null ? "来源有变化，异源点不连线" : plotModel.UniformKind.Value switch
        {
            AbilityKind.Real => "真实值",
            AbilityKind.Predicted => "预测 CA",
            _ => "感知 PA",
        };
        Gui.Label(new Rect(x, y, width, 22f),
            $"{points[0].Date:yyyy-MM-dd} 至 {points[^1].Date:yyyy-MM-dd}  ·  {source}", _mutedStyle);
        y += 28f;
        var plot = new Rect(x + 42f, y + 6f, Mathf.Max(1f, width - 50f), Mathf.Max(1f, footerY - y - 38f));
        var min = plotModel.Min;
        var max = plotModel.Max;
        var firstDate = points[0].Date;
        var lastDate = points[^1].Date;
        Vector2 Position(AbilityPlotSample sample)
        {
            var (nx, ny) = DevelopmentPlot.Project(sample.Date, sample.Value, firstDate, lastDate, min, max);
            return new Vector2(plot.x + nx * plot.width, plot.y + ny * plot.height);
        }

        DrawBorderedRect(plot, SurfaceColor, RowLineColor);
        for (var i = 0; i <= 4; i++)
        {
            var lineY = plot.y + plot.height * i / 4f;
            var label = (max - (max - min) * i / 4.0).ToString("0.#", CultureInfo.InvariantCulture);
            DrawRect(new Rect(plot.x, lineY, plot.width, 1f), RowLineColor);
            Gui.Label(new Rect(x, lineY - 10f, 36f, 20f), label, _cellDimStyle);
        }
        foreach (var (from, to) in plotModel.Segments)
        {
            if (plotModel.Samples[from] is { } a && plotModel.Samples[to] is { } b)
                DrawPlotLine(Position(a), Position(b), KindDotColor(a.Kind));
        }
        foreach (var sample in plotModel.Samples)
        {
            if (sample is not { } current) continue;
            var end = Position(current);
            DrawRect(new Rect(end.x - 3f, end.y - 3f, 6f, 6f), KindDotColor(current.Kind));
        }
        Gui.Label(new Rect(plot.x, plot.yMax + 5f, plot.width / 2f, 20f), points[0].Date.ToString("yyyy-MM-dd"), _mutedStyle);
        Gui.Label(new Rect(plot.x + plot.width / 2f, plot.yMax + 5f, plot.width / 2f, 20f),
            points[^1].Date.ToString("yyyy-MM-dd"), _hintStyle);
    }

    // Drawn as short axis-aligned GUI.Box segments; avoids GUI.matrix rotation under IL2CPP.
    private static void DrawPlotLine(Vector2 start, Vector2 end, Color color)
    {
        var dx = end.x - start.x;
        var dy = end.y - start.y;
        var length = Mathf.Sqrt(dx * dx + dy * dy);
        if (length < 0.1f) return;
        const float step = 1.5f;
        const float thickness = 2.5f;
        var steps = Mathf.Max(1, Mathf.CeilToInt(length / step));
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)steps;
            var px = start.x + dx * t;
            var py = start.y + dy * t;
            DrawRect(new Rect(px - thickness * 0.5f, py - thickness * 0.5f, thickness, thickness), color);
        }
    }

    private static void DrawAttributeHistory(float x, float y, float width, float footerY,
        IReadOnlyList<DevelopmentPoint> points)
    {
        if (!ReferenceEquals(_changePoints, points))
        {
            _changePoints = points;
            _changes = DevelopmentHistory.AttributeChanges(points, includeUnchanged: true);
        }
        var changes = _changes;
        Gui.Label(new Rect(x, y, width, 24f),
            $"{points[0].Date:yyyy-MM-dd} 至 {points[^1].Date:yyyy-MM-dd}  ·  点击属性查看走势", _mutedStyle);
        y += 28f;
        if (changes.Count == 0)
        {
            Gui.Label(new Rect(x, y, width, 28f), "首末两期没有共同可见的属性数据", _cellCenterStyle);
            return;
        }
        DrawBorderedRect(new Rect(x, y, width, 30f), RaisedColor, DividerColor);
        Gui.Label(new Rect(x + 8f, y, width - 180f, 30f), "属性", _headerStyle);
        Gui.Label(new Rect(x + width - 174f, y, 50f, 30f), "此前", _headerCenterStyle);
        Gui.Label(new Rect(x + width - 118f, y, 50f, 30f), "现在", _headerCenterStyle);
        Gui.Label(new Rect(x + width - 62f, y, 50f, 30f), "变化", _headerCenterStyle);
        var list = new Rect(x, y + 32f, width, Mathf.Max(1f, footerY - y - 36f));
        var maxScroll = Mathf.Max(0f, changes.Count * RowHeight - list.height);
        var e = Event.current;
        if (e is not null && e.type == EventType.ScrollWheel && list.Contains(MousePos(e)))
        {
            _scroll.y = Mathf.Clamp(_scroll.y + e.delta.y * RowHeight, 0f, maxScroll);
            e.Use();
        }
        _scroll.y = Mathf.Clamp(_scroll.y, 0f, maxScroll);
        DrawListScrollbar(list, maxScroll);
        string? hovered = null;
        if (e is not null && list.Contains(MousePos(e)) && MousePos(e).x < list.xMax - 14f)
        {
            var index = Mathf.FloorToInt((MousePos(e).y - list.y + _scroll.y) / RowHeight);
            if (index >= 0 && index < changes.Count) hovered = changes[index].Name;
        }
        if (e?.type == EventType.MouseDown && e.button == 0 && hovered is not null)
        {
            _pressedAttribute = hovered;
            e.Use();
        }
        else if (e?.type == EventType.MouseUp && e.button == 0 && _pressedAttribute is not null)
        {
            if (_pressedAttribute == hovered)
            {
                _selectedAttribute = hovered;
                _scroll = default;
            }
            _pressedAttribute = null;
            e.Use();
        }
        else if (e?.type == EventType.MouseLeaveWindow) _pressedAttribute = null;
        Gui.BeginClip(list);
        try
        {
            for (var i = 0; i < changes.Count; i++)
            {
                var rowY = i * RowHeight - _scroll.y;
                if (rowY + RowHeight <= 0 || rowY >= list.height) continue;
                var change = changes[i];
                if (hovered == change.Name)
                {
                    DrawRect(new Rect(0, rowY, width - 14f, RowHeight), RowHoverColor);
                    DrawRect(new Rect(0, rowY, 3f, RowHeight), AccentColor);
                }
                DrawRect(new Rect(0, rowY + RowHeight - 1f, width - 14f, 1f), RowLineColor);
                Gui.Label(new Rect(8f, rowY, width - 180f, RowHeight),
                    AttributeNames.GetValueOrDefault(change.Name, change.Name), hovered == change.Name ? _playerNameHoverStyle : _playerNameStyle);
                Gui.Label(new Rect(width - 174f, rowY, 50f, RowHeight), change.Before.ToString(), _cellDimStyle);
                Gui.Label(new Rect(width - 118f, rowY, 50f, RowHeight), change.After.ToString(), _valueStyle);
                Gui.Label(new Rect(width - 62f, rowY, 50f, RowHeight),
                    (change.Delta > 0 ? "+" : "") + change.Delta.ToString(CultureInfo.InvariantCulture),
                    change.Delta > 0 ? _accentStyle : _cellDimStyle);
            }
        }
        finally { Gui.EndClip(); }
    }
}
