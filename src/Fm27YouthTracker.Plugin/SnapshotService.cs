using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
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
    private bool _dateFailureLogged;
    private bool _readFailureLogged;
    private bool _f9WasDown;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    public YouthSquadReading? CurrentReading { get; private set; }
    public string? LastStatus { get; private set; }
    public string? LastSnapshotId { get; private set; }

    public SnapshotService(PluginConfig config, GameBridge bridge)
    {
        _config = config;
        _bridge = bridge;
        _outputDir = config.ResolveOutputDir();
        _manualKey = config.ParseManualKey();
        LastSnapshotId = SnapshotStore.LastSnapshot(_outputDir)?.SnapshotId;
    }

    public void OnUpdate()
    {
        if (_manualKey.MainKey != KeyCode.None &&
            (_manualKey.IsDown() || IsInputSystemHotkeyDown() || IsWin32F9Pressed()))
        {
            PluginLog.Info("检测到手动快照快捷键。");
            OnManualKey();
        }

        if (_clock.Elapsed < _nextAutoPoll)
            return;
        _nextAutoPoll = _clock.Elapsed + AutoPollInterval;
        AutoTick();
    }

    private bool IsInputSystemHotkeyDown()
    {
        try
        {
            if (_manualKey.MainKey != KeyCode.F9)
                return false;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            return kb is not null && kb.f9Key.wasPressedThisFrame;
        }
        catch
        {
            return false;
        }
    }

    private bool IsWin32F9Pressed()
    {
        try
        {
            if (_manualKey.MainKey != KeyCode.F9)
                return false;
            var down = (GetAsyncKeyState(0x78) & 0x8000) != 0;
            var pressed = down && !_f9WasDown && Application.isFocused;
            _f9WasDown = down;
            return pressed;
        }
        catch
        {
            return false;
        }
    }

    public void OnManualKey()
    {
        TakeManualSnapshot();
    }

    /// <summary>Takes a manual snapshot (F9 / overlay button) and updates the display cache.</summary>
    public bool TakeManualSnapshot()
    {
        var reading = Read();
        if (reading is null)
        {
            LastStatus = "读取球员数据失败，未写快照";
            return false;
        }
        CurrentReading = reading;
        Apply(reading, SnapshotPolicy.TriggerManual);
        return true;
    }

    /// <summary>Read-only refresh used by the in-game overlay (does not write CSV files).</summary>
    public bool RefreshForDisplay()
    {
        var reading = Read();
        if (reading is null)
        {
            LastStatus = "读取球员数据失败";
            return false;
        }
        CurrentReading = reading;
        LastStatus = $"已刷新 {reading.Players.Count} 名青训球员（{reading.GameDate:yyyy-MM-dd}）";
        return true;
    }

    public bool HasGameDate() => ReadGameDate() is not null;

    public bool OpenPlayer(long uid)
    {
        // Resolve against the currently loaded save before using a game reference.
        var reading = Read();
        if (reading is null)
        {
            LastStatus = "无法刷新球员引用，请载入存档后重试";
            return false;
        }
        CurrentReading = reading;
        if (!_bridge.TryGetPlayerReference(uid, out var reference) || reference is null)
        {
            LastStatus = "球员已不在当前青训名单中，请刷新名单";
            return false;
        }

        var opened = PlayerNavigator.TryOpen(reference, out var status);
        LastStatus = status;
        return opened;
    }

    public void AutoTick()
    {
        if (!_config.AutoEnabled.Value)
            return;
        var gameDate = ReadGameDate();
        if (gameDate is null)
            return;

        var today = SnapshotPolicy.FormatSnapshotDate(gameDate.Value);
        var last = SnapshotStore.LastSnapshot(_outputDir);
        LastSnapshotId = last?.SnapshotId;
        if (last is not null && last.SnapshotId == today)
            return;

        var season = SnapshotPolicy.FormatSeason(gameDate.Value);
        var frequency = _config.ParseFrequency();
        if (!SnapshotPolicy.ShouldAutoSnapshot(frequency, season, gameDate.Value, last))
            return;

        var reading = Read();
        if (reading is null)
            return;
        CurrentReading = reading;
        var trigger = frequency == SnapshotFrequency.Season
            ? SnapshotPolicy.TriggerAutoSeason
            : SnapshotPolicy.TriggerAutoMonth;
        Apply(reading, trigger);
    }

    private DateOnly? ReadGameDate()
    {
        try
        {
            var gameDate = _bridge.TryReadGameDate();
            if (gameDate is null && !_dateFailureLogged)
            {
                _dateFailureLogged = true;
                PluginLog.Warn("未取到游戏日期，本次快照检查跳过。");
            }
            if (gameDate is not null)
                _dateFailureLogged = false;
            return gameDate;
        }
        catch (Exception ex)
        {
            PluginLog.Error("读取游戏日期失败", ex);
            return null;
        }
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
            LastStatus = $"读取到 {reading.Players.Count} 名球员，低于防呆阈值，未写快照";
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
            LastSnapshotId = info.SnapshotId;
            LastStatus = $"快照已保存 {info.SnapshotId}：{result.WrittenRows} 人，排名已更新";
            PluginLog.Info(
                $"快照已写入: id={info.SnapshotId} season={info.Season} trigger={trigger} " +
                $"written={result.WrittenRows} total={result.TotalSnapshotRows} rank={result.RankingRows} active={result.RosterActive} " +
                $"departed={result.RosterDeparted} added={result.RosterAdded} removed={result.RosterRemoved} dir={_outputDir}");
        }
        catch (Exception ex)
        {
            LastStatus = "写入快照失败，详见 plugin.log";
            PluginLog.Error("写入快照失败", ex);
        }
    }
}
