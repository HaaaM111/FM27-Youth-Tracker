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

internal static class Overlay
{
    private const float BallSize = 58f;
    private const float RowHeight = 34f;
    private const float CompactWidth = 620f;

    private static readonly Color PanelColor = new(0.055f, 0.085f, 0.125f, 0.985f);
    private static readonly Color SurfaceColor = new(0.085f, 0.13f, 0.18f, 1f);
    private static readonly Color RaisedColor = new(0.11f, 0.17f, 0.22f, 1f);
    private static readonly Color DividerColor = new(0.19f, 0.27f, 0.33f, 1f);
    private static readonly Color AccentColor = new(0.27f, 0.85f, 0.74f, 1f);
    private static readonly Color TextColor = new(0.93f, 0.96f, 0.98f, 1f);
    private static readonly Color MutedColor = new(0.66f, 0.74f, 0.80f, 1f);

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
    private static bool _pendingSnapshot;
    private static long? _pendingPlayerUid;
    private static long? _pressedPlayerUid;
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
    private static Texture2D? _ballActiveTex;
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
            UpdateWorldVisibility();
            UpdateInputBlock();
            if (!_worldVisible)
                return;
            if (IsHotkeyJustPressed(_toggleKey.MainKey, out var hotkeySource))
                TogglePanel(hotkeySource);

            if (_pendingPlayerUid is long playerUid)
            {
                _pendingPlayerUid = null;
                if (_service?.OpenPlayer(playerUid) == true)
                    _open = false;
            }
            else if (_pendingSnapshot)
            {
                _pendingSnapshot = false;
                _pendingRefresh = false;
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
        var active = GameWorldState.IsActive();
        var now = Time.realtimeSinceStartup;
        if (!active)
        {
            _saveReady = false;
            _nextSaveCheck = 0f;
        }
        else if (!_saveReady && now >= _nextSaveCheck)
        {
            _saveReady = _service?.HasGameDate() == true;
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
            _dragging = false;
            _scrollDragging = false;
            _pressedControl = null;
            _pressedPlayerUid = null;
            _pendingPlayerUid = null;
            _pendingRefresh = false;
            _pendingSnapshot = false;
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
            ballRect = new Rect(_ballPos.x, _ballPos.y, BallSize, BallSize);
            if (_open)
                panelRect = PanelRect();
            shouldBlock = ballRect.Contains(cursor) || (_open && panelRect.Contains(cursor));
        }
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
        var tl = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(rect.x, rect.y));
        var br = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(rect.xMax, rect.yMax));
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
        guiPos = new Vector2(pt.X, pt.Y);
        return true;
    }

    private static Rect PanelRect()
    {
        var w = Screen.width;
        var h = Screen.height;
        var panelW = Mathf.Min(860f, Mathf.Max(1f, w - 24f));
        var panelH = Mathf.Min(660f, Mathf.Max(1f, h - 88f));
        if (!_ballInitialized)
            return new Rect((w - panelW) * 0.5f, (h - panelH) * 0.5f, panelW, panelH);

        const float gap = 8f;
        const float margin = 8f;
        var ballCenterX = _ballPos.x + BallSize * 0.5f;
        var x = ballCenterX - panelW * 0.5f;
        var y = _ballPos.y + BallSize + gap;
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
        _pressedControl = null;
        PluginLog.Info($"Overlay: 面板 {(_open ? "打开" : "关闭")}（{reason}）");
        if (_open)
        {
            _pendingRefresh = true;
            _pendingSnapshot = false;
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
        if (!_installed || !_uiEnabled || !_worldVisible)
            return;
        try
        {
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
            if (!_errorLogged)
            {
                _errorLogged = true;
                PluginLog.Error("Overlay: OnGUI 异常", ex);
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
        T("label", () => GUI.Label(new Rect(-100f, -100f, 10f, 10f), "测", _cellStyle));
        T("box", () => GUI.Box(new Rect(-100f, -100f, 1f, 1f), GUIContent.none, _boxStyle));
        T("boxText", () => GUI.Box(new Rect(-100f, -100f, 1f, 1f), "测", _buttonStyle));
        T("rect", () => DrawRect(new Rect(-100f, -100f, 1f, 1f), new Color(1f, 0f, 0f, 0.5f)));
        T("clip", () => { GUI.BeginClip(new Rect(-100f, -100f, 1f, 1f)); GUI.EndClip(); });
        PluginLog.Info($"Overlay self-test: font={_font?.name ?? "null"} {sb}");
    }

    private static void EnsureStyles()
    {
        if (_stylesReady)
            return;

        _whiteTex = MakeSolidTexture(1, 1, Color.white);
        _ballTex = MakeCircleTexture(64, new Color(0.06f, 0.23f, 0.25f, 0.98f), AccentColor);
        _ballActiveTex = MakeCircleTexture(64, new Color(0.03f, 0.40f, 0.36f, 0.98f), new Color(0.55f, 0.97f, 0.86f, 1f));

        _font = CreateFont();
        _titleStyle = MakeLabelStyle(22, FontStyle.Bold, TextColor, TextAnchor.MiddleLeft);
        _infoStyle = MakeLabelStyle(14, FontStyle.Normal, MutedColor, TextAnchor.MiddleLeft);
        _headerStyle = MakeLabelStyle(14, FontStyle.Bold, MutedColor, TextAnchor.MiddleLeft);
        _headerCenterStyle = MakeLabelStyle(14, FontStyle.Bold, MutedColor, TextAnchor.MiddleCenter);
        _cellStyle = MakeLabelStyle(15, FontStyle.Normal, TextColor, TextAnchor.MiddleLeft);
        _playerNameStyle = MakeLabelStyle(15, FontStyle.Normal, new Color(0.54f, 0.90f, 0.82f, 1f), TextAnchor.MiddleLeft);
        _playerNameHoverStyle = MakeLabelStyle(15, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);
        _cellDimStyle = MakeLabelStyle(14, FontStyle.Normal, MutedColor, TextAnchor.MiddleCenter);
        _cellCenterStyle = MakeLabelStyle(15, FontStyle.Bold, TextColor, TextAnchor.MiddleCenter);
        _valueStyle = MakeLabelStyle(15, FontStyle.Bold, TextColor, TextAnchor.MiddleCenter);
        _accentStyle = MakeLabelStyle(15, FontStyle.Bold, AccentColor, TextAnchor.MiddleCenter);
        _mutedStyle = MakeLabelStyle(13, FontStyle.Normal, MutedColor, TextAnchor.MiddleLeft);
        _footerStyle = MakeLabelStyle(13, FontStyle.Normal, MutedColor, TextAnchor.MiddleLeft);
        _hintStyle = MakeLabelStyle(13, FontStyle.Normal, MutedColor, TextAnchor.MiddleRight);
        _ballTextStyle = MakeLabelStyle(15, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);

        _buttonStyle = MakeButtonStyle(RaisedColor, DividerColor, SurfaceColor, TextColor);
        _buttonHoverStyle = MakeButtonStyle(DividerColor, DividerColor, SurfaceColor, Color.white);
        _buttonAccentStyle = MakeButtonStyle(
            new Color(0.02f, 0.39f, 0.35f, 1f),
            new Color(0.03f, 0.47f, 0.42f, 1f),
            new Color(0.02f, 0.32f, 0.29f, 1f),
            Color.white);
        _buttonAccentHoverStyle = MakeButtonStyle(new Color(0.03f, 0.47f, 0.42f, 1f), RaisedColor, SurfaceColor, Color.white);
        _tabStyle = MakeButtonStyle(SurfaceColor, RaisedColor, PanelColor, MutedColor);
        _tabActiveStyle = MakeButtonStyle(
            new Color(0.10f, 0.27f, 0.27f, 1f), new Color(0.13f, 0.33f, 0.32f, 1f),
            SurfaceColor, AccentColor);

        _boxStyle = MakeBoxStyle(_whiteTex);
        _roundedStyle = MakeBoxStyle(MakeRoundedTexture(32, 10, Color.white));
        _roundedStyle.border = new RectOffset { left = 10, right = 10, top = 10, bottom = 10 };
        _ballStyle = MakeBoxStyle(_ballTex);
        _ballActiveStyle = MakeBoxStyle(_ballActiveTex);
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
            fontSize = size,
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

    private static GUIStyle MakeButtonStyle(Color normal, Color hover, Color active, Color textColor)
    {
        var s = new GUIStyle
        {
            font = _font,
            fontSize = 14,
            fontStyle = FontStyle.Normal,
            alignment = TextAnchor.MiddleCenter,
            border = new RectOffset { left = 6, right = 6, top = 6, bottom = 6 },
            padding = new RectOffset { left = 8, right = 8, top = 3, bottom = 3 },
        };
        s.normal.background = MakeRoundedTexture(18, 5, normal);
        s.hover.background = MakeRoundedTexture(18, 5, hover);
        s.active.background = MakeRoundedTexture(18, 5, active);
        s.focused.background = s.hover.background;
        s.normal.textColor = textColor;
        s.hover.textColor = Color.white;
        s.active.textColor = Color.white;
        s.focused.textColor = textColor;
        return s;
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
        GUI.backgroundColor = color;
        GUI.Box(rect, GUIContent.none, _boxStyle);
        GUI.backgroundColor = Color.white;
    }

    private static void DrawRounded(Rect rect, Color color)
    {
        if (_roundedStyle is null || rect.width <= 0f || rect.height <= 0f)
            return;
        GUI.backgroundColor = color;
        GUI.Box(rect, GUIContent.none, _roundedStyle);
        GUI.backgroundColor = Color.white;
    }

    // IMGUI's GUI.Button hot-control tracking is unreliable in the injected component,
    // so buttons are handled with explicit mouse events (same approach as the ball).
    private static void Clickable(string id, Rect rect, string text, GUIStyle? style, Action onClick, GUIStyle? hoverStyle = null)
    {
        var e = Event.current;
        if (e is not null)
        {
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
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
                    if (rect.Contains(e.mousePosition))
                        onClick();
                    return;
                }
            }
        }
        if (e is null || e.type == EventType.Repaint)
        {
            if (style is not null)
            {
                GUI.backgroundColor = Color.white;
                var drawStyle = e is not null && rect.Contains(e.mousePosition) && hoverStyle is not null ? hoverStyle : style;
                GUI.Box(rect, text, drawStyle);
            }
        }
    }

    private static long? HandlePlayerNameInput(
        Rect listRect, float nameX, float nameWidth, float scrollY, IReadOnlyList<RankedPlayer> players)
    {
        var e = Event.current;
        if (e is null)
            return null;

        long? hoveredUid = null;
        var nameColumn = new Rect(listRect.x + nameX, listRect.y, nameWidth, listRect.height);
        if (listRect.Contains(e.mousePosition) && nameColumn.Contains(e.mousePosition))
        {
            var index = Mathf.FloorToInt((e.mousePosition.y - listRect.y + scrollY) / RowHeight);
            if (index >= 0 && index < players.Count)
                hoveredUid = players[index].PlayerUid;
        }

        if (e.type == EventType.MouseDown && e.button == 0)
        {
            _pressedPlayerUid = hoveredUid;
            if (hoveredUid.HasValue)
                e.Use();
        }
        else if (e.type == EventType.MouseUp && e.button == 0)
        {
            if (_pressedPlayerUid.HasValue)
            {
                if (_pressedPlayerUid == hoveredUid)
                    _pendingPlayerUid = hoveredUid;
                e.Use();
            }
            _pressedPlayerUid = null;
        }
        else if (e.type == EventType.MouseLeaveWindow)
        {
            _pressedPlayerUid = null;
        }
        return hoveredUid;
    }

    private static void DrawBall()
    {
        var w = Screen.width;
        var h = Screen.height;
        if (!_ballInitialized && w > 320 && h > 240)
        {
            _ballInitialized = true;
            // Top-center stays clear of FM's edge navigation arrows and header buttons.
            _ballPos = new Vector2(w * 0.5f - BallSize * 0.5f, 6f);
            PluginLog.Info($"Overlay: 悬浮球初始位置 ({_ballPos.x:0},{_ballPos.y:0}) 屏幕 {w}x{h}");
        }
        if (!_ballInitialized)
            return;
        _ballPos.x = Mathf.Clamp(_ballPos.x, 6f, Mathf.Max(6f, w - BallSize - 6f));
        _ballPos.y = Mathf.Clamp(_ballPos.y, 6f, Mathf.Max(6f, h - BallSize - 6f));

        var rect = new Rect(_ballPos.x, _ballPos.y, BallSize, BallSize);
        var e = Event.current;
        var hover = e is not null && rect.Contains(e.mousePosition);

        if (e is not null)
        {
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                _dragging = true;
                _dragMoved = false;
                _dragOffset = e.mousePosition - new Vector2(rect.x, rect.y);
                e.Use();
            }
            else if (_dragging && e.type == EventType.MouseDrag)
            {
                var next = e.mousePosition - _dragOffset;
                if ((next - _ballPos).sqrMagnitude > 1f)
                    _dragMoved = true;
                _ballPos = new Vector2(
                    Mathf.Clamp(next.x, 6f, Mathf.Max(6f, w - BallSize - 6f)),
                    Mathf.Clamp(next.y, 6f, Mathf.Max(6f, h - BallSize - 6f)));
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

        var ballStyle = _open ? _ballActiveStyle : _ballStyle;
        if (ballStyle is not null)
        {
            GUI.color = new Color(1f, 1f, 1f, hover || _open ? 1f : 0.9f);
            GUI.Box(rect, GUIContent.none, ballStyle);
            GUI.color = Color.white;
        }
        if (_ballTextStyle is not null)
            GUI.Label(rect, "青训", _ballTextStyle);
    }

    private static void DrawPanel()
    {
        var pr = PanelRect();
        var px = pr.x;
        var py = pr.y;
        var panelW = pr.width;
        var panelH = pr.height;
        var compact = panelW < CompactWidth;
        var dense = panelH < 420f;
        var pad = panelW < 420f ? 10f : 18f;
        var headerH = compact ? (dense ? 92f : 110f) : (dense ? 62f : 76f);

        DrawRounded(new Rect(px - 3f, py + 5f, panelW + 6f, panelH + 2f), new Color(0f, 0f, 0f, 0.14f));
        DrawRounded(new Rect(px - 1f, py + 3f, panelW + 2f, panelH), new Color(0f, 0f, 0f, 0.20f));
        DrawRounded(pr, PanelColor);

        var reading = _service?.CurrentReading;
        var titleY = py + (dense ? 7f : 12f);
        GUI.Label(new Rect(px + pad, titleY, compact ? panelW - pad * 2f : panelW - 240f, 30f),
            "青训成长追踪器", _titleStyle);
        var info = reading is null
            ? "载入青训数据后可查看排名"
            : string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd}  ·  {1} 赛季  ·  {2} 名球员",
                reading.GameDate, reading.Season, reading.Players.Count);
        GUI.Label(new Rect(px + pad, titleY + 32f, panelW - pad * 2f, 20f), info, _infoStyle);

        var buttonY = compact ? py + (dense ? 55f : 70f) : py + (dense ? 15f : 22f);
        var buttonH = dense ? 28f : 32f;
        var scale = Mathf.Min(1f, Mathf.Max(0.5f, (panelW - pad * 2f) / 206f));
        var closeW = 50f * scale;
        var snapshotW = 82f * scale;
        var refreshW = 54f * scale;
        var gap = 7f * scale;
        var closeRect = new Rect(px + panelW - pad - closeW, buttonY, closeW, buttonH);
        var snapRect = new Rect(closeRect.x - gap - snapshotW, buttonY, snapshotW, buttonH);
        var refreshRect = new Rect(snapRect.x - gap - refreshW, buttonY, refreshW, buttonH);
        Clickable("close", closeRect, "关闭", _buttonStyle, () =>
        {
            _open = false;
            _pressedPlayerUid = null;
            PluginLog.Info("Overlay: 面板 关闭（button）");
        }, _buttonHoverStyle);
        Clickable("snapshot", snapRect, "保存快照", _buttonAccentStyle, () =>
        {
            _pendingSnapshot = true;
            _pendingRefresh = false;
        }, _buttonAccentHoverStyle);
        Clickable("refresh", refreshRect, "刷新", _buttonStyle, () =>
        {
            _pendingRefresh = true;
            _pendingSnapshot = false;
        }, _buttonHoverStyle);

        var dividerY = py + headerH;
        DrawRect(new Rect(px + pad, dividerY, panelW - pad * 2f, 1f), DividerColor);
        DrawRect(new Rect(px + pad, dividerY, Mathf.Min(42f, panelW - pad * 2f), 2f), AccentColor);

        var tabsY = dividerY + 10f;
        var tabW = compact ? 76f : 94f;
        var tabH = 30f;
        var tabStart = px + pad;
        if (panelW >= 390f)
        {
            GUI.Label(new Rect(tabStart, tabsY, 57f, tabH), "排行榜", _headerStyle);
            tabStart += 62f;
        }
        Clickable("tab-pa", new Rect(tabStart, tabsY, tabW, tabH), "PA 潜力",
            _sortByCa ? _tabStyle : _tabActiveStyle, () => { _sortByCa = false; _scroll = default; },
            _sortByCa ? _buttonHoverStyle : null);
        Clickable("tab-ca", new Rect(tabStart + tabW + 6f, tabsY, tabW, tabH), "CA 能力",
            _sortByCa ? _tabActiveStyle : _tabStyle, () => { _sortByCa = true; _scroll = default; },
            _sortByCa ? null : _buttonHoverStyle);
        if (panelW >= 700f)
            GUI.Label(new Rect(tabStart + tabW * 2f + 14f, tabsY, px + panelW - pad - (tabStart + tabW * 2f + 14f), tabH),
                "点击姓名查看球员", _hintStyle);

        var tableX = px + pad;
        var tableW = panelW - pad * 2f;
        var headerY = tabsY + tabH + 9f;
        const float tableHeaderH = 30f;
        var footerH = 46f;
        var footerY = py + panelH - footerH;
        var scrollTop = headerY + tableHeaderH + 2f;
        var scrollH = Mathf.Max(1f, footerY - scrollTop - 4f);
        var viewRect = new Rect(tableX, scrollTop, tableW, scrollH);
        const float scrollbarW = 14f;
        var contentW = tableW - scrollbarW;

        var showPosition = panelW >= 470f;
        var xRank = 3f;
        var wRank = compact ? 40f : 48f;
        var xName = xRank + wRank + 5f;
        var wAge = compact ? 34f : 50f;
        var wPos = showPosition ? (compact ? 46f : 66f) : 0f;
        var wCa = compact ? 60f : 84f;
        var wPa = compact ? 60f : 84f;
        var wName = Mathf.Max(1f, contentW - xName - wAge - wPos - wCa - wPa - 8f);
        var xAge = xName + wName + 2f;
        var xPos = xAge + wAge;
        var xCa = xPos + wPos;
        var xPa = xCa + wCa;

        DrawRounded(new Rect(tableX, headerY, tableW, tableHeaderH), RaisedColor);
        GUI.Label(new Rect(tableX + xRank, headerY, wRank, tableHeaderH), "排名", _headerCenterStyle);
        GUI.Label(new Rect(tableX + xName, headerY, wName, tableHeaderH), "姓名", _headerStyle);
        GUI.Label(new Rect(tableX + xAge, headerY, wAge, tableHeaderH), "年龄", _headerCenterStyle);
        if (showPosition)
            GUI.Label(new Rect(tableX + xPos, headerY, wPos, tableHeaderH), "位置", _headerCenterStyle);
        GUI.Label(new Rect(tableX + xCa, headerY, wCa, tableHeaderH),
            reading is { RealCaAvailable: false } ? "CA 预测" : "CA", _headerCenterStyle);
        GUI.Label(new Rect(tableX + xPa, headerY, wPa, tableHeaderH),
            reading is { RealPaAvailable: false } ? "PA 感知" : "PA", _headerCenterStyle);

        string? hoveredPosition = null;
        if (reading is null || reading.Players.Count == 0)
        {
            GUI.Label(new Rect(tableX + 8f, scrollTop + Mathf.Min(24f, scrollH / 4f), tableW - 16f, 26f),
                "暂无青训数据", _cellCenterStyle);
            if (scrollH > 60f)
                GUI.Label(new Rect(tableX + 8f, scrollTop + 50f, tableW - 16f, 24f),
                    "请载入存档后点击刷新", _cellDimStyle);
        }
        else
        {
            var ordered = GetRanking(reading);
            var contentH = Mathf.Max(scrollH, ordered.Count * RowHeight);
            var maxScroll = Mathf.Max(0f, contentH - scrollH);
            var e = Event.current;
            if (e is not null && e.type == EventType.ScrollWheel && viewRect.Contains(e.mousePosition))
            {
                _scroll.y = Mathf.Clamp(_scroll.y + e.delta.y * RowHeight, 0f, maxScroll);
                e.Use();
            }
            _scroll.y = Mathf.Clamp(_scroll.y, 0f, maxScroll);

            var barX = viewRect.xMax - 7f;
            var barRect = new Rect(barX, viewRect.y + 3f, 4f, Mathf.Max(1f, scrollH - 6f));
            var thumbH = Mathf.Min(barRect.height, Mathf.Max(24f, barRect.height * scrollH / contentH));
            var thumbRange = Mathf.Max(1f, barRect.height - thumbH);
            var thumbY = barRect.y + (maxScroll > 0f ? _scroll.y / maxScroll * thumbRange : 0f);
            if (e is not null)
            {
                if (e.type == EventType.MouseDown && e.button == 0 && maxScroll > 0f)
                {
                    var thumbHit = new Rect(barX - 4f, thumbY, 12f, thumbH);
                    if (thumbHit.Contains(e.mousePosition))
                    {
                        _scrollDragging = true;
                        _scrollDragOffset = e.mousePosition.y - thumbY;
                        e.Use();
                    }
                    else if (new Rect(barX - 4f, barRect.y, 12f, barRect.height).Contains(e.mousePosition))
                    {
                        _scroll.y = Mathf.Clamp01((e.mousePosition.y - barRect.y - thumbH * 0.5f) / thumbRange) * maxScroll;
                        e.Use();
                    }
                }
                else if (_scrollDragging && e.type == EventType.MouseDrag)
                {
                    _scroll.y = Mathf.Clamp01((e.mousePosition.y - _scrollDragOffset - barRect.y) / thumbRange) * maxScroll;
                    e.Use();
                }
                else if (_scrollDragging && (e.type == EventType.MouseUp || e.type == EventType.MouseLeaveWindow))
                {
                    _scrollDragging = false;
                }
            }
            _scroll.y = Mathf.Clamp(_scroll.y, 0f, maxScroll);
            if (maxScroll > 0f)
            {
                DrawRounded(barRect, DividerColor);
                thumbY = barRect.y + _scroll.y / maxScroll * thumbRange;
                DrawRounded(new Rect(barX, thumbY, 4f, thumbH), MutedColor);
            }

            var scrollY = _scroll.y;
            var hoveredPlayerUid = HandlePlayerNameInput(viewRect, xName, wName, scrollY, ordered);
            var clipped = false;
            try
            {
                GUI.BeginClip(viewRect);
                clipped = true;
                for (var i = 0; i < ordered.Count; i++)
                {
                    var rowY = i * RowHeight - scrollY;
                    if (rowY + RowHeight <= 0f || rowY >= scrollH)
                        continue;
                    var r = ordered[i];
                    var hovered = r.PlayerUid == hoveredPlayerUid;
                    if (hovered && !showPosition)
                        hoveredPosition = r.Position;
                    if (hovered)
                        DrawRect(new Rect(0f, rowY, contentW, RowHeight), new Color(0.12f, 0.25f, 0.25f, 1f));
                    else if ((i & 1) == 1)
                        DrawRect(new Rect(0f, rowY, contentW, RowHeight), SurfaceColor);
                    DrawRect(new Rect(0f, rowY + RowHeight - 1f, contentW, 1f), new Color(0.15f, 0.22f, 0.27f, 0.65f));

                    var rank = _sortByCa ? r.CaRank : r.PaRank;
                    var rankText = rank > 0 ? rank.ToString(CultureInfo.InvariantCulture) : "—";
                    var caValue = r.Ca > 0 ? r.Ca : r.PredictedCa;
                    var caText = caValue > 0 ? caValue.ToString(CultureInfo.InvariantCulture) : "—";
                    var paText = r.Pa > 0 ? r.Pa.ToString(CultureInfo.InvariantCulture) : "—";
                    GUI.Label(new Rect(xRank, rowY, wRank, RowHeight), rankText,
                        rank is > 0 and <= 3 ? _accentStyle : _cellCenterStyle);
                    GUI.Label(new Rect(xName, rowY, wName, RowHeight), r.Name,
                        hovered ? _playerNameHoverStyle : _playerNameStyle);
                    GUI.Label(new Rect(xAge, rowY, wAge, RowHeight), r.Age.ToString(CultureInfo.InvariantCulture), _cellDimStyle);
                    if (showPosition)
                        GUI.Label(new Rect(xPos, rowY, wPos, RowHeight), r.Position, _cellDimStyle);
                    GUI.Label(new Rect(xCa, rowY, wCa, RowHeight), caText, caValue > 0 ? _valueStyle : _cellDimStyle);
                    GUI.Label(new Rect(xPa, rowY, wPa, RowHeight), paText, r.Pa > 0 ? _valueStyle : _cellDimStyle);
                }
            }
            finally
            {
                if (clipped)
                    GUI.EndClip();
            }
        }

        DrawRect(new Rect(px + pad, footerY, panelW - pad * 2f, 1f), DividerColor);
        var status = _service?.LastStatus ?? "就绪";
        var hintW = panelW >= 520f ? 142f : 0f;
        GUI.Label(new Rect(px + pad, footerY + 3f, panelW - pad * 2f - hintW, 20f), status, _footerStyle);
        if (hintW > 0f)
            GUI.Label(new Rect(px + panelW - pad - hintW, footerY + 3f, hintW, 20f), "点击姓名查看详情", _hintStyle);
        var sourceNote = reading is null ? "非官方插件" :
            (reading.RealCaAvailable ? "CA 真实值" : "CA 基于可见属性预测") + "  ·  " +
            (reading.RealPaAvailable ? "PA 真实值" : "PA 为球探感知");
        if (!showPosition && !string.IsNullOrEmpty(hoveredPosition))
            sourceNote = $"位置 {hoveredPosition}  ·  点击姓名查看球员";
        GUI.Label(new Rect(px + pad, footerY + 23f, panelW - pad * 2f, 19f), sourceNote, _mutedStyle);

        var ev = Event.current;
        if (ev is not null &&
            (ev.type == EventType.MouseDown || ev.type == EventType.MouseUp ||
             ev.type == EventType.MouseDrag || ev.type == EventType.ScrollWheel) &&
            pr.Contains(ev.mousePosition))
            ev.Use();
    }

    private static IReadOnlyList<RankedPlayer> GetRanking(YouthSquadReading reading)
    {
        if (!ReferenceEquals(_rankingFor, reading))
        {
            _rankingFor = reading;
            _ranking = YouthRanking.Build(reading.Players);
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
