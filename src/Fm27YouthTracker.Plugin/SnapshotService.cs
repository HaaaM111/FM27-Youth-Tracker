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
    private GameBridge _bridge;
    private string _outputDir;
    private readonly CareerSession _careers;
    private DevelopmentTracker? _development;
    private int _careerGeneration;
    private float _nextCareerCheck;
    private bool _wasAtMenu;
    private readonly KeyboardShortcut _manualKey;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _nextAutoPoll;
    private bool _dateFailureLogged;
    private bool _readFailureLogged;
    private bool _f9WasDown;
    private TimeSpan _nextAutoHistoryAttempt;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    public YouthSquadReading? CurrentReading { get; private set; }
    public string? LastStatus { get; private set; }
    public string? LastSnapshotId { get; private set; }
    public DevelopmentTracker Development => _development ?? throw new InvalidOperationException("档案尚未就绪");
    public bool ProfileReady => _careers.Ready && _development is not null;
    public int ProfileGeneration => _careerGeneration;
    public string ProfileLabel
    {
        get
        {
            var location = _careers.Location;
            if (location?.Id is not { } id) return location?.Label ?? _careers.Error ?? "等待档案";
            return location.Label.Replace(id, id[..8]) + (_careers.Error is null ? "" : " · 索引不可用");
        }
    }

    public SnapshotService(PluginConfig config, GameBridge bridge)
    {
        _config = config;
        _bridge = bridge;
        _outputDir = config.ResolveOutputDir();
        _manualKey = config.ParseManualKey();
        _careers = new CareerSession(_outputDir, config.AutoProfiles.Value, config.DevelopmentProfile.Value,
            config.ImportLegacyProfile.Value);
    }

    public void OnUpdate()
    {
        UpdateCareer();
        if (!ProfileReady)
            return;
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

    private void UpdateCareer()
    {
        var now = Time.realtimeSinceStartup;
        if (now < _nextCareerCheck) return;
        _nextCareerCheck = now + 0.25f;
        var active = GameWorldState.IsActive();
        var atMenu = !active && GameWorldState.IsAtMenu();
        if (atMenu && !_wasAtMenu)
        {
            ResetBridge();
            CurrentReading = null;
        }
        _wasAtMenu = atMenu;
        var date = active ? ReadGameDate() : null;
        _careers.Update(active, atMenu, date, now);
        if (!_careers.Ready || _careers.Location is not { } location || _careerGeneration == _careers.Generation)
            return;
        _careerGeneration = _careers.Generation;
        _outputDir = location.OutputDir;
        ResetBridge();
        _development = new DevelopmentTracker(_outputDir, location.DevelopmentProfile);
        CurrentReading = null;
        LastSnapshotId = null;
        LastStatus = "档案已载入";
        _nextAutoPoll = _nextAutoHistoryAttempt = TimeSpan.Zero;
    }

    public void QueueCareerLoad(string? file)
    {
        _careers.QueueLoad(file);
        if (_config.AutoProfiles.Value)
        {
            CurrentReading = null;
            ResetBridge();
            _nextCareerCheck = 0;
        }
    }

    private void ResetBridge()
    {
        try { _bridge.Dispose(); } catch { }
        _bridge = new GameBridge();
    }

    public void QueueNewCareer() => QueueCareerLoad(null);
    public void CareerSaved(string? file) => _careers.Saved(file);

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
        if (!ProfileReady || !GameWorldState.IsActive())
        {
            LastStatus = "游戏尚未进入存档，未写快照";
            return false;
        }
        var reading = Read();
        if (reading is null)
        {
            LastStatus = "读取球员数据失败，未写快照";
            return false;
        }
        CurrentReading = reading;
        return Apply(reading, SnapshotPolicy.TriggerManual);
    }

    /// <summary>Read-only refresh used by the in-game overlay (does not write CSV files).</summary>
    public bool RefreshForDisplay()
    {
        if (!ProfileReady) return false;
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

    public bool DisplayDateIsStale()
    {
        if (!ProfileReady) return false;
        var date = ReadGameDate();
        return date.HasValue && (CurrentReading is null || CurrentReading.GameDate != date.Value);
    }

    public void ToggleFavorite(PlayerRecord player)
    {
        if (!ProfileReady) return;
        if (!Development.ToggleFavorite(player))
        {
            LastStatus = Development.FavoritesError ?? "收藏操作失败";
            return;
        }
        LastStatus = Development.IsFavorite(player.Uid) ? $"已收藏 {player.Name}" : $"已取消收藏 {player.Name}";
    }

    public bool OpenPlayer(long uid)
    {
        if (!ProfileReady) return false;
        if (GameWorldState.IsActive() && _bridge.TryGetPlayerReference(uid, out var cached) && cached is not null)
        {
            var cachedOpened = PlayerNavigator.TryOpen(cached, out var cachedStatus);
            if (cachedOpened)
            {
                LastStatus = cachedStatus;
                return true;
            }
        }
        // Resolve against the currently loaded save when cache is cold or direct open failed.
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
        if (!ProfileReady || !_config.AutoEnabled.Value || _clock.Elapsed < _nextAutoHistoryAttempt || !GameWorldState.IsActive())
            return;
        var gameDate = ReadGameDate();
        if (gameDate is null)
            return;

        var today = SnapshotPolicy.FormatSnapshotDate(gameDate.Value);
        var last = Development.HistoryReadable
            ? Development.LastSnapshotAtOrBefore(gameDate.Value)
            : SnapshotStore.LastSnapshot(_outputDir);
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

    private bool Apply(YouthSquadReading reading, string trigger)
    {
        var minPlayers = Math.Max(1, _config.MinPlayers.Value);
        if (reading.Players.Count < minPlayers)
        {
            LastStatus = $"读取到 {reading.Players.Count} 名球员，低于防呆阈值，未写快照";
            PluginLog.Warn($"读取到 {reading.Players.Count} 名球员，低于 Guard.MinPlayers={minPlayers}，视为失败，不写任何文件。");
            return false;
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
            if (!Development.Record(reading.GameDate, reading.Players))
            {
                LastStatus += "，成长历史未保存";
                _nextAutoHistoryAttempt = _clock.Elapsed + TimeSpan.FromSeconds(30);
            }
            else
            {
                _nextAutoHistoryAttempt = TimeSpan.Zero;
            }
            PluginLog.Info(
                $"快照已写入: id={info.SnapshotId} season={info.Season} trigger={trigger} " +
                $"written={result.WrittenRows} total={result.TotalSnapshotRows} rank={result.RankingRows} active={result.RosterActive} " +
                $"departed={result.RosterDeparted} added={result.RosterAdded} removed={result.RosterRemoved} dir={_outputDir}");
            return true;
        }
        catch (Exception ex)
        {
            LastStatus = "写入快照失败，详见 plugin.log";
            PluginLog.Error("写入快照失败", ex);
            _nextAutoHistoryAttempt = _clock.Elapsed + TimeSpan.FromSeconds(30);
            return false;
        }
    }
}
