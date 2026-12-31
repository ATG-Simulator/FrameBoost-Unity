// The in-game menu. Unity calls OnGUI several times per frame and throws an error if the controls change in between.
// So a click only goes into the list _deferred, and OnGUI runs that list at the very end.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace FrameBoost
{
    /// <summary>The in-game menu. Works with the old Input Manager and with the new Input System.</summary>
    [AddComponentMenu("Rendering/FrameBoost Menu")]
    [DisallowMultipleComponent]
    public sealed class FrameBoostMenu : MonoBehaviour
    {
        [Tooltip("Opens and closes the menu, together with the keys below. If the player picks another key in the menu, that one wins.")]
        public KeyCode toggleKey = KeyCode.F10;
        public EventModifiers toggleModifiers = EventModifiers.Shift;
        [Tooltip("Loads the next preset, together with the keys below. If the player picks another key in the menu, that one wins.")]
        public KeyCode nextPresetKey = KeyCode.None;
        public EventModifiers nextPresetModifiers = EventModifiers.None;
        [Tooltip("Loads the previous preset, together with the keys below. If the player picks another key in the menu, that one wins.")]
        public KeyCode previousPresetKey = KeyCode.None;
        public EventModifiers previousPresetModifiers = EventModifiers.None;
        [Tooltip("Shows the menu when the game starts.")]
        public bool startVisible;
        [Tooltip("The menu already grows with the resolution. This makes it even bigger or smaller.")]
        [Range(0.5f, 2.5f)] public float uiScale = 1f;
        [Tooltip("Shows the mouse cursor while the menu is open.")]
        public bool unlockCursorWhileOpen = true;
        [Tooltip("Keeps the menu when another scene loads.")]
        public bool persistAcrossScenes = true;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
        const int WindowId = 0x46424D;
        const string MenuPrefsKey = "FrameBoost.Menu";
        const string NameField = "FrameBoostPresetName";
        const EventModifiers HotkeyModifiers = EventModifiers.Shift | EventModifiers.Control | EventModifiers.Alt | EventModifiers.Command;
        static readonly string[] s_tabs = { "Home", "Statistics", "Log", "Settings" };
        static readonly string[] s_slResults =
        {
            // the error names of NVIDIA Streamline, same order as in sl_result.h
            "eOk", "eErrorIO", "eErrorDriverOutOfDate", "eErrorOSOutOfDate", "eErrorOSDisabledHWS", "eErrorDeviceNotCreated",
            "eErrorNoSupportedAdapterFound", "eErrorAdapterNotSupported", "eErrorNoPlugins", "eErrorVulkanAPI", "eErrorDXGIAPI",
            "eErrorD3DAPI", "eErrorNRDAPI", "eErrorNVAPI", "eErrorReflexAPI", "eErrorNGXFailed", "eErrorJSONParsing",
            "eErrorMissingProxy", "eErrorMissingResourceState", "eErrorInvalidIntegration", "eErrorMissingInputParameter",
            "eErrorNotInitialized", "eErrorComputeFailed", "eErrorInitNotCalled", "eErrorExceptionHandler", "eErrorInvalidParameter",
            "eErrorMissingConstants", "eErrorDuplicatedConstants", "eErrorMissingOrInvalidAPI", "eErrorCommonConstantsMissing",
            "eErrorUnsupportedInterface", "eErrorFeatureMissing", "eErrorFeatureNotSupported", "eErrorFeatureMissingHooks",
            "eErrorFeatureFailedToLoad", "eErrorFeatureWrongPriority", "eErrorFeatureMissingDependency",
            "eErrorFeatureManagerInvalidState", "eErrorInvalidState", "eWarnOutOfVRAM",
        };
        static readonly float[] s_frameLimits = { 0f, 30f, 60f, 120f, 144f, 240f };

        enum Bind { None, Menu, NextPreset, PreviousPreset }

        [Serializable]
        class MenuPrefs
        {
            public KeyCode toggleKey, nextPresetKey, previousPresetKey;
            public EventModifiers toggleModifiers;
            public EventModifiers nextPresetModifiers, previousPresetModifiers;
            public float uiScale;
            public bool unlockCursorWhileOpen;
        }

        readonly FrameBoostGui _gui = new FrameBoostGui();
        bool _visible;
        int _tab;
        Vector2 _scroll, _logScroll;
        Rect _window;
        bool _windowPlaced;
        CursorLockMode _prevLock;
        bool _prevCursorVisible;
        bool _cursorSaved;
        bool _dirty;
        readonly List<Action<FrameBoostSettings>> _deferred = new List<Action<FrameBoostSettings>>();

        // which sections are open: Upscaling, DLSS 5, Frame Generation, Reflex, Ray tracing
        readonly bool[] _expanded = { true, false, false, false, false };
        bool _naming, _focusName, _confirmDelete;
        string _newName = "";
        Bind _capture;

        readonly float[] _frameMs = new float[180];
        int _frameHead;
        float _fpsAccum;
        int _fpsFrames;
        float _fps, _ms;
        Texture2D _graph;
        Color32[] _graphPixels;
        FrameBoostCamera _camera;
        float _nextCameraSearch;

        public bool Visible
        {
            get => _visible;
            set
            {
                if (_visible == value)
                    return;
                _visible = value;
                useGUILayout = value;
                _capture = Bind.None;
                _naming = false;
                _confirmDelete = false;
                if (value && unlockCursorWhileOpen)
                {
                    _prevLock = Cursor.lockState;
                    _prevCursorVisible = Cursor.visible;
                    _cursorSaved = true;
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
                else if (!value && _cursorSaved)
                {
                    _cursorSaved = false;
                    Cursor.lockState = _prevLock;
                    Cursor.visible = _prevCursorVisible;
                }
            }
        }

        void Awake()
        {
            if (persistAcrossScenes && transform.parent == null)
                DontDestroyOnLoad(gameObject);
            LoadMenuPrefs();
            useGUILayout = false;
            Visible = startVisible;
        }

        void OnDisable()
        {
            Visible = false;
        }

        void OnDestroy()
        {
            _gui.Dispose();
            if (_graph != null)
                Destroy(_graph);
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            _frameMs[_frameHead] = dt * 1000f;
            _frameHead = (_frameHead + 1) % _frameMs.Length;
            _fpsAccum += dt;
            _fpsFrames++;
            if (_fpsAccum >= 0.5f)
            {
                _fps = _fpsFrames / _fpsAccum;
                _ms = 1000f * _fpsAccum / _fpsFrames;
                _fpsAccum = 0f;
                _fpsFrames = 0;
            }
            if (_visible && Time.unscaledTime >= _nextCameraSearch && (_camera == null || !_camera.isActiveAndEnabled))
            {
                _camera = FindAnyObjectByType<FrameBoostCamera>();
                _nextCameraSearch = Time.unscaledTime + 1f;
            }
        }

        void OnGUI()
        {
            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode != KeyCode.None && HandleKey(e))
            {
                e.Use();
                return;
            }
            if (!_visible || e.type == EventType.Used)
                return;

            // Steps of 0.05, because every new size makes all pictures of the menu again.
            float scale = Mathf.Clamp(Screen.height / 1080f, 0.75f, 3f) * uiScale;
            _gui.Build(Mathf.Round(scale * 20f) / 20f);

            float width = _gui.Px(500), height = Mathf.Min(_gui.Px(720), Screen.height - _gui.Px(32));
            if (!_windowPlaced)
            {
                _window = new Rect(_gui.Px(24), _gui.Px(24), width, height);
                _windowPlaced = true;
            }
            _window.width = width;
            _window.height = height;

            GUISkin prevSkin = GUI.skin;
            GUI.skin = _gui.Skin;
            GUI.depth = -1000;
            _window = GUILayout.Window(WindowId, _window, DrawWindow, GUIContent.none, _gui.Window, GUILayout.Width(width), GUILayout.Height(height));
            _window.x = Mathf.Clamp(_window.x, 0f, Mathf.Max(0f, Screen.width - _window.width));
            _window.y = Mathf.Clamp(_window.y, 0f, Mathf.Max(0f, Screen.height - _window.height));
            GUI.skin = prevSkin;

            if (_deferred.Count > 0)
            {
                foreach (Action<FrameBoostSettings> change in _deferred)
                    change(FrameBoostRuntime.Settings);
                _deferred.Clear();
            }
            if (_dirty)
            {
                _dirty = false;
                FrameBoostRuntime.Apply();
            }
        }

        bool HandleKey(Event e)
        {
            EventModifiers mods = e.modifiers & HotkeyModifiers; // F-keys also set EventModifiers.FunctionKey, ignore that
            if (_capture != Bind.None)
            {
                if (IsModifierKey(e.keyCode))
                    return false;
                if (e.keyCode != KeyCode.Escape)
                    SetBinding(_capture, e.keyCode, mods);
                _capture = Bind.None;
                return true;
            }
            if (e.keyCode == toggleKey && mods == (toggleModifiers & HotkeyModifiers))
            {
                Visible = !_visible;
                return true;
            }
            if (_naming)
                return false;
            if (e.keyCode == nextPresetKey && mods == (nextPresetModifiers & HotkeyModifiers))
            {
                CyclePreset(1);
                return true;
            }
            if (e.keyCode == previousPresetKey && mods == (previousPresetModifiers & HotkeyModifiers))
            {
                CyclePreset(-1);
                return true;
            }
            return false;
        }

        void CyclePreset(int step)
        {
            _confirmDelete = false;
            FrameBoostPresets.Cycle(step);
        }

        void DrawWindow(int id)
        {
            FrameBoostGui g = _gui;
            NativeCaps caps = FrameBoostRuntime.Caps;

            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical();
            GUILayout.Label("FrameBoost", g.Title);
            GUILayout.Label(Application.platform == RuntimePlatform.WebGLPlayer ? "for the web" : "DLSS  ·  FSR  ·  Frame Generation  ·  Reflex", g.Subtitle);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("×", g.CloseButton, GUILayout.Width(g.Px(32)), GUILayout.Height(g.Px(32))))
                _deferred.Add(_ => Visible = false);
            GUILayout.EndHorizontal();
            GUILayout.Space(g.Px(4));

            int tab = g.Tabs(_tab, s_tabs);
            if (tab != _tab)
                _deferred.Add(_ => { _tab = tab; _capture = Bind.None; _confirmDelete = false; });
            GUILayout.Space(g.Px(6));

            if (_tab == 2)
            {
                DrawLog(caps);
            }
            else
            {
                _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUI.skin.horizontalScrollbar, GUI.skin.verticalScrollbar, GUIStyle.none);
                if (!FrameBoostRuntime.NativeReady && !FrameBoostRuntime.OnWeb)
                    DrawNotReady(caps);
                bool nothingToShow = Application.platform == RuntimePlatform.WebGLPlayer && !FrameBoostRuntime.OnWeb;
                switch (nothingToShow ? -1 : _tab)
                {
                    case 0: DrawHome(caps); break;
                    case 1: DrawStatistics(caps); break;
                    default: DrawSettings(caps); break;
                }
                GUILayout.Space(g.Px(8));
                GUILayout.EndScrollView();
            }

            GUILayout.Label($"{HotkeyName(toggleKey, toggleModifiers)} to close  ·  settings are saved automatically", g.SmallDim);

            GUI.DragWindow(new Rect(0, 0, 10000, g.Px(56)));
        }

        void DrawStatus(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            GUILayout.BeginVertical(g.CardStyle);
            GUILayout.BeginHorizontal();

            GUILayout.BeginVertical(GUILayout.Width(g.Px(130)));
            GUILayout.BeginHorizontal();
            GUILayout.Label(_fps > 0f ? _fps.ToString("0") : "-", g.Big);
            GUILayout.Label("fps", g.BigUnit, GUILayout.Height(g.Px(44)));
            GUILayout.EndHorizontal();
            GUILayout.Label(_ms > 0f ? $"{_ms:0.0} ms rendered" : "", g.SmallDim);
            GUILayout.EndVertical();

            GUILayout.FlexibleSpace();
            GUILayout.BeginVertical();
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            Upscaler up = FrameBoostRuntime.EffectiveUpscaler;
            bool upscaling = _camera != null && _camera.IsUpscaling;
            if (up == Upscaler.DLSS)
                g.Badge(upscaling ? $"DLSS · {QualityName(Upscaler.DLSS, FrameBoostRuntime.Settings.quality)}" : "DLSS · idle", FrameBoostGui.Nvidia);
            else if (up == Upscaler.STP)
                g.Badge(upscaling ? $"STP · {QualityName(up, FrameBoostRuntime.Settings.quality)}" : "STP · idle", FrameBoostGui.Accent);
            else if (up == Upscaler.FSR)
                g.Badge(upscaling ? $"FSR · {QualityName(Upscaler.FSR, FrameBoostRuntime.Settings.quality)}" : "FSR · idle", FrameBoostGui.Amd);
            else
                g.Badge("NATIVE", FrameBoostGui.TextDim);
            GUILayout.Space(g.Px(4));
            if (FrameBoostRuntime.EffectiveFrameGeneration)
            {
                bool dlssg = FrameBoostRuntime.DlssgAvailable;
                string mult = dlssg ? $"{Mathf.Min(FrameBoostRuntime.Settings.frameGenMultiplier, FrameBoostRuntime.MaxFrameGenMultiplier)}×" : "2×";
                g.Badge($"FG {mult}", dlssg ? FrameBoostGui.Nvidia : FrameBoostGui.Amd);
                GUILayout.Space(g.Px(4));
            }
            if (FrameBoostRuntime.ReflexAvailable && FrameBoostRuntime.Settings.reflex != ReflexMode.Off)
                g.Badge(FrameBoostRuntime.Settings.reflex == ReflexMode.Boost ? "REFLEX+BOOST" : "REFLEX", FrameBoostGui.Nvidia);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (_camera != null && _camera.isActiveAndEnabled && _camera.DisplaySize.x > 0)
            {
                Vector2Int r = _camera.RenderSize, d = _camera.DisplaySize;
                float pixels = (float)r.x * r.y / Mathf.Max(1f, (float)d.x * d.y);
                GUILayout.Label(upscaling ? $"{r.x}×{r.y} to {d.x}×{d.y}  ({pixels:P0} pixels)" : $"{d.x}×{d.y} native", g.SmallDim);
            }
            else
            {
                GUILayout.Label("No active FrameBoost Camera", g.SmallDim);
            }
            GUILayout.EndHorizontal();
            if (FrameBoostRuntime.EffectiveFrameGeneration)
            {
                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                GUILayout.Label(caps.fgPresenting != 0 ? "generated frames are on the screen" : "Frame Generation is on, but nothing is on the screen yet",
                    caps.fgPresenting != 0 ? g.Small : g.SmallDim);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            Rect graphRect = GUILayoutUtility.GetRect(0, g.Px(40), GUILayout.ExpandWidth(true), GUILayout.Height(g.Px(40)));
            DrawGraph(graphRect);
            GUILayout.EndVertical();
        }

        // structSize is 0 if the plugin was never loaded
        void DrawNotReady(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            GUILayout.BeginVertical(g.CardStyle);
            GUILayout.Label("Not active", g.Label);
            string why;
            if (Application.platform == RuntimePlatform.WebGLPlayer)
                why = "This browser has no WebGPU, so you see the normal picture of the game.";
            else if (!FrameBoostRuntime.OnWindows)
                why = "FrameBoost only works on 64-bit Windows. In the Editor, the build target has to be Windows too.";
            else if (caps.structSize == 0)
                why = "GfxPluginFrameBoost.dll was not loaded. Click the file in Unity: it needs Windows x86_64 and \"Load on startup\".";
            else if (caps.isD3D12 == 0)
                why = "The game doesn't run on Direct3D 12. Put Direct3D12 first in Player Settings > Other Settings > Graphics APIs for Windows.";
            else
                why = "The plugin is still starting.";
            g.NoteText(why, FrameBoostGui.Warn);
            GUILayout.EndVertical();
        }

        void DrawHome(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            Upscaler effective = FrameBoostRuntime.EffectiveUpscaler;
            Color upAccent = effective == Upscaler.DLSS ? FrameBoostGui.Nvidia : effective == Upscaler.FSR ? FrameBoostGui.Amd : FrameBoostGui.Accent;

            DrawPresetBar();
            g.Section("Effects");

            bool upOn = s.autoUpscaler || s.upscaler != Upscaler.Off;
            bool hasCamera = _camera != null && _camera.isActiveAndEnabled;
            string upSummary = !upOn ? "off" : effective == Upscaler.Off ? "not available" : !hasCamera ? "no camera uses FrameBoost"
                : $"{UpscalerName(effective)} · {QualityName(effective, s.quality)}";
            if (Row(0, "Upscaling", upSummary, upOn, true, upAccent,
                    st => { if (upOn) { st.autoUpscaler = false; st.upscaler = Upscaler.Off; } else st.autoUpscaler = true; }, true))
                Body(() => DrawUpscaling(caps));

            if (!FrameBoostRuntime.OnWeb)
                DrawWindowsRows(caps, s, effective);

            bool reflex = FrameBoostRuntime.ReflexAvailable;
            bool rxOn = s.reflex != ReflexMode.Off;
            string rxWhy = FrameBoostRules.WhyNot(nameof(s.reflex), s, FrameBoostRuntime.DlssgAvailable);
            bool web = FrameBoostRuntime.OnWeb;
            string rxSummary = web ? s.frameLimitFps > 0f ? "on" : "off" : !reflex ? "no Reflex" : !rxOn ? "Reflex off" : s.reflex == ReflexMode.Boost ? "On + Boost" : "On";
            if (s.frameLimitFps > 0f)
                rxSummary += $" · {s.frameLimitFps:0} fps";
            if (Row(3, web ? "Frame limit" : "Reflex + frame limit", rxSummary, web ? s.frameLimitFps > 0f : rxOn, reflex && (!rxOn || rxWhy == null),
                    FrameBoostGui.Nvidia,
                    st => st.reflex = rxOn ? ReflexMode.Off : ReflexMode.On, false))
                Body(() => DrawLatency(caps));

            bool rays = FrameBoostRuntime.RayTracingAvailable;
            bool rtOn = s.pathTracing || s.rayShadows || s.rayAmbientOcclusion || s.rayGlobalIllumination || s.rayReflections;
            string rtSummary = !rays ? "not available" : !rtOn ? "off" : s.pathTracing ? "path tracing" : !FrameBoostRuntime.RayEffectsAvailable
                ? "not in this build"
                : string.Join(", ", new[] { s.rayShadows ? "shadows" : null, s.rayGlobalIllumination ? "bounce light" : s.rayAmbientOcclusion
                    ? "occlusion" : null,
                    s.rayReflections ? "reflections" : null }.Where(t => t != null));
            if (Row(4, "Ray tracing", rtSummary, rtOn, rays, FrameBoostGui.Accent, st =>
                {
                    bool effects = !rtOn && FrameBoostRuntime.RayEffectsAvailable;
                    st.rayShadows = st.rayGlobalIllumination = st.rayReflections = effects;
                    st.rayAmbientOcclusion = false;
                    st.pathTracing = !rtOn && !effects;
                }, true))
                Body(() => DrawRayTracing(caps));
        }

        void DrawWindowsRows(NativeCaps caps, FrameBoostSettings s, Upscaler effective)
        {
            bool d5Avail = FrameBoostRuntime.Dlss5Available;
            bool d5On = s.dlss5;
            string d5Summary = !d5Avail ? "not available" : !d5On ? "off" : effective == Upscaler.Off ? "needs an upscaler"
                : caps.dlssNrAmdState == 1 ? "preparing" : "active";
            if (Row(1, "DLSS 5 (experimental)", d5Summary, d5On, d5Avail && effective != Upscaler.Off,
                    FrameBoostRuntime.Dlss5OnAmd ? FrameBoostGui.Amd : FrameBoostGui.Nvidia,
                    st => st.dlss5 = !d5On, true))
                Body(() => DrawDlss5(caps));

            bool dlssg = FrameBoostRuntime.DlssgAvailable, fsrfg = FrameBoostRuntime.FsrFrameGenAvailable;
            bool fgOn = s.frameGeneration;
            string fgWhy = FrameBoostRules.WhyNot(nameof(s.frameGeneration), s, dlssg);
            string fgSummary;
            if (!dlssg && !fsrfg)
                fgSummary = "not available";
            else if (!fgOn)
                fgSummary = fgWhy == null ? "off" : "off · switch Reflex on first";
            else if (dlssg)
                fgSummary = s.frameGenDynamic ? "DLSS · dynamic" : $"DLSS · {Mathf.Clamp(s.frameGenMultiplier, 2, FrameBoostRuntime.MaxFrameGenMultiplier)}×";
            else
                fgSummary = "FSR · 2×";
            if (fgOn && (dlssg || fsrfg) && !FrameBoostRuntime.GameplayFrames)
                fgSummary += " · paused";
            if (Row(2, "Frame Generation", fgSummary, fgOn, (dlssg || fsrfg) && (fgOn || fgWhy == null), dlssg ? FrameBoostGui.Nvidia : FrameBoostGui.Amd,
                    st => st.frameGeneration = !fgOn, false))
                Body(() => DrawFrameGeneration(caps));
        }

        bool Row(int index, string name, string summary, bool on, bool canToggle, Color accent, Action<FrameBoostSettings> toggle, bool resetHistory)
        {
            _gui.EffectRow(name, summary, on, canToggle, _expanded[index], accent, out bool toggled, out bool expand);
            if (toggled)
                Defer(toggle, resetHistory);
            if (expand)
                _deferred.Add(_ => _expanded[index] = !_expanded[index]);
            return _expanded[index];
        }

        void Body(Action draw)
        {
            GUILayout.BeginVertical(_gui.CardStyle);
            draw();
            GUILayout.EndVertical();
        }

        void DrawPresetBar()
        {
            FrameBoostGui g = _gui;
            IReadOnlyList<string> names = FrameBoostPresets.Names;
            string active = FrameBoostPresets.Active;
            bool prevEnabled = GUI.enabled;

            GUILayout.BeginVertical(g.CardStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Preset", g.LabelDim, GUILayout.Width(g.Px(56)), GUILayout.Height(g.Px(30)));
            if (_naming)
            {
                Event ev = Event.current;
                if (ev.type == EventType.KeyDown && (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter))
                {
                    CommitName();
                    ev.Use();
                }
                else if (ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape)
                {
                    _deferred.Add(_ => _naming = false);
                    ev.Use();
                }
                GUI.SetNextControlName(NameField);
                _newName = GUILayout.TextField(_newName ?? "", 40, g.Field, GUILayout.ExpandWidth(true));
                if (_focusName && Event.current.type == EventType.Repaint)
                {
                    GUI.FocusControl(NameField);
                    _focusName = false;
                }
                GUILayout.Space(g.Px(6));
                GUI.enabled = prevEnabled && !string.IsNullOrWhiteSpace(_newName);
                if (g.Button("OK", 56))
                    CommitName();
                GUI.enabled = prevEnabled;
                GUILayout.Space(g.Px(6));
                if (g.Button("Cancel", 72))
                    _deferred.Add(_ => _naming = false);
            }
            else
            {
                GUI.enabled = prevEnabled && names.Count > 0;
                if (g.Button("<", 30))
                    _deferred.Add(_ => CyclePreset(-1));
                string shown = active == null ? "(none)" : FrameBoostPresets.IsModified ? active + " *" : active;
                GUILayout.Label(shown, active == null ? g.TabText : g.TabTextOn, GUILayout.ExpandWidth(true), GUILayout.Height(g.Px(30)));
                if (g.Button(">", 30))
                    _deferred.Add(_ => CyclePreset(1));
                GUI.enabled = prevEnabled;
            }
            GUILayout.EndHorizontal();

            if (!_naming)
            {
                GUILayout.BeginHorizontal();
                GUI.enabled = prevEnabled && active != null;
                if (g.Button("Save"))
                    _deferred.Add(_ => FrameBoostPresets.Save(active));
                GUI.enabled = prevEnabled;
                GUILayout.Space(g.Px(6));
                if (g.Button("Save as..."))
                    _deferred.Add(_ => { _naming = true; _focusName = true; _newName = SuggestName(); _confirmDelete = false; });
                GUILayout.Space(g.Px(6));
                GUI.enabled = prevEnabled && active != null;
                if (g.Button(_confirmDelete ? "Click again to delete" : "Delete"))
                    _deferred.Add(_ => { if (_confirmDelete) FrameBoostPresets.Delete(active); _confirmDelete = !_confirmDelete; });
                GUI.enabled = prevEnabled;
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                string next = nextPresetKey == KeyCode.None ? "" : $" {HotkeyName(nextPresetKey, nextPresetModifiers)} loads the next preset.";
                g.NoteText(names.Count == 0
                    ? "Save as... saves your settings under a name." + next
                    : "* = something is different from the saved preset." + next);
            }
            GUILayout.EndVertical();
        }

        void CommitName()
        {
            string name = _newName;
            _deferred.Add(_ =>
            {
                if (!string.IsNullOrWhiteSpace(name))
                    FrameBoostPresets.Save(name);
                _naming = false;
            });
        }

        static string SuggestName()
        {
            for (int i = 1; ; i++)
            {
                string n = $"Preset {i}";
                if (!Contains(FrameBoostPresets.Names, n))
                    return n;
            }
        }

        static bool Contains(IReadOnlyList<string> list, string value)
        {
            foreach (string v in list)
                if (v == value)
                    return true;
            return false;
        }

        void DrawUpscaling(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            Upscaler effective = FrameBoostRuntime.EffectiveUpscaler;

            g.Section("Upscaler");
            if (FrameBoostRuntime.OnWeb)
            {
                bool off = effective == Upscaler.Off;
                if (g.Segmented(off ? 1 : 0, new[] { "On", "Off" }) == 0 == off)
                    Defer(st => { st.autoUpscaler = off; st.upscaler = Upscaler.Off; }, true);
                g.NoteText("Draws a smaller picture and makes it big again with STP from Unity. DLSS and FSR can't run in a browser.");
            }
            else
                DrawUpscalerChoice(caps, s, effective);

            if (effective != Upscaler.Off)
                DrawQuality(s, effective);
        }

        void DrawUpscalerChoice(NativeCaps caps, FrameBoostSettings s, Upscaler effective)
        {
            FrameBoostGui g = _gui;
            int sel = s.autoUpscaler ? 0 : s.upscaler == Upscaler.DLSS ? 1 : s.upscaler == Upscaler.FSR ? 2 : 3;
            int newSel = g.Segmented(sel, new[] { "Auto", "DLSS", "FSR", "Off" },
                new[] { true, FrameBoostRuntime.DlssAvailable, FrameBoostRuntime.FsrAvailable, true },
                effective == Upscaler.DLSS ? FrameBoostGui.Nvidia : effective == Upscaler.FSR ? FrameBoostGui.Amd : FrameBoostGui.Accent);
            if (newSel != sel)
            {
                Defer(st => { st.autoUpscaler = newSel == 0; if (newSel > 0) st.upscaler = newSel == 1 ? Upscaler.DLSS : newSel == 2
                    ? Upscaler.FSR : Upscaler.Off; }, true);
            }
            if (s.autoUpscaler)
                g.NoteText($"Auto takes DLSS on NVIDIA RTX cards and FSR on all others. Now: <b>{UpscalerName(effective)}</b>.");
            if (!FrameBoostRuntime.DlssAvailable)
                g.NoteText("No DLSS: " + DlssReason(caps), FrameBoostGui.TextDim);
            if (!FrameBoostRuntime.FsrAvailable)
                g.NoteText("No FSR: AMD's files are missing or damaged. The Log tab says more.", FrameBoostGui.TextDim);
        }

        void DrawQuality(FrameBoostSettings s, Upscaler effective)
        {
            FrameBoostGui g = _gui;
            g.Section(UpscalerName(effective) + " mode");
            string[] names = new string[5];
            for (int i = 0; i < 5; i++)
                names[i] = QualityName(effective, (UpscaleQuality)i);
            int q = g.Segmented((int)s.quality, names, null,
                effective == Upscaler.DLSS ? FrameBoostGui.Nvidia : effective == Upscaler.FSR ? FrameBoostGui.Amd : FrameBoostGui.Accent);
            if (q != (int)s.quality)
            {
                Defer(st => { st.quality = (UpscaleQuality)q; }, true);
            }
            g.NoteText(QualityHint(effective, s.quality));

            if (effective == Upscaler.DLSS)
            {
                g.Section("DLSS model");
                int p = PresetIndex(s.dlssPreset);
                int np = g.Segmented(p, new[] { "Default", "J", "K", "L", "M" }, null, FrameBoostGui.Nvidia);
                if (np != p)
                {
                    // J to M are the numbers 10 to 13
                    Defer(st => { st.dlssPreset = np == 0 ? DLSSPreset.Default : (DLSSPreset)(9 + np); }, true);
                }
                g.NoteText(PresetHint(s.dlssPreset));
            }

            GUILayout.Space(g.Px(6));
            float sharp = g.Slider("Sharpness", s.fsrSharpness, 0f, 1f, v => v <= 0f ? "off" : v.ToString("0.00"), true, 0.01f);
            if (!Mathf.Approximately(sharp, s.fsrSharpness))
            {
                Defer(st => { st.fsrSharpness = sharp; }, false);
            }

            GUILayout.Space(g.Px(6));
            bool mip = g.Switch("Sharp textures", s.applyMipBias, true, "Keeps textures sharp while upscaling (mip bias).");
            if (mip != s.applyMipBias)
            {
                Defer(st => { st.applyMipBias = mip; }, false);
            }
        }

        void DrawDlss5(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            GUILayout.BeginHorizontal();
            GUILayout.Label("DLSS 5", g.Label);
            GUILayout.FlexibleSpace();
            if (FrameBoostRuntime.Dlss5Available)
                g.Badge(!s.dlss5 || FrameBoostRuntime.EffectiveUpscaler == Upscaler.Off ? "READY" : caps.dlssNrAmdState == 1 ? "PREPARING" : "ACTIVE",
                    FrameBoostRuntime.Dlss5OnAmd ? FrameBoostGui.Amd : FrameBoostGui.Nvidia);
            else
                g.Badge("NOT AVAILABLE", FrameBoostGui.TextDim);
            GUILayout.EndHorizontal();
            string amd = caps.DlssNrAmdText;
            string status = amd != "" ? amd : caps.dlssNrSupport == 0 && caps.dlssNrEvaluations == 0
                ? $"ready ({Or(caps.DlssNrVersion, "unknown")})"
                : caps.dlssNrBridge == 0 ? "nvngx_dlssnr.dll is not in this build"
                : caps.vendorId != 0x10DE ? "this graphics card can't run it"
                : caps.dlssNrEvaluations == 0 ? "ready, needs DLSS or FSR"
                : $"last result 0x{caps.dlssNrLastResult:X8}{(caps.dlssNrLastResult == 1 ? " (ok)" : " (failed)")} · {caps.dlssNrEvaluations} calls";
            bool bad = amd != "" ? caps.dlssNrAmdState == 0 : caps.dlssNrEvaluations > 0 && caps.dlssNrLastResult != 1;
            g.InfoRow("Status", status, bad ? FrameBoostGui.Bad : (Color?)null);
            g.NoteText(amd == "" ? "Experimental. Runs after DLSS or FSR. Needs your own nvngx_dlssnr.dll."
                : "Needs a Radeon RX 9000 and was never tested on one. If it doesn't run, %LOCALAPPDATA%\\FrameBoost\\dlss5_amd.txt says why.");

            // NVIDIA doesn't say which values are allowed, so these limits are ours.
            bool on = FrameBoostRuntime.Dlss5Available;
            float intensity = g.Slider("Intensity", s.dlss5Intensity, 0f, 2f, v => v.ToString("0.00"), on, 0.05f);
            if (!Mathf.Approximately(intensity, s.dlss5Intensity))
                Defer(st => { st.dlss5Intensity = intensity; }, false);
            float style = g.Slider("Style", s.dlss5Style, -1f, 8f, v => v < 0f ? "default" : v.ToString("0"), on, 1f);
            if (Mathf.RoundToInt(style) != s.dlss5Style)
                Defer(st => { st.dlss5Style = Mathf.RoundToInt(style); }, false);
            float ls = g.Slider("Local structure", s.dlss5LocalStructure, -0.05f, 4f, v => v < 0f ? "default" : v.ToString("0.00"), on, 0.05f);
            if (!Mathf.Approximately(ls, s.dlss5LocalStructure))
                Defer(st => { st.dlss5LocalStructure = ls; }, false);
            float lt = g.Slider("Local tone", s.dlss5LocalTone, -0.05f, 4f, v => v < 0f ? "default" : v.ToString("0.00"), on, 0.05f);
            if (!Mathf.Approximately(lt, s.dlss5LocalTone))
                Defer(st => { st.dlss5LocalTone = lt; }, false);
            float sk = g.Slider("Skin structure", s.dlss5SkinStructure, -0.05f, 4f, v => v < 0f ? "same as local structure" : v.ToString("0.00"), on, 0.05f);
            if (!Mathf.Approximately(sk, s.dlss5SkinStructure))
                Defer(st => { st.dlss5SkinStructure = sk; }, false);
            bool nvidiaOnly = on && amd == "";
            float preset = g.Slider("Preset (restart)", s.dlss5Preset, 0f, 8f, v => v.ToString("0"), nvidiaOnly, 1f);
            if (Mathf.RoundToInt(preset) != s.dlss5Preset)
                Defer(st => { st.dlss5Preset = Mathf.RoundToInt(preset); }, false);
            float passes = g.Slider("Passes", s.dlss5Passes, 1f, 10f, v => v.ToString("0"), on, 1f);
            if (Mathf.RoundToInt(passes) != s.dlss5Passes)
                Defer(st => { st.dlss5Passes = Mathf.RoundToInt(passes); }, false);
            float gt = g.Slider("Global tone", s.dlss5GlobalTone, -0.05f, 2f, v => v < 0f ? "default" : v.ToString("0.00"), nvidiaOnly, 0.05f);
            if (!Mathf.Approximately(gt, s.dlss5GlobalTone))
                Defer(st => { st.dlss5GlobalTone = gt; }, false);
            float am = g.Slider("Auto mask", s.dlss5AutoMask, -1f, 1f, v => v < 0f ? "default" : v < 0.5f ? "off" : "on", on, 1f);
            if (Mathf.RoundToInt(am) != s.dlss5AutoMask)
                Defer(st => { st.dlss5AutoMask = Mathf.RoundToInt(am); }, false);
        }

        bool _fineTuning;

        void DrawRayTracing(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            bool rays = FrameBoostRuntime.RayTracingAvailable, effects = FrameBoostRuntime.RayEffectsAvailable;
            if (!rays && FrameBoostRuntime.OnWeb)
                g.NoteText("Not in this build.", FrameBoostGui.TextDim);
            else if (!rays)
                g.NoteText("Needs Direct3D 12 and a graphics card with ray tracing: NVIDIA RTX, AMD RX 6000 or newer.", FrameBoostGui.TextDim);
            else if (!effects)
                g.NoteText("Only path tracing is in this build. For the other effects, switch on Ray tracing in Unity: Tools > FrameBoost > Setup.", FrameBoostGui.Warn);

            // If something is in the way, the switch looks off and a text says why. The saved value doesn't change.
            void Effect(string field, string label, bool on, bool can, string hint, Action<FrameBoostSettings, bool> set)
            {
                string why = can ? FrameBoostRules.WhyNot(field, s) : null;
                on &= why == null;
                bool now = g.Switch(label, on, can && why == null, why ?? hint);
                if (now != on)
                    Defer(st => set(st, now), true);
                GUILayout.Space(g.Px(4));
            }
            void Slide(string field, string label, float value, float min, float max, Func<float, string> format, bool can, float step,
                Action<FrameBoostSettings, float> set)
            {
                string why = can ? FrameBoostRules.WhyNot(field, s) : null;
                float now = g.Slider(label, value, min, max, why == null ? format : _ => why, can && why == null, step);
                if (!Mathf.Approximately(now, value))
                    Defer(st => set(st, now), false);
            }
            Effect(nameof(s.rayShadows), "Shadows", s.rayShadows, effects, "Of the main light. Sharp at the object, softer further away.",
                (st, v) => st.rayShadows = v);
            Effect(nameof(s.rayGlobalIllumination), "Bounce light", s.rayGlobalIllumination, effects,
                "Light that comes back from walls and floors. Replaces baked light on solid objects.", (st, v) => st.rayGlobalIllumination = v);
            Effect(nameof(s.rayAmbientOcclusion), "Ambient occlusion", s.rayAmbientOcclusion, effects, "Darker corners.",
                (st, v) => st.rayAmbientOcclusion = v);
            Effect(nameof(s.rayReflections), "Reflections", s.rayReflections, effects, "Also of things outside the picture.", (st, v) => st.rayReflections = v);
            Effect(nameof(s.pathTracing), "Path tracing", s.pathTracing, rays,
                "All light of solid objects, instead of the four above. It looks best.", (st, v) => st.pathTracing = v);
            Effect(nameof(s.rayGlass), "Glass", s.rayGlass, rays, "Glass bends what is behind it. Only for materials that the game made for it.",
                (st, v) => st.rayGlass = v);
            Effect(nameof(s.rayFocusedLight), "Focused light", s.rayFocusedLight, rays,
                "Bright spots behind glass balls and lenses, where the game asks for it.", (st, v) => st.rayFocusedLight = v);

            GUILayout.Space(g.Px(6));
            bool any = rays && (s.pathTracing || s.rayGlobalIllumination || s.rayReflections);
            int quality = Array.FindIndex(new[] { 0, 1, 2, 3 },
                i => { FrameBoostSettings t = s.Clone(); t.SetRayQuality((RayQuality)i); return t.rayFast == s.rayFast
                && t.rayBounces == s.rayBounces && t.rayCount == s.rayCount; });
            GUILayout.Label("Ray quality", g.Label);
            int wanted = g.Segmented(quality, Enum.GetNames(typeof(RayQuality)), any ? null : new bool[4]);
            if (wanted != quality)
                Defer(st => st.SetRayQuality((RayQuality)wanted), false);
            g.NoteText("Sets Fast rays, Bounces and Rays per pixel together. Fast is for weaker cards, Ultra for pictures.");
            GUILayout.Space(g.Px(6));
            Slide(nameof(s.rayCount), "Rays per pixel", s.rayCount, 1f, 8f, v => v.ToString("0"), rays, 1f, (st, v) => st.rayCount = Mathf.RoundToInt(v));
            Slide(nameof(s.rayBounces), "Bounces", s.rayBounces, 1f, 8f, v => v.ToString("0"), rays, 1f, (st, v) => st.rayBounces = Mathf.RoundToInt(v));
            Slide(nameof(s.raySunSize), "Sun size", s.raySunSize, 0f, 5f, v => v <= 0f ? "hard shadows" : v.ToString("0.0") + "°", rays, 0.1f,
                (st, v) => st.raySunSize = v);
            Slide(nameof(s.rayOcclusionRadius), "Occlusion radius", s.rayOcclusionRadius, 0.1f, 10f, v => v.ToString("0.0") + " m", effects, 0.1f,
                (st, v) => st.rayOcclusionRadius = v);

            Slide(nameof(s.rayLimit), "Rays up to", s.rayLimit, 0f, 1000f, v => v <= 0f ? "everywhere" : v.ToString("0") + " m", rays, 5f,
                (st, v) => st.rayLimit = v);
            g.NoteText("Everything further away is the normal picture without rays. Saves time in wide places.");

            GUILayout.Space(g.Px(6));
            if (g.Button(_fineTuning ? "Hide fine tuning" : "Fine tuning"))
                _deferred.Add(_ => _fineTuning = !_fineTuning);
            GUILayout.Space(g.Px(6));
            if (_fineTuning)
            {
                Effect(nameof(s.rayFast), "Fast rays", s.rayFast, rays,
                    "Path tracing takes about half the time, but has more noise. Switches the AI noise filters off.", (st, v) => st.rayFast = v);
                Effect(nameof(s.raySolidLeaves), "Solid leaves", s.raySolidLeaves, rays,
                    "Faster with many leaves, fences and grass. A little darker around them.", (st, v) => st.raySolidLeaves = v);
                Effect(nameof(s.rayKnownLight), "Reuse known light", s.rayKnownLight, rays,
                    "Fewer shadow rays, more noise. Saves almost no time.", (st, v) => st.rayKnownLight = v);
                Slide(nameof(s.rayDistance), "Bounce up to", s.rayDistance, 0f, 1000f, v => v <= 0f ? "everywhere" : v.ToString("0") + " m", rays,
                    5f, (st, v) => st.rayDistance = v);
                Slide(nameof(s.rayLength), "Ray length", s.rayLength, 0f, 1000f, v => v <= 0f ? "no limit" : v.ToString("0") + " m", rays, 5f,
                    (st, v) => st.rayLength = v);
                Slide(nameof(s.rayMinSmoothness), "Reflections from", s.rayMinSmoothness, 0f, 1f, v => "smoothness " + v.ToString("0.00"),
                    effects, 0.05f, (st, v) => st.rayMinSmoothness = v);
                Slide(nameof(s.rayFocusedLightRays), "Focused light rays", s.rayFocusedLightRays, 128f, 1024f, v => v.ToString("0") + "²", rays,
                    128f, (st, v) => st.rayFocusedLightRays = Mathf.RoundToInt(v));
                g.NoteText("Bounce up to: things further away get the light of the sky instead of bounce light. Ray length: a longer ray counts as sky. It changes the look and saves almost no time.");
                GUILayout.Space(g.Px(6));
            }
            if (FrameBoostRuntime.OnWeb)
                return;
            if (caps.vendorId != 0x10DE)
            {
                bool amd = FrameBoostRuntime.RayRegenerationAvailable;
                Effect(nameof(s.rayRegeneration), "FSR Ray Regeneration", s.rayRegeneration, amd, !amd ? "Not available: needs a Radeon RX 9000."
                    : "Experimental: AMD's AI removes the noise. Not tested on a real card yet.", (st, v) => st.rayRegeneration = v);
                return;
            }
            bool can = FrameBoostRuntime.RayReconstructionAvailable;
            Effect(nameof(s.rayReconstruction), "DLSS Ray Reconstruction", s.rayReconstruction, can,
                can ? "NVIDIA's AI removes the noise, together with DLSS." : "Not available: " + Support(caps.dlssRrSupport, "") + ".", (st, v)
                    => st.rayReconstruction = v);
        }

        void DrawFrameGeneration(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            bool dlssg = FrameBoostRuntime.DlssgAvailable;
            bool fsrfg = FrameBoostRuntime.FsrFrameGenAvailable;
            Color accent = dlssg ? FrameBoostGui.Nvidia : FrameBoostGui.Amd;

            GUILayout.BeginHorizontal();
            GUILayout.Label(dlssg ? "DLSS Frame Generation" : fsrfg ? "FSR Frame Generation" : "Frame Generation", g.Label);
            GUILayout.FlexibleSpace();
            if (dlssg || fsrfg)
                g.Badge(FrameBoostRuntime.EffectiveFrameGeneration ? (caps.fgPresenting != 0 ? "PRESENTING" : "ON") : "OFF",
                    FrameBoostRuntime.EffectiveFrameGeneration ? accent : FrameBoostGui.TextDim);
            else
                g.Badge("NOT AVAILABLE", FrameBoostGui.TextDim);
            GUILayout.EndHorizontal();
            if (!dlssg && !fsrfg)
                g.NoteText(FrameGenReason(caps), FrameBoostGui.Warn);
            if (!FrameBoostRuntime.GameplayFrames)
                g.NoteText("The game has paused it (FrameBoostRuntime.GameplayFrames is false).", FrameBoostGui.TextDim);

            if (dlssg)
            {
                int max = FrameBoostRuntime.MaxFrameGenMultiplier;
                g.Section("Multiplier");
                string[] opts = new string[Mathf.Max(1, max - 1)];
                for (int i = 0; i < opts.Length; i++)
                    opts[i] = $"{i + 2}×";
                int cur = Mathf.Clamp(s.frameGenMultiplier, 2, max) - 2;
                string why = caps.dlssgDynamicSupported != 0 ? FrameBoostRules.WhyNot(nameof(s.frameGenMultiplier), s) : null;
                bool[] free = new bool[opts.Length];
                Array.Fill(free, why == null);
                int ns = g.Segmented(cur, opts, free, FrameBoostGui.Nvidia);
                if (why != null)
                    g.NoteText(why);
                if (ns != cur)
                {
                    Defer(st => { st.frameGenMultiplier = ns + 2; }, false);
                }
                g.NoteText(max > 2
                    ? $"Your card can add up to {max - 1} frames to each real one."
                    : "Your card can only do 2×. More needs a newer card.");

                if (caps.dlssgDynamicSupported != 0)
                {
                    GUILayout.Space(g.Px(6));
                    bool dyn = g.Switch("Dynamic Multiplier", s.frameGenDynamic, true,
                        "DLSS changes the multiplier all the time to reach the target.", FrameBoostGui.Nvidia);
                    if (dyn != s.frameGenDynamic)
                    {
                        Defer(st => { st.frameGenDynamic = dyn; }, false);
                    }
                    if (s.frameGenDynamic)
                    {
                        string targetWhy = FrameBoostRules.WhyNot(nameof(s.frameGenDynamicTargetFps), s);
                        float target = g.Slider("Target", s.frameGenDynamicTargetFps, 0f, 480f,
                            v => targetWhy ?? (v <= 0f ? "same as the display" : $"{v:0} fps"), targetWhy == null, 1f);
                        if (!Mathf.Approximately(target, s.frameGenDynamicTargetFps))
                        {
                            Defer(st => { st.frameGenDynamicTargetFps = target; }, false);
                        }
                    }
                }

                if (caps.dlssgStatus != 0)
                    g.NoteText("DLSS says: " + DlssgStatusText(caps.dlssgStatus), FrameBoostGui.Warn);
            }
            else if (fsrfg)
            {
                g.NoteText("FSR adds one frame to each real one (2×).");
            }

            g.Section("At the next start of the game");
            int provider = (int)FrameBoostRuntime.PendingProvider;
            int np = g.Segmented(provider, new[] { "Off", "Auto", "DLSS FG", "FSR FG" }, null, FrameBoostGui.Accent);
            if (np != provider)
                _deferred.Add(_ => FrameBoostRuntime.SetStartupProvider((FrameGenProvider)np));
            GUILayout.BeginHorizontal();
            g.NoteText("This only changes when the game starts again. Presets don't change it.");
            if (FrameBoostRuntime.RestartRequired)
                g.Badge("RESTART REQUIRED", FrameBoostGui.Warn);
            GUILayout.EndHorizontal();
            g.NoteText("DLSS Frame Generation needs Windows 10 version 2004 or newer, and in the graphics settings of Windows " +
                       "\"Hardware-accelerated GPU scheduling\" has to be on.");
        }

        void DrawLatency(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            bool reflex = FrameBoostRuntime.ReflexAvailable;

            if (!FrameBoostRuntime.OnWeb)
                DrawReflex(s, reflex);

            g.Section("Frame rate limit");
            int idx = Array.IndexOf(s_frameLimits, s.frameLimitFps);
            string[] labels = { "Off", "30", "60", "120", "144", "240" };
            int ni = g.Segmented(idx, labels, null, FrameBoostGui.Accent);
            if (ni != idx && ni >= 0)
            {
                Defer(st => { st.frameLimitFps = s_frameLimits[ni]; }, false);
            }
            float custom = g.Slider("Custom", s.frameLimitFps, 0f, 360f, v => v <= 0f ? "off" : $"{v:0} fps", true, 1f);
            if (!Mathf.Approximately(custom, s.frameLimitFps))
            {
                Defer(st => { st.frameLimitFps = custom; }, false);
            }
            g.NoteText(FrameBoostRuntime.OnWeb ? "Never more than your display can show." : reflex
                ? "Counts the real frames, without the generated ones."
                : "Has no effect while VSync is on.");

            if (FrameBoostRuntime.OnWeb)
                return;
            g.Section("VSync");
            bool vsyncAllowed = !(FrameBoostRuntime.EffectiveFrameGeneration && FrameBoostRuntime.DlssgAvailable && caps.dlssgVsyncSupported == 0);
            bool vsync = g.Switch("VSync", QualitySettings.vSyncCount > 0, vsyncAllowed,
                vsyncAllowed ? "No torn pictures, but a bit more delay." : "Doesn't work together with DLSS Frame Generation on this PC.");
            if (vsync != QualitySettings.vSyncCount > 0)
                _deferred.Add(_ => QualitySettings.vSyncCount = vsync ? 1 : 0);
        }

        void DrawReflex(FrameBoostSettings s, bool reflex)
        {
            FrameBoostGui g = _gui;
            g.Section("NVIDIA Reflex");
            string offWhy = FrameBoostRules.WhyNot(nameof(s.reflex), s, FrameBoostRuntime.DlssgAvailable);
            int r = g.Segmented((int)s.reflex, new[] { "Off", "On", "On + Boost" }, new[] { reflex && offWhy == null, reflex, reflex }, FrameBoostGui.Nvidia);
            if (r != (int)s.reflex)
            {
                Defer(st => { st.reflex = (ReflexMode)r; }, false);
            }
            if (!reflex)
                g.NoteText("Reflex only works on NVIDIA cards.", FrameBoostGui.TextDim);
            else
                g.NoteText(offWhy ?? "Less delay between mouse and screen. Boost helps a bit more, but the card needs more power.");
        }

        void DrawStatistics(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            DrawStatus(caps);

            g.Section("Hardware");
            GUILayout.BeginVertical(g.CardStyle);
            if (FrameBoostRuntime.OnWeb)
            {
                g.InfoRow("GPU", SystemInfo.graphicsDeviceName);
                g.InfoRow("Graphics API", SystemInfo.graphicsDeviceType.ToString());
                GUILayout.EndVertical();
                return;
            }
            g.InfoRow("GPU", caps.AdapterName);
            g.InfoRow("Vendor", VendorName(caps.vendorId));
            g.InfoRow("Graphics API", caps.structSize == 0 ? "plugin not loaded" : caps.isD3D12 != 0 ? "Direct3D 12"
                : SystemInfo.graphicsDeviceType.ToString());
            g.InfoRow("Swap chain", SwapchainName((SwapchainKind)caps.swapchainKind));
            g.InfoRow("Back buffer", caps.backbufferWidth > 0 ? $"{caps.backbufferWidth}×{caps.backbufferHeight}, DXGI format {caps.backbufferFormat}" : "");
            GUILayout.EndVertical();

            g.Section("Versions");
            GUILayout.BeginVertical(g.CardStyle);
            g.InfoRow("Streamline", caps.slLoaded != 0 ? Or(caps.SlVersion, "loaded") : "not loaded");
            g.InfoRow("DLSS Super Resolution", Support(caps.dlssSupport, caps.DlssVersion));
            g.InfoRow("DLSS Frame Generation", Support(caps.dlssgSupport, caps.DlssgVersion));
            g.InfoRow("DLSS Ray Reconstruction", Support(caps.dlssRrSupport, caps.DlssRrVersion));
            g.InfoRow("Reflex", Support(caps.reflexSupport, ""));
            g.InfoRow("DLSS 5 (DLSS_NR)", caps.DlssNrAmdText != "" ? caps.DlssNrAmdText : Support(caps.dlssNrSupport, caps.DlssNrVersion));
            g.InfoRow("FSR upscaler", caps.ffxUpscalerReady != 0 || caps.ffxLoaded != 0 ? Or(caps.FfxUpscalerVersion, "loaded") : "not loaded");
            g.InfoRow("FSR Ray Regeneration", caps.ffxDenoiserReady != 0 ? Or(caps.FfxDenoiserVersion, "ready") : "not available");
            g.InfoRow("FSR Frame Generation", caps.ffxFgReady != 0 ? Or(caps.FfxFgVersion, "ready") : caps.ffxLoaded != 0 ? "loaded" : "not loaded");
            g.InfoRow("Last upscale", caps.lastEvaluateOk != 0 ? "ok" : caps.evaluateFailures > 0 ? $"failed ({caps.evaluateFailures}×)" : "—",
                caps.evaluateFailures > 0 && caps.lastEvaluateOk == 0 ? FrameBoostGui.Bad : (Color?)null);
            string err = caps.LastError;
            if (!string.IsNullOrEmpty(err))
                g.InfoRow("Last error", err, FrameBoostGui.Bad);
            GUILayout.EndVertical();
        }

        void DrawLog(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            var log = FrameBoostRuntime.RecentLog;
            GUILayout.BeginHorizontal();
            if (g.Button("Copy diagnostics"))
                GUIUtility.systemCopyBuffer = Diagnostics(caps);
            GUILayout.FlexibleSpace();
            GUILayout.Label($"{log.Count} lines (the last 200 are kept)", g.SmallDim, GUILayout.Height(g.Px(30)));
            GUILayout.EndHorizontal();
            GUILayout.BeginVertical(g.CardStyle, GUILayout.ExpandHeight(true));
            _logScroll = GUILayout.BeginScrollView(_logScroll, false, false, GUI.skin.horizontalScrollbar, GUI.skin.verticalScrollbar, GUIStyle.none,
                GUILayout.ExpandHeight(true));
            if (log.Count == 0)
                GUILayout.Label("(empty)", g.Mono);
            for (int i = 0; i < log.Count; i++)
                GUILayout.Label(log[i], g.Mono);
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        void DrawSettings(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            FrameBoostSettings s = FrameBoostRuntime.Settings;

            g.Section("Menu");
            GUILayout.BeginVertical(g.CardStyle);
            KeyRow("Open / close menu", Bind.Menu, toggleKey, toggleModifiers, false);
            KeyRow("Next preset", Bind.NextPreset, nextPresetKey, nextPresetModifiers, true);
            KeyRow("Previous preset", Bind.PreviousPreset, previousPresetKey, previousPresetModifiers, true);
            if (_capture != Bind.None)
                g.NoteText("Press a key, also together with Shift, Ctrl or Alt. Esc cancels.", FrameBoostGui.Warn);
            GUILayout.Space(g.Px(6));
            float sc = g.Slider("Size of the menu", uiScale, 0.5f, 2.5f, v => $"{v:0.00}×", true, 0.05f);
            if (!Mathf.Approximately(sc, uiScale))
                _deferred.Add(_ => { uiScale = sc; SaveMenuPrefs(); });
            GUILayout.Space(g.Px(6));
            bool cur = g.Switch("Show the mouse cursor", unlockCursorWhileOpen, true, "While the menu is open. Counts from the next time you open it.");
            if (cur != unlockCursorWhileOpen)
                _deferred.Add(_ => { unlockCursorWhileOpen = cur; SaveMenuPrefs(); });
            g.NoteText("These are saved on this PC and win over the values in the Inspector.");
            GUILayout.EndVertical();

            g.Section("Advanced");
            if (Application.platform != RuntimePlatform.WebGLPlayer)
                DrawUpscalerInput(s);
            GUILayout.Space(g.Px(6));
            GUILayout.BeginHorizontal();
            if (g.Button("Reset history"))
                FrameBoostRuntime.RequestHistoryReset();
            GUILayout.Space(g.Px(6));
            if (g.Button("Defaults"))
                _deferred.Add(_ => FrameBoostRuntime.ResetToDefaults());
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            g.NoteText("Defaults brings back the settings of the first start. Your presets stay.");
        }

        void DrawUpscalerInput(FrameBoostSettings s)
        {
            FrameBoostGui g = _gui;
            int hdr = s.hdrInputOverride + 1;
            GUILayout.Label("Upscaler input", g.Label);
            int nh = g.Segmented(hdr, new[] { "Auto", "LDR", "HDR" });
            if (nh != hdr)
            {
                Defer(st => { st.hdrInputOverride = nh - 1; }, true);
            }
            bool ae = g.Switch("Auto exposure", s.autoExposure, true, "The upscaler finds out by itself how bright the picture is. Only for HDR.");
            if (ae != s.autoExposure)
            {
                Defer(st => { st.autoExposure = ae; }, true);
            }
            bool dbg = g.Switch("Debug overlay", s.debugView, true, "Test views of FSR and FSR Frame Generation.");
            if (dbg != s.debugView)
            {
                Defer(st => { st.debugView = dbg; }, false);
            }
        }

        void KeyRow(string label, Bind bind, KeyCode key, EventModifiers mods, bool clearable)
        {
            FrameBoostGui g = _gui;
            bool capturing = _capture == bind;
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, g.Label, GUILayout.Height(g.Px(30)));
            GUILayout.FlexibleSpace();
            GUILayout.Label(capturing ? "press a key..." : HotkeyName(key, mods), capturing ? g.Small : g.SmallDim, GUILayout.Height(g.Px(30)));
            GUILayout.Space(g.Px(8));
            if (g.Button(capturing ? "Cancel" : "Set", 72))
                _deferred.Add(_ => _capture = capturing ? Bind.None : bind);
            if (clearable)
            {
                GUILayout.Space(g.Px(6));
                if (g.Button("Clear", 72))
                    _deferred.Add(_ => SetBinding(bind, KeyCode.None, EventModifiers.None));
            }
            GUILayout.EndHorizontal();
        }

        void SetBinding(Bind bind, KeyCode key, EventModifiers mods)
        {
            switch (bind)
            {
                case Bind.Menu: toggleKey = key; toggleModifiers = mods; break;
                case Bind.NextPreset: nextPresetKey = key; nextPresetModifiers = mods; break;
                case Bind.PreviousPreset: previousPresetKey = key; previousPresetModifiers = mods; break;
                default: return;
            }
            SaveMenuPrefs();
        }

        void LoadMenuPrefs()
        {
            string json = PlayerPrefs.GetString(MenuPrefsKey, "");
            if (string.IsNullOrEmpty(json))
                return;
            MenuPrefs p = CurrentMenuPrefs();
            try
            {
                JsonUtility.FromJsonOverwrite(json, p);
            }
            catch (Exception)
            {
                return;
            }
            if (p.toggleKey != KeyCode.None)
            {
                toggleKey = p.toggleKey;
                toggleModifiers = p.toggleModifiers & HotkeyModifiers;
            }
            nextPresetKey = p.nextPresetKey;
            nextPresetModifiers = p.nextPresetModifiers & HotkeyModifiers;
            previousPresetKey = p.previousPresetKey;
            previousPresetModifiers = p.previousPresetModifiers & HotkeyModifiers;
            uiScale = Mathf.Clamp(p.uiScale, 0.5f, 2.5f);
            unlockCursorWhileOpen = p.unlockCursorWhileOpen;
        }

        void SaveMenuPrefs()
        {
            PlayerPrefs.SetString(MenuPrefsKey, JsonUtility.ToJson(CurrentMenuPrefs()));
            PlayerPrefs.Save();
        }

        MenuPrefs CurrentMenuPrefs() => new MenuPrefs
        {
            toggleKey = toggleKey,
            toggleModifiers = toggleModifiers,
            nextPresetKey = nextPresetKey,
            nextPresetModifiers = nextPresetModifiers,
            previousPresetKey = previousPresetKey,
            previousPresetModifiers = previousPresetModifiers,
            uiScale = uiScale,
            unlockCursorWhileOpen = unlockCursorWhileOpen,
        };

        static bool IsModifierKey(KeyCode k) =>
            k == KeyCode.LeftShift || k == KeyCode.RightShift || k == KeyCode.LeftControl || k == KeyCode.RightControl ||
            k == KeyCode.LeftAlt || k == KeyCode.RightAlt || k == KeyCode.AltGr || k == KeyCode.LeftCommand || k == KeyCode.RightCommand ||
            k == KeyCode.LeftWindows || k == KeyCode.RightWindows;

        static string HotkeyName(KeyCode k, EventModifiers m)
        {
            if (k == KeyCode.None)
                return "None";
            var sb = new StringBuilder();
            if ((m & EventModifiers.Control) != 0) sb.Append("Ctrl+");
            if ((m & EventModifiers.Alt) != 0) sb.Append("Alt+");
            if ((m & EventModifiers.Shift) != 0) sb.Append("Shift+");
            if ((m & EventModifiers.Command) != 0) sb.Append("Cmd+");
            return sb.Append(k).ToString();
        }

        void Defer(Action<FrameBoostSettings> change, bool resetHistory)
        {
            _deferred.Add(st =>
            {
                change(st);
                _dirty = true;
                if (resetHistory)
                    FrameBoostRuntime.RequestHistoryReset();
            });
        }

        void DrawGraph(Rect rect)
        {
            const int W = 180, H = 40;
            if (_graph == null)
            {
                _graph = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave };
                _graphPixels = new Color32[W * H];
            }
            if (Event.current.type != EventType.Repaint)
                return;

            float maxMs = 33.4f;
            for (int i = 0; i < _frameMs.Length; i++)
                maxMs = Mathf.Max(maxMs, _frameMs[i]);
            maxMs = Mathf.Min(maxMs, 100f);
            var clear = new Color32(0, 0, 0, 0);
            var grid = (Color32)new Color(1f, 1f, 1f, 0.08f);
            for (int i = 0; i < _graphPixels.Length; i++)
                _graphPixels[i] = clear;
            int y60 = Mathf.RoundToInt(16.67f / maxMs * (H - 1));
            for (int x = 0; x < W; x++)
                _graphPixels[y60 * W + x] = grid;
            for (int x = 0; x < W; x++)
            {
                float ms = _frameMs[(_frameHead + x) % _frameMs.Length];
                int h = Mathf.Clamp(Mathf.RoundToInt(ms / maxMs * (H - 1)), 0, H - 1);
                Color32 c = ms <= 17.5f ? (Color32)FrameBoostGui.Good : ms <= 34f ? (Color32)FrameBoostGui.Warn : (Color32)FrameBoostGui.Bad;
                for (int y = 0; y <= h; y++)
                {
                    Color32 px = c;
                    px.a = (byte)(y == h ? 255 : 70);
                    _graphPixels[y * W + x] = px;
                }
            }
            _graph.SetPixels32(_graphPixels);
            _graph.Apply(false);
            GUI.DrawTexture(rect, _graph, ScaleMode.StretchToFill, true);
            GUI.Label(new Rect(rect.x + _gui.Px(4), rect.y, rect.width, _gui.Px(14)), $"{maxMs:0} ms", _gui.SmallDim);
        }

        static string Or(string value, string fallback) => string.IsNullOrEmpty(value) ? fallback : value;

        static string UpscalerName(Upscaler u) => u == Upscaler.DLSS ? "DLSS" : u == Upscaler.FSR ? "FSR" : u == Upscaler.STP ? "STP" : "Off";

        static string QualityName(Upscaler u, UpscaleQuality q)
        {
            switch (q)
            {
                case UpscaleQuality.NativeAA: return u == Upscaler.DLSS ? "DLAA" : "Native AA";
                case UpscaleQuality.Quality: return "Quality";
                case UpscaleQuality.Balanced: return "Balanced";
                case UpscaleQuality.Performance: return "Perf";
                default: return "Ultra Perf";
            }
        }

        static string QualityHint(Upscaler u, UpscaleQuality q)
        {
            if (q == UpscaleQuality.NativeAA)
                return u == Upscaler.DLSS ? "DLAA: full resolution, DLSS only makes the edges smooth."
                    : $"Native AA: full resolution, {UpscalerName(u)} only makes the edges smooth.";
            if (u == Upscaler.STP)
                return $"The game renders {FrameBoostRuntime.PixelShare(q):0} % of the pixels and STP makes the picture big again.";
            return u == Upscaler.DLSS
                ? "The game renders fewer pixels and DLSS makes the picture big again. DLSS chooses how many."
                : "The game renders fewer pixels and FSR makes the picture big again. FSR chooses how many.";
        }

        static int PresetIndex(DLSSPreset p) => p == DLSSPreset.Default ? 0 : Mathf.Clamp((int)p - 9, 1, 4);

        // the texts are from NVIDIA's sl_dlss.h
        static string PresetHint(DLSSPreset p)
        {
            switch (p)
            {
                case DLSSPreset.J: return "J: like K, with fewer trails but more flicker. NVIDIA recommends K.";
                case DLSSPreset.K: return "K: NVIDIA's own choice for DLAA, Quality and Balanced.";
                case DLSSPreset.L: return "L: sharper, calmer and fewer trails than J and K, but slower.";
                case DLSSPreset.M: return "M: looks almost like L and is almost as fast as K.";
                default: return "Default: DLSS chooses the model. A new driver can change that.";
            }
        }

        static string SlResult(int r)
        {
            if (r < 0)
                return "not queried";
            return r < s_slResults.Length ? s_slResults[r] : $"result {r}";
        }

        static string Support(int result, string version)
        {
            if (result == 0)
                return string.IsNullOrEmpty(version) ? "supported" : $"supported · {version}";
            return result < 0 ? "not available" : $"unsupported ({SlResult(result)})";
        }

        static string DlssReason(NativeCaps c)
        {
            if (!FrameBoostRuntime.NativeReady)
                return "the plugin doesn't run. It needs Direct3D 12.";
            if (c.isEditor != 0)
                return "it only works in a built game. The Editor uses FSR.";
            if (c.vendorId != 0x10DE)
                return "it needs an NVIDIA RTX card.";
            if (c.slLoaded == 0)
                return "the NVIDIA files are not in this build, or NVIDIA's signature check failed. Add them in Unity: Tools > FrameBoost > Setup.";
            if (c.slInitResult > 0)
                return $"NVIDIA's Streamline did not start ({SlResult(c.slInitResult)}).";
            if (!FrameBoostRuntime.StreamlineOwnsPresent)
                return "GfxPluginFrameBoost.dll needs \"Load on startup\" in Unity.";
            if (c.dlssSupport != 0)
                return c.dlssSupport == 2 ? "the NVIDIA driver is too old." : $"doesn't work on this PC ({SlResult(c.dlssSupport)}).";
            return "no reason given. The Log tab may say more.";
        }

        static string FrameGenReason(NativeCaps c)
        {
            if (!FrameBoostRuntime.NativeReady)
                return "The plugin doesn't run. It needs Direct3D 12.";
            if (c.isEditor != 0)
                return "Frame Generation only works in a built game, not in the Editor.";
            if (FrameBoostRuntime.StartupProvider == FrameGenProvider.Off)
                return "It was switched off when the game started. Choose one below and start the game again.";
            if (c.swapchainKind == (int)SwapchainKind.None)
                return "GfxPluginFrameBoost.dll needs \"Load on startup\" in Unity.";
            if (c.dlssgSupport > 0 && FrameBoostRuntime.StartupProvider == FrameGenProvider.DLSSG)
                return $"DLSS Frame Generation doesn't work on this PC ({SlResult(c.dlssgSupport)}).";
            if (c.ffxLoaded == 0)
                return "AMD's files for Frame Generation are missing or damaged.";
            return "Frame Generation could not start. The Log tab says more.";
        }

        static string DlssgStatusText(int status)
        {
            var sb = new StringBuilder();
            void Add(int bit, string text)
            {
                if ((status & bit) == 0)
                    return;
                if (sb.Length > 0)
                    sb.Append("; ");
                sb.Append(text);
            }
            // sl::DLSSGStatus
            Add(1 << 0, "resolution too low");
            Add(1 << 1, "Reflex is missing");
            Add(1 << 2, "HDR format not supported");
            Add(1 << 3, "camera values are wrong");
            Add(1 << 4, "GetCurrentBackBufferIndex not called");
            return sb.Length > 0 ? sb.ToString() : $"status 0x{status:X}";
        }

        static string VendorName(uint id)
        {
            switch (id)
            {
                case 0x10DE: return "NVIDIA (0x10DE)";
                case 0x1002: return "AMD (0x1002)";
                case 0x8086: return "Intel (0x8086)";
                case 0: return "";
                default: return $"0x{id:X4}";
            }
        }

        static string SwapchainName(SwapchainKind k)
        {
            switch (k)
            {
                case SwapchainKind.Native: return "native DXGI";
                case SwapchainKind.Streamline: return "NVIDIA Streamline";
                case SwapchainKind.FSRFrameGeneration: return "AMD FSR frame generation";
                case SwapchainKind.StreamlineOverFSR: return "Streamline over FSR frame generation";
                default: return "not intercepted";
            }
        }

        string Diagnostics(NativeCaps c)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"FrameBoost diagnostics  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"Unity {Application.unityVersion}, {SystemInfo.operatingSystem}, {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType})");
            sb.AppendLine($"adapter={c.AdapterName} vendor=0x{c.vendorId:X4} d3d12={c.isD3D12} editor={c.isEditor} hooks={c.hooksInstalled} swapchain={(SwapchainKind)c.swapchainKind} fg={(FrameGenProvider)c.fgProviderActive}");
            sb.AppendLine($"streamline loaded={c.slLoaded} init={SlResult(c.slInitResult)} device={SlResult(c.slDeviceResult)} version={c.SlVersion}");
            sb.AppendLine($"dlss={SlResult(c.dlssSupport)} {c.DlssVersion}  dlssg={SlResult(c.dlssgSupport)} {c.DlssgVersion} max={c.dlssgMaxFramesToGenerate} dynamic={c.dlssgDynamicSupported} status=0x{c.dlssgStatus:X}");
            sb.AppendLine($"reflex={SlResult(c.reflexSupport)} lowLatency={c.reflexLowLatencyAvailable}  dlss5={SlResult(c.dlssNrSupport)} {c.DlssNrVersion} bridge={c.dlssNrBridge} nrLast=0x{c.dlssNrLastResult:X8} nrCalls={c.dlssNrEvaluations} nrAmd={c.dlssNrAmdState} \"{c.DlssNrAmdText}\"");
            sb.AppendLine($"ffx loaded={c.ffxLoaded} upscaler={c.FfxUpscalerVersion} fgReady={c.ffxFgReady} fg={c.FfxFgVersion}");
            sb.AppendLine($"backbuffer={c.backbufferWidth}x{c.backbufferHeight} fmt={c.backbufferFormat} lastEvaluateOk={c.lastEvaluateOk} failures={c.evaluateFailures} fgPresenting={c.fgPresenting}");
            sb.AppendLine($"error={c.LastError}");
            sb.AppendLine("settings=" + JsonUtility.ToJson(FrameBoostRuntime.Settings));
            foreach (string line in FrameBoostRuntime.RecentLog)
                sb.AppendLine(line);
            return sb.ToString();
        }
#else
        public bool Visible { get => false; set { } }
#endif
    }
}
