using BepInEx;
using BepInEx.Unity.IL2CPP;

namespace Fm27YouthTracker.Plugin;

[BepInPlugin(Guid, Name, Version)]
public sealed class Plugin : BasePlugin
{
    public const string Guid = "com.fm27plugins.youthtracker";
    public const string Name = "FM27 Youth Tracker";
    public const string Version = "0.1.0";

    public override void Load()
    {
        var config = new PluginConfig(Config);
        if (!config.Enabled.Value)
        {
            Log.LogInfo($"{Name} v{Version} disabled via General.Enabled=false.");
            return;
        }

        var outputDir = config.ResolveOutputDir();
        PluginLog.Init(outputDir);
        Log.LogInfo($"{Name} v{Version} loading. OutputDir={outputDir}");

        var probeEnabled = config.DebugProbe.Value;
        if (probeEnabled)
            Probe.Configure(outputDir);
        var service = new SnapshotService(config, new GameBridge());
        var hooked = GameHooks.TryInstall(() =>
        {
            service.OnUpdate();
            if (probeEnabled)
                Probe.Tick();
        });

        PluginLog.Info(
            $"{Name} v{Version} loaded. Frequency={config.ParseFrequency()} Auto={config.AutoEnabled.Value} " +
            $"ManualKey={config.ParseManualKey().MainKey} TickHook={(hooked ? "ok" : "missing")}");
        Log.LogInfo($"{Name} v{Version} loaded.");
    }
}
