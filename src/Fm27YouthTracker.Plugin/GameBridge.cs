using System.Globalization;
using System.Text;
using FM.UI.VisualFunctions;
using Fm27YouthTracker.Core;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;

namespace Fm27YouthTracker.Plugin;

public sealed record YouthSquadReading(
    DateOnly GameDate,
    string Season,
    IReadOnlyList<PlayerRecord> Players,
    bool RealCaAvailable = false,
    bool RealPaAvailable = false);

/// <summary>
/// Read-only gateway to the running save (manager club -> youth squads -> players).
/// The only module allowed to touch game internals; never calls setters on game data.
/// Synthetic slots only hold copied references for reading and are removed when the bridge is disposed.
/// </summary>
public sealed class GameBridge : IDisposable
{
    private const string DatePath = "game.CurrentGameDate";
    private const string SyntheticSlotPrefix = "fm27yt/read/s";
    private const string ClubLoanPlayersPath = "game.GameCurrentManager.Club.PlayersOutOnLoan";

    private static readonly string[] TeamPlayerPaths =
    {
        "game.GameCurrentManager.Club.HighestLevelYouthTeam.Players",
        "game.GameCurrentManager.Club.SecondHighestLevelYouthTeam.Players",
    };

    private static readonly string[] TeamLoanPlayerPaths =
    {
        "game.GameCurrentManager.Club.HighestLevelYouthTeam.PlayersOutOnLoan",
        "game.GameCurrentManager.Club.SecondHighestLevelYouthTeam.PlayersOutOnLoan",
    };

    private static readonly string[] SlotBoundProps =
    {
        "UniqueId", "Name", "DateOfBirth", "Age",
        "BestPositionMask", "BestPositionShortString", "PerceivedPotentialAbility",
    };

    private static readonly string[] CaPropCandidates =
    {
        "PlayerCurrentAbility", "CurrentAbility", "CurrentAbilityScore",
        "DebugCurrentAbility", "PlayerCurrentAbilityValue", "DebugStaffOpinionOfCA",
    };

    private static readonly string[] PaPropCandidates =
    {
        "PlayerPotentialAbility", "PotentialAbility", "PotentialAbilityScore",
        "DebugPotentialAbility", "PlayerPotentialAbilityValue", "DebugStaffOpinionOfPA",
    };

    private sealed class PlayerSlot
    {
        public string Path = "";
        public Bindings.Key RootKey;
        public bool RootCreated;
        public readonly Dictionary<string, TypedValue> Values = new(StringComparer.Ordinal);
        public readonly HashSet<string> BoundPaths = new(StringComparer.Ordinal);
        public readonly List<Bindings.Key> ChildKeys = new();
        public readonly List<object> KeepAlive = new();
    }

    private static readonly Dictionary<string, Il2CppStructArray<char>> SpanArrays = new(StringComparer.Ordinal);

    private Bindings? _bindings;
    private bool _disposed;
    private bool _playersUnavailableLogged;
    private readonly Dictionary<string, List<TypedValue>> _playersCache = new(StringComparer.Ordinal);
    private readonly HashSet<string> _capturedLists = new(StringComparer.Ordinal);
    private Dictionary<long, TypedValue> _playerReferences = new();
    private readonly HashSet<string> _playerListsBound = new(StringComparer.Ordinal);
    private readonly List<Bindings.Key> _rootKeys = new();
    private readonly List<PlayerSlot> _slots = new();
    private readonly List<object> _rootKeep = new();
    private bool _rootBound;
    private bool _unavailableLogged;
    private bool _errorLogged;
    private bool _firstPlayerLogged;
    private bool _firstAttrLogged;
    private bool _caMissingLogged;
    private bool _starRangeLogged;
    private bool _loanSummaryLogged;
    private int _realCaSeen;
    private int _realPaSeen;
    private int _failRoot;
    private int _failUid;
    private int _failEx;
    private readonly HashSet<string> _unknownPositions = new(StringComparer.Ordinal);

    public bool TryGetPlayerReference(long uid, out TypedValue? reference)
    {
        reference = null;
        return !_disposed && _playerReferences.TryGetValue(uid, out reference);
    }

    public DateOnly? TryReadGameDate()
    {
        if (_disposed) return null;
        var b = FindBindings();
        if (b is null)
        {
            LogUnavailableOnce();
            return null;
        }
        EnsureRootBindings(b);
        return ReadGameDate(b);
    }

    public YouthSquadReading? TryRead(int maxAge, bool includeLoanedOut)
    {
        if (_disposed) return null;
        var b = FindBindings();
        if (b is null)
        {
            LogUnavailableOnce();
            return null;
        }
        EnsureRootBindings(b);
        var date = ReadGameDate(b);
        if (date is null)
            return null;

        var players = new List<PlayerRecord>();
        var playerReferences = new Dictionary<long, TypedValue>();
        var seen = new HashSet<long>();
        _realCaSeen = 0;
        _realPaSeen = 0;
        _failRoot = 0;
        _failUid = 0;
        _failEx = 0;
        var skippedAge = 0;
        var failed = 0;
        var listed = 0;
        var missingLists = 0;
        var slotCursor = 0;

        foreach (var playerPath in TeamPlayerPaths)
        {
            var list = ReadPlayersList(b, playerPath);
            if (list is null || list.Count == 0)
            {
                if (!_playersUnavailableLogged)
                {
                    _playersUnavailableLogged = true;
                    PluginLog.Warn($"GameBridge: 球队列表暂不可用（存档未载入或未找到球队）: {playerPath}");
                }
                missingLists++;
                continue;
            }
            _playersUnavailableLogged = false;
            listed += list.Count;
            if (Probe.IsConfigured && list.Count > 0)
            {
                try { Probe.RunAbilityProbe(b, list[0], playerPath); }
                catch { }
            }
            foreach (var item in list)
            {
                ProcessItem(b, item, date.Value, maxAge, seen, players, playerReferences,
                    ref slotCursor, ref failed, ref skippedAge);
            }
        }

        var mainResolved = players.Count;
        var loanListed = 0;
        var loanAdded = 0;
        if (includeLoanedOut)
        {
            foreach (var loanPath in TeamLoanPlayerPaths)
            {
                var loanList = ReadPlayersList(b, loanPath);
                if (loanList is null || loanList.Count == 0)
                    continue;
                loanListed += loanList.Count;
                foreach (var item in loanList)
                {
                    if (item is null) continue;
                    var before = players.Count;
                    ProcessItem(b, item, date.Value, maxAge, seen, players, playerReferences,
                        ref slotCursor, ref failed, ref skippedAge);
                    loanAdded += players.Count - before;
                }
            }
            if (loanListed == 0)
            {
                var clubLoanList = ReadPlayersList(b, ClubLoanPlayersPath);
                if (clubLoanList is not null && clubLoanList.Count > 0)
                {
                    foreach (var item in clubLoanList)
                    {
                        if (item is null) continue;
                        var before = players.Count;
                        ProcessItem(b, item, date.Value, maxAge, seen, players, playerReferences,
                            ref slotCursor, ref failed, ref skippedAge);
                        loanAdded += players.Count - before;
                    }
                }
            }
            if (!_loanSummaryLogged)
            {
                _loanSummaryLogged = true;
                PluginLog.Info($"GameBridge: 外租名单读取 loanListed={loanListed} 新增球员={loanAdded}（含 MaxAge 过滤）");
            }
        }

        if (missingLists > 0 || (listed > 0 && mainResolved * 2 < listed))
        {
            PluginLog.Warn(
                $"GameBridge: 球员数据尚未就绪，本次跳过（已解析 {players.Count}/{listed}，失败 {failed}，超龄 {skippedAge}，" +
                $"失败原因 invalidRoot={_failRoot} uidZero={_failUid} ex={_failEx}，缺失列表 {missingLists}）。");
            return null;
        }
        if (players.Count == 0)
            return null;
        _playerReferences = playerReferences;
        if (failed > 0)
            PluginLog.Warn($"GameBridge: {failed}/{listed} 名球员未能解析，已跳过。");
        if (skippedAge > 0)
            PluginLog.Info($"GameBridge: 跳过 {skippedAge} 名超过 MaxAge={maxAge} 的球员。");
        var realCaAvailable = _realCaSeen > 0;
        var realPaAvailable = _realPaSeen > 0;
        if (!realCaAvailable && !_caMissingLogged)
        {
            _caMissingLogged = true;
            PluginLog.Warn("GameBridge: 未读到真实 CA/PA（绑定属性为空）；CA 记为 0，PA 回退为 PerceivedPotentialAbility。");
        }
        PluginLog.Info(
            $"GameBridge: date={date.Value:yyyy-MM-dd} season={SnapshotPolicy.FormatSeason(date.Value)} " +
            $"players={players.Count} skippedAge={skippedAge} includeLoanedOut={includeLoanedOut} " +
            $"realCa={_realCaSeen} realPa={_realPaSeen} predictedCa={players.Count(p => p.PredictedCa > 0)} slots={_slots.Count}");
        return new YouthSquadReading(
            date.Value, SnapshotPolicy.FormatSeason(date.Value), players, realCaAvailable, realPaAvailable);
    }

    private void ProcessItem(Bindings b, TypedValue? item, DateOnly gameDate, int maxAge,
        HashSet<long> seen, List<PlayerRecord> players, Dictionary<long, TypedValue> playerReferences,
        ref int slotCursor, ref int failed, ref int skippedAge)
    {
        if (item is null)
        {
            failed++;
            return;
        }

        var slotIndex = slotCursor++;
        PlayerRecord? rec;
        try
        {
            var slot = GetOrCreateSlot(b, slotIndex);
            rec = ReadPlayer(b, slot, item, gameDate);
        }
        catch (Exception ex)
        {
            LogErrorOnce("读取球员失败", ex);
            failed++;
            return;
        }
        if (rec is null)
        {
            failed++;
            return;
        }
        if (maxAge > 0 && rec.Age > maxAge)
        {
            skippedAge++;
            return;
        }
        if (!seen.Add(rec.Uid))
            return;
        players.Add(rec);
        try { playerReferences[rec.Uid] = TypedValue.CreateCopyFrom(item); }
        catch { playerReferences[rec.Uid] = item; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var b = _bindings;
        if (b is not null)
        {
            foreach (var slot in _slots)
            {
                for (var i = slot.ChildKeys.Count - 1; i >= 0; i--)
                {
                    try { var key = slot.ChildKeys[i]; b.Remove(ref key); } catch { }
                }
                if (slot.RootCreated)
                {
                    try { var rk = slot.RootKey; b.Remove(ref rk); } catch { }
                }
            }
            for (var i = _rootKeys.Count - 1; i >= 0; i--)
            {
                try { var key = _rootKeys[i]; b.Remove(ref key); } catch { }
            }
        }
        foreach (var slot in _slots)
        {
            slot.ChildKeys.Clear();
            slot.KeepAlive.Clear();
            slot.Values.Clear();
        }
        _rootKeys.Clear();
        _rootKeep.Clear();
        _slots.Clear();
        _playersCache.Clear();
        _capturedLists.Clear();
        _playerListsBound.Clear();
        _playerReferences.Clear();
    }

    private static Bindings? FindBindings()
    {
        var subs = GameSubsystems.s_subsystems;
        if (subs is null)
            return null;
        for (var i = 0; i < subs.Count; i++)
        {
            var s = subs[i];
            if (s is null)
                continue;
            var b = s.TryCast<Bindings>();
            if (b is not null)
                return b;
        }
        return null;
    }

    private void EnsureRootBindings(Bindings b)
    {
        _bindings = b;
        if (_rootBound)
            return;
        _rootBound = true;
        BindRoot(b, DatePath);
    }

    private void BindRoot(Bindings b, string path)
    {
        try
        {
            Action<Bindings.Key, TypedValue> act = (k, v) => { };
            Bindings.ValueChangedCallback cb = act;
            _rootKeep.Add(act);
            _rootKeep.Add(cb);
            var span = ToSpan(path);
            var key = b.Bind(ref span, b, cb);
            _rootKeys.Add(key);
        }
        catch (Exception ex)
        {
            LogErrorOnce("绑定数据路径失败: " + path, ex);
        }
    }

    private DateOnly? ReadGameDate(Bindings b)
    {
        try
        {
            var v = b.Get(ToSpan(DatePath));
            if (v is null)
                return null;
            var gd = GameDateFunctions.GetGameDate(v);
            var dt = FM.GamePlugin.GameDate.ToDateTime(gd);
            return new DateOnly(dt.Year, dt.Month, dt.Day);
        }
        catch (Exception ex)
        {
            LogErrorOnce("读取游戏日期失败", ex);
            return null;
        }
    }

    private List<TypedValue>? ReadPlayersList(Bindings b, string rootPath)
    {
        if (_capturedLists.Contains(rootPath) && _playersCache.TryGetValue(rootPath, out var cached))
            return cached;
        if (_playerListsBound.Add(rootPath))
            BindPlayersList(b, rootPath);
        if (_capturedLists.Contains(rootPath) && _playersCache.TryGetValue(rootPath, out var captured))
            return captured;
        try
        {
            var v = b.Get(ToSpan(rootPath));
            if (v is null)
                return null;
            var list = ExtractList(v);
            if (list is null)
                return null;
            PluginLog.Info($"GameBridge: fallback Get list {rootPath} count={list.Count}");
            var copies = CopyItems(list);
            _playersCache[rootPath] = copies;
            return copies;
        }
        catch
        {
            return null;
        }
    }

    private void BindPlayersList(Bindings b, string rootPath)
    {
        try
        {
            Action<Bindings.Key, TypedValue> listAct = (k, v) =>
            {
                try
                {
                    var list = ExtractList(v);
                    if (list is null)
                        return;
                    _playersCache[rootPath] = CopyItems(list);
                    _capturedLists.Add(rootPath);
                }
                catch { }
            };
            Bindings.ValueChangedCallback listCb = listAct;
            _rootKeep.Add(listAct);
            _rootKeep.Add(listCb);
            var span = ToSpan(rootPath);
            var key = b.Bind(ref span, b, listCb);
            _rootKeys.Add(key);
        }
        catch (Exception ex)
        {
            LogErrorOnce("绑定球队球员列表失败: " + rootPath, ex);
        }
    }

    private static List<TypedValue> CopyItems(Il2CppSystem.Collections.Generic.List<TypedValue> list)
    {
        var copies = new List<TypedValue>(list.Count);
        for (var i = 0; i < list.Count; i++)
        {
            try
            {
                var item = list[i];
                if (item is not null)
                    copies.Add(TypedValue.CreateCopyFrom(item));
            }
            catch { }
        }
        return copies;
    }

    private static Il2CppSystem.Collections.Generic.List<TypedValue>? ExtractList(TypedValue v)
    {
        var list = v.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
        if (list is not null)
            return list;
        try { return v.As<Il2CppSystem.Collections.Generic.List<TypedValue>>(); }
        catch { return null; }
    }

    private PlayerSlot GetOrCreateSlot(Bindings b, int index)
    {
        while (_slots.Count <= index)
        {
            var slot = new PlayerSlot { Path = SyntheticSlotPrefix + _slots.Count };
            _slots.Add(slot);
        }
        var result = _slots[index];
        if (!result.RootCreated)
        {
            var pathSpan = ToSpan(result.Path);
            result.RootKey = b.Create(ref pathSpan, Bindings.NodeFlags.Temporary);
            result.RootCreated = result.RootKey.IsValid();
        }
        return result;
    }

    private void BindSlotPath(Bindings b, PlayerSlot slot, string relPath)
    {
        if (slot.BoundPaths.Contains(relPath))
            return;
        slot.BoundPaths.Add(relPath);
        try
        {
            var pathKey = relPath;
            Action<Bindings.Key, TypedValue> act = (k, v) =>
            {
                if (v is not null)
                    slot.Values[pathKey] = SafeCopy(v);
            };
            Bindings.ValueChangedCallback cb = act;
            slot.KeepAlive.Add(act);
            slot.KeepAlive.Add(cb);
            var r = slot.RootKey;
            var rel = ToSpan(relPath);
            var key = b.Bind(ref r, ref rel, b, cb);
            slot.ChildKeys.Add(key);
            if (!slot.Values.ContainsKey(relPath))
            {
                try
                {
                    var tv = b.Get(ref key);
                    if (tv is not null)
                        slot.Values[relPath] = SafeCopy(tv);
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            LogErrorOnce("绑定球员属性失败: " + relPath, ex);
        }
    }

    private static TypedValue SafeCopy(TypedValue v)
    {
        try { return TypedValue.CreateCopyFrom(v) ?? v; }
        catch { return v; }
    }

    private static TypedValue? GetDirect(Bindings b, PlayerSlot slot, string relPath)
    {
        try
        {
            if (slot.Values.TryGetValue(relPath, out var cached) && cached is not null)
                return cached;
            var r = slot.RootKey;
            var rel = ToSpan(relPath);
            var tv = b.Get(ref r, ref rel);
            if (tv is not null)
                slot.Values[relPath] = SafeCopy(tv);
            return tv;
        }
        catch
        {
            return null;
        }
    }

    private PlayerRecord? ReadPlayer(Bindings b, PlayerSlot slot, TypedValue item, DateOnly gameDate)
    {
        foreach (var prop in SlotBoundProps)
            BindSlotPath(b, slot, prop);

        slot.Values.Clear();
        try
        {
            b.Set(ref slot.RootKey, item, Bindings.SetFlags.UpdateHandler | Bindings.SetFlags.ForceUpdateValue);
        }
        catch (Exception ex)
        {
            _failEx++;
            LogErrorOnce("更新临时槽位绑定节点失败", ex);
            return null;
        }
        if (!slot.RootKey.IsValid())
        {
            slot.RootCreated = false;
            _failRoot++;
            return null;
        }

        foreach (var prop in SlotBoundProps)
            GetDirect(b, slot, prop);

        var uid = TryGetInt(slot.Values, "UniqueId") ?? 0;
        if (uid == 0)
        {
            _failUid++;
            return null;
        }

        var name = DecodeDisplayString(TryGetString(slot.Values, "Name")) ?? "";
        var dob = TryGetDate(slot.Values, "DateOfBirth");
        var ageProp = TryGetInt(slot.Values, "Age");
        var age = dob.HasValue ? CalculateAge(dob.Value, gameDate) : (ageProp ?? 0);

        var shortPos = DecodeDisplayString(TryGetString(slot.Values, "BestPositionShortString"));
        var mask = TryGetInt(slot.Values, "BestPositionMask") ?? 0;
        if (!string.IsNullOrEmpty(shortPos) &&
            !PositionParser.TryResolveText(PositionParser.NormalizeText(shortPos), out _) &&
            _unknownPositions.Add(PositionParser.NormalizeText(shortPos)))
        {
            PluginLog.Warn($"GameBridge: 未知位置文本 '{PositionParser.NormalizeText(shortPos)}'，将回退到位掩码。");
        }
        var position = PositionParser.Resolve(shortPos, mask);

        var attributes = ReadAttributes(b, slot, position);
        var predictedCa = CaPredictor.Predict(position, attributes);

        var realCa = FirstInt(slot.Values, CaPropCandidates, k => GetDirect(b, slot, k), out var caProp);
        var realPa = FirstInt(slot.Values, PaPropCandidates, k => GetDirect(b, slot, k), out var paProp);
        var perceivedPa = TryGetInt(slot.Values, "PerceivedPotentialAbility") ?? 0;
        TryGetRange(GetDirect(b, slot, "CurrentAbilityStarRange"), out var caStarMin, out var caStarMax, ref _starRangeLogged);
        TryGetRange(GetDirect(b, slot, "PotentialAbilityStarRange"), out var paStarMin, out var paStarMax, ref _starRangeLogged);
        var debugCa = TryGetIntNullable(GetDirect(b, slot, "DebugStaffOpinionOfCA"));
        var debugPa = TryGetIntNullable(GetDirect(b, slot, "DebugStaffOpinionOfPA"));
        if (realCa is > 0)
            _realCaSeen++;
        if (realPa is > 0)
            _realPaSeen++;

        if (!_firstPlayerLogged)
        {
            _firstPlayerLogged = true;
            PluginLog.Info(
                $"GameBridge debug first player: uid={uid} name={name} dob={dob?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} " +
                $"age={age} ageProp={ageProp} mask={mask} shortPos={shortPos} pos={position} " +
                $"realCa={realCa} realPa={realPa} perceivedPa={perceivedPa} " +
                $"caStar={caStarMin}-{caStarMax} paStar={paStarMin}-{paStarMax} debugCa={debugCa} debugPa={debugPa} " +
                $"caProp={caProp} paProp={paProp} predictedCa={predictedCa}");
        }
        if (!_firstAttrLogged)
        {
            _firstAttrLogged = true;
            var required = CaPredictor.GetRequiredAttributes(position);
            var missing = required.Where(k => !attributes.ContainsKey(k)).ToList();
            PluginLog.Info(
                $"GameBridge debug attributes: uid={uid} name={name} pos={position} predictedCa={predictedCa} " +
                $"count={attributes.Count}/{required.Count} missing=[{string.Join(",", missing)}] " +
                $"values=[{string.Join(" ", attributes.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value))}]");
        }

        var ca = realCa ?? 0;
        var pa = realPa ?? perceivedPa;
        return new PlayerRecord
        {
            Uid = uid,
            Name = name,
            BirthDate = dob?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
            Age = age,
            Position = position,
            Ca = ca,
            Pa = pa,
            PredictedCa = predictedCa,
            PaIsReal = realPa is > 0,
            CaStarMin = caStarMin >= 0 ? caStarMin : null,
            CaStarMax = caStarMax >= 0 ? caStarMax : null,
            Attributes = attributes,
        };
    }

    private Dictionary<string, int> ReadAttributes(Bindings b, PlayerSlot slot, string position)
    {
        var attributes = new Dictionary<string, int>(StringComparer.Ordinal);
        var required = CaPredictor.GetRequiredAttributes(position);
        if (required.Count == 0)
            return attributes;
        foreach (var attr in required)
        {
            // Canonical path is bound once per slot; fallbacks use non-binding Get so they never leak keys.
            var lowerPath = "attribute" + attr.ToLowerInvariant() + ".PropertyValue";
            BindSlotPath(b, slot, lowerPath);
            int? value = null;
            if (slot.Values.TryGetValue(lowerPath, out var tv))
                value = tv is null ? null : TryGetIntValue(tv);
            if (!IsAttributeValue(value))
                value = TryGetIntNullable(GetDirect(b, slot, lowerPath));
            if (!IsAttributeValue(value))
                value = TryGetIntNullable(GetDirect(b, slot, "Attribute" + attr + ".PropertyValue"));
            if (!IsAttributeValue(value))
                value = TryGetIntNullable(GetDirect(b, slot, "attribute" + attr.ToLowerInvariant()));
            if (IsAttributeValue(value))
                attributes[attr] = value!.Value;
        }
        return attributes;
    }

    private static int? TryGetIntNullable(TypedValue? v) => v is null ? null : TryGetIntValue(v);

    private static bool IsAttributeValue(int? value) => value is >= 1 and <= 20;

    private static string? TryGetString(Dictionary<string, TypedValue> values, string key)
    {
        if (!values.TryGetValue(key, out var v) || v is null)
            return null;
        try
        {
            return v.AsString();
        }
        catch
        {
            return null;
        }
    }

    private static int CalculateAge(DateOnly birth, DateOnly on)
    {
        var age = on.Year - birth.Year;
        if (on.Month < birth.Month || (on.Month == birth.Month && on.Day < birth.Day))
            age--;
        return age;
    }

    private static string? DecodeDisplayString(string? raw)
    {
        if (raw is null)
            return null;
        var start = raw.IndexOf('\u0002');
        string text;
        if (start >= 0)
        {
            var end = raw.IndexOf('\u0001', start + 1);
            text = end > start ? raw.Substring(start + 1, end - start - 1) : raw.Substring(start + 1);
        }
        else
        {
            text = raw;
        }
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch == '\u200B' || ch == '\u200C' || ch == '\u200D' || ch == '\uFEFF')
                continue;
            sb.Append(ch);
        }
        return sb.ToString().Trim();
    }

    private static int? TryGetInt(Dictionary<string, TypedValue> values, string key)
    {
        if (!values.TryGetValue(key, out var v) || v is null)
            return null;
        return TryGetIntValue(v);
    }

    private static int? FirstInt(Dictionary<string, TypedValue> values, string[] candidates,
        Func<string, TypedValue?> getDirect, out string? matched)
    {
        foreach (var key in candidates)
        {
            var value = TryGetInt(values, key) ?? TryGetIntNullable(getDirect(key));
            if (value is > 0)
            {
                matched = key;
                return value;
            }
        }
        matched = null;
        return null;
    }

    private static DateOnly? TryGetDate(Dictionary<string, TypedValue> values, string key)
    {
        if (!values.TryGetValue(key, out var v) || v is null)
            return null;
        try
        {
            var gd = GameDateFunctions.GetGameDate(v);
            var dt = FM.GamePlugin.GameDate.ToDateTime(gd);
            var d = new DateOnly(dt.Year, dt.Month, dt.Day);
            return d.Year >= 1900 && d.Year <= 2100 ? d : null;
        }
        catch
        {
            return null;
        }
    }

    private bool TryGetRange(TypedValue? v, out int min, out int max, ref bool loggedAny)
    {
        min = -1;
        max = -1;
        var has = false;
        if (v is null)
            return false;
        try
        {
            var obj = v.Get();
            var dr = obj?.TryCast<DynamicReference>();
            if (dr is null)
            {
                try { dr = v.As<DynamicReference>(); } catch { }
            }
            if (dr is null)
                return false;

            if (dr.TryGetValue(1298755158u, out var minTv))
            {
                var x = TryGetIntValue(minTv);
                if (x.HasValue) { min = x.Value; has = true; }
            }
            if (dr.TryGetValue(1298233430u, out var maxTv))
            {
                var x = TryGetIntValue(maxTv);
                if (x.HasValue) { max = x.Value; has = true; }
            }
            if (!has && dr.Count > 0)
            {
                var en = dr.GetEnumerator();
                while (en.MoveNext())
                {
                    var cur = en.Current;
                    if (cur.Key == 1298755158)
                    {
                        var x = TryGetIntValue(cur.Value);
                        if (x.HasValue) { min = x.Value; has = true; }
                    }
                    else if (cur.Key == 1298233430)
                    {
                        var x = TryGetIntValue(cur.Value);
                        if (x.HasValue) { max = x.Value; has = true; }
                    }
                }
            }
            if (!loggedAny && (dr.Count > 0 || has))
            {
                loggedAny = true;
                var sample = new List<string>();
                var it = dr.GetEnumerator();
                while (it.MoveNext() && sample.Count < 8)
                    sample.Add(it.Current.Key + "=" + TryGetIntValue(it.Current.Value));
                PluginLog.Info($"GameBridge: 星级区间字典 count={dr.Count} sample=[{string.Join(",", sample)}] min={min} max={max}");
            }
        }
        catch
        {
            return false;
        }
        return has;
    }

    private static int? TryGetIntValue(TypedValue v)
    {
        if (v is null)
            return null;
        try { if (v.TryGet<int>(out var i)) return i; } catch { }
        try { if (v.TryGet<uint>(out var ui) && ui <= int.MaxValue) return (int)ui; } catch { }
        try { if (v.TryGet<short>(out var sh)) return sh; } catch { }
        try { if (v.TryGet<long>(out var l) && l >= int.MinValue && l <= int.MaxValue) return (int)l; } catch { }
        try
        {
            if (v.TryGet<double>(out var d) && !double.IsNaN(d) && d >= int.MinValue && d <= int.MaxValue)
                return (int)Math.Round(d);
        }
        catch { }
        try
        {
            if (v.TryGet<float>(out var f) && !float.IsNaN(f) && f >= int.MinValue && f <= int.MaxValue)
                return (int)Math.Round(f);
        }
        catch { }
        try
        {
            var s = v.AsString();
            if (!string.IsNullOrWhiteSpace(s) &&
                int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
        }
        catch { }
        return null;
    }

    private void LogUnavailableOnce()
    {
        if (_unavailableLogged)
            return;
        _unavailableLogged = true;
        PluginLog.Warn("GameBridge: 尚未找到 FM 绑定子系统（Bindings），本次无法取数。");
    }

    private void LogErrorOnce(string what, Exception ex)
    {
        if (_errorLogged)
            return;
        _errorLogged = true;
        PluginLog.Error("GameBridge: " + what, ex);
    }

    private static Il2CppSystem.ReadOnlySpan<char> ToSpan(string s)
    {
        if (!SpanArrays.TryGetValue(s, out var arr) || arr is null)
        {
            arr = new Il2CppStructArray<char>(s.Length);
            for (var i = 0; i < s.Length; i++)
                arr[i] = s[i];
            SpanArrays[s] = arr;
        }
        return new Il2CppSystem.ReadOnlySpan<char>(arr);
    }
}
