using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx.Unity.IL2CPP.Configuration;
using Fm27YouthTracker.Core;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using UnityEngine.UIElements;

namespace Fm27YouthTracker.Plugin;

/// <summary>
/// Injected Unity component that draws the IMGUI overlay on top of the game (floating ball + youth panel).
/// Only reads the snapshot service's cached state; never touches game data.
/// </summary>
public class YouthOverlayBehaviour : MonoBehaviour
{
    public YouthOverlayBehaviour(IntPtr ptr) : base(ptr)
    {
    }

    private void Update()
    {
        Overlay.FrameUpdate();
    }

    private void OnGUI()
    {
        Overlay.Draw();
    }
}

internal static partial class Overlay
{
    private const float BallWidth = 144f;
    private const float BallHeight = 32f;
    private const float RowHeight = 34f;
    private const float CompactWidth = 620f;
    private const float BaseScreenHeight = 1080f;
    private static float _uiScale = 1f;

    private static readonly Color PanelColor = new(0.075f, 0.102f, 0.145f, 0.985f);
    private static readonly Color SurfaceColor = new(0.106f, 0.145f, 0.196f, 1f);
    private static readonly Color RaisedColor = new(0.145f, 0.192f, 0.255f, 1f);
    private static readonly Color DividerColor = new(0.22f, 0.28f, 0.36f, 1f);
    private static readonly Color RowLineColor = new(0.16f, 0.21f, 0.28f, 1f);
    private static readonly Color AccentColor = new(0.545f, 0.239f, 1f, 1f);
    private static readonly Color AccentTextColor = new(0.76f, 0.61f, 1f, 1f);
    private static readonly Color AccentFillColor = new(0.482f, 0.188f, 0.918f, 1f);
    private static readonly Color AccentFillHoverColor = new(0.58f, 0.28f, 0.98f, 1f);
    private static readonly Color RowHoverColor = new(0.22f, 0.14f, 0.38f, 1f);
    private static readonly Color TextColor = new(0.95f, 0.96f, 0.98f, 1f);
    private static readonly Color MutedColor = new(0.60f, 0.67f, 0.75f, 1f);

    private static SnapshotService? _service;
    private static PluginConfig? _config;
    private static Action? _frameTick;
    private static bool _uiEnabled = true;
    private static bool _installed;
    private static bool _errorLogged;
    private static bool _tickErrorLogged;
    private static bool _selfTested;
    private static readonly WorldVisibilityGate VisibilityGate = new();
    private static bool _worldVisible;
    private static bool _saveReady;
    private static float _nextSaveCheck;
    private static float _nextDisplayDateCheck;

    private static bool _open;
    private static bool _sortByCa;
    private static Vector2 _ballPos;
    private static bool _ballInitialized;
    private static bool _dragging;
    private static bool _dragMoved;
    private static Vector2 _dragOffset;
    private static Vector2 _scroll;
    private static bool _scrollDragging;
    private static float _scrollDragOffset;

    private static bool _pendingRefresh;
    private static float _openRefreshAt;
    private static bool _pendingSnapshot;
    private static long? _pendingPlayerUid;
    private static PlayerRecord? _pendingFavorite;
    private static PlayerRecord? _pendingHistory;
    private static string? _pressedControl;
    private static int _retryLeft;
    private static bool _retrySnapshot;
    private static float _retryAt;
    private static int _warmupLeft;
    private static float _warmupAt;
    private const int WarmupMaxAttempts = 15;
    private const float WarmupDelay = 0.5f;

    private static KeyboardShortcut _toggleKey = new(KeyCode.F8);
    private static bool _hotkeyWasDown;
    private static bool _gameInputBlocked;
    private static bool _inputBlockErrorLogged;
    private static readonly List<UnityEngine.InputSystem.InputAction> _blockedActions = new();

    private sealed class PanelBlocker
    {
        public UIDocument Doc;
        public int Id;
        public VisualElement Ball;
        public VisualElement Panel;
    }

    private static readonly List<PanelBlocker> _panelBlockers = new();
    private static float _blockerRefreshAt;
    private static bool _blockersActive;
    private static bool _blockerErrorLogged;
    private static bool _blockerCreatedLogged;
    private static bool _blockerGeometryLogged;

    private static bool _stylesReady;
    private static Font? _font;
    private static Texture2D? _whiteTex;
    private static GUIStyle? _boxStyle;
    private static GUIStyle? _roundedStyle;
    private static GUIStyle? _ballStyle;
    private static GUIStyle? _ballActiveStyle;
    private static Texture2D? _ballTex;
    private static Texture2D? _ballHoverTex;
    private static Texture2D? _ballActiveTex;
    private static Texture2D? _dotTex;
    private static GUIStyle? _dotStyle;
    private static int _onGuiErrorCount;
    private static GUIStyle? _ballHoverStyle;
    private static GUIStyle? _ballBadgeStyle;
    private static GUIStyle? _ballKeyStyle;
    private static GUIStyle? _titleStyle;
    private static GUIStyle? _infoStyle;
    private static GUIStyle? _headerStyle;
    private static GUIStyle? _headerCenterStyle;
    private static GUIStyle? _valueStyle;
    private static GUIStyle? _accentStyle;
    private static GUIStyle? _mutedStyle;
    private static GUIStyle? _cellStyle;
    private static GUIStyle? _playerNameStyle;
    private static GUIStyle? _playerNameHoverStyle;
    private static GUIStyle? _cellDimStyle;
    private static GUIStyle? _cellCenterStyle;
    private static GUIStyle? _footerStyle;
    private static GUIStyle? _hintStyle;
    private static GUIStyle? _ballTextStyle;
    private static GUIStyle? _buttonStyle;
    private static GUIStyle? _buttonAccentStyle;
    private static GUIStyle? _buttonHoverStyle;
    private static GUIStyle? _buttonAccentHoverStyle;
    private static GUIStyle? _tabStyle;
    private static GUIStyle? _tabActiveStyle;

    private static YouthSquadReading? _rankingFor;
    private static bool _rankingPreferPredicted;
    private static IReadOnlyList<RankedPlayer> _ranking = Array.Empty<RankedPlayer>();
    private static IReadOnlyList<RankedPlayer> _rankingByCa = Array.Empty<RankedPlayer>();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT p);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hWnd, ref POINT p);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private static bool PreferPredicted => _config?.CaPreferPredicted.Value ?? true;
    private static bool ShowEstimateMarker => _config?.ShowEstimateMarker.Value ?? true;
    private static string MarkEstimate(string text, bool estimated) =>
        estimated && ShowEstimateMarker ? "~" + text : text;

    private static void UpdateUiScale()
    {
        var configured = _config?.UiScale.Value ?? 0f;
        var scale = configured > 0.01f ? configured : Screen.height / BaseScreenHeight;
        scale = Mathf.Clamp(scale, 0.5f, 4f);
        if (Mathf.Abs(scale - _uiScale) < 0.001f)
            return;
        _uiScale = scale;
        _stylesReady = false;
        _rowStyle = null;
    }

    internal static Rect ScaleRect(Rect rect) =>
        new(rect.x * _uiScale, rect.y * _uiScale, rect.width * _uiScale, rect.height * _uiScale);

    private static float ScreenWidth => Screen.width / _uiScale;
    private static float ScreenHeight => Screen.height / _uiScale;

    private static Vector2 MousePos(Event e) =>
        new(e.mousePosition.x / _uiScale, e.mousePosition.y / _uiScale);

    private static int ScaledPx(float value) => Mathf.Max(1, Mathf.RoundToInt(value * _uiScale));

    public static bool Install(SnapshotService service, PluginConfig config, Action frameTick, bool uiEnabled)
    {
        _service = service;
        _config = config;
        _frameTick = frameTick;
        _uiEnabled = uiEnabled;
        _toggleKey = config.ParseUiHotkey();
        try
        {
            ClassInjector.RegisterTypeInIl2Cpp<YouthOverlayBehaviour>();
            var go = new GameObject("Fm27YouthTrackerOverlay");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<YouthOverlayBehaviour>();
            _installed = true;
            PluginLog.Info($"Overlay: 已注入组件（每帧回调 + 悬浮球{(uiEnabled ? "开启" : "关闭")}，面板快捷键 {_toggleKey.MainKey}）。");
            return true;
        }
        catch (Exception ex)
        {
            PluginLog.Error("Overlay: 注入组件失败", ex);
            return false;
        }
    }

    public static void FrameUpdate()
    {
        if (!_installed)
            return;
        try
        {
            _frameTick?.Invoke();
        }
        catch (Exception ex)
        {
            if (!_tickErrorLogged)
            {
                _tickErrorLogged = true;
                PluginLog.Error("Overlay: 每帧回调异常", ex);
            }
        }
        if (_uiEnabled)
            Tick();
    }

    public static void Tick()
    {
        if (!_installed)
            return;
        try
        {
            UpdateUiScale();
            UpdateWorldVisibility();
            UpdateInputBlock();
            if (!_worldVisible)
                return;
            if (IsHotkeyJustPressed(_toggleKey.MainKey, out var hotkeySource))
                TogglePanel(hotkeySource);

            if (_open && Time.realtimeSinceStartup >= _nextDisplayDateCheck)
            {
                _nextDisplayDateCheck = Time.realtimeSinceStartup + 2f;
                if (_service?.DisplayDateIsStale() == true && !_pendingSnapshot)
                    _pendingRefresh = true;
            }

            if (_pendingFavorite is { } favorite)
            {
                _pendingFavorite = null;
                _service?.ToggleFavorite(favorite);
            }
            else if (_pendingHistory is { } history)
            {
                _pendingHistory = null;
                OpenHistory(history);
            }
            else if (_pendingPlayerUid is long playerUid)
            {
                _pendingPlayerUid = null;
                if (_service?.OpenPlayer(playerUid) == true)
                    _open = false;
            }
            else if (_pendingSnapshot)
            {
                _pendingSnapshot = false;
                _pendingRefresh = false;
                _openRefreshAt = 0f;
                ResetRetry();
                var ok = _service?.TakeManualSnapshot() ?? false;
                if (!ok)
                    ScheduleRetry(snapshot: true);
                else
                    AfterReadingUpdated();
            }
            else if (_pendingRefresh)
            {
                _pendingRefresh = false;
                _openRefreshAt = 0f;
                ResetRetry();
                var ok = _service?.RefreshForDisplay() ?? false;
                if (!ok)
                    ScheduleRetry(snapshot: false);
                else
                    AfterReadingUpdated();
            }
            else if (_openRefreshAt > 0f && Time.realtimeSinceStartup >= _openRefreshAt)
            {
                _openRefreshAt = 0f;
                ResetRetry();
                var ok = _service?.RefreshForDisplay() ?? false;
                if (!ok)
                    ScheduleRetry(snapshot: false);
                else
                    AfterReadingUpdated();
            }
            else if (_retryLeft > 0 && Time.realtimeSinceStartup >= _retryAt)
            {
                var ok = _retrySnapshot
                    ? (_service?.TakeManualSnapshot() ?? false)
                    : (_service?.RefreshForDisplay() ?? false);
                if (ok)
                {
                    ResetRetry();
                    AfterReadingUpdated();
                }
                else
                {
                    _retryLeft--;
                    _retryAt = Time.realtimeSinceStartup + 0.5f;
                }
            }
            else if (_warmupLeft > 0 && Time.realtimeSinceStartup >= _warmupAt)
            {
                var ok = _service?.RefreshForDisplay() ?? false;
                if (ok && HasAnyPredictedCa())
                {
                    _warmupLeft = 0;
                    PluginLog.Info("Overlay: 属性预热完成，CA 预测值已刷新");
                }
                else
                {
                    _warmupLeft--;
                    _warmupAt = Time.realtimeSinceStartup + WarmupDelay;
                    if (_warmupLeft <= 0)
                        PluginLog.Warn("Overlay: 属性预热重试次数用尽，CA 预测值仍为 0");
                }
            }
        }
        catch (Exception ex)
        {
            if (!_errorLogged)
            {
                _errorLogged = true;
                PluginLog.Error("Overlay: Tick 异常", ex);
            }
        }
    }

    private static void UpdateWorldVisibility()
    {
        var active = GameWorldState.IsActive() && _service?.ProfileReady == true;
        var now = Time.realtimeSinceStartup;
        if (!active)
        {
            _saveReady = false;
            _nextSaveCheck = 0f;
        }
        else if (!_saveReady && now >= _nextSaveCheck)
        {
            _saveReady = _service?.ProfileReady == true;
            _nextSaveCheck = now + 0.5f;
        }

        var visible = VisibilityGate.Update(active, _saveReady, now);
        if (visible == _worldVisible)
            return;

        _worldVisible = visible;
        if (visible)
        {
            _pendingRefresh = true;
            PluginLog.Info("Overlay: 游戏世界已就绪，显示悬浮球。");
        }
        else
        {
            _open = false;
            CancelSearchFocus();
            _dragging = false;
            _scrollDragging = false;
            _pressedControl = null;
            _pressedRow = null;
            _pendingPlayerUid = null;
            _pendingFavorite = null;
            _pendingHistory = null;
            _pendingRefresh = false;
            _pendingSnapshot = false;
            _openRefreshAt = 0f;
            _retryLeft = 0;
            _warmupLeft = 0;
            PluginLog.Info("Overlay: 游戏世界未就绪，隐藏悬浮球。");
        }
    }

    private static void ResetRetry()
    {
        _retryLeft = 0;
    }

    // Attribute bindings resolve asynchronously in the game's binding tree: the first read after
    // launch returns players without attributes, and a later refresh gets the cached values.
    private static void AfterReadingUpdated()
    {
        var reading = _service?.CurrentReading;
        if (reading is null || reading.Players.Count == 0 || HasAnyPredictedCa())
        {
            _warmupLeft = 0;
            return;
        }
        _warmupLeft = WarmupMaxAttempts;
        _warmupAt = Time.realtimeSinceStartup + WarmupDelay;
    }

    private static bool HasAnyPredictedCa()
    {
        var players = _service?.CurrentReading?.Players;
        if (players is null)
            return false;
        for (var i = 0; i < players.Count; i++)
        {
            if (players[i].PredictedCa > 0)
                return true;
        }
        return false;
    }

    // Two independent input paths can deliver a click to the game UI:
    // 1. UI Toolkit / InputForUI picks the VisualElement under the pointer. We add transparent
    //    top-most blocker elements to every UIDocument panel over the ball/panel area so the
    //    pointer hit lands on our blocker instead of game widgets.
    // 2. FM input actions owned by FMNavigationManager. Those are temporarily disabled too.
    // Outside the ball/panel nothing is blocked, so the game and overlay stay independently usable.
    private static void UpdateInputBlock()
    {
        var shouldBlock = false;
        var cursor = default(Vector2);
        var ballRect = default(Rect);
        var panelRect = default(Rect);
        if (_installed && _uiEnabled && _worldVisible && _ballInitialized && TryGetOverlayCursor(out cursor))
        {
            ballRect = new Rect(_ballPos.x, _ballPos.y, BallWidth, BallHeight);
            if (_open)
                panelRect = PanelRect();
            shouldBlock = ballRect.Contains(cursor) || (_open && panelRect.Contains(cursor));
        }
        if (_installed && _uiEnabled && _worldVisible && _open && _searchFocused && Application.isFocused)
            shouldBlock = true;
        if (shouldBlock)
            UpdatePanelBlockers(ballRect, panelRect);
        else
            HidePanelBlockers();

        if (shouldBlock == _gameInputBlocked)
            return;
        try
        {
            if (shouldBlock)
            {
                _blockedActions.Clear();
                try
                {
                    var managers = UnityEngine.Object.FindObjectsOfType<FM.UI.FMNavigationManager>();
                    if (managers is not null)
                    {
                        for (var i = 0; i < managers.Length; i++)
                        {
                            var list = managers[i]?.InputActions;
                            if (list is null)
                                continue;
                            for (var j = 0; j < list.Count; j++)
                            {
                                var a = list[j];
                                if (a is null || !a.enabled)
                                    continue;
                                a.Disable();
                                _blockedActions.Add(a);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!_inputBlockErrorLogged)
                    {
                        _inputBlockErrorLogged = true;
                        PluginLog.Warn("Overlay: 枚举 FM 输入动作失败: " + ex.GetType().Name + ": " + ex.Message);
                    }
                }
                if (_blockedActions.Count == 0)
                {
                    if (!_inputBlockErrorLogged)
                    {
                        _inputBlockErrorLogged = true;
                        PluginLog.Warn("Overlay: 未找到可禁用的 FM 输入动作，无法屏蔽游戏 UI 输入");
                    }
                    return;
                }
                _gameInputBlocked = true;
                PluginLog.Info($"Overlay: 指针位于悬浮层上（cursor={cursor.x},{cursor.y} open={_open}），已暂停游戏 UI 输入（{_blockedActions.Count} 个动作）");
            }
            else
            {
                var restored = 0;
                for (var i = 0; i < _blockedActions.Count; i++)
                {
                    try
                    {
                        var a = _blockedActions[i];
                        if (a is not null && !a.enabled)
                        {
                            a.Enable();
                            restored++;
                        }
                    }
                    catch { }
                }
                _blockedActions.Clear();
                _gameInputBlocked = false;
                PluginLog.Info($"Overlay: 指针离开悬浮层，已恢复游戏 UI 输入（{restored} 个动作）");
            }
        }
        catch (Exception ex)
        {
            _gameInputBlocked = false;
            if (!_inputBlockErrorLogged)
            {
                _inputBlockErrorLogged = true;
                PluginLog.Warn("Overlay: 屏蔽游戏 UI 输入失败: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private static void UpdatePanelBlockers(Rect ballRect, Rect panelRect)
    {
        if (!_blockersActive || Time.realtimeSinceStartup >= _blockerRefreshAt)
        {
            RefreshPanelBlockers();
            _blockersActive = true;
        }
        var panelOpen = _open && panelRect.height > 0f;
        for (var i = 0; i < _panelBlockers.Count; i++)
        {
            var b = _panelBlockers[i];
            try
            {
                UpdateBlockerElement(b.Ball, ballRect);
                if (panelOpen)
                    UpdateBlockerElement(b.Panel, panelRect);
                else
                    SetBlockerPicking(b.Panel, false);
                b.Ball.BringToFront();
                if (panelOpen)
                    b.Panel.BringToFront();
            }
            catch (Exception ex)
            {
                if (!_blockerErrorLogged)
                {
                    _blockerErrorLogged = true;
                    PluginLog.Warn("Overlay: 更新 UI 屏蔽层失败: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }
    }

    private static void RefreshPanelBlockers()
    {
        _blockerRefreshAt = Time.realtimeSinceStartup + 0.5f;
        UIDocument[] docs;
        try
        {
            docs = UnityEngine.Object.FindObjectsOfType<UIDocument>();
        }
        catch (Exception ex)
        {
            if (!_blockerErrorLogged)
            {
                _blockerErrorLogged = true;
                PluginLog.Warn("Overlay: 枚举 UIDocument 失败: " + ex.GetType().Name + ": " + ex.Message);
            }
            return;
        }

        var seen = new HashSet<int>();
        if (docs is not null)
        {
            for (var i = 0; i < docs.Length; i++)
            {
                var doc = docs[i];
                if (doc is null)
                    continue;
                try
                {
                    var id = doc.GetInstanceID();
                    if (!seen.Add(id))
                        continue;
                    var existing = FindPanelBlocker(id);
                    if (existing is not null)
                    {
                        if (IsBlockerAttached(existing.Ball) && IsBlockerAttached(existing.Panel))
                            continue;
                        RemovePanelBlocker(existing);
                    }
                    var root = doc.rootVisualElement;
                    if (root is null)
                        continue;
                    var entry = new PanelBlocker { Doc = doc, Id = id };
                    entry.Ball = CreateBlockerElement(root);
                    entry.Panel = CreateBlockerElement(root);
                    if (entry.Ball is null || entry.Panel is null)
                        continue;
                    _panelBlockers.Add(entry);
                }
                catch (Exception ex)
                {
                    if (!_blockerErrorLogged)
                    {
                        _blockerErrorLogged = true;
                        PluginLog.Warn("Overlay: 创建 UI 屏蔽层失败: " + ex.GetType().Name + ": " + ex.Message);
                    }
                }
            }
        }

        for (var i = _panelBlockers.Count - 1; i >= 0; i--)
        {
            if (!seen.Contains(_panelBlockers[i].Id))
                RemovePanelBlocker(_panelBlockers[i]);
        }

        if (!_blockerCreatedLogged && _panelBlockers.Count > 0)
        {
            _blockerCreatedLogged = true;
            PluginLog.Info($"Overlay: UI Toolkit 点击屏蔽层已就绪（{_panelBlockers.Count} 个 UIDocument）");
        }
    }

    private static PanelBlocker FindPanelBlocker(int id)
    {
        for (var i = 0; i < _panelBlockers.Count; i++)
        {
            if (_panelBlockers[i].Id == id)
                return _panelBlockers[i];
        }
        return null;
    }

    private static bool IsBlockerAttached(VisualElement el)
    {
        if (el is null)
            return false;
        try
        {
            return el.panel is not null;
        }
        catch
        {
            return false;
        }
    }

    private static VisualElement CreateBlockerElement(VisualElement root)
    {
        var el = new VisualElement();
        el.pickingMode = PickingMode.Ignore;
        var st = el.style;
        st.position = Position.Absolute;
        st.left = -10000f;
        st.top = -10000f;
        st.width = 0f;
        st.height = 0f;
        root.Add(el);
        return el;
    }

    private static void RemovePanelBlocker(PanelBlocker entry)
    {
        try { entry.Ball?.RemoveFromHierarchy(); } catch { }
        try { entry.Panel?.RemoveFromHierarchy(); } catch { }
        _panelBlockers.Remove(entry);
    }

    private static void HidePanelBlockers()
    {
        if (!_blockersActive)
            return;
        for (var i = 0; i < _panelBlockers.Count; i++)
        {
            try
            {
                SetBlockerPicking(_panelBlockers[i].Ball, false);
                SetBlockerPicking(_panelBlockers[i].Panel, false);
            }
            catch { }
        }
        _blockersActive = false;
        _blockerRefreshAt = 0f;
    }

    private static void SetBlockerPicking(VisualElement el, bool active)
    {
        if (el is null)
            return;
        el.pickingMode = active ? PickingMode.Position : PickingMode.Ignore;
    }

    private static void UpdateBlockerElement(VisualElement el, Rect rect)
    {
        if (el is null)
            return;
        IPanel panel;
        try
        {
            panel = el.panel;
        }
        catch
        {
            panel = null;
        }
        if (panel is null)
        {
            SetBlockerPicking(el, false);
            return;
        }

        // UI Toolkit's screen-space convention here is top-left origin pixels (its event system
        // flips Y before calling ScreenToPanel); ScreenToPanel scales into panel layout units.
        var pixel = ScaleRect(rect);
        var tl = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(pixel.x, pixel.y));
        var br = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(pixel.xMax, pixel.yMax));
        var left = Mathf.Min(tl.x, br.x);
        var top = Mathf.Min(tl.y, br.y);
        var width = Mathf.Max(1f, Mathf.Abs(br.x - tl.x));
        var height = Mathf.Max(1f, Mathf.Abs(br.y - tl.y));
        var st = el.style;
        st.left = left;
        st.top = top;
        st.width = width;
        st.height = height;
        el.pickingMode = PickingMode.Position;
        if (!_blockerGeometryLogged)
        {
            _blockerGeometryLogged = true;
            PluginLog.Info($"Overlay: 屏蔽层坐标换算 screen=({rect.x:F0},{rect.y:F0},{rect.width:F0}x{rect.height:F0}) -> panel=({left:F0},{top:F0},{width:F0}x{height:F0})");
        }
    }

    private static bool TryGetOverlayCursor(out Vector2 guiPos)
    {
        guiPos = default;
        if (!Application.isFocused)
            return false;
        var hwnd = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
        if (hwnd == IntPtr.Zero || GetForegroundWindow() != hwnd)
            return false;
        if (!GetCursorPos(out var pt) || !ScreenToClient(hwnd, ref pt))
            return false;
        guiPos = new Vector2(pt.X / _uiScale, pt.Y / _uiScale);
        return true;
    }

    private static Rect PanelRect()
    {
        var w = ScreenWidth;
        var h = ScreenHeight;
        var panelW = Mathf.Min(860f, Mathf.Max(1f, w - 24f));
        var panelH = Mathf.Min(660f, Mathf.Max(1f, h - 88f));
        if (!_ballInitialized)
            return new Rect((w - panelW) * 0.5f, (h - panelH) * 0.5f, panelW, panelH);

        const float gap = 8f;
        const float margin = 8f;
        var ballCenterX = _ballPos.x + BallWidth * 0.5f;
        var x = ballCenterX - panelW * 0.5f;
        var y = _ballPos.y + BallHeight + gap;
        if (y + panelH > h - margin)
        {
            var above = _ballPos.y - gap - panelH;
            y = above >= margin ? above : Mathf.Clamp(y, margin, Mathf.Max(margin, h - panelH - margin));
        }
        x = Mathf.Clamp(x, margin, Mathf.Max(margin, w - panelW - margin));
        y = Mathf.Clamp(y, margin, Mathf.Max(margin, h - panelH - margin));
        return new Rect(x, y, panelW, panelH);
    }

    private static void ScheduleRetry(bool snapshot)
    {
        _retrySnapshot = snapshot;
        _retryLeft = 2;
        _retryAt = Time.realtimeSinceStartup + 0.5f;
    }

    private static void TogglePanel(string reason)
    {
        _open = !_open;
        if (!_open) CancelSearchFocus();
        _pressedControl = null;
        PluginLog.Info($"Overlay: 面板 {(_open ? "打开" : "关闭")}（{reason}）");
        if (_open)
        {
            // Show the cached reading immediately; refresh the binding tree a moment later.
            _pendingRefresh = false;
            _pendingSnapshot = false;
            _openRefreshAt = Time.realtimeSinceStartup + 0.05f;
        }
        else
        {
            _openRefreshAt = 0f;
        }
    }

    private static bool IsHotkeyJustPressed(KeyCode key, out string source)
    {
        source = "";
        if (key == KeyCode.None)
            return false;
        try
        {
            var vk = key switch
            {
                KeyCode.F1 => 0x70,
                KeyCode.F2 => 0x71,
                KeyCode.F3 => 0x72,
                KeyCode.F4 => 0x73,
                KeyCode.F5 => 0x74,
                KeyCode.F6 => 0x75,
                KeyCode.F7 => 0x76,
                KeyCode.F8 => 0x77,
                KeyCode.F9 => 0x78,
                KeyCode.F10 => 0x79,
                KeyCode.F11 => 0x7A,
                KeyCode.F12 => 0x7B,
                _ => 0,
            };
            if (vk != 0)
            {
                var down = (GetAsyncKeyState(vk) & 0x8000) != 0;
                var pressed = down && !_hotkeyWasDown && Application.isFocused;
                _hotkeyWasDown = down;
                if (pressed)
                {
                    source = "win32";
                    return true;
                }
            }
            if (_toggleKey.IsDown())
            {
                source = "shortcut";
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    // ------------------------------------------------------------------ drawing

    public static void Draw()
    {
        if (!_installed || !_uiEnabled || !_worldVisible || _service?.ProfileReady != true)
            return;
        try
        {
            UpdateUiScale();
            EnsureStyles();
            if (!_selfTested)
            {
                _selfTested = true;
                RunSelfTest();
            }
            DrawBall();
            if (_open)
                DrawPanel();
        }
        catch (Exception ex)
        {
            if (_onGuiErrorCount < 10)
            {
                _onGuiErrorCount++;
                PluginLog.Error($"Overlay: OnGUI 异常 #{_onGuiErrorCount}", ex);
            }
        }
    }

    private static void RunSelfTest()
    {
        var sb = new StringBuilder();
        void T(string name, Action act)
        {
            try
            {
                act();
                sb.Append(name).Append("=OK ");
            }
            catch (Exception ex)
            {
                sb.Append(name).Append("=FAIL(").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append(") ");
            }
        }
        T("font", () => { if (_font is null) throw new InvalidOperationException("null"); });
        T("label", () => Gui.Label(new Rect(-100f, -100f, 10f, 10f), "测", _cellStyle));
        T("box", () => Gui.Box(new Rect(-100f, -100f, 1f, 1f), GUIContent.none, _boxStyle));
        T("boxText", () => Gui.Box(new Rect(-100f, -100f, 1f, 1f), "测", _buttonStyle));
        T("rect", () => DrawRect(new Rect(-100f, -100f, 1f, 1f), new Color(1f, 0f, 0f, 0.5f)));
        T("clip", () => { Gui.BeginClip(new Rect(-100f, -100f, 1f, 1f)); Gui.EndClip(); });
        PluginLog.Info($"Overlay self-test: font={_font?.name ?? "null"} {sb}");
    }

    private static void EnsureStyles()
    {
        if (_stylesReady)
            return;

        _whiteTex = MakeSolidTexture(1, 1, Color.white);
        _ballTex = MakeCapsuleTexture(96, 32, new Color(0.075f, 0.102f, 0.145f, 0.94f), new Color(0.26f, 0.33f, 0.42f, 0.95f), 1.25f);
        _ballHoverTex = MakeCapsuleTexture(96, 32, new Color(0.11f, 0.14f, 0.22f, 0.98f), AccentColor, 1.4f);
        _ballActiveTex = MakeCapsuleTexture(96, 32, new Color(0.36f, 0.14f, 0.72f, 0.98f), AccentTextColor, 1.5f);
        _dotTex = MakeCircleTexture(16, Color.white, Color.white);
        _dotStyle = MakeBoxStyle(_dotTex);
        _dotStyle.border = new RectOffset { left = ScaledPx(6), right = ScaledPx(6), top = ScaledPx(6), bottom = ScaledPx(6) };

        _font = CreateFont();
        _titleStyle = MakeLabelStyle(22, FontStyle.Bold, TextColor, TextAnchor.MiddleLeft);
        _infoStyle = MakeLabelStyle(14, FontStyle.Normal, MutedColor, TextAnchor.MiddleLeft);
        _headerStyle = MakeLabelStyle(14, FontStyle.Bold, MutedColor, TextAnchor.MiddleLeft);
        _headerCenterStyle = MakeLabelStyle(14, FontStyle.Bold, MutedColor, TextAnchor.MiddleCenter);
        _cellStyle = MakeLabelStyle(15, FontStyle.Normal, TextColor, TextAnchor.MiddleLeft);
        _playerNameStyle = MakeLabelStyle(15, FontStyle.Normal, TextColor, TextAnchor.MiddleLeft);
        _playerNameHoverStyle = MakeLabelStyle(15, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleLeft);
        _cellDimStyle = MakeLabelStyle(14, FontStyle.Normal, MutedColor, TextAnchor.MiddleCenter);
        _cellCenterStyle = MakeLabelStyle(15, FontStyle.Bold, TextColor, TextAnchor.MiddleCenter);
        _valueStyle = MakeLabelStyle(15, FontStyle.Bold, TextColor, TextAnchor.MiddleCenter);
        _accentStyle = MakeLabelStyle(15, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleCenter);
        _mutedStyle = MakeLabelStyle(13, FontStyle.Normal, MutedColor, TextAnchor.MiddleLeft);
        _footerStyle = MakeLabelStyle(13, FontStyle.Normal, MutedColor, TextAnchor.MiddleLeft);
        _hintStyle = MakeLabelStyle(13, FontStyle.Normal, MutedColor, TextAnchor.MiddleRight);
        _ballTextStyle = MakeLabelStyle(13, FontStyle.Bold, TextColor, TextAnchor.MiddleLeft);
        _ballBadgeStyle = MakeLabelStyle(12, FontStyle.Bold, AccentTextColor, TextAnchor.MiddleCenter);
        _ballKeyStyle = MakeLabelStyle(11, FontStyle.Normal, MutedColor, TextAnchor.MiddleCenter);

        _buttonStyle = MakeButtonStyle(SurfaceColor, RaisedColor, PanelColor, TextColor, DividerColor, AccentColor);
        _buttonHoverStyle = MakeButtonStyle(RaisedColor, RaisedColor, SurfaceColor, Color.white, DividerColor, AccentColor);
        _buttonAccentStyle = MakeButtonStyle(
            AccentFillColor, AccentFillHoverColor, AccentFillColor, Color.white,
            new Color(0.62f, 0.42f, 1f, 1f), AccentTextColor, bold: true);
        _buttonAccentHoverStyle = MakeButtonStyle(
            AccentFillHoverColor, AccentFillHoverColor, AccentFillColor, Color.white,
            AccentTextColor, AccentTextColor, bold: true);
        _tabStyle = MakeButtonStyle(SurfaceColor, RaisedColor, PanelColor, MutedColor, DividerColor, AccentColor);
        _tabActiveStyle = MakeButtonStyle(
            AccentFillColor, AccentFillHoverColor, AccentFillColor, Color.white,
            AccentColor, AccentTextColor, bold: true);

        _boxStyle = MakeBoxStyle(_whiteTex);
        _roundedStyle = MakeBoxStyle(MakeRoundedTexture(32, 4, Color.white));
        _roundedStyle.border = new RectOffset { left = ScaledPx(4), right = ScaledPx(4), top = ScaledPx(4), bottom = ScaledPx(4) };
        _ballStyle = MakeBoxStyle(_ballTex);
        _ballStyle.border = new RectOffset { left = ScaledPx(18), right = ScaledPx(18), top = 0, bottom = 0 };
        _ballHoverStyle = MakeBoxStyle(_ballHoverTex);
        _ballHoverStyle.border = new RectOffset { left = ScaledPx(18), right = ScaledPx(18), top = 0, bottom = 0 };
        _ballActiveStyle = MakeBoxStyle(_ballActiveTex);
        _ballActiveStyle.border = new RectOffset { left = ScaledPx(18), right = ScaledPx(18), top = 0, bottom = 0 };
        _stylesReady = true;
    }

    private static GUIStyle MakeBoxStyle(Texture2D? background)
    {
        var s = new GUIStyle
        {
            border = new RectOffset { left = 0, right = 0, top = 0, bottom = 0 },
            padding = new RectOffset { left = 0, right = 0, top = 0, bottom = 0 },
            margin = new RectOffset { left = 0, right = 0, top = 0, bottom = 0 },
        };
        s.normal.background = background;
        return s;
    }

    private static Font? CreateFont()
    {
        var candidates = new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "SimSun", "Arial" };
        foreach (var name in candidates)
        {
            try
            {
                var f = Font.CreateDynamicFontFromOSFont(name, 16);
                if (f is not null)
                    return f;
            }
            catch { }
        }
        return null;
    }

    private static GUIStyle MakeLabelStyle(int size, FontStyle fontStyle, Color color, TextAnchor anchor)
    {
        var s = new GUIStyle
        {
            font = _font,
            fontSize = ScaledPx(size),
            fontStyle = fontStyle,
            alignment = anchor,
            wordWrap = false,
            richText = false,
            clipping = TextClipping.Clip,
        };
        s.normal.textColor = color;
        s.padding = new RectOffset { left = 0, right = 0, top = 0, bottom = 0 };
        s.margin = new RectOffset { left = 0, right = 0, top = 0, bottom = 0 };
        return s;
    }

    private static GUIStyle MakeButtonStyle(Color normal, Color hover, Color active, Color textColor,
        Color? borderNormal = null, Color? borderHover = null, int fontSize = 14, bool bold = false)
    {
        var s = new GUIStyle
        {
            font = _font,
            fontSize = ScaledPx(fontSize),
            fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
            alignment = TextAnchor.MiddleCenter,
            border = new RectOffset { left = ScaledPx(6), right = ScaledPx(6), top = ScaledPx(6), bottom = ScaledPx(6) },
            padding = new RectOffset { left = ScaledPx(8), right = ScaledPx(8), top = ScaledPx(3), bottom = ScaledPx(3) },
        };
        s.normal.background = MakeBorderedRoundedTexture(normal, borderNormal ?? normal);
        s.hover.background = MakeBorderedRoundedTexture(hover, borderHover ?? borderNormal ?? hover);
        s.active.background = MakeBorderedRoundedTexture(active, borderHover ?? borderNormal ?? active);
        s.focused.background = s.hover.background;
        s.normal.textColor = textColor;
        s.hover.textColor = textColor;
        s.active.textColor = Color.white;
        s.focused.textColor = textColor;
        return s;
    }

    private static Texture2D MakeBorderedRoundedTexture(Color fill, Color border)
    {
        const int size = 32;
        const float radius = 4.0f;
        var tex = new Texture2D(size, size);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var fx = x < radius ? radius - x - 0.5f : (x >= size - radius ? x - (size - radius) + 0.5f : 0f);
                var fy = y < radius ? radius - y - 0.5f : (y >= size - radius ? y - (size - radius) + 0.5f : 0f);
                var dist = Mathf.Sqrt(fx * fx + fy * fy);
                var alpha = Mathf.Clamp01(radius - dist + 0.5f);
                var edgeDepth = radius - dist;
                var rimMix = Mathf.Clamp01(1.5f - edgeDepth);
                var col = new Color(
                    Mathf.Lerp(fill.r, border.r, rimMix),
                    Mathf.Lerp(fill.g, border.g, rimMix),
                    Mathf.Lerp(fill.b, border.b, rimMix),
                    Mathf.Lerp(fill.a, border.a, rimMix) * alpha);
                tex.SetPixel(x, y, col);
            }
        }
        tex.Apply();
        tex.hideFlags = HideFlags.HideAndDontSave;
        return tex;
    }

    private static Texture2D MakeSolidTexture(int w, int h, Color color)
    {
        var tex = new Texture2D(w, h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                tex.SetPixel(x, y, color);
        tex.Apply();
        tex.hideFlags = HideFlags.HideAndDontSave;
        return tex;
    }

    private static Texture2D MakeCircleTexture(int size, Color fill, Color rim)
    {
        var tex = new Texture2D(size, size);
        var c = (size - 1) / 2f;
        var r = size / 2f - 1.5f;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var dx = x - c;
                var dy = y - c;
                var dist = Mathf.Sqrt(dx * dx + dy * dy);
                var alpha = Mathf.Clamp01(r - dist + 0.5f);
                var rimMix = Mathf.Clamp01((dist - (r - 3f)) / 3f);
                var col = new Color(
                    Mathf.Lerp(fill.r, rim.r, rimMix),
                    Mathf.Lerp(fill.g, rim.g, rimMix),
                    Mathf.Lerp(fill.b, rim.b, rimMix),
                    Mathf.Lerp(fill.a, rim.a, rimMix) * alpha);
                tex.SetPixel(x, y, col);
            }
        }
        tex.Apply();
        tex.hideFlags = HideFlags.HideAndDontSave;
        return tex;
    }

    private static Texture2D MakeCapsuleTexture(int width, int height, Color fill, Color rim, float rimThickness)
    {
        var tex = new Texture2D(width, height);
        var radius = (height - 1) * 0.5f;
        var leftCenter = radius;
        var rightCenter = width - 1 - radius;
        var centerY = (height - 1) * 0.5f;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var cx = Mathf.Clamp(x, leftCenter, rightCenter);
                var dx = x - cx;
                var dy = y - centerY;
                var dist = Mathf.Sqrt(dx * dx + dy * dy);
                var alpha = Mathf.Clamp01(radius - dist + 0.5f);
                var rimMix = Mathf.Clamp01((dist - (radius - rimThickness)) / Mathf.Max(0.5f, rimThickness));
                var col = new Color(
                    Mathf.Lerp(fill.r, rim.r, rimMix),
                    Mathf.Lerp(fill.g, rim.g, rimMix),
                    Mathf.Lerp(fill.b, rim.b, rimMix),
                    Mathf.Lerp(fill.a, rim.a, rimMix) * alpha);
                tex.SetPixel(x, y, col);
            }
        }
        tex.Apply();
        tex.hideFlags = HideFlags.HideAndDontSave;
        return tex;
    }

    private static Texture2D MakeRoundedTexture(int size, int radius, Color color)
    {
        var tex = new Texture2D(size, size);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var fx = x < radius ? radius - x - 0.5f : (x >= size - radius ? x - (size - radius) + 0.5f : 0f);
                var fy = y < radius ? radius - y - 0.5f : (y >= size - radius ? y - (size - radius) + 0.5f : 0f);
                var dist = Mathf.Sqrt(fx * fx + fy * fy);
                var alpha = Mathf.Clamp01(radius - dist + 0.5f);
                tex.SetPixel(x, y, new Color(color.r, color.g, color.b, color.a * alpha));
            }
        }
        tex.Apply();
        tex.hideFlags = HideFlags.HideAndDontSave;
        return tex;
    }

    private static void DrawRect(Rect rect, Color color)
    {
        if (_boxStyle is null)
            return;
        Gui.backgroundColor = color;
        Gui.Box(rect, GUIContent.none, _boxStyle);
        Gui.backgroundColor = Color.white;
    }

    private static void DrawRounded(Rect rect, Color color)
    {
        if (_roundedStyle is null || rect.width <= 0f || rect.height <= 0f)
            return;
        Gui.backgroundColor = color;
        Gui.Box(rect, GUIContent.none, _roundedStyle);
        Gui.backgroundColor = Color.white;
    }

    private static void DrawBorderedRect(Rect rect, Color fill, Color border)
    {
        if (rect.width <= 2f || rect.height <= 2f)
        {
            DrawRounded(rect, fill);
            return;
        }
        DrawRounded(rect, border);
        DrawRounded(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), fill);
    }

    private static Color KindDotColor(AbilityKind kind) => kind == AbilityKind.Real ? AccentColor : EstimateColor;

    // IMGUI's GUI.Button hot-control tracking is unreliable in the injected component,
    // so buttons are handled with explicit mouse events (same approach as the ball).
    private static void Clickable(string id, Rect rect, string text, GUIStyle? style, Action onClick, GUIStyle? hoverStyle = null)
    {
        var e = Event.current;
        if (e is not null)
        {
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(MousePos(e)))
            {
                _pressedControl = id;
                e.Use();
            }
            else if (e.type == EventType.MouseUp && e.button == 0)
            {
                if (_pressedControl == id)
                {
                    _pressedControl = null;
                    e.Use();
                    if (rect.Contains(MousePos(e)))
                        onClick();
                    return;
                }
            }
        }
        if (e is null || e.type == EventType.Repaint)
        {
            if (style is not null)
            {
                Gui.backgroundColor = Color.white;
                var drawStyle = e is not null && rect.Contains(MousePos(e)) && hoverStyle is not null ? hoverStyle : style;
                Gui.Box(rect, text, drawStyle);
            }
        }
    }

    private static void DrawBall()
    {
        var w = ScreenWidth;
        var h = ScreenHeight;
        if (!_ballInitialized && w > 320 && h > 240)
        {
            _ballInitialized = true;
            // Top-center capsule stays clear of FM's edge navigation arrows and takes minimal height.
            _ballPos = new Vector2(w * 0.5f - BallWidth * 0.5f, 8f);
            PluginLog.Info($"Overlay: 入口胶囊初始位置 ({_ballPos.x:0},{_ballPos.y:0}) 屏幕 {w}x{h}");
        }
        if (!_ballInitialized)
            return;
        _ballPos.x = Mathf.Clamp(_ballPos.x, 6f, Mathf.Max(6f, w - BallWidth - 6f));
        _ballPos.y = Mathf.Clamp(_ballPos.y, 6f, Mathf.Max(6f, h - BallHeight - 6f));

        var rect = new Rect(_ballPos.x, _ballPos.y, BallWidth, BallHeight);
        var e = Event.current;
        var hover = e is not null && rect.Contains(MousePos(e));

        if (e is not null)
        {
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(MousePos(e)))
            {
                _dragging = true;
                _dragMoved = false;
                _dragOffset = MousePos(e) - new Vector2(rect.x, rect.y);
                e.Use();
            }
            else if (_dragging && e.type == EventType.MouseDrag)
            {
                var next = MousePos(e) - _dragOffset;
                if ((next - _ballPos).sqrMagnitude > 1f)
                    _dragMoved = true;
                _ballPos = new Vector2(
                    Mathf.Clamp(next.x, 6f, Mathf.Max(6f, w - BallWidth - 6f)),
                    Mathf.Clamp(next.y, 6f, Mathf.Max(6f, h - BallHeight - 6f)));
                e.Use();
            }
            else if (_dragging && (e.type == EventType.MouseUp || e.type == EventType.MouseLeaveWindow))
            {
                _dragging = false;
                e.Use();
                if (!_dragMoved)
                    TogglePanel("ball-click");
            }
        }

        // Soft drop shadow for subtle depth against game chrome
        DrawRounded(new Rect(rect.x, rect.y + 2f, rect.width, rect.height), new Color(0f, 0f, 0f, 0.28f));

        var capsuleStyle = _open ? _ballActiveStyle : hover ? _ballHoverStyle : _ballStyle;
        if (capsuleStyle is not null)
        {
            Gui.color = Color.white;
            Gui.Box(rect, GUIContent.none, capsuleStyle);
        }

        var reading = _service?.CurrentReading;
        var count = reading?.Players.Count ?? 0;

        // Status indicator dot on the left
        if (_dotStyle is not null)
        {
            var dotColor = _open ? AccentTextColor :
                count > 0 ? AccentColor : MutedColor;
            Gui.backgroundColor = dotColor;
            Gui.Box(new Rect(rect.x + 12f, rect.y + (rect.height - 8f) * 0.5f, 8f, 8f), GUIContent.none, _dotStyle);
            Gui.backgroundColor = Color.white;
        }

        // Primary label
        if (_ballTextStyle is not null)
        {
            _ballTextStyle.normal.textColor = _open || hover ? Color.white : TextColor;
            Gui.Label(new Rect(rect.x + 25f, rect.y, 40f, rect.height), "青训", _ballTextStyle);
        }

        // Player count badge
        var badgeRect = new Rect(rect.x + 62f, rect.y + 7f, 34f, rect.height - 14f);
        DrawRounded(badgeRect, _open ? new Color(0.24f, 0.09f, 0.48f, 0.85f) : new Color(0.05f, 0.07f, 0.11f, 0.75f));
        if (_ballBadgeStyle is not null)
        {
            _ballBadgeStyle.normal.textColor = count > 0 ? AccentTextColor : MutedColor;
            Gui.Label(badgeRect, count > 0 ? count.ToString(CultureInfo.InvariantCulture) : "—", _ballBadgeStyle);
        }

        // Subtle divider + hotkey/chevron chip on the right
        DrawRect(new Rect(rect.x + 102f, rect.y + 8f, 1f, rect.height - 16f), DividerColor);
        if (_ballKeyStyle is not null)
        {
            var keyText = _open ? "▴" : (_toggleKey.MainKey == KeyCode.None ? "▾" : _toggleKey.MainKey.ToString());
            _ballKeyStyle.normal.textColor = _open || hover ? TextColor : MutedColor;
            Gui.Label(new Rect(rect.x + 105f, rect.y, 32f, rect.height), keyText, _ballKeyStyle);
        }
    }

    private static IReadOnlyList<RankedPlayer> GetRanking(YouthSquadReading reading)
    {
        var preferPredicted = PreferPredicted;
        if (!ReferenceEquals(_rankingFor, reading) || _rankingPreferPredicted != preferPredicted)
        {
            _rankingFor = reading;
            _rankingPreferPredicted = preferPredicted;
            _ranking = YouthRanking.Build(reading.Players, preferPredicted);
            _rankingByCa = _ranking
                .OrderBy(r => r.CaRank == 0 ? int.MaxValue : r.CaRank)
                .ThenBy(r => r.PaRank == 0 ? int.MaxValue : r.PaRank)
                .ThenBy(r => r.Name, StringComparer.Ordinal)
                .ThenBy(r => r.PlayerUid)
                .ToList();
        }
        return _sortByCa ? _rankingByCa : _ranking;
    }
}

/// <summary>Scales overlay IMGUI rects from virtual layout units to screen pixels.</summary>
internal static class Gui
{
    public static Color backgroundColor
    {
        get => GUI.backgroundColor;
        set => GUI.backgroundColor = value;
    }

    public static Color color
    {
        get => GUI.color;
        set => GUI.color = value;
    }

    public static void Label(Rect rect, string text, GUIStyle? style) =>
        GUI.Label(Overlay.ScaleRect(rect), text, style);

    public static void Box(Rect rect, GUIContent content, GUIStyle? style) =>
        GUI.Box(Overlay.ScaleRect(rect), content, style);

    public static void Box(Rect rect, string text, GUIStyle? style) =>
        GUI.Box(Overlay.ScaleRect(rect), text, style);

    public static void BeginClip(Rect rect) => GUI.BeginClip(Overlay.ScaleRect(rect));

    public static void EndClip() => GUI.EndClip();
}
