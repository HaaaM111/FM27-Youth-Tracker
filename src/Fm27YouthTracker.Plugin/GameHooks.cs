using System.Reflection;
using HarmonyLib;

namespace Fm27YouthTracker.Plugin;

/// <summary>
/// Hooks a managed per-frame Update() that ships in FM's IL2CPP assemblies so the plugin gets a
/// main-thread tick without needing a custom injected MonoBehaviour.
/// </summary>
internal static class GameHooks
{
    private static readonly string[] CandidateTypes =
    {
        "FM.UI.FMNavigationManager, FM.UI",
        "FM.Game.FMInitialiser, FMGame",
        "SI.Bindable.Bindings, SI.Bindable",
    };

    private static Action? _onUpdate;

    public static bool TryInstall(Action onUpdate)
    {
        _onUpdate = onUpdate;
        var harmony = new Harmony(Plugin.Guid);
        foreach (var typeName in CandidateTypes)
        {
            try
            {
                var type = Type.GetType(typeName, throwOnError: false);
                var method = type is null ? null : FindUpdate(type);
                if (method is null)
                    continue;
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(GameHooks), nameof(Prefix)));
                PluginLog.Info($"GameHooks: patched {typeName}::{method.Name}");
                return true;
            }
            catch (Exception ex)
            {
                PluginLog.Warn($"GameHooks: 无法挂钩 {typeName}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        PluginLog.Error("GameHooks: 未找到可用于每帧回调的托管 Update 方法，快捷键与自动快照将不可用。");
        return false;
    }

    private static MethodInfo? FindUpdate(Type type) => type.GetMethod(
        "Update",
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
        binder: null,
        types: Type.EmptyTypes,
        modifiers: null);

    private static void Prefix()
    {
        try
        {
            _onUpdate?.Invoke();
        }
        catch (Exception ex)
        {
            PluginLog.Error("每帧回调异常", ex);
        }
    }
}
