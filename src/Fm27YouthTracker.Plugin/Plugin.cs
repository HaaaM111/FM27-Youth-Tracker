using BepInEx;
using BepInEx.Unity.IL2CPP;

namespace Fm27YouthTracker.Plugin;

[BepInPlugin(Guid, Name, Version)]
public sealed class Plugin : BasePlugin
{
    public const string Guid = "com.fm27plugins.youthtracker";
    public const string Name = "FM27 Youth Tracker";
    public const string Version = "0.3.0";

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
        try
        {
            CareerHooks.Install(service.QueueCareerLoad, service.QueueNewCareer, service.CareerSaved);
        }
        catch (Exception ex)
        {
            PluginLog.Error("CareerHooks 初始化失败，档案将使用安全回退", ex);
        }
        var uiEnabled = config.UiEnabled.Value;
        Action frameTick = () =>
        {
            service.OnUpdate();
            if (probeEnabled)
                Probe.Tick();
        };
        var componentInstalled = Overlay.Install(service, config, frameTick, uiEnabled);
        var hooked = componentInstalled ||
                     GameHooks.TryInstall(() =>
                     {
                         frameTick();
                         if (uiEnabled)
                             Overlay.Tick();
                     });

        PluginLog.Info(
            $"{Name} v{Version} loaded. Frequency={config.ParseFrequency()} Auto={config.AutoEnabled.Value} " +
            $"ManualKey={config.ParseManualKey().MainKey} TickHook={(componentInstalled ? "behaviour" : hooked ? "harmony" : "missing")} " +
            $"Ui={(componentInstalled && uiEnabled ? "ok" : "off")}");
        Log.LogInfo($"{Name} v{Version} loaded.");
    }
}
