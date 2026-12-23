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
/// The only module allowed to touch game internals; never calls setters or writes game data.
/// </summary>
public sealed class GameBridge
{
    private const string DatePath = "game.CurrentGameDate";
    private const string SyntheticPathPrefix = "fm27yt/read/";

    private static readonly string[] TeamPlayerPaths =
    {
        "game.GameCurrentManager.Club.HighestLevelYouthTeam.Players",
        "game.GameCurrentManager.Club.SecondHighestLevelYouthTeam.Players",
    };

    private static readonly string[] PlayerProps =
    {
        "UniqueId", "Name", "DateOfBirth", "Age",
        "BestPositionMask", "BestPositionShortString",
        "PlayerCurrentAbility", "PlayerPotentialAbility", "PerceivedPotentialAbility",
        "CurrentAbility", "PotentialAbility",
        "CurrentAbilityScore", "PotentialAbilityScore",
        "DebugCurrentAbility", "DebugPotentialAbility",
        "PlayerCurrentAbilityValue", "PlayerPotentialAbilityValue",
        "CurrentAbilityStarRange", "PotentialAbilityStarRange",
        "DebugStaffOpinionOfCA", "DebugStaffOpinionOfPA",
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

    private static readonly Dictionary<string, string> PositionLabels = new(StringComparer.Ordinal)
    {
        ["门将"] = "GK",
        ["中后卫"] = "DC",
        ["清道夫"] = "SW",
        ["左后卫"] = "DL",
        ["右后卫"] = "DR",
        ["左翼卫"] = "WBL",
        ["右翼卫"] = "WBR",
        ["后腰"] = "DM",
        ["中场 (中)"] = "MC",
        ["中场 (左)"] = "ML",
        ["中场 (右)"] = "MR",
        ["攻击型中场 (中)"] = "AMC",
        ["攻击型中场 (左)"] = "AML",
        ["攻击型中场 (右)"] = "AMR",
        ["前腰"] = "AMC",
        ["前腰 (中)"] = "AMC",
        ["前腰 (左)"] = "AML",
        ["前腰 (右)"] = "AMR",
        ["后卫 (中)"] = "DC",
        ["后卫 (左)"] = "DL",
        ["后卫 (右)"] = "DR",
        ["前锋"] = "ST",
        ["前锋 (中)"] = "ST",
        ["中锋"] = "ST",
        // Compact multi-side forms the game emits for two-footed / two-sided players.
        ["右左"] = "DR",
        ["左右"] = "DL",
        ["中左"] = "DC",
        ["中右"] = "DC",
        ["左中"] = "DL",
        ["右中"] = "DR",
        ["左"] = "DL",
        ["右"] = "DR",
        ["中"] = "DC",
        // English shorthands.
        ["AM (C)"] = "AMC",
        ["AM (L)"] = "AML",
        ["AM (R)"] = "AMR",
        ["M (C)"] = "MC",
        ["M (L)"] = "ML",
        ["M (R)"] = "MR",
        ["D (C)"] = "DC",
        ["D (L)"] = "DL",
        ["D (R)"] = "DR",
        ["WB (L)"] = "WBL",
        ["WB (R)"] = "WBR",
        ["ST (C)"] = "ST",
    };

    private static readonly HashSet<string> PositionAbbreviations = new(StringComparer.Ordinal)
    {
        "GK", "DC", "SW", "DL", "DR", "WBL", "WBR", "DM", "MC", "ML", "MR",
        "AMC", "AML", "AMR", "ST",
    };

    private static readonly string[] PositionLabelKeysByLength =
        PositionLabels.Keys.OrderByDescending(k => k.Length).ThenBy(k => k, StringComparer.Ordinal).ToArray();

    private static readonly char[] PositionSeparators = { '/', ',', ';', '|', '+', '&', ' ' };

    private readonly List<object> _rootKeep = new();
    private bool _playersUnavailableLogged;
    private readonly Dictionary<string, List<TypedValue>> _playersCache = new(StringComparer.Ordinal);
    private Dictionary<long, TypedValue> _playerReferences = new();
    private readonly HashSet<string> _playerListsBound = new(StringComparer.Ordinal);
    private int _synthSeq;
    private bool _rootBound;
    private bool _unavailableLogged;
    private bool _errorLogged;
    private bool _firstPlayerLogged;
    private bool _firstAttrLogged;
    private bool _caMissingLogged;
    private int _realCaSeen;
    private int _realPaSeen;
    private int _failRoot;
    private int _failUid;
    private int _failEx;
    private readonly HashSet<string> _unknownPositions = new(StringComparer.Ordinal);

    public bool TryGetPlayerReference(long uid, out TypedValue? reference) =>
        _playerReferences.TryGetValue(uid, out reference);

    public DateOnly? TryReadGameDate()
    {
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
            for (var i = 0; i < list.Count; i++)
            {
                var item = list[i];
                if (item is null)
                {
                    failed++;
                    continue;
                }
                PlayerRecord? rec;
                try { rec = ReadPlayer(b, item, date.Value); }
                catch (Exception ex)
                {
                    LogErrorOnce("读取球员失败", ex);
                    failed++;
                    continue;
                }
                if (rec is null)
                {
                    failed++;
                    continue;
                }
                if (maxAge > 0 && rec.Age > maxAge)
                {
                    skippedAge++;
                    continue;
                }
                if (!seen.Add(rec.Uid))
                    continue;
                players.Add(rec);
                playerReferences[rec.Uid] = item;
            }
        }

        if (missingLists > 0 || (listed > 0 && players.Count * 2 < listed))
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
            $"realCa={_realCaSeen} realPa={_realPaSeen} predictedCa={players.Count(p => p.PredictedCa > 0)}");
        return new YouthSquadReading(
            date.Value, SnapshotPolicy.FormatSeason(date.Value), players, realCaAvailable, realPaAvailable);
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
            _rootKeep.Add(key);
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
        if (_playersCache.TryGetValue(rootPath, out var cached) && cached.Count > 0)
            return cached;
        if (_playerListsBound.Add(rootPath))
            BindPlayersList(b, rootPath, rootPath);
        if (_playersCache.TryGetValue(rootPath, out var captured) && captured.Count > 0)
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

    private void BindPlayersList(Bindings b, string rootPath, string bindPath)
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
                }
                catch { }
            };
            Bindings.ValueChangedCallback listCb = listAct;
            _rootKeep.Add(listAct);
            _rootKeep.Add(listCb);
            var span = ToSpan(bindPath);
            var key = b.Bind(ref span, b, listCb);
            _rootKeep.Add(key);
        }
        catch (Exception ex)
        {
            LogErrorOnce("绑定球队球员列表失败: " + bindPath, ex);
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

    private PlayerRecord? ReadPlayer(Bindings b, TypedValue item, DateOnly gameDate)
    {
        var copy = TypedValue.CreateCopyFrom(item);
        var sp = ToSpan(SyntheticPathPrefix + (++_synthSeq));
        Bindings.Key root;
        try
        {
            root = b.Set(ref sp, copy, Bindings.NodeFlags.Temporary, Bindings.SetFlags.UpdateHandler);
        }
        catch (Exception ex)
        {
            _failEx++;
            LogErrorOnce("创建临时绑定节点失败", ex);
            return null;
        }
        if (!root.IsValid())
        {
            _failRoot++;
            return null;
        }

        var values = new Dictionary<string, TypedValue>(StringComparer.Ordinal);
        var keep = new List<object>();
        _rootKeep.Add(root);
        foreach (var prop in PlayerProps)
        {
            try
            {
                var propName = prop;
                Action<Bindings.Key, TypedValue> act = (k, v) =>
                {
                    if (v is not null)
                        values[propName] = v;
                };
                Bindings.ValueChangedCallback cb = act;
                keep.Add(act);
                keep.Add(cb);
                var r = root;
                var rel = ToSpan(prop);
                var key = b.Bind(ref r, ref rel, b, cb);
                keep.Add(key);
                if (!values.ContainsKey(prop))
                {
                    try
                    {
                        var tv = b.Get(ref key);
                        if (tv is not null)
                            values[prop] = tv;
                    }
                    catch { }
                }
            }
            catch { }
        }
        _rootKeep.AddRange(keep);

        var uid = TryGetInt(values, "UniqueId") ?? 0;
        if (uid == 0)
        {
            _failUid++;
            return null;
        }

        var name = DecodeDisplayString(TryGetString(values, "Name")) ?? "";
        var dob = TryGetDate(values, "DateOfBirth");
        var ageProp = TryGetInt(values, "Age");
        var age = dob.HasValue ? CalculateAge(dob.Value, gameDate) : (ageProp ?? 0);

        var shortPos = DecodeDisplayString(TryGetString(values, "BestPositionShortString"));
        var mask = TryGetInt(values, "BestPositionMask") ?? 0;
        var position = ResolvePosition(shortPos, mask);

        var attributes = ReadAttributes(b, root, position);
        var predictedCa = CaPredictor.Predict(position, attributes);

        var realCa = FirstInt(values, CaPropCandidates, out var caProp);
        var realPa = FirstInt(values, PaPropCandidates, out var paProp);
        var perceivedPa = TryGetInt(values, "PerceivedPotentialAbility") ?? 0;
        TryGetRange(values.GetValueOrDefault("CurrentAbilityStarRange"), out var caStarMin, out var caStarMax);
        TryGetRange(values.GetValueOrDefault("PotentialAbilityStarRange"), out var paStarMin, out var paStarMax);
        var debugCa = TryGetInt(values, "DebugStaffOpinionOfCA");
        var debugPa = TryGetInt(values, "DebugStaffOpinionOfPA");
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
            Attributes = attributes,
        };
    }

    private Dictionary<string, int> ReadAttributes(Bindings b, Bindings.Key root, string position)
    {
        var attributes = new Dictionary<string, int>(StringComparer.Ordinal);
        var required = CaPredictor.GetRequiredAttributes(position);
        if (required.Count == 0)
            return attributes;
        var keep = new List<object>();
        foreach (var attr in required)
        {
            // Game bundles bind attribute properties with lowercase identifiers (e.g. attributepassing.PropertyValue).
            var lowerPath = "attribute" + attr.ToLowerInvariant();
            int? value = ReadRelativeInt(b, root, lowerPath + ".PropertyValue", keep);
            if (!IsAttributeValue(value))
                value = ReadRelativeInt(b, root, "Attribute" + attr + ".PropertyValue", keep);
            if (!IsAttributeValue(value))
                value = ReadRelativeInt(b, root, lowerPath, keep);
            if (!IsAttributeValue(value))
                value = ReadRelativeInt(b, root, "Attribute" + attr, keep);
            if (IsAttributeValue(value))
                attributes[attr] = value!.Value;
        }
        _rootKeep.AddRange(keep);
        return attributes;
    }

    private static bool IsAttributeValue(int? value) => value is >= 1 and <= 20;

    private static int? ReadRelativeInt(Bindings b, Bindings.Key root, string relPath, List<object> keep)
    {
        try
        {
            TypedValue? captured = null;
            Action<Bindings.Key, TypedValue> act = (k, v) =>
            {
                if (v is not null)
                    captured = v;
            };
            Bindings.ValueChangedCallback cb = act;
            keep.Add(act);
            keep.Add(cb);
            var r = root;
            var rel = ToSpan(relPath);
            var key = b.Bind(ref r, ref rel, b, cb);
            keep.Add(key);
            if (captured is null)
            {
                try
                {
                    captured = b.Get(ref key);
                }
                catch { }
            }
            return captured is null ? null : TryGetIntValue(captured);
        }
        catch
        {
            return null;
        }
    }

    private string ResolvePosition(string? shortPos, int mask)
    {
        if (!string.IsNullOrEmpty(shortPos))
        {
            var normalized = NormalizePositionText(shortPos);
            if (TryResolvePositionText(normalized, out var abbr))
                return abbr;
            if (_unknownPositions.Add(normalized))
                PluginLog.Warn($"GameBridge: 未知位置文本 '{normalized}'，将回退到位掩码。");
        }
        return MaskToAbbreviation(mask);
    }

    private static string NormalizePositionText(string text) => text
        .Replace("（", "(").Replace("）", ")")
        .Replace("／", "/").Replace("，", ",").Replace("、", ",")
        .Replace("；", ";").Replace("｜", "|").Replace("　", " ")
        .Trim();

    /// <summary>Resolves a single or multi-position label (e.g. "右左", "DC/DM", "左后卫,右后卫") to its primary abbreviation.</summary>
    private static bool TryResolvePositionText(string normalized, out string abbr)
    {
        if (PositionLabels.TryGetValue(normalized, out abbr))
            return true;
        var parts = normalized.Split(PositionSeparators, StringSplitOptions.RemoveEmptyEntries);
        foreach (var raw in parts)
        {
            var part = raw.Trim();
            if (part.Length == 0)
                continue;
            if (PositionLabels.TryGetValue(part, out abbr))
                return true;
            var upper = part.ToUpperInvariant();
            if (PositionAbbreviations.Contains(upper))
            {
                abbr = upper;
                return true;
            }
            if (!string.IsNullOrEmpty(upper) && PositionLabels.TryGetValue(upper, out abbr))
                return true;
            // Labels with extra decorations, e.g. "左后卫(进攻)": match the longest embedded known label.
            foreach (var key in PositionLabelKeysByLength)
            {
                if (part.Contains(key, StringComparison.Ordinal))
                {
                    abbr = PositionLabels[key];
                    return true;
                }
            }
            // Concatenated abbreviations such as "DCDM".
            if (part.All(c => c is >= 'A' and <= 'Z'))
            {
                string? matched = null;
                foreach (var candidate in PositionAbbreviations)
                {
                    if (upper.StartsWith(candidate, StringComparison.Ordinal) &&
                        (matched is null || candidate.Length > matched.Length))
                        matched = candidate;
                }
                if (matched is not null)
                {
                    abbr = matched;
                    return true;
                }
            }
        }
        // No delimiter: fall back to the first embedded Chinese label.
        foreach (var key in PositionLabelKeysByLength)
        {
            if (key.Length >= 2 && normalized.Contains(key, StringComparison.Ordinal))
            {
                abbr = PositionLabels[key];
                return true;
            }
        }
        abbr = "";
        return false;
    }

    private static string MaskToAbbreviation(int mask)
    {
        if ((mask & 1) != 0) return "GK";
        if ((mask & 16) != 0) return "DC";
        if ((mask & 8) != 0) return "DL";
        if ((mask & 4) != 0) return "DR";
        if ((mask & 64) != 0) return "WBL";
        if ((mask & 32) != 0) return "WBR";
        if ((mask & 128) != 0) return "DM";
        if ((mask & 1024) != 0) return "MC";
        if ((mask & 512) != 0) return "ML";
        if ((mask & 256) != 0) return "MR";
        if ((mask & 8192) != 0) return "AMC";
        if ((mask & 4096) != 0) return "AML";
        if ((mask & 2048) != 0) return "AMR";
        if ((mask & 16384) != 0) return "ST";
        if ((mask & 32768) != 0) return "ST";
        if ((mask & 65536) != 0) return "ST";
        return "";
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

    private static int? FirstInt(Dictionary<string, TypedValue> values, string[] candidates, out string? matched)
    {
        foreach (var key in candidates)
        {
            var value = TryGetInt(values, key);
            if (value is > 0)
            {
                matched = key;
                return value;
            }
        }
        matched = null;
        return null;
    }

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

    private static bool TryGetRange(TypedValue? v, out int min, out int max)
    {
        min = -1;
        max = -1;
        var has = false;
        if (v is null)
            return false;
        try
        {
            var o = v.Get();
            var dr = o?.TryCast<DynamicReference>();
            if (dr is null)
                return false;
            var dict = dr.TryCast<Il2CppSystem.Collections.Generic.Dictionary<uint, TypedValue>>();
            if (dict is null)
                return false;
            var en = dict.GetEnumerator();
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
        var arr = new Il2CppStructArray<char>(s.Length);
        for (var i = 0; i < s.Length; i++)
            arr[i] = s[i];
        return new Il2CppSystem.ReadOnlySpan<char>(arr);
    }
}
