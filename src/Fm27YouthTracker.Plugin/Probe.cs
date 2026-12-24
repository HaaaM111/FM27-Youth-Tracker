#if FM27_PROBE
using System.Text;
using FM.UI;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;

namespace Fm27YouthTracker.Plugin;

/// <summary>
/// Temporary diagnostic: dumps what FM's managed binding tree exposes so we can learn the
/// interop-channel paths used for player data. Read-only; writes only into the output dir.
/// </summary>
internal static class Probe
{
    private static bool _initDone;
    private static string _dir = "";
    private static long _lastDumpTick;
    private static int _tickCount;
    private static bool _errorLogged;

    // Experiment state.
    private static readonly StringBuilder _cbLog = new();
    private static int _cbSeq;
    private static bool _callbacksDirty;
    private static bool _loadedSeen;
    private static bool _stage1Done;
    private static bool _stage2Done;
    private static readonly List<object> _keep = new();
    private static readonly Dictionary<string, Bindings.Key> _nodeKeys = new();
    private static readonly Dictionary<string, string> _nodeVals = new();
    private static readonly List<string> _personPropNames = new();
    private static readonly List<string> _teamPropNames = new();
    private static readonly List<string> _clubPropNames = new();
    private static readonly List<string> _dynPropNames = new();
    private static readonly HashSet<string> _boundLabels = new();
    private static readonly List<(string label, TypedValue item, string desc)> _listItems = new();
    private static readonly List<(string label, int index, TypedValue item)> _youthItems = new();
    private static readonly HashSet<string> _synthDone = new();
    private static readonly HashSet<string> _listSeen = new();
    private static int _listCbCount;
    private static bool _abilityProbeDone;

    public static void Configure(string outputDir) => _dir = outputDir;

    public static void Tick()
    {
        _tickCount++;
        if (!_initDone)
        {
            _initDone = true;
            try
            {
                DumpSubsystems();
                DumpTree();
            }
            catch (Exception ex)
            {
                PluginLog.Error("Probe init failed", ex);
            }
        }
        if (_tickCount - _lastDumpTick >= 200)
        {
            _lastDumpTick = _tickCount;
            try
            {
                DumpTree();
                Experiment();
                DumpPathTests();
            }
            catch (Exception ex)
            {
                if (!_errorLogged)
                {
                    _errorLogged = true;
                    PluginLog.Error("Probe tree dump failed", ex);
                }
            }
        }
        FlushCallbacks();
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

    private static void FlushCallbacks()
    {
        if (!_callbacksDirty)
            return;
        _callbacksDirty = false;
        try
        {
            string text;
            lock (_cbLog)
                text = _cbLog.ToString();
            File.WriteAllText(Path.Combine(_dir, "probe-callbacks.txt"), text, Encoding.UTF8);
        }
        catch { }
    }

    private static void DumpSubsystems()
    {
        var sb = new StringBuilder();
        var subs = GameSubsystems.s_subsystems;
        sb.AppendLine($"subsystems count={(subs is null ? -1 : subs.Count)}");
        if (subs is not null)
        {
            for (var i = 0; i < subs.Count; i++)
            {
                var s = subs[i];
                string native = "?";
                try
                {
                    if (s is not null)
                    {
                        var ptr = IL2CPP.Il2CppObjectBaseToPtr(s);
                        var cls = IL2CPP.il2cpp_object_get_class(ptr);
                        native = System.Runtime.InteropServices.Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(cls)) ?? "?";
                    }
                }
                catch { }
                sb.AppendLine($" - {s?.GetType().FullName} native={native}");
            }
        }
        File.WriteAllText(Path.Combine(_dir, "probe-subsystems.txt"), sb.ToString(), Encoding.UTF8);
        PluginLog.Info($"Probe: dumped subsystems ({(subs is null ? 0 : subs.Count)}).");
    }

    private static void DumpTree()
    {
        var bindings = FindBindings();
        var sb = new StringBuilder();
        sb.AppendLine($"tick={_tickCount} bindings={(bindings is null ? "null" : "ok")}");
        if (bindings is not null)
        {
            var root = bindings.RootNode;
            sb.AppendLine($"root={(root is null ? "null" : root.GetType().Name)}");
            var count = 0;
            _nodeKeys.Clear();
            _nodeVals.Clear();
            if (root is not null)
            {
                Walk(root, 0, "", sb, ref count);
                sb.AppendLine();
                sb.AppendLine($"nodes written={count}");
            }
        }
        File.WriteAllText(Path.Combine(_dir, "probe-tree.txt"), sb.ToString(), Encoding.UTF8);
    }

    private static void Walk(IReadOnlyNode node, int depth, string prefix, StringBuilder sb, ref int count)
    {
        if (count >= 20000 || depth > 14)
            return;
        for (var cur = node.FirstChild; cur is not null; cur = cur.NextSibling)
        {
            var name = cur.Name ?? "";
            var path = prefix.Length == 0 ? name : prefix + "/" + name;
            var val = "?";
            try
            {
                val = SafeValue(cur);
                sb.AppendLine($"{new string(' ', depth * 2)}{name} | key={cur.Key.m_key} | prop={cur.PropID.ID} | val={val}");
                if (!_nodeKeys.ContainsKey(path))
                {
                    _nodeKeys[path] = cur.Key;
                    _nodeVals[path] = val;
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine($"{new string(' ', depth * 2)}{name} | <err:{ex.GetType().Name}>");
            }
            count++;
            Walk(cur, depth + 1, path, sb, ref count);
        }
    }

    private static string SafeValue(IReadOnlyNode node)
    {
        try
        {
            var v = node.Value;
            if (v is null)
                return "<null>";
            var typeName = "?";
            try { typeName = v.DataType?.Name ?? "?"; } catch { }
            string? s = null;
            try { s = v.AsString(); } catch { }
            if (s is not null && s.Length > 100)
                s = s.Substring(0, 100) + "…";
            return $"{typeName}({s})";
        }
        catch (Exception ex)
        {
            return $"<err:{ex.GetType().Name}>";
        }
    }

    private static Il2CppSystem.ReadOnlySpan<char> ToSpan(string s)
    {
        var arr = new Il2CppStructArray<char>(s.Length);
        for (var i = 0; i < s.Length; i++)
            arr[i] = s[i];
        return new Il2CppSystem.ReadOnlySpan<char>(arr);
    }

    private static string InspectTyped(TypedValue v)
    {
        var sb = new StringBuilder();
        try
        {
            var o = v.Get();
            if (o is null)
                sb.Append(" Get()=null");
            else
            {
                try { sb.Append(" Get()=" + o.GetType().FullName + "/" + o.GetIl2CppType().FullName); }
                catch { sb.Append(" Get()=" + o.GetType().FullName); }
                try
                {
                    var s = o.ToString();
                    if (!string.IsNullOrEmpty(s))
                        sb.Append(" ToString=" + s);
                }
                catch { }
            }
        }
        catch (Exception ex) { sb.Append(" GetERR=" + ex.GetType().Name + ":" + ex.Message); }
        try { if (v.TryGet<int>(out var i)) sb.Append(" int=" + i); } catch { }
        try { if (v.TryGet<float>(out var f)) sb.Append(" float=" + f); } catch { }
        try { if (v.TryGet<long>(out var l)) sb.Append(" long=" + l); } catch { }
        try { if (v.TryGet<string>(out var s2) && s2 is not null) sb.Append(" str=" + (s2.Length > 80 ? s2.Substring(0, 80) + "…" : s2)); } catch { }
        try
        {
            var raw = v.AsString();
            if (raw is not null && raw.IndexOf('\u0002') >= 0)
            {
                var a = raw.IndexOf('\u0002') + 1;
                var b2 = raw.IndexOf('\u0001', a);
                var decoded = b2 > a ? raw.Substring(a, b2 - a) : raw.Substring(a);
                sb.Append(" decoded=[" + decoded + "]");
            }
        }
        catch { }
        try { if (v.TryGet<Il2CppSystem.Object>(out var ob) && ob is not null) sb.Append(" obj=" + ob.GetType().FullName); } catch { }
        try
        {
            var o2 = v.Get();
            if (o2 is not null)
            {
                var dr = o2.TryCast<DynamicReference>();
                if (dr is not null)
                {
                    var d = dr.TryCast<Il2CppSystem.Collections.Generic.Dictionary<uint, TypedValue>>();
                    if (d is null)
                        sb.Append(" drDict=null");
                    else
                    {
                        sb.Append(" drCount=" + d.Count);
                        var en = d.GetEnumerator();
                        var guard = 0;
                        while (en.MoveNext() && guard++ < 40)
                        {
                            var cur = en.Current;
                            string pn;
                            try { pn = PropertyIdentifierSet.Instance.GetInfo(new PropertyID(cur.Key))?.Name ?? "?"; }
                            catch { pn = "?"; }
                            sb.Append($" [{pn}({cur.Key})={DescribeTyped(cur.Value)}]");
                        }
                    }
                }
            }
        }
        catch (Exception ex) { sb.Append(" drERR=" + ex.GetType().Name + ":" + ex.Message); }
        return sb.ToString();
    }

    private static string DescribeTyped(TypedValue v)
    {
        if (v is null)
            return "<null>";
        string tn = "?";
        try { tn = v.DataType?.Name ?? "?"; } catch { }
        string s;
        try
        {
            var r = v.AsString();
            s = r is null ? "<null-str>" : r.Length > 120 ? r.Substring(0, 120) + "…" : r;
        }
        catch (Exception ex)
        {
            s = $"<err:{ex.GetType().Name}>";
        }
        return $"{tn}({s})";
    }

    // ------------------------------------------------------------------ experiment

    private static void LogCbLine(string line)
    {
        lock (_cbLog)
        {
            if (_cbLog.Length > 400000)
                _cbLog.Clear();
            _cbLog.AppendLine(line);
        }
        _callbacksDirty = true;
    }

    private static Bindings.ValueChangedCallback MakeCb(string label)
    {
        Action<Bindings.Key, TypedValue> act = (k, v) =>
        {
            string desc;
            try { desc = DescribeTyped(v); }
            catch (Exception ex) { desc = "<err:" + ex.GetType().Name + ">"; }
            LogCbLine($"[{_tickCount}] CB#{++_cbSeq} {label} key={k.m_key} val={desc}");
            try
            {
                if (v is not null && (desc.StartsWith("Object(") || desc.StartsWith("DynamicReference(") ||
                    desc.StartsWith("String(") || label.StartsWith("synth") || label.StartsWith("listperson")))
                {
                    var ex = InspectTyped(v);
                    if (ex.Length > 0)
                        LogCbLine($"[{_tickCount}]   INSPECT {label} {ex}");
                }
            }
            catch { }
            if (label.Contains("players", StringComparison.OrdinalIgnoreCase) || desc.StartsWith("List`1"))
                HandleListCb(label, v);
        };
        _keep.Add(act);
        Bindings.ValueChangedCallback cb = act;
        _keep.Add(cb);
        return cb;
    }

    private static void BindPath(Bindings b, string path, string label)
    {
        var fullLabel = label + "|" + path;
        if (!_boundLabels.Add(fullLabel))
            return;
        try
        {
            var span = ToSpan(path);
            var cb = MakeCb(label);
            var key = b.Bind(ref span, b, cb);
            _keep.Add(key);
            LogCbLine($"[{_tickCount}] BIND {label} path={path} key={key.m_key} valid={key.IsValid()}");
        }
        catch (Exception ex)
        {
            LogCbLine($"[{_tickCount}] BIND-ERR {label} path={path} {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static Bindings.Key BindRelative(Bindings b, Bindings.Key rootKey, string relativePath, string label)
    {
        var fullLabel = label + "|" + rootKey.m_key + "|" + relativePath;
        if (!_boundLabels.Add(fullLabel))
            return default;
        try
        {
            var span = ToSpan(relativePath);
            var cb = MakeCb(label);
            var key = b.Bind(ref rootKey, ref span, b, cb);
            _keep.Add(key);
            LogCbLine($"[{_tickCount}] REL-BIND {label} root={rootKey.m_key} rel={relativePath} key={key.m_key} valid={key.IsValid()}");
            return key;
        }
        catch (Exception ex)
        {
            LogCbLine($"[{_tickCount}] REL-BIND-ERR {label} root={rootKey.m_key} rel={relativePath} {ex.GetType().Name}: {ex.Message}");
            return default;
        }
    }

    private static void HandleListCb(string label, TypedValue v)
    {
        _listCbCount++;
        if (v is null)
        {
            LogCbLine($"[{_tickCount}] LIST {label} null");
            return;
        }
        if (!_listSeen.Add(label))
            return;
        Il2CppSystem.Collections.Generic.List<TypedValue> list = null;
        try
        {
            var obj = v.Get();
            string ot = "null";
            try
            {
                if (obj is not null)
                    ot = obj.GetType().FullName + "/" + obj.GetIl2CppType().FullName;
            }
            catch { }
            LogCbLine($"[{_tickCount}] LIST {label} Get()={ot}");
            list = obj?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
        }
        catch (Exception ex)
        {
            LogCbLine($"[{_tickCount}] LIST {label} Get/TryCast ERR {ex.GetType().Name}: {ex.Message}");
        }
        if (list is null)
        {
            try
            {
                list = v.As<Il2CppSystem.Collections.Generic.List<TypedValue>>();
                LogCbLine($"[{_tickCount}] LIST {label} As<List> -> {(list is null ? "null" : "ok")}");
            }
            catch (Exception ex)
            {
                LogCbLine($"[{_tickCount}] LIST {label} As<List> ERR {ex.GetType().Name}: {ex.Message}");
            }
        }
        if (list is null)
        {
            try
            {
                if (v.TryGet<Il2CppSystem.Collections.Generic.List<TypedValue>>(out var l3))
                    list = l3;
                LogCbLine($"[{_tickCount}] LIST {label} TryGet<List> -> {(list is null ? "null" : "ok")}");
            }
            catch (Exception ex)
            {
                LogCbLine($"[{_tickCount}] LIST {label} TryGet<List> ERR {ex.GetType().Name}: {ex.Message}");
            }
        }
        if (list is null)
            return;
        LogCbLine($"[{_tickCount}] LIST {label} count={list.Count}");
        for (var i = 0; i < list.Count && i < 120; i++)
        {
            TypedValue item;
            try { item = list[i]; }
            catch (Exception ex)
            {
                LogCbLine($"[{_tickCount}] LIST {label} [{i}] ERR {ex.GetType().Name}: {ex.Message}");
                continue;
            }
            var desc = DescribeTyped(item);
            string extra = "";
            if (i < 3)
            {
                try
                {
                    var o = item?.Get();
                    var pr = o?.TryCast<PersonReference>();
                    if (pr is not null)
                    {
                        string data1 = "?";
                        try { data1 = pr.Data1.ToString(); } catch { }
                        string idx = "?";
                        try { idx = pr.Index.ToString(); } catch { }
                        extra = $" idx={idx} data1={data1}";
                    }
                }
                catch (Exception ex) { extra = $" refErr={ex.GetType().Name}:{ex.Message}"; }
            }
            LogCbLine($"[{_tickCount}] LIST {label} [{i}] {desc}{extra}");
            if (item is not null && _listItems.Count < 120)
            {
                try
                {
                    var copy = TypedValue.CreateCopyFrom(item);
                    _listItems.Add((label, copy, desc));
                }
                catch { _listItems.Add((label, item, desc)); }
            }
            if (item is not null && i < 2 && label.StartsWith("yte2-players:game/GameCurrentManager/Club/"))
            {
                try { _youthItems.Add((label, i, TypedValue.CreateCopyFrom(item))); }
                catch { _youthItems.Add((label, i, item)); }
            }
        }
    }

    private static void Experiment()
    {
        var b = FindBindings();
        if (b is null)
            return;

        if (!_loadedSeen)
        {
            try
            {
                var v = b.Get(ToSpan("game.GameCurrentManager.Team"));
                if (v is not null && DescribeTyped(v).StartsWith("TeamReference"))
                    _loadedSeen = true;
            }
            catch { }
            if (!_loadedSeen)
                return;
        }

        if (!_stage1Done)
        {
            _stage1Done = true;
            try { DumpRefProperties(); }
            catch (Exception ex) { LogCbLine($"DumpRefProperties ERR {ex}"); }

            string[] paths =
            {
                "game.CurrentGameDate",
                "game.GameCurrentManager.Team",
                "game.GameCurrentManager.Team.HighestLevelYouthTeam",
                "game.GameCurrentManager.Team.SecondHighestLevelYouthTeam",
                "game.GameCurrentManager.Team.TeamContainer",
                "game.GameCurrentManager.Team.TeamContainer.HighestLevelYouthTeam",
                "game.GameCurrentManager.Team.TeamContainer.SecondHighestLevelYouthTeam",
                "game.GameCurrentManager.Team.Players",
                "game.GameCurrentManager.Club",
                "game.GameCurrentManager.Club.HighestLevelYouthTeam",
                "game.GameCurrentManager.Club.SecondHighestLevelYouthTeam",
                "game.GameCurrentManager.Club.YouthTeam3",
                "game.GameCurrentManager.Club.YouthTeam4",
                "game.GameCurrentManager.Club.MainTeam.Players",
                "GameStateCache2C.Manager.Club.HighestLevelYouthTeam",
                "GameStateCache2C.Manager.Club.SecondHighestLevelYouthTeam",
                "GameStateCache2C.Manager.Club.YouthTeam3",
                "GameStateCache2C.Manager.Club.YouthTeam4",
                "GameStateCache2C.Manager.Club.MainTeam.Players",
            };
            foreach (var p in paths)
                BindPath(b, p, "root");
            LogCbLine($"[{_tickCount}] STAGE1 done");
        }

        if (!_stage2Done && _nodeKeys.Count > 0)
        {
            var did = false;

            // Relative bindings from reference nodes that already exist in the tree.
            if (_nodeKeys.TryGetValue("game/GameCurrentManager/Team", out var teamKey))
            {
                BindRelative(b, teamKey, "HighestLevelYouthTeam", "team");
                BindRelative(b, teamKey, "SecondHighestLevelYouthTeam", "team");
                BindRelative(b, teamKey, "TeamContainer", "team");
                BindRelative(b, teamKey, "Club", "team");
                BindRelative(b, teamKey, "Players", "team");
                did = true;
            }
            if (_nodeKeys.TryGetValue("GameStateCache2C/Manager/Club", out var clubKey))
            {
                BindRelative(b, clubKey, "HighestLevelYouthTeam", "club");
                BindRelative(b, clubKey, "SecondHighestLevelYouthTeam", "club");
                BindRelative(b, clubKey, "YouthTeam3", "club");
                BindRelative(b, clubKey, "YouthTeam4", "club");
                BindRelative(b, clubKey, "MainTeam", "club");
                did = true;
            }
            foreach (var kv in _nodeKeys)
            {
                if (kv.Key.StartsWith("game/GameCurrentManager/Team/HighestLevelYouthTeam") ||
                    kv.Key.StartsWith("game/GameCurrentManager/Team/SecondHighestLevelYouthTeam") ||
                    kv.Key.StartsWith("GameStateCache2C/Manager/Club/HighestLevelYouthTeam") ||
                    kv.Key.StartsWith("GameStateCache2C/Manager/Club/SecondHighestLevelYouthTeam"))
                {
                    if (_nodeVals.TryGetValue(kv.Key, out var val) && val.StartsWith("TeamReference"))
                    {
                        if (kv.Key.EndsWith("HighestLevelYouthTeam") || kv.Key.EndsWith("SecondHighestLevelYouthTeam"))
                            BindRelative(b, kv.Value, "Players", "yte-players:" + kv.Key);
                    }
                }
            }

            // Bind candidate properties on the first main-team player reference node.
            BindPersonProps(b, ref did);

            if (did)
            {
                _stage2Done = true;
                LogCbLine($"[{_tickCount}] STAGE2 done");
            }
        }

        // Once youth team nodes show up, bind their Players list and dump player props.
        if (_stage2Done)
        {
            foreach (var kv in _nodeKeys)
            {
                var nm = kv.Key.Substring(kv.Key.LastIndexOf('/') + 1);
                if ((nm == "HighestLevelYouthTeam" || nm == "SecondHighestLevelYouthTeam") &&
                    _nodeVals.TryGetValue(kv.Key, out var val) && val.StartsWith("TeamReference"))
                {
                    BindRelative(b, kv.Value, "Players", "yte2-players:" + kv.Key);
                }
            }
            BindListPersonProps(b);
            BindSyntheticItems(b);
        }
    }

    private static readonly string[] SynthProps =
    {
        "UniqueId", "Age", "Height", "DateOfBirth", "Position", "Condition", "Personality",
        "Name", "Surname", "DebugPersonName", "ShirtName", "InitialSurname", "FullName", "CommonName", "Firstname",
        "NaturalPosition", "NaturalPositionShortString", "BestPositionShortString", "BestPositionMask",
        "PositionCombinedString", "PositionCombinedStringLong", "PositionStrengthString", "SecondPositionString",
        "ScoutedBestPosition", "Footedness", "PreferredFoot",
        "PlayerCurrentAbility", "PlayerPotentialAbility", "PerceivedPotentialAbility",
        "CurrentAbilityStarRange", "PotentialAbilityStarRange",
        "DebugRecommendedCurrentAbility", "DebugRecommendedCurrentAbilityStrings",
        "DebugBestRecommendedCurrentAbilityString", "DebugPerceivedPotentialDisguised",
        "DebugCalculatedPerceivedPotential", "DebugStoredPerceivedPotential",
        "AbilityProgressHistory", "PlayerCurrentReputation", "Reputation",
        "Team", "Club", "AbilityGoalkeeper", "AbilityCentreMidfielder", "AbilityForward",
        "ScoutCurrentAbilityStarRange", "ScoutPotentialAbilityStarRange", "PlayerWorldReputationStarRating",
        "StarRange", "CurrentAbility", "PotentialAbility", "ScoutedCurrentAbility", "ScoutedPotentialAbility",
        "PerceivedCurrentAbility", "PerceivedAbility", "CurrentAbilityRange", "PotentialAbilityRange",
        "DebugStaffOpinionOfCA", "DebugStaffOpinionOfPA", "NonPlayerCurrentAbility", "NonPlayerPotentialAbility",
        "NonPlayerStarRating", "AgentAbility", "DebugAbilityResolveIssuePlayers",
        "DevCentreSquadReportPotentialString", "DevCentreSquadReportGoodnessStarRating", "OverallAverageRating",
    };

    private static void BindListPersonProps(Bindings b)
    {
        var done = 0;
        foreach (var kv in _nodeKeys)
        {
            if (done >= 2)
                break;
            if (kv.Key.Contains("/Players/ListLoader0/") &&
                _nodeVals.TryGetValue(kv.Key, out var val) && val.StartsWith("PersonReference"))
            {
                LogCbLine($"[{_tickCount}] personPath={kv.Key}");
                Bindings.Key rangeKey = default, potentialKey = default, footKey = default;
                foreach (var p in SynthProps)
                {
                    var k = BindRelative(b, kv.Value, p, $"listperson{done}");
                    if (done == 0)
                    {
                        if (p == "CurrentAbilityStarRange") rangeKey = k;
                        else if (p == "PotentialAbilityStarRange") potentialKey = k;
                        else if (p == "Footedness") footKey = k;
                    }
                }
                if (done == 0)
                {
                    BindDynamicRange(b, rangeKey, $"dyncurr0");
                    BindDynamicRange(b, potentialKey, $"dynpot0");
                    BindDynamicRange(b, footKey, $"dynfoot0");
                }
                done++;
            }
        }
        BindYouthItems(b);
    }

    private static void BindDynamicRange(Bindings b, Bindings.Key rangeKey, string label)
    {
        if (!rangeKey.IsValid() || _dynPropNames.Count == 0)
            return;
        LogCbLine($"[{_tickCount}] DYNRANGE {label} key={rangeKey.m_key} props={_dynPropNames.Count}");
        foreach (var dp in _dynPropNames)
            BindRelative(b, rangeKey, dp, label);
    }

    private static void BindYouthItems(Bindings b)
    {
        if (_youthItems.Count == 0)
            return;
        var done = 0;
        foreach (var y in _youthItems)
        {
            var team = y.label.Contains("SecondHighestLevelYouthTeam") ? "shyt" : "hyt";
            var path = $"probe/youth/{team}/{y.index}";
            if (!_synthDone.Add(path))
                continue;
            try
            {
                var copy = TypedValue.CreateCopyFrom(y.item);
                var sp = ToSpan(path);
                var key = b.Set(ref sp, copy, Bindings.NodeFlags.Temporary, Bindings.SetFlags.UpdateHandler);
                _keep.Add(key);
                LogCbLine($"[{_tickCount}] YOUTH-SET {path} src={y.label} desc={DescribeTyped(y.item)} key={key.m_key}");
                foreach (var p in SynthProps)
                    BindRelative(b, key, p, $"youth-{team}{y.index}");
                done++;
            }
            catch (Exception ex)
            {
                LogCbLine($"[{_tickCount}] YOUTH-ERR {path} {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    private static void BindSyntheticItems(Bindings b)
    {
        if (_listItems.Count == 0)
            return;
        var max = Math.Min(_listItems.Count, 4);
        for (var i = 0; i < max; i++)
        {
            var path = $"probe/synth/{i}";
            if (!_synthDone.Add(path))
                continue;
            try
            {
                var item = _listItems[i].item;
                var copy = TypedValue.CreateCopyFrom(item);
                var sp = ToSpan(path);
                var key = b.Set(ref sp, copy, Bindings.NodeFlags.Temporary, Bindings.SetFlags.UpdateHandler);
                _keep.Add(key);
                LogCbLine($"[{_tickCount}] SYNTH-SET {path} src={_listItems[i].label} desc={_listItems[i].desc} key={key.m_key} valid={key.IsValid()}");
                foreach (var p in SynthProps)
                    BindRelative(b, key, p, $"synth{i}");
            }
            catch (Exception ex)
            {
                LogCbLine($"[{_tickCount}] SYNTH-ERR {path} {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    private static void BindPersonProps(Bindings b, ref bool did)
    {
        string? personPath = null;
        foreach (var kv in _nodeVals)
        {
            if (kv.Key.StartsWith("GameStateCache2C/Manager/Club/MainTeam/Players/ListLoader0/") &&
                kv.Value.StartsWith("PersonReference"))
            {
                personPath = kv.Key;
                break;
            }
        }
        if (personPath is null)
            return;
        if (!_nodeKeys.TryGetValue(personPath, out var personKey))
            return;

        var preferred = new[]
        {
            "Name", "FullName", "CommonName", "DisplayName", "Firstname", "Surname",
            "Age", "DateOfBirth", "BirthDate", "CurrentAbility", "PotentialAbility",
            "Ability", "CurrentRating", "PotentialRating", "Position", "BestPosition",
            "PreferredFoot", "Height", "Nationality", "Club", "Team", "Squad",
            "Contract", "ContractExpiryDate", "Wage", "Value", "MarketValue",
            "Personality", "Reputation", "Condition", "Injury", "UniqueId", "Uid"
        };
        var chosen = new List<string>();
        foreach (var p in _personPropNames)
        {
            foreach (var w in preferred)
            {
                if (string.Equals(p, w, StringComparison.OrdinalIgnoreCase) ||
                    p.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0 && (w.Contains("Ability") || w.Contains("Birth") || w.Contains("Potential")))
                {
                    if (!chosen.Contains(p))
                        chosen.Add(p);
                    break;
                }
            }
        }
        LogCbLine($"[{_tickCount}] personPath={personPath} props={_personPropNames.Count} chosen={chosen.Count}");
        foreach (var p in chosen)
            BindRelative(b, personKey, p, "person");
        did = true;
    }

    private static void DumpRefProperties()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"tick={_tickCount}");
        _personPropNames.Clear();
        _teamPropNames.Clear();
        _clubPropNames.Clear();
        try
        {
            var set = PropertyIdentifierSet.Instance;
            sb.AppendLine($"PropertyIdentifierSet.Instance={(set is null ? "null" : "ok")}");
            var plist = new Il2CppSystem.Collections.Generic.List<PropertyID>();
            PersonReference.GetPropertiesInternal(plist);
            DumpPropList(sb, "PersonReference", plist, _personPropNames, (id) => PersonReference.GetPropertyDescriptionInternal(id), (id) => PersonReference.GetPropertyTypeInternal(id).ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine($"PersonReference ERR {ex.GetType().Name}: {ex.Message}");
            sb.AppendLine(ex.StackTrace);
        }
        try
        {
            var tlist = new Il2CppSystem.Collections.Generic.List<PropertyID>();
            TeamReference.GetPropertiesInternal(tlist);
            DumpPropList(sb, "TeamReference", tlist, _teamPropNames, (id) => TeamReference.GetPropertyDescriptionInternal(id), (id) => TeamReference.GetPropertyTypeInternal(id).ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine($"TeamReference ERR {ex.GetType().Name}: {ex.Message}");
        }
        try
        {
            var clist = new Il2CppSystem.Collections.Generic.List<PropertyID>();
            ClubReference.GetPropertiesInternal(clist);
            DumpPropList(sb, "ClubReference", clist, _clubPropNames, (id) => ClubReference.GetPropertyDescriptionInternal(id), (id) => ClubReference.GetPropertyTypeInternal(id).ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine($"ClubReference ERR {ex.GetType().Name}: {ex.Message}");
        }
        try
        {
            var dlist = new Il2CppSystem.Collections.Generic.List<PropertyID>();
            DynamicReference.GetPropertiesInternal(dlist);
            DumpPropList(sb, "DynamicReference", dlist, _dynPropNames, (id) => DynamicReference.GetPropertyDescriptionInternal(id), (id) => DynamicReference.GetPropertyTypeInternal(id).ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine($"DynamicReference ERR {ex.GetType().Name}: {ex.Message}");
        }
        File.WriteAllText(Path.Combine(_dir, "probe-refprops.txt"), sb.ToString(), Encoding.UTF8);
    }

    private static void DumpPropList(
        StringBuilder sb,
        string label,
        Il2CppSystem.Collections.Generic.List<PropertyID> list,
        List<string> namesOut,
        Func<uint, string> describe,
        Func<uint, string> kind)
    {
        sb.AppendLine($"== {label} list={list.Count} ==");
        for (var i = 0; i < list.Count; i++)
        {
            var pid = list[i];
            string nm;
            try { nm = PropertyIdentifierSet.Instance.GetInfo(pid)?.Name ?? "?"; }
            catch (Exception ex) { nm = "<err:" + ex.GetType().Name + ">"; }
            string desc = "";
            try { desc = describe(pid.ID) ?? ""; } catch { }
            string k = "";
            try { k = kind(pid.ID) ?? ""; } catch { }
            sb.AppendLine($"{pid.ID}\t{nm}\t{k}\t{desc}");
            if (nm != "?")
                namesOut.Add(nm);
        }
    }

    // ------------------------------------------------------------------ path tests

    private static readonly string[] TestPaths =
    {
        "game.CurrentGameDate",
        "game.GameCurrentManager",
        "game.GameCurrentManager.Team",
        "game.GameCurrentManager.Team.Players",
        "game.GameCurrentManager.Team.HighestLevelYouthTeam",
        "game.GameCurrentManager.Team.HighestLevelYouthTeam.Players",
        "game.GameCurrentManager.Team.SecondHighestLevelYouthTeam",
        "game.GameCurrentManager.Team.SecondHighestLevelYouthTeam.Players",
        "game.GameCurrentManager.Team.TeamContainer",
        "game.GameCurrentManager.Team.TeamContainer.HighestLevelYouthTeam",
        "game.GameCurrentManager.Club",
        "game.GameCurrentManager.Club.HighestLevelYouthTeam",
        "game.GameCurrentManager.Club.HighestLevelYouthTeam.Players",
        "GameStateCache2C.Manager.Club.MainTeam.Players",
    };

    private static void DumpPathTests()
    {
        var bindings = FindBindings();
        var sb = new StringBuilder();
        sb.AppendLine($"tick={_tickCount} bindings={(bindings is null ? "null" : "ok")}");
        if (bindings is not null)
        {
            foreach (var path in TestPaths)
            {
                try
                {
                    var v = bindings.Get(ToSpan(path));
                    sb.AppendLine($"{path} => {(v is null ? "<null>" : $"{v.DataType?.Name}:{(TryAsString(v))}")}");
                }
                catch (Exception ex)
                {
                    sb.AppendLine($"{path} => ERR {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
        File.WriteAllText(Path.Combine(_dir, "probe-paths.txt"), sb.ToString(), Encoding.UTF8);
    }

    private static string TryAsString(TypedValue v)
    {
        try
        {
            var s = v.AsString();
            return s is null ? "<null-str>" : s.Length > 100 ? s.Substring(0, 100) + "…" : s;
        }
        catch (Exception ex)
        {
            return $"<err:{ex.GetType().Name}>";
        }
    }

    internal static bool IsConfigured => _dir.Length > 0;

    internal static void RunAbilityProbe(Bindings b, TypedValue item, string sourceLabel)
    {
        if (_abilityProbeDone || _dir.Length == 0 || b is null || item is null)
            return;
        _abilityProbeDone = true;
        var sb = new StringBuilder();
        void Flush()
        {
            try { File.WriteAllText(Path.Combine(_dir, "probe-caprobe.txt"), sb.ToString(), Encoding.UTF8); } catch { }
        }
        try
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                var set = PropertyIdentifierSet.Instance;
                var dict = set?.m_idToInfo;
                if (dict is not null)
                {
                    var en = dict.GetEnumerator();
                    while (en.MoveNext())
                    {
                        string? nm = null;
                        try { nm = en.Current.Value?.Name; } catch { }
                        if (string.IsNullOrEmpty(nm))
                            continue;
                        if (nm.Contains("Ability", StringComparison.OrdinalIgnoreCase) ||
                            nm.Contains("Current", StringComparison.OrdinalIgnoreCase) ||
                            nm.Contains("Potential", StringComparison.OrdinalIgnoreCase) ||
                            nm == "CA" || nm == "PA")
                            names.Add(nm);
                    }
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("ENUMERR " + ex.GetType().Name + ": " + ex.Message);
            }
            foreach (var extra in new[]
                     {
                         "PlayerCurrentAbility", "PlayerPotentialAbility", "CurrentAbility", "PotentialAbility",
                         "PerceivedPotentialAbility", "CurrentAbilityStarRange", "PotentialAbilityStarRange",
                         "DebugStaffOpinionOfCA", "DebugStaffOpinionOfPA", "UniqueId", "Name",
                     })
                names.Add(extra);
            var sorted = names.ToList();
            sorted.Sort(StringComparer.Ordinal);
            sb.AppendLine($"source={sourceLabel}");
            sb.AppendLine($"total matching property names: {sorted.Count}");
            foreach (var n in sorted)
                sb.AppendLine("NAME " + n);

            var copy = TypedValue.CreateCopyFrom(item);
            var sp = ToSpan("fm27yt/capprobe/" + (++_cbSeq));
            sb.AppendLine($"source={sourceLabel}");
            sb.AppendLine($"copy ok, setting synthetic root");
            Flush();
            var root = b.Set(ref sp, copy, Bindings.NodeFlags.Temporary, Bindings.SetFlags.UpdateHandler);
            _keep.Add(root);
            sb.AppendLine($"root valid={root.IsValid()}");
            Flush();
            var nonEmpty = 0;
            var bound = 0;
            var nullVals = 0;
            foreach (var n in sorted)
            {
                if (n.Length > 48)
                    continue;
                Flush();
                try
                {
                    var r = root;
                    var rel = ToSpan(n);
                    TypedValue? captured = null;
                    Action<Bindings.Key, TypedValue> act = (k, v) =>
                    {
                        if (v is not null)
                            captured = v;
                    };
                    Bindings.ValueChangedCallback cb = act;
                    _keep.Add(act);
                    _keep.Add(cb);
                    var key = b.Bind(ref r, ref rel, b, cb);
                    _keep.Add(key);
                    bound++;
                    if (captured is null)
                    {
                        try
                        {
                            var got = b.Get(ref key);
                            if (got is not null)
                                captured = got;
                        }
                        catch { }
                    }
                    if (captured is null)
                    {
                        nullVals++;
                        continue;
                    }
                    var desc = DescribeTyped(captured);
                    if (!desc.StartsWith("Object(<null", StringComparison.Ordinal))
                    {
                        nonEmpty++;
                        sb.AppendLine($"VAL {n} => {desc} |{InspectTyped(captured)}");
                    }
                    else if (n is "PlayerCurrentAbility" or "PlayerPotentialAbility" or "CurrentAbility" or "PotentialAbility"
                        or "PerceivedPotentialAbility" or "CurrentAbilityStarRange" or "PotentialAbilityStarRange"
                        or "DebugStaffOpinionOfCA" or "DebugStaffOpinionOfPA")
                    {
                        sb.AppendLine($"EMPTY {n} => {desc} |{InspectTyped(captured)}");
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine($"ERR {n}: {ex.GetType().Name}: {ex.Message}");
                }
            }
            // Paths used by the v13 skin patch hidden-attributes panel (and context lookup).
            var extraPaths = new[]
            {
                "AttributeAdaptabilitySJTA", "AttributeAmbitionSJTA", "AttributeControversy", "AttributeLoyalty",
                "AttributePressureSJTA", "AttributeProfessionalism", "AttributeSportsmanship", "AttributeTemperament",
                "Versatility", "Consistency", "DirtinessSJTA", "ImportantMatches", "InjuryProneness",
                "player.playercurrentability", "player.playerpotentialability",
                "player.TransferValueRange.BaseAskingPrice", "player.AttributeAdaptabilitySJTA",
                "player.AttributeAmbitionSJTA",
                "TransferValueRange.BaseAskingPrice", "TransferValueRange",
                "Person.PlayerCurrentAbility", "Person.PlayerPotentialAbility",
            };
            foreach (var n in extraPaths)
            {
                Flush();
                try
                {
                    var r = root;
                    var rel = ToSpan(n);
                    TypedValue? captured = null;
                    Action<Bindings.Key, TypedValue> act = (k, v) =>
                    {
                        if (v is not null)
                            captured = v;
                    };
                    Bindings.ValueChangedCallback cb = act;
                    _keep.Add(act);
                    _keep.Add(cb);
                    var key = b.Bind(ref r, ref rel, b, cb);
                    _keep.Add(key);
                    if (captured is null)
                    {
                        try
                        {
                            var got = b.Get(ref key);
                            if (got is not null)
                                captured = got;
                        }
                        catch { }
                    }
                    sb.AppendLine(captured is null
                        ? $"EXTRA {n} => <null>"
                        : $"EXTRA {n} => {DescribeTyped(captured)} |{InspectTyped(captured)}");
                }
                catch (Exception ex)
                {
                    sb.AppendLine($"EXTRA-ERR {n}: {ex.GetType().Name}: {ex.Message}");
                }
            }
            foreach (var ctxName in new[] { "player", "Player", "person" })
            {
                Flush();
                try
                {
                    var rk = root;
                    var cs = ToSpan(ctxName);
                    var ck = b.FindContext(ref rk, ref cs);
                    sb.AppendLine($"CTX {ctxName} valid={ck.IsValid()} key={ck.m_key}");
                    if (!ck.IsValid())
                        continue;
                    foreach (var relPath in new[]
                             {
                                 "playercurrentability", "playerpotentialability",
                                 "AttributeAdaptabilitySJTA", "TransferValueRange.BaseAskingPrice", "Name",
                             })
                    {
                        Flush();
                        try
                        {
                            var r = ck;
                            var rel = ToSpan(relPath);
                            TypedValue? captured = null;
                            Action<Bindings.Key, TypedValue> act = (k, v) =>
                            {
                                if (v is not null)
                                    captured = v;
                            };
                            Bindings.ValueChangedCallback cb = act;
                            _keep.Add(act);
                            _keep.Add(cb);
                            var key = b.Bind(ref r, ref rel, b, cb);
                            _keep.Add(key);
                            sb.AppendLine(captured is null
                                ? $"CTXVAL {ctxName}.{relPath} => <null>"
                                : $"CTXVAL {ctxName}.{relPath} => {DescribeTyped(captured)} |{InspectTyped(captured)}");
                        }
                        catch (Exception ex)
                        {
                            sb.AppendLine($"CTXVAL-ERR {ctxName}.{relPath}: {ex.GetType().Name}: {ex.Message}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    sb.AppendLine($"CTX-ERR {ctxName}: {ex.GetType().Name}: {ex.Message}");
                }
            }
            sb.AppendLine($"bound={bound} null={nullVals} non-empty bindings: {nonEmpty}");
        }
        catch (Exception ex)
        {
            sb.AppendLine("TOPERR " + ex);
        }
        try { File.WriteAllText(Path.Combine(_dir, "probe-caprobe.txt"), sb.ToString(), Encoding.UTF8); } catch { }
    }
}
#else
internal static class Probe
{
    internal static bool IsConfigured => false;
    public static void Configure(string outputDir) { }
    public static void Tick() { }
    internal static void RunAbilityProbe(SI.Bindable.Bindings b, SI.Core.TypedValue item, string sourceLabel) { }
}
#endif
