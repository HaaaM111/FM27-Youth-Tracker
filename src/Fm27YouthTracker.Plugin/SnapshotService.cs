using System.Diagnostics;
using System.Globalization;
using BepInEx.Unity.IL2CPP.Configuration;
using Fm27YouthTracker.Core;
using UnityEngine;

namespace Fm27YouthTracker.Plugin;

internal sealed class SnapshotService
{
    private static readonly TimeSpan AutoPollInterval = TimeSpan.FromSeconds(2);

    private readonly PluginConfig _config;
    private readonly GameBridge _bridge;
    private readonly string _outputDir;
    private readonly KeyboardShortcut _manualKey;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _nextAutoPoll;
    private bool _readFailureLogged;

    public SnapshotService(PluginConfig config, GameBridge bridge)
    {
        _config = config;
        _bridge = bridge;
        _outputDir = config.ResolveOutputDir();
        _manualKey = config.ParseManualKey();
    }

    public void OnUpdate()
    {
        if (_manualKey.MainKey != KeyCode.None && _manualKey.IsDown())
        {
            PluginLog.Info("检测到手动快照快捷键。");
            OnManualKey();
        }

        if (_clock.Elapsed < _nextAutoPoll)
            return;
        _nextAutoPoll = _clock.Elapsed + AutoPollInterval;
        AutoTick();
    }

    public void OnManualKey()
    {
        var reading = Read();
        if (reading is null)
            return;
        Apply(reading, SnapshotPolicy.TriggerManual);
    }

    public void AutoTick()
    {
        if (!_config.AutoEnabled.Value)
            return;
        var reading = Read();
        if (reading is null)
            return;

        var today = SnapshotPolicy.FormatSnapshotDate(reading.GameDate);
        var last = SnapshotStore.LastSnapshot(_outputDir);
        if (last is not null && last.SnapshotId == today)
            return;

        var frequency = _config.ParseFrequency();
        if (!SnapshotPolicy.ShouldAutoSnapshot(frequency, reading.Season, reading.GameDate, last))
            return;

        var trigger = frequency == SnapshotFrequency.Season
            ? SnapshotPolicy.TriggerAutoSeason
            : SnapshotPolicy.TriggerAutoMonth;
        Apply(reading, trigger);
    }

    private YouthSquadReading? Read()
    {
        try
        {
            var reading = _bridge.TryRead(_config.MaxAge.Value, _config.IncludeLoanedOut.Value);
            if (reading is null && !_readFailureLogged)
            {
                _readFailureLogged = true;
                PluginLog.Warn("未取到球员数据，本次快照跳过。");
            }
            if (reading is not null)
                _readFailureLogged = false;
            return reading;
        }
        catch (Exception ex)
        {
            PluginLog.Error("读取球员数据失败", ex);
            return null;
        }
    }

    private void Apply(YouthSquadReading reading, string trigger)
    {
        var minPlayers = Math.Max(1, _config.MinPlayers.Value);
        if (reading.Players.Count < minPlayers)
        {
            PluginLog.Warn($"读取到 {reading.Players.Count} 名球员，低于 Guard.MinPlayers={minPlayers}，视为失败，不写任何文件。");
            return;
        }

        var info = new SnapshotInfo
        {
            SnapshotId = SnapshotPolicy.FormatSnapshotDate(reading.GameDate),
            CapturedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            Season = reading.Season,
            Trigger = trigger,
        };
        try
        {
            var result = SnapshotStore.Apply(_outputDir, info, reading.Players);
            PluginLog.Info(
                $"快照已写入: id={info.SnapshotId} season={info.Season} trigger={trigger} " +
                $"written={result.WrittenRows} total={result.TotalSnapshotRows} active={result.RosterActive} " +
                $"departed={result.RosterDeparted} added={result.RosterAdded} removed={result.RosterRemoved} dir={_outputDir}");
        }
        catch (Exception ex)
        {
            PluginLog.Error("写入快照失败", ex);
        }
    }
}
