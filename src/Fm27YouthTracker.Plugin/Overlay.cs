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
    private const float RowHeight = 26f;
    private const int PanelMinWidth = 520;

    private static SnapshotService? _service;
    private static PluginConfig? _config;
    private static Action? _frameTick;
    private static bool _uiEnabled = true;
    private static bool _installed;
    private static bool _errorLogged;
    private static bool _tickErrorLogged;
    private static bool _selfTested;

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
    private static GUIStyle? _ballStyle;
    private static GUIStyle? _ballActiveStyle;
    private static Texture2D? _ballTex;
    private static Texture2D? _ballActiveTex;
    private static GUIStyle? _titleStyle;
    private static GUIStyle? _infoStyle;
    private static GUIStyle? _headerStyle;
    private static GUIStyle? _cellStyle;
    private static GUIStyle? _cellDimStyle;
    private static GUIStyle? _cellCenterStyle;
    private static GUIStyle? _footerStyle;
    private static GUIStyle? _hintStyle;
    private static GUIStyle? _ballTextStyle;
    private static GUIStyle? _buttonStyle;
    private static GUIStyle? _buttonAccentStyle;
    private static GUIStyle? _tabStyle;
    private static GUIStyle? _tabActiveStyle;

    private static YouthSquadReading? _rankingFor;
    private static IReadOnlyList<RankedPlayer> _ranking = Array.Empty<RankedPlayer>();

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
            UpdateInputBlock();
            if (IsHotkeyJustPressed(_toggleKey.MainKey, out var hotkeySource))
                TogglePanel(hotkeySource);

            if (_pendingSnapshot)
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
        if (_installed && _uiEnabled && _ballInitialized && TryGetOverlayCursor(out cursor))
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
        var panelW = Mathf.Min(800f, w - 80f);
        if (panelW < PanelMinWidth)
            panelW = Mathf.Max(360f, w - 24f);
        var panelH = Mathf.Min(620f, h - 48f);
        if (panelH < 300f)
            panelH = Mathf.Max(220f, h - 16f);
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
        if (!_installed || !_uiEnabled)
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
        _ballTex = MakeCircleTexture(64, new Color(0.09f, 0.42f, 0.78f, 0.96f), new Color(0.29f, 0.66f, 0.98f, 1f));
        _ballActiveTex = MakeCircleTexture(64, new Color(0.06f, 0.62f, 0.42f, 0.96f), new Color(0.34f, 0.90f, 0.66f, 1f));

        _font = CreateFont();
        var textColor = new Color(0.94f, 0.96f, 0.99f, 1f);
        var dimColor = new Color(0.66f, 0.75f, 0.86f, 1f);

        _titleStyle = MakeLabelStyle(19, FontStyle.Bold, textColor, TextAnchor.MiddleLeft);
        _infoStyle = MakeLabelStyle(13, FontStyle.Normal, new Color(0.72f, 0.83f, 0.95f, 1f), TextAnchor.MiddleLeft);
        _headerStyle = MakeLabelStyle(13, FontStyle.Bold, new Color(0.69f, 0.83f, 1f, 1f), TextAnchor.MiddleLeft);
        _cellStyle = MakeLabelStyle(13, FontStyle.Normal, textColor, TextAnchor.MiddleLeft);
        _cellDimStyle = MakeLabelStyle(13, FontStyle.Normal, dimColor, TextAnchor.MiddleLeft);
        _cellCenterStyle = MakeLabelStyle(13, FontStyle.Bold, textColor, TextAnchor.MiddleCenter);
        _footerStyle = MakeLabelStyle(12, FontStyle.Normal, dimColor, TextAnchor.MiddleLeft);
        _hintStyle = MakeLabelStyle(12, FontStyle.Normal, new Color(0.52f, 0.62f, 0.74f, 1f), TextAnchor.MiddleRight);
        _ballTextStyle = MakeLabelStyle(15, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);

        _buttonStyle = MakeButtonStyle(
            new Color(0.13f, 0.22f, 0.34f, 1f),
            new Color(0.19f, 0.31f, 0.46f, 1f),
            new Color(0.10f, 0.17f, 0.27f, 1f),
            textColor);
        _buttonAccentStyle = MakeButtonStyle(
            new Color(0.12f, 0.47f, 0.86f, 1f),
            new Color(0.20f, 0.57f, 0.96f, 1f),
            new Color(0.09f, 0.37f, 0.70f, 1f),
            Color.white);
        _tabStyle = MakeButtonStyle(
            new Color(0.12f, 0.19f, 0.29f, 1f),
            new Color(0.17f, 0.26f, 0.39f, 1f),
            new Color(0.10f, 0.16f, 0.25f, 1f),
            dimColor);
        _tabActiveStyle = MakeButtonStyle(
            new Color(0.12f, 0.47f, 0.86f, 1f),
            new Color(0.20f, 0.57f, 0.96f, 1f),
            new Color(0.09f, 0.37f, 0.70f, 1f),
            Color.white);

        _boxStyle = MakeBoxStyle(_whiteTex);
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
            fontSize = 13,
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

    // IMGUI's GUI.Button hot-control tracking is unreliable in the injected component,
    // so buttons are handled with explicit mouse events (same approach as the ball).
    private static void Clickable(string id, Rect rect, string text, GUIStyle? style, Action onClick)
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
                GUI.Box(rect, text, style);
            }
        }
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

        // Frame: shadow, body, top accent.
        DrawRect(new Rect(px - 5f, py - 5f, panelW + 10f, panelH + 10f), new Color(0f, 0f, 0f, 0.35f));
        DrawRect(new Rect(px - 1f, py - 1f, panelW + 2f, panelH + 2f), new Color(0.24f, 0.38f, 0.55f, 0.95f));
        DrawRect(new Rect(px, py, panelW, panelH), new Color(0.055f, 0.09f, 0.14f, 0.97f));
        DrawRect(new Rect(px, py, panelW, 3f), new Color(0.18f, 0.58f, 0.96f, 1f));

        // Header row.
        GUI.Label(new Rect(px + 18f, py + 10f, panelW - 340f, 30f), "青训成长追踪器", _titleStyle);
        var btnW = 66f;
        var btnH = 26f;
        var btnY = py + 12f;
        var closeRect = new Rect(px + panelW - 18f - btnW, btnY, btnW, btnH);
        var snapRect = new Rect(closeRect.x - 8f - 82f, btnY, 82f, btnH);
        var refreshRect = new Rect(snapRect.x - 8f - btnW, btnY, btnW, btnH);
        Clickable("close", closeRect, "关闭", _buttonStyle, () =>
        {
            _open = false;
            PluginLog.Info("Overlay: 面板 关闭（button）");
        });
        Clickable("snapshot", snapRect, "保存快照", _buttonAccentStyle, () =>
        {
            _pendingSnapshot = true;
            _pendingRefresh = false;
        });
        Clickable("refresh", refreshRect, "刷新", _buttonStyle, () =>
        {
            _pendingRefresh = true;
            _pendingSnapshot = false;
        });

        var reading = _service?.CurrentReading;
        // Info row.
        string info;
        if (reading is not null)
        {
            info = string.Format(
                CultureInfo.InvariantCulture,
                "游戏日期 {0:yyyy-MM-dd}   赛季 {1}   青训球员 {2} 人   最近快照 {3}",
                reading.GameDate,
                reading.Season,
                reading.Players.Count,
                _service?.LastSnapshotId ?? "无");
        }
        else
        {
            info = "尚未读取到青训数据：请先载入存档，然后点击「刷新」。";
        }
        GUI.Label(new Rect(px + 18f, py + 42f, panelW - 36f, 20f), info, _infoStyle);

        // Sort tabs + source note.
        var tabY = py + 68f;
        var tabW = 124f;
        var tabH = 26f;
        Clickable("tab-pa", new Rect(px + 18f, tabY, tabW, tabH), "按 PA 潜力排名", _sortByCa ? _tabStyle : _tabActiveStyle, () => _sortByCa = false);
        Clickable("tab-ca", new Rect(px + 18f + tabW + 8f, tabY, tabW, tabH), "按 CA 当前排名", _sortByCa ? _tabActiveStyle : _tabStyle, () => _sortByCa = true);
        var sourceNote = reading is null
            ? ""
            : reading.RealCaAvailable || reading.RealPaAvailable
                ? "CA/PA 来源：真实值" + (!reading.RealCaAvailable ? "（CA 为预测值）" : "") + (!reading.RealPaAvailable ? "（PA 为感知潜力）" : "")
                : "未读到真实 CA：CA 为属性预测值，PA 为球探感知潜力";
        if (sourceNote.Length > 0)
            GUI.Label(new Rect(px + 18f + tabW * 2f + 24f, tabY, panelW - tabW * 2f - 60f, tabH), sourceNote, _hintStyle);

        // Table header.
        var tableX = px + 12f;
        var tableW = panelW - 24f;
        var headerY = py + 102f;
        DrawRect(new Rect(tableX, headerY, tableW, 28f), new Color(0.10f, 0.18f, 0.28f, 0.98f));
        DrawRect(new Rect(tableX, headerY + 27f, tableW, 1f), new Color(0.22f, 0.36f, 0.52f, 0.7f));

        var footerH = 48f;
        var scrollTop = headerY + 31f;
        var scrollH = Mathf.Max(60f, py + panelH - footerH - scrollTop - 4f);
        var viewRect = new Rect(tableX, scrollTop, tableW, scrollH);
        var scrollbarW = 18f;
        var contentW = tableW - scrollbarW;

        // Column layout.
        var xRank = 10f;
        var wRank = 46f;
        var xName = xRank + wRank + 4f;
        var wAge = 46f;
        var wPos = 62f;
        var wCa = 84f;
        var wPa = 84f;
        var wName = Mathf.Max(120f, contentW - xName - wAge - wPos - wCa - wPa - 20f);
        var xAge = xName + wName + 4f;
        var xPos = xAge + wAge + 2f;
        var xCa = xPos + wPos + 6f;
        var xPa = xCa + wCa + 2f;

        GUI.Label(new Rect(tableX + xRank, headerY, wRank, 28f), "排名", _headerStyle);
        GUI.Label(new Rect(tableX + xName, headerY, wName, 28f), "姓名", _headerStyle);
        GUI.Label(new Rect(tableX + xAge, headerY, wAge, 28f), "年龄", _headerStyle);
        GUI.Label(new Rect(tableX + xPos, headerY, wPos, 28f), "位置", _headerStyle);
        GUI.Label(new Rect(tableX + xCa, headerY, wCa, 28f), reading is { RealCaAvailable: false } ? "CA(预测)" : "CA", _headerStyle);
        GUI.Label(new Rect(tableX + xPa, headerY, wPa, 28f), reading is { RealPaAvailable: false } ? "PA(感知)" : "PA", _headerStyle);

        if (reading is null)
        {
            GUI.Label(new Rect(tableX + 20f, scrollTop + 24f, tableW - 40f, 24f),
                "暂无数据。进入存档后会自动尝试读取；也可以点击右上角「刷新」。", _infoStyle);
        }
        else
        {
            var ranked = GetRanking(reading);
            var ordered = _sortByCa
                ? ranked.OrderBy(r => r.CaRank == 0 ? int.MaxValue : r.CaRank).ThenBy(r => r.PaRank == 0 ? int.MaxValue : r.PaRank).ThenBy(r => r.Name, StringComparer.Ordinal).ThenBy(r => r.PlayerUid).ToList()
                : ranked.OrderBy(r => r.PaRank == 0 ? int.MaxValue : r.PaRank).ThenBy(r => r.CaRank == 0 ? int.MaxValue : r.CaRank).ThenBy(r => r.Name, StringComparer.Ordinal).ThenBy(r => r.PlayerUid).ToList();

            var contentH = Mathf.Max(viewRect.height, ordered.Count * RowHeight + 4f);
            var maxScroll = Mathf.Max(0f, contentH - viewRect.height);
            var e = Event.current;
            if (e is not null && e.type == EventType.ScrollWheel && viewRect.Contains(e.mousePosition))
            {
                _scroll.y = Mathf.Clamp(_scroll.y + e.delta.y * RowHeight, 0f, maxScroll);
                e.Use();
            }
            _scroll.y = Mathf.Clamp(_scroll.y, 0f, maxScroll);

            var barX = viewRect.xMax - 10f;
            var barRect = new Rect(barX, viewRect.y + 2f, 6f, viewRect.height - 4f);
            var thumbH = Mathf.Max(28f, barRect.height * viewRect.height / contentH);
            var thumbRange = Mathf.Max(1f, barRect.height - thumbH);
            var thumbY = barRect.y + (maxScroll > 0f ? (_scroll.y / maxScroll) * thumbRange : 0f);
            if (e is not null)
            {
                if (e.type == EventType.MouseDown && e.button == 0 && maxScroll > 0f)
                {
                    var thumbHit = new Rect(barX - 4f, thumbY, 14f, thumbH);
                    if (thumbHit.Contains(e.mousePosition))
                    {
                        _scrollDragging = true;
                        _scrollDragOffset = e.mousePosition.y - thumbY;
                        e.Use();
                    }
                    else if (barRect.Contains(e.mousePosition))
                    {
                        var frac = Mathf.Clamp01((e.mousePosition.y - barRect.y - thumbH * 0.5f) / thumbRange);
                        _scroll.y = frac * maxScroll;
                        e.Use();
                    }
                }
                else if (_scrollDragging && e.type == EventType.MouseDrag)
                {
                    var y = Mathf.Clamp(e.mousePosition.y - _scrollDragOffset, barRect.y, barRect.y + thumbRange);
                    _scroll.y = ((y - barRect.y) / thumbRange) * maxScroll;
                    e.Use();
                }
                else if (_scrollDragging && (e.type == EventType.MouseUp || e.type == EventType.MouseLeaveWindow))
                {
                    _scrollDragging = false;
                }
            }
            _scroll.y = Mathf.Clamp(_scroll.y, 0f, maxScroll);
            thumbY = barRect.y + (maxScroll > 0f ? (_scroll.y / maxScroll) * thumbRange : 0f);
            if (maxScroll > 0f)
            {
                DrawRect(barRect, new Color(1f, 1f, 1f, 0.07f));
                DrawRect(new Rect(barX - 2f, thumbY, 10f, thumbH), new Color(0.45f, 0.62f, 0.82f, 0.75f));
            }

            var scrollY = _scroll.y;
            var clipped = false;
            try
            {
                GUI.BeginClip(viewRect);
                clipped = true;
                var alt = new Color(1f, 1f, 1f, 0.035f);
                for (var i = 0; i < ordered.Count; i++)
                {
                    var rowY = i * RowHeight - scrollY;
                    if (rowY + RowHeight <= 0f || rowY >= viewRect.height)
                        continue;
                    var r = ordered[i];
                    if ((i & 1) == 1)
                        DrawRect(new Rect(0f, rowY, contentW, RowHeight), alt);

                    var rank = _sortByCa ? r.CaRank : r.PaRank;
                    var rankText = rank > 0 ? rank.ToString(CultureInfo.InvariantCulture) : "—";
                    var caValue = r.Ca > 0 ? r.Ca : r.PredictedCa;
                    var caText = caValue > 0 ? caValue.ToString(CultureInfo.InvariantCulture) : "—";
                    var paText = r.Pa > 0 ? r.Pa.ToString(CultureInfo.InvariantCulture) : "—";

                    GUI.Label(new Rect(xRank, rowY, wRank, RowHeight), rankText, rank > 0 ? _cellCenterStyle : _cellDimStyle);
                    GUI.Label(new Rect(xName, rowY, wName, RowHeight), r.Name, _cellStyle);
                    GUI.Label(new Rect(xAge, rowY, wAge, RowHeight), r.Age.ToString(CultureInfo.InvariantCulture), _cellStyle);
                    GUI.Label(new Rect(xPos, rowY, wPos, RowHeight), r.Position, _cellStyle);
                    GUI.Label(new Rect(xCa, rowY, wCa, RowHeight), caText, caValue > 0 ? _cellStyle : _cellDimStyle);
                    GUI.Label(new Rect(xPa, rowY, wPa, RowHeight), paText, r.Pa > 0 ? _cellStyle : _cellDimStyle);
                }
            }
            finally
            {
                if (clipped)
                    GUI.EndClip();
            }
        }

        // Footer.
        var footerY = py + panelH - footerH + 4f;
        DrawRect(new Rect(tableX, footerY - 4f, tableW, 1f), new Color(0.22f, 0.36f, 0.52f, 0.55f));
        GUI.Label(new Rect(tableX + 4f, footerY, tableW - 8f, 18f),
            "免责声明：本工具与游戏官方无关；CA(预测) 为按可见属性反推的估算值，并非游戏真实 CA，仅供参考。", _hintStyle);
        var statusY = footerY + 20f;
        var status = _service?.LastStatus ?? "就绪";
        GUI.Label(new Rect(tableX + 4f, statusY, tableW - 240f, 22f), status, _footerStyle);
        GUI.Label(new Rect(px + panelW - 244f, statusY, 232f, 22f), "点击悬浮球或按快捷键开关面板", _hintStyle);

        var ev = Event.current;
        if (ev is not null &&
            (ev.type == EventType.MouseDown || ev.type == EventType.MouseUp ||
             ev.type == EventType.MouseDrag || ev.type == EventType.ScrollWheel) &&
            new Rect(px, py, panelW, panelH).Contains(ev.mousePosition))
            ev.Use();
    }

    private static IReadOnlyList<RankedPlayer> GetRanking(YouthSquadReading reading)
    {
        if (ReferenceEquals(_rankingFor, reading))
            return _ranking;
        _rankingFor = reading;
        _ranking = YouthRanking.Build(reading.Players);
        return _ranking;
    }
}
