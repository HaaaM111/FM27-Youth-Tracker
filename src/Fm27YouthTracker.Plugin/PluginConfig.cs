using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP.Configuration;
using Fm27YouthTracker.Core;
using UnityEngine;

namespace Fm27YouthTracker.Plugin;

internal sealed class PluginConfig
{
    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<string> OutputDir { get; }
    public ConfigEntry<string> Frequency { get; }
    public ConfigEntry<bool> AutoEnabled { get; }
    public ConfigEntry<string> ManualKey { get; }
    public ConfigEntry<int> MaxAge { get; }
    public ConfigEntry<bool> IncludeLoanedOut { get; }
    public ConfigEntry<int> MinPlayers { get; }
    public ConfigEntry<bool> DebugProbe { get; }
    public ConfigEntry<bool> UiEnabled { get; }
    public ConfigEntry<string> UiHotkey { get; }
    public ConfigEntry<float> UiScale { get; }
    public ConfigEntry<bool> CaPreferPredicted { get; }
    public ConfigEntry<bool> ShowEstimateMarker { get; }
    public ConfigEntry<string> DevelopmentProfile { get; }
    public ConfigEntry<bool> AutoProfiles { get; }
    public ConfigEntry<string> ImportLegacyProfile { get; }

    public PluginConfig(ConfigFile cfg)
    {
        Enabled = cfg.Bind("General", "Enabled", true, "Master switch for the plugin.");
        DebugProbe = cfg.Bind("Diagnostics", "Probe", false, "Write exploratory probe dumps to the output folder (development only).");
        OutputDir = cfg.Bind("General", "OutputDir", "", "Empty = %MyDocuments%\\Sports Interactive\\Football Manager 27\\fm27-youth-tracker");
        Frequency = cfg.Bind("Snapshot", "Frequency", "monthly", "monthly or season");
        AutoEnabled = cfg.Bind("Snapshot", "AutoEnabled", true, "Take snapshots automatically when the game date crosses a month or season boundary.");
        ManualKey = cfg.Bind("Snapshot", "ManualKey", "F9", "Hotkey that takes a manual snapshot.");
        MaxAge = cfg.Bind("Youth", "MaxAge", 21, "Age ceiling for the youth-player heuristic.");
        IncludeLoanedOut = cfg.Bind("Youth", "IncludeLoanedOut", false, "Count youth players who are out on loan.");
        MinPlayers = cfg.Bind("Guard", "MinPlayers", 1, "Reads below this count are treated as failures and nothing is written.");
        UiEnabled = cfg.Bind("Ui", "Enabled", true, "Show the in-game floating ball and youth panel overlay.");
        UiHotkey = cfg.Bind("Ui", "Hotkey", "F8", "Hotkey that opens/closes the in-game youth panel.");
        UiScale = cfg.Bind("Ui", "Scale", 0f, "Overlay scale factor. 0 = auto from screen height (1080p baseline, clamped 0.75-3).");
        CaPreferPredicted = cfg.Bind("Ui", "CaPreferPredicted", true, "Use predicted CA consistently for ranking, CA filter, overview and growth even when real CA is readable.");
        ShowEstimateMarker = cfg.Bind("Ui", "ShowEstimateMarker", true, "Show the ~ prefix on estimated (predicted CA / perceived PA) values.");
        DevelopmentProfile = cfg.Bind("Development", "Profile", "default",
            "Manual profile used when AutoProfiles is false. Letters, digits, - and _ only.");
        AutoProfiles = cfg.Bind("Development", "AutoProfiles", true,
            "Separate careers using observed save-file identifiers. Disable to select a manual profile.");
        ImportLegacyProfile = cfg.Bind("Development", "ImportLegacyProfile", "",
            "Optional one-time import of an old profile into the first active automatic career. Clear after import.");
    }

    public SnapshotFrequency ParseFrequency() =>
        string.Equals(Frequency.Value.Trim(), "season", StringComparison.OrdinalIgnoreCase)
            ? SnapshotFrequency.Season
            : SnapshotFrequency.Monthly;

    public KeyboardShortcut ParseManualKey()
    {
        var text = ManualKey.Value.Trim();
        try
        {
            var parsed = KeyboardShortcut.Deserialize(text);
            if (parsed.MainKey != KeyCode.None)
                return parsed;
        }
        catch
        {
            // fall through to default
        }
        PluginLog.Warn($"Invalid Snapshot.ManualKey '{text}', falling back to F9.");
        return new KeyboardShortcut(KeyCode.F9);
    }

    public KeyboardShortcut ParseUiHotkey()
    {
        var text = UiHotkey.Value.Trim();
        try
        {
            var parsed = KeyboardShortcut.Deserialize(text);
            if (parsed.MainKey != KeyCode.None)
                return parsed;
        }
        catch
        {
            // fall through to default
        }
        PluginLog.Warn($"Invalid Ui.Hotkey '{text}', falling back to F8.");
        return new KeyboardShortcut(KeyCode.F8);
    }

    public string ResolveOutputDir()
    {
        var configured = OutputDir.Value.Trim();
        if (configured.Length > 0)
            return configured;
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Path.Combine(docs, "Sports Interactive", "Football Manager 27", "fm27-youth-tracker");
    }
}
