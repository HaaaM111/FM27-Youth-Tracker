using System.Reflection;
using FM.UI;
using HarmonyLib;
using SI.Bindable.Reference.Core;
using SI.Core;

namespace Fm27YouthTracker.Plugin;

/// <summary>Observes game UI requests without changing the game or its save records.</summary>
internal static class CareerHooks
{
    private static Action<string?>? _loading;
    private static Action? _creating;
    private static Action<string?>? _saving;
    private static bool _missingNameLogged;

    public static void Install(Action<string?> loading, Action creating, Action<string?> saving)
    {
        _loading = loading;
        _creating = creating;
        _saving = saving;
        var harmony = new Harmony(Plugin.Guid + ".careers");
        Patch(typeof(LoadGameHandlerModule), "StartLoadingSave", nameof(LoadPrefix), prefix: true);
        Patch(typeof(NewGameHandlerModule), "SendCreateGameEvent", nameof(NewPrefix), prefix: true);
        Patch(typeof(SaveGameHandlerModule), "DoSaveGame", nameof(SavePostfix), prefix: false);

        void Patch(Type type, string methodName, string patchName, bool prefix)
        {
            try
            {
                var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                var patch = typeof(CareerHooks).GetMethod(patchName, BindingFlags.Static | BindingFlags.NonPublic);
                if (method is null || patch is null) throw new MissingMethodException(type.FullName, methodName);
                if (prefix) harmony.Patch(method, prefix: new HarmonyMethod(patch));
                else harmony.Patch(method, postfix: new HarmonyMethod(patch));
                PluginLog.Info($"CareerHooks: {type.Name}.{methodName} 已挂接");
            }
            catch (Exception ex)
            {
                PluginLog.Warn($"CareerHooks: {type.Name}.{methodName} 不可用，档案将使用安全回退。{ex.Message}");
            }
        }
    }

    private static void LoadPrefix(Record __0)
    {
        string? file = null;
        try { file = ReadFileIdentifier(__0); }
        catch (Exception ex) { PluginLog.Warn($"读取载入档案标识失败：{ex.Message}"); }
        SafeInvoke(() => _loading?.Invoke(file), "载入回调");
    }

    private static void NewPrefix() => SafeInvoke(() => _creating?.Invoke(), "新建回调");

    private static void SavePostfix(Record __0)
    {
        string? file = null;
        try { file = ReadFileIdentifier(__0); }
        catch (Exception ex) { PluginLog.Warn($"读取保存档案标识失败：{ex.Message}"); }
        SafeInvoke(() => _saving?.Invoke(file), "保存回调");
    }

    private static void SafeInvoke(Action action, string label)
    {
        try { action(); }
        catch (Exception ex) { PluginLog.Error($"CareerHooks {label}执行失败", ex); }
    }

    private static string? ReadFileIdentifier(Record? record)
    {
        if (record is null) return null;
        var candidates = new List<(int Priority, string Value)>();
        var fields = new List<string>();
        var iterator = record.GetEnumerator();
        while (iterator.MoveNext())
        {
            var pair = iterator.Current;
            string? name = null;
            try { name = PropertyIdentifierSet.Instance.GetInfo(pair.Key)?.Name; } catch { }
            if (!string.IsNullOrEmpty(name)) fields.Add(name);
            string? value = null;
            try { value = pair.Value?.AsString(); } catch { }
            if (string.IsNullOrWhiteSpace(value) || value.Length > 1024 || value.Contains('\0')) continue;
            value = value.Trim();
            var field = (name ?? "").Replace("_", "").ToLowerInvariant();
            var extension = value.EndsWith(".fm", StringComparison.OrdinalIgnoreCase) ||
                value.EndsWith(".fmf", StringComparison.OrdinalIgnoreCase);
            var priority = field switch
            {
                "fullpath" or "filepath" or "savefilepath" => 3,
                "filename" or "savefilename" or "savegamefilename" => 2,
                "savename" or "savegamename" => 1,
                _ => extension ? 0 : -1,
            };
            if (priority >= 0) candidates.Add((priority, value));
        }
        if (candidates.Count > 0)
        {
            var best = candidates.Max(c => c.Priority);
            var values = candidates.Where(c => c.Priority == best).Select(c => c.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (values.Count == 1) return values[0];
        }
        if (!_missingNameLogged)
        {
            _missingNameLogged = true;
            PluginLog.Warn($"CareerHooks: 存档记录没有可确认的文件标识。字段 {string.Join(", ", fields)}");
        }
        return null;
    }
}
