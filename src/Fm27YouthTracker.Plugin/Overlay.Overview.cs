using System.Globalization;
using Fm27YouthTracker.Core;
using UnityEngine;

namespace Fm27YouthTracker.Plugin;

internal static partial class Overlay
{
    private static object? _overviewReading;
    private static bool _overviewPreferPredicted;
    private static SquadSummary? _overviewSummary;
    private static string? _pressedOverviewId;

    private static SquadSummary GetOverviewSummary(YouthSquadReading reading)
    {
        var preferPredicted = PreferPredicted;
        if (ReferenceEquals(_overviewReading, reading) && _overviewPreferPredicted == preferPredicted &&
            _overviewSummary is not null)
            return _overviewSummary;
        _overviewReading = reading;
        _overviewPreferPredicted = preferPredicted;
        _overviewSummary = SquadAnalytics.Summarize(reading.Players, topUpsideLimit: 8, preferPredicted);
        return _overviewSummary;
    }

    private static void DrawOverview(float x, float y, float width, float footerY, YouthSquadReading? reading)
    {
        if (reading is null || reading.Players.Count == 0)
        {
            Gui.Label(new Rect(x, y + 20f, width, 30f), "暂无青训数据，请载入存档后刷新", _cellCenterStyle);
            return;
        }

        var summary = GetOverviewSummary(reading);
        var contentH = EstimateOverviewHeight(summary, width);
        var viewRect = new Rect(x, y, width, Mathf.Max(1f, footerY - y - 4f));
        var maxScroll = Mathf.Max(0f, contentH - viewRect.height);
        var e = Event.current;
        if (e?.type == EventType.ScrollWheel && viewRect.Contains(MousePos(e)))
        {
            _scroll.y = Mathf.Clamp(_scroll.y + e.delta.y * RowHeight, 0f, maxScroll);
            e.Use();
        }
        _scroll.y = Mathf.Clamp(_scroll.y, 0f, maxScroll);
        DrawListScrollbar(viewRect, maxScroll);

        var innerW = maxScroll > 0f ? width - 14f : width;
        var hoveredKey = "";
        Action? pendingAction = null;

        Gui.BeginClip(viewRect);
        try
        {
            var curY = -_scroll.y;
            var cols = innerW >= 540f ? 4 : 2;
            var cardGap = 8f;
            var cardW = (innerW - cardGap * (cols - 1)) / cols;
            const float cardH = 58f;

            var cards = new[]
            {
                ("在队人数", summary.TotalPlayers.ToString(CultureInfo.InvariantCulture),
                    $"均龄 {FormatOneDecimal(summary.AverageAge)} 岁", TextColor),
                ("平均 CA / PA", $"{FormatOneDecimal(summary.AverageCa)} / {FormatOneDecimal(summary.AveragePa)}",
                    PreferPredicted
                        ? $"统一预测 CA · 共 {summary.WithPredictedCaCount} 人"
                        : $"真实 CA {summary.WithRealCaCount} · 预测 {summary.WithPredictedCaCount}", TextColor),
                ("潜力兑现度", summary.AverageCompletionPercent > 0
                    ? summary.AverageCompletionPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%" : "—",
                    $"平均余量 {FormatSignedOneDecimal(summary.AverageGap)}", TextColor),
                ("高潜梯队", $"PA≥150: {summary.HighPotentialCount}",
                    $"PA≥170: {summary.WonderkidCount} 名", TextColor),
            };

            for (var i = 0; i < cards.Length; i++)
            {
                var col = i % cols;
                var row = i / cols;
                var cx = col * (cardW + cardGap);
                var cy = curY + row * (cardH + cardGap);
                DrawOverviewCard(new Rect(cx, cy, cardW, cardH), cards[i].Item1, cards[i].Item2, cards[i].Item3, cards[i].Item4);
            }
            curY += ((cards.Length + cols - 1) / cols) * (cardH + cardGap) + 6f;

            // Section: Position breakdown (clickable to filter ranking)
            DrawSectionHeader(innerW, curY);
            Gui.Label(new Rect(8f, curY, innerW * 0.45f, 28f), "位置分布", _headerStyle);
            Gui.Label(new Rect(innerW * 0.45f, curY, innerW * 0.55f - 8f, 28f), "点击位置跳转筛选", _hintStyle);
            curY += 32f;

            var maxPosCount = Math.Max(1, summary.Positions.Max(p => p.Count));
            foreach (var pos in summary.Positions)
            {
                var rowRect = new Rect(0f, curY, innerW, 30f);
                var key = "pos-" + pos.Group;
                var isHover = HandleOverviewClick(viewRect, rowRect, key, pos.Count > 0, ref hoveredKey, () =>
                {
                    _search = new PlayerSearch(Position: pos.Group);
                    _filtersExpanded = true;
                    _sortByCa = false;
                    _view = PanelView.Ranking;
                    _scroll = default;
                }, ref pendingAction);

                if (isHover) { DrawRect(rowRect, RowHoverColor); DrawRect(new Rect(0f, rowRect.y, 3f, rowRect.height), AccentColor); }
                else DrawRect(rowRect, SurfaceColor);
                DrawRect(new Rect(0f, curY + 29f, innerW, 1f), RowLineColor);

                var labelW = 48f;
                var countW = 46f;
                var statsW = innerW >= 500f ? 150f : 112f;
                var barX = labelW + countW + 8f;
                var barW = Mathf.Max(20f, innerW - barX - statsW - 10f);

                Gui.Label(new Rect(8f, curY, labelW, 30f), pos.Label,
                    pos.Count > 0 && isHover ? _playerNameHoverStyle : _cellStyle);
                Gui.Label(new Rect(labelW, curY, countW, 30f), $"{pos.Count} 人", _cellDimStyle);

                DrawRounded(new Rect(barX, curY + 10f, barW, 10f), DividerColor);
                if (pos.Count > 0)
                {
                    var fillW = Mathf.Max(4f, barW * pos.Count / maxPosCount);
                    DrawRounded(new Rect(barX, curY + 10f, fillW, 10f), AccentColor);
                }

                var statText = pos.Count > 0
                    ? $"CA {FormatOneDecimal(pos.AverageCa)} · PA {FormatOneDecimal(pos.AveragePa)}"
                    : "—";
                Gui.Label(new Rect(innerW - statsW - 6f, curY, statsW, 30f), statText, _hintStyle);
                curY += 32f;
            }
            curY += 10f;

            // Section: Age buckets
            DrawSectionHeader(innerW, curY);
            Gui.Label(new Rect(8f, curY, innerW - 16f, 28f), "年龄结构", _headerStyle);
            curY += 32f;

            var maxAgeCount = Math.Max(1, summary.AgeBuckets.Max(b => b.Count));
            foreach (var bucket in summary.AgeBuckets)
            {
                var rowRect = new Rect(0f, curY, innerW, 28f);
                DrawRect(rowRect, SurfaceColor);
                DrawRect(new Rect(0f, curY + 27f, innerW, 1f), RowLineColor);

                var labelW = 68f;
                var countW = 46f;
                var statsW = innerW >= 500f ? 150f : 112f;
                var barX = labelW + countW + 8f;
                var barW = Mathf.Max(20f, innerW - barX - statsW - 10f);

                Gui.Label(new Rect(8f, curY, labelW, 28f), bucket.Label, _cellStyle);
                Gui.Label(new Rect(labelW, curY, countW, 28f), $"{bucket.Count} 人", _cellDimStyle);

                DrawRounded(new Rect(barX, curY + 9f, barW, 10f), DividerColor);
                if (bucket.Count > 0)
                {
                    var fillW = Mathf.Max(4f, barW * bucket.Count / maxAgeCount);
                    DrawRounded(new Rect(barX, curY + 9f, fillW, 10f), EstimateColor);
                }

                var statText = bucket.Count > 0
                    ? $"CA {FormatOneDecimal(bucket.AverageCa)} · PA {FormatOneDecimal(bucket.AveragePa)}"
                    : "—";
                Gui.Label(new Rect(innerW - statsW - 6f, curY, statsW, 28f), statText, _hintStyle);
                curY += 30f;
            }
            curY += 10f;

            // Section: Top Upside (PA - CA)
            DrawSectionHeader(innerW, curY);
            Gui.Label(new Rect(8f, curY, innerW * 0.5f, 28f), "潜力余量榜 (PA - CA)", _headerStyle);
            Gui.Label(new Rect(innerW * 0.5f, curY, innerW * 0.5f - 8f, 28f), "点击姓名进入球员页面", _hintStyle);
            curY += 32f;

            if (summary.TopUpside.Count == 0)
            {
                Gui.Label(new Rect(8f, curY, innerW - 16f, 28f), "当前缺少同时具备 CA 和 PA 的球员数据", _cellDimStyle);
            }
            else
            {
                for (var i = 0; i < summary.TopUpside.Count; i++)
                {
                    var entry = summary.TopUpside[i];
                    var rowRect = new Rect(0f, curY, innerW, RowHeight);
                    var key = "upside-" + entry.Player.Uid;
                    var isHover = HandleOverviewClick(viewRect, rowRect, key, true, ref hoveredKey, () =>
                    {
                        _pendingPlayerUid = entry.Player.Uid;
                    }, ref pendingAction);

                    if (isHover) { DrawRect(rowRect, RowHoverColor); DrawRect(new Rect(0f, rowRect.y, 3f, rowRect.height), AccentColor); }
                    else if ((i & 1) == 1) DrawRect(rowRect, SurfaceColor);
                    DrawRect(new Rect(0f, curY + RowHeight - 1f, innerW, 1f), RowLineColor);

                    var rankW = 30f;
                    var gapW = 60f;
                    var pctW = 58f;
                    var posW = innerW >= 480f ? 52f : 0f;
                    var nameW = Mathf.Max(40f, innerW - rankW - gapW - pctW - posW - 16f);

                    Gui.Label(new Rect(4f, curY, rankW, RowHeight), (i + 1).ToString(CultureInfo.InvariantCulture),
                        i < 3 ? _accentStyle : _cellCenterStyle);
                    Gui.Label(new Rect(rankW + 4f, curY, nameW, RowHeight), entry.Player.Name,
                        isHover ? _playerNameHoverStyle : _playerNameStyle);
                    var xCursor = rankW + nameW + 4f;
                    if (posW > 0f)
                    {
                        Gui.Label(new Rect(xCursor, curY, posW, RowHeight), entry.Player.Position, _cellDimStyle);
                        xCursor += posW;
                    }
                    var prefix = ShowEstimateMarker && (entry.CaIsPredicted || !entry.PaIsReal) ? "~" : "";
                    var gapText = prefix + (entry.Gap > 0 ? "+" : "") + entry.Gap.ToString(CultureInfo.InvariantCulture);
                    Gui.Label(new Rect(xCursor, curY, gapW, RowHeight), gapText, entry.Gap > 0 ? _accentStyle : _valueStyle);
                    Gui.Label(new Rect(xCursor + gapW, curY, pctW, RowHeight),
                        entry.CompletionPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%", _cellDimStyle);
                    curY += RowHeight;
                }
            }
        }
        finally { Gui.EndClip(); }

        pendingAction?.Invoke();
        if (e?.type == EventType.MouseUp && e.button == 0)
            _pressedOverviewId = null;
        else if (e?.type == EventType.MouseLeaveWindow)
            _pressedOverviewId = null;
    }

    private static float EstimateOverviewHeight(SquadSummary summary, float width)
    {
        var cols = width >= 540f ? 4 : 2;
        var cardRows = (4 + cols - 1) / cols;
        var cardsH = cardRows * 66f + 6f;
        var posH = 32f + summary.Positions.Count * 32f + 10f;
        var ageH = 32f + summary.AgeBuckets.Count * 30f + 10f;
        var upsideRows = Math.Max(1, summary.TopUpside.Count);
        var upsideH = 32f + upsideRows * RowHeight + 8f;
        return cardsH + posH + ageH + upsideH;
    }

    private static void DrawSectionHeader(float innerW, float curY)
    {
        DrawBorderedRect(new Rect(0f, curY, innerW, 28f), RaisedColor, DividerColor);
        DrawRect(new Rect(1f, curY + 1f, 3f, 26f), AccentColor);
    }

    private static void DrawOverviewCard(Rect rect, string title, string value, string sub, Color valueColor)
    {
        DrawBorderedRect(rect, SurfaceColor, DividerColor);
        DrawRect(new Rect(rect.x + 1f, rect.y + 1f, 3f, rect.height - 2f), valueColor);
        Gui.Label(new Rect(rect.x + 10f, rect.y + 4f, rect.width - 14f, 16f), title, _mutedStyle);
        var prev = _valueStyle.normal.textColor;
        _valueStyle.normal.textColor = valueColor;
        _valueStyle.alignment = TextAnchor.MiddleLeft;
        Gui.Label(new Rect(rect.x + 10f, rect.y + 20f, rect.width - 14f, 20f), value, _valueStyle);
        _valueStyle.normal.textColor = prev;
        _valueStyle.alignment = TextAnchor.MiddleCenter;
        Gui.Label(new Rect(rect.x + 10f, rect.y + 40f, rect.width - 14f, 16f), sub, _cellDimStyle);
    }

    private static bool HandleOverviewClick(Rect clipRect, Rect localRect, string id, bool enabled,
        ref string hoveredKey, Action onClick, ref Action? pendingAction)
    {
        var e = Event.current;
        if (e is null || !enabled) return false;
        var localMouse = MousePos(e);
        var inside = localRect.Contains(localMouse);
        if (!inside) return false;
        hoveredKey = id;
        if (e.type == EventType.MouseDown && e.button == 0)
        {
            _pressedOverviewId = id;
            e.Use();
        }
        else if (e.type == EventType.MouseUp && e.button == 0 && _pressedOverviewId == id)
        {
            pendingAction = onClick;
            _pressedOverviewId = null;
            e.Use();
        }
        return true;
    }

    private static string FormatOneDecimal(double value) =>
        value > 0 ? value.ToString("0.#", CultureInfo.InvariantCulture) : "—";

    private static string FormatSignedOneDecimal(double value) =>
        value == 0 ? "0" : (value > 0 ? "+" : "") + value.ToString("0.#", CultureInfo.InvariantCulture);
}
