// IMGUI runs OnGUI once for the layout and once more for the event itself, and throws "Getting control X's position in a group
// with only Y controls" when the two differ. A click must not change what is drawn until the window is finished, so every
// change goes into _deferred and OnGUI runs that list at the end.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace FrameBoost
{
    /// <summary>The keys are read from IMGUI events, so they work with the old Input Manager and with the Input System package.</summary>
    [AddComponentMenu("Rendering/FrameBoost Menu")]
    [DisallowMultipleComponent]
    public sealed class FrameBoostMenu : MonoBehaviour
    {
        [Tooltip("Key that opens and closes the menu (with the modifiers below). A key set by the player in the Settings tab wins.")]
        public KeyCode toggleKey = KeyCode.F10;
        public EventModifiers toggleModifiers = EventModifiers.Shift;
        [Tooltip("Key that loads the next preset (with the modifiers below). A key set by the player in the Settings tab wins.")]
        public KeyCode nextPresetKey = KeyCode.None;
        public EventModifiers nextPresetModifiers = EventModifiers.None;
        [Tooltip("Key that loads the previous preset (with the modifiers below). A key set by the player in the Settings tab wins.")]
        public KeyCode previousPresetKey = KeyCode.None;
        public EventModifiers previousPresetModifiers = EventModifiers.None;
        [Tooltip("Show the menu when the component starts.")]
        public bool startVisible;
        [Tooltip("Multiplier on top of the automatic resolution-based scale.")]
        [Range(0.5f, 2.5f)] public float uiScale = 1f;
        [Tooltip("Unlock and show the mouse cursor while the menu is open, restore it afterwards.")]
        public bool unlockCursorWhileOpen = true;
        [Tooltip("Keep the menu alive across scene loads.")]
        public bool persistAcrossScenes = true;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR
        const int WindowId = 0x46424D;
        const string MenuPrefsKey = "FrameBoost.Menu";
        const string NameField = "FrameBoostPresetName";
        const EventModifiers HotkeyModifiers = EventModifiers.Shift | EventModifiers.Control | EventModifiers.Alt | EventModifiers.Command;
        static readonly string[] s_tabs = { "Home", "Statistics", "Log", "Settings" };
        static readonly string[] s_slResults =
        {
            // Order as in sl_result.h, Streamline 2.14.1.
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

        // Upscaling, DLSS 5, Frame Generation, Reflex, Ray tracing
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

            // In steps of 0.05, because every new scale rebuilds the skin.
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
            EventModifiers mods = e.modifiers & HotkeyModifiers; // F-keys also set EventModifiers.FunctionKey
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
            GUILayout.Label("DLSS  ·  FSR  ·  Frame Generation  ·  Reflex", g.Subtitle);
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
                if (!FrameBoostRuntime.NativeReady)
                    DrawNotReady(caps);
                switch (_tab)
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
            GUILayout.Label(_fps > 0f ? _fps.ToString("0") : "—", g.Big);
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
                GUILayout.Label(upscaling ? $"{r.x}×{r.y} → {d.x}×{d.y}  ({pixels:P0} pixels)" : $"{d.x}×{d.y} native", g.SmallDim);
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
                GUILayout.Label(caps.fgPresenting != 0 ? "generated frames reaching the display" : "frame generation armed, not presenting yet",
                    caps.fgPresenting != 0 ? g.Small : g.SmallDim);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            Rect graphRect = GUILayoutUtility.GetRect(0, g.Px(40), GUILayout.ExpandWidth(true), GUILayout.Height(g.Px(40)));
            DrawGraph(graphRect);
            GUILayout.EndVertical();
        }

        // structSize is 0 when the plugin was never loaded.
        void DrawNotReady(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            GUILayout.BeginVertical(g.CardStyle);
            GUILayout.Label("Not active", g.Label);
            string why;
            if (!FrameBoostRuntime.OnWindows)
                why = "FrameBoost runs on Windows (x64) only. In the Editor, the build target has to be Windows, too.";
            else if (caps.structSize == 0)
                why = "The native plugin GfxPluginFrameBoost.dll was not loaded. Check that it is imported for Windows x86_64 with \"Load on startup\" enabled.";
            else if (caps.isD3D12 == 0)
                why = "Direct3D 12 is not the active graphics API. Put Direct3D12 first in Player Settings → Other Settings → Graphics APIs for Windows.";
            else
                why = "The native plugin is not ready yet.";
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
            string fgSummary;
            if (!dlssg && !fsrfg)
                fgSummary = "not available";
            else if (!fgOn)
                fgSummary = "off";
            else if (dlssg)
                fgSummary = s.frameGenDynamic ? "DLSS-G · dynamic" : $"DLSS-G · {Mathf.Clamp(s.frameGenMultiplier, 2, FrameBoostRuntime.MaxFrameGenMultiplier)}×";
            else
                fgSummary = "FSR · 2×";
            if (fgOn && (dlssg || fsrfg) && !FrameBoostRuntime.GameplayFrames)
                fgSummary += " · paused";
            if (Row(2, "Frame Generation", fgSummary, fgOn, dlssg || fsrfg, dlssg ? FrameBoostGui.Nvidia : FrameBoostGui.Amd,
                    st => st.frameGeneration = !fgOn, false))
                Body(() => DrawFrameGeneration(caps));

            bool reflex = FrameBoostRuntime.ReflexAvailable;
            bool rxOn = s.reflex != ReflexMode.Off;
            string rxSummary = !reflex ? "Reflex n/a" : !rxOn ? "Reflex off" : s.reflex == ReflexMode.Boost ? "On + Boost" : "On";
            if (s.frameLimitFps > 0f)
                rxSummary += $" · {s.frameLimitFps:0} fps";
            if (Row(3, "Reflex + frame limit", rxSummary, rxOn, reflex, FrameBoostGui.Nvidia,
                    st => st.reflex = rxOn ? ReflexMode.Off : ReflexMode.On, false))
                Body(() => DrawLatency(caps));

            bool rays = FrameBoostRuntime.RayTracingAvailable;
            bool rtOn = s.pathTracing || s.rayShadows || s.rayAmbientOcclusion || s.rayGlobalIllumination || s.rayReflections;
            string rtSummary = !rays ? "not available" : !rtOn ? "off" : s.pathTracing ? "path tracing" : !FrameBoostRuntime.RayEffectsAvailable ? "not in this build"
                : string.Join(", ", new[] { s.rayShadows ? "shadows" : null, s.rayGlobalIllumination ? "bounce light" : s.rayAmbientOcclusion ? "occlusion" : null,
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
                if (g.Button("Save as…"))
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
                    ? "Save as… stores the current settings as a named preset." + next
                    : "* = changed since the preset was saved. Presets do not change the frame generation provider." + next);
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
            int sel = s.autoUpscaler ? 0 : s.upscaler == Upscaler.DLSS ? 1 : s.upscaler == Upscaler.FSR ? 2 : 3;
            int newSel = g.Segmented(sel, new[] { "Auto", "DLSS", "FSR", "Off" },
                new[] { true, FrameBoostRuntime.DlssAvailable, FrameBoostRuntime.FsrAvailable, true },
                effective == Upscaler.DLSS ? FrameBoostGui.Nvidia : effective == Upscaler.FSR ? FrameBoostGui.Amd : FrameBoostGui.Accent);
            if (newSel != sel)
            {
                Defer(st => { st.autoUpscaler = newSel == 0; if (newSel > 0) st.upscaler = newSel == 1 ? Upscaler.DLSS : newSel == 2 ? Upscaler.FSR : Upscaler.Off; }, true);
            }
            if (s.autoUpscaler)
                g.NoteText($"Auto uses DLSS on supported NVIDIA GPUs and FSR everywhere else. Now: <b>{UpscalerName(effective)}</b>.");
            if (!FrameBoostRuntime.DlssAvailable)
                g.NoteText("DLSS unavailable: " + DlssReason(caps), FrameBoostGui.TextDim);
            if (!FrameBoostRuntime.FsrAvailable)
                g.NoteText("FSR unavailable: the AMD FidelityFX runtime DLLs were not found or failed signature verification (see the Log tab).", FrameBoostGui.TextDim);

            if (effective != Upscaler.Off)
            {
                g.Section(effective == Upscaler.DLSS ? "DLSS mode" : "FSR mode");
                string[] names = new string[5];
                for (int i = 0; i < 5; i++)
                    names[i] = QualityName(effective, (UpscaleQuality)i);
                int q = g.Segmented((int)s.quality, names, null, effective == Upscaler.DLSS ? FrameBoostGui.Nvidia : FrameBoostGui.Amd);
                if (q != (int)s.quality)
                {
                    Defer(st => { st.quality = (UpscaleQuality)q; }, true);
                }
                g.NoteText(QualityHint(effective, s.quality));

                if (effective == Upscaler.DLSS)
                {
                    g.Section("DLSS model preset");
                    int p = PresetIndex(s.dlssPreset);
                    int np = g.Segmented(p, new[] { "Default", "J", "K", "L", "M" }, null, FrameBoostGui.Nvidia);
                    if (np != p)
                    {
                        // J..M are 10..13.
                        Defer(st => { st.dlssPreset = np == 0 ? DLSSPreset.Default : (DLSSPreset)(9 + np); }, true);
                    }
                    g.NoteText(PresetHint(s.dlssPreset));
                }

                GUILayout.Space(g.Px(6));
                float sharp = g.Slider("Sharpness (RCAS)", s.fsrSharpness, 0f, 1f, v => v <= 0f ? "off" : v.ToString("0.00"), true, 0.01f);
                if (!Mathf.Approximately(sharp, s.fsrSharpness))
                {
                    Defer(st => { st.fsrSharpness = sharp; }, false);
                }

                GUILayout.Space(g.Px(6));
                bool mip = g.Switch("Texture LOD bias", s.applyMipBias, true, "Keeps textures sharp at the lower render resolution (log2(render/display) − 1).");
                if (mip != s.applyMipBias)
                {
                    Defer(st => { st.applyMipBias = mip; }, false);
                }
            }
        }

        void DrawDlss5(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            GUILayout.BeginHorizontal();
            GUILayout.Label("DLSS 5 · neural rendering", g.Label);
            GUILayout.FlexibleSpace();
            if (FrameBoostRuntime.Dlss5Available)
                g.Badge(!s.dlss5 || FrameBoostRuntime.EffectiveUpscaler == Upscaler.Off ? "READY" : caps.dlssNrAmdState == 1 ? "PREPARING" : "ACTIVE",
                    FrameBoostRuntime.Dlss5OnAmd ? FrameBoostGui.Amd : FrameBoostGui.Nvidia);
            else
                g.Badge("NOT AVAILABLE", FrameBoostGui.TextDim);
            GUILayout.EndHorizontal();
            string amd = caps.DlssNrAmdText;
            string status = amd != "" ? amd : caps.dlssNrSupport == 0 && caps.dlssNrEvaluations == 0
                ? $"Streamline DLSS_NR supported ({Or(caps.DlssNrVersion, "unknown")})"
                : caps.dlssNrBridge == 0 ? "nvngx_dlssnr.dll is not in this build"
                : caps.vendorId != 0x10DE ? "this graphics card can't run it"
                : caps.dlssNrEvaluations == 0 ? "bridge found · not run yet (needs DLSS or FSR)"
                : $"bridge · last NGX result 0x{caps.dlssNrLastResult:X8}{(caps.dlssNrLastResult == 1 ? " (ok)" : " (failed)")} · {caps.dlssNrEvaluations} calls";
            bool bad = amd != "" ? caps.dlssNrAmdState == 0 : caps.dlssNrEvaluations > 0 && caps.dlssNrLastResult != 1;
            g.InfoRow("Status", status, bad ? FrameBoostGui.Bad : (Color?)null);
            g.NoteText(amd == "" ? "Optional and experimental. Runs after DLSS or FSR on the upscaled image. Needs your own nvngx_dlssnr.dll."
                : "Needs a Radeon RX 9000. Not tested on one yet: please tell us how it works, and send %LOCALAPPDATA%\\FrameBoost\\dlss5_amd.txt.");

            // NVIDIA doesn't document the ranges of these.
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
            float sk = g.Slider("Skin structure", s.dlss5SkinStructure, -0.05f, 4f, v => v < 0f ? "follow local structure" : v.ToString("0.00"), on, 0.05f);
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

        void DrawRayTracing(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            bool rays = FrameBoostRuntime.RayTracingAvailable, effects = FrameBoostRuntime.RayEffectsAvailable;
            if (!rays)
                g.NoteText("Needs Direct3D 12 and a graphics card with ray tracing: NVIDIA RTX, AMD RX 6000 or newer.", FrameBoostGui.TextDim);
            else if (!effects)
                g.NoteText("Only path tracing is in this build. For the other effects, switch on Ray tracing in Unity: Tools > FrameBoost > Setup.", FrameBoostGui.Warn);

            void Effect(string label, bool on, bool can, string hint, Action<FrameBoostSettings, bool> set)
            {
                bool now = g.Switch(label, on, can, hint);
                if (now != on)
                    Defer(st => set(st, now), true);
                GUILayout.Space(g.Px(4));
            }
            bool each = effects && !s.pathTracing;
            Effect("Shadows", s.rayShadows, each, "Of the main light. Sharp at the object, softer further away.", (st, v) => st.rayShadows = v);
            Effect("Bounce light", s.rayGlobalIllumination, each, "Light that comes back from walls and floors. Replaces baked light on solid objects.", (st, v) => st.rayGlobalIllumination = v);
            Effect("Ambient occlusion", s.rayAmbientOcclusion, each && !s.rayGlobalIllumination, "Darker corners. Bounce light already has it.", (st, v) => st.rayAmbientOcclusion = v);
            Effect("Reflections", s.rayReflections, each, "Also of things outside the picture.", (st, v) => st.rayReflections = v);
            Effect("Path tracing", s.pathTracing, rays, "All light of solid objects, instead of the four above. The slowest one.", (st, v) => st.pathTracing = v);

            GUILayout.Space(g.Px(6));
            float bounces = g.Slider("Bounces", s.rayBounces, 1f, 8f, v => v.ToString("0"), rays && (s.pathTracing || s.rayGlobalIllumination), 1f);
            if (Mathf.RoundToInt(bounces) != s.rayBounces)
                Defer(st => { st.rayBounces = Mathf.RoundToInt(bounces); }, false);
            float sun = g.Slider("Sun size", s.raySunSize, 0f, 5f, v => v <= 0f ? "hard shadows" : v.ToString("0.0") + "°", rays && (s.pathTracing || s.rayShadows), 0.1f);
            if (!Mathf.Approximately(sun, s.raySunSize))
                Defer(st => { st.raySunSize = sun; }, false);
            float radius = g.Slider("Occlusion radius", s.rayOcclusionRadius, 0.1f, 10f, v => v.ToString("0.0") + " m", each && s.rayAmbientOcclusion && !s.rayGlobalIllumination, 0.1f);
            if (!Mathf.Approximately(radius, s.rayOcclusionRadius))
                Defer(st => { st.rayOcclusionRadius = radius; }, false);

            GUILayout.Space(g.Px(6));
            if (caps.vendorId != 0x10DE)
            {
                bool amd = FrameBoostRuntime.RayRegenerationAvailable;
                Effect("FSR Ray Regeneration", s.rayRegeneration, amd, !amd ? "Not available: needs a Radeon RX 9000." : "Experimental: AMD's AI removes the noise. Not tested on a real card yet.", (st, v) => st.rayRegeneration = v);
                return;
            }
            bool can = FrameBoostRuntime.RayReconstructionAvailable;
            Effect("DLSS Ray Reconstruction", s.rayReconstruction, can, !can ? "Not available: " + Support(caps.dlssRrSupport, "") + "."
                : FrameBoostRuntime.EffectiveUpscaler == Upscaler.DLSS ? "NVIDIA's AI removes the noise, together with DLSS." : "Needs DLSS as the upscaler.", (st, v) => st.rayReconstruction = v);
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
                g.NoteText("Paused by the game (FrameBoostRuntime.GameplayFrames = false).", FrameBoostGui.TextDim);

            if (dlssg)
            {
                int max = FrameBoostRuntime.MaxFrameGenMultiplier;
                g.Section("Multiplier");
                string[] opts = new string[Mathf.Max(1, max - 1)];
                for (int i = 0; i < opts.Length; i++)
                    opts[i] = $"{i + 2}×";
                int cur = Mathf.Clamp(s.frameGenMultiplier, 2, max) - 2;
                int ns = g.Segmented(cur, opts, null, FrameBoostGui.Nvidia);
                if (ns != cur)
                {
                    Defer(st => { st.frameGenMultiplier = ns + 2; }, false);
                }
                g.NoteText(max > 2
                    ? $"This GPU can generate up to {max - 1} frames per rendered frame (reported by DLSS-G)."
                    : "This GPU reports 2× as its maximum (Multi Frame Generation needs hardware that supports it).");

                if (caps.dlssgDynamicSupported != 0)
                {
                    GUILayout.Space(g.Px(6));
                    bool dyn = g.Switch("Dynamic Multi Frame Generation", s.frameGenDynamic, true,
                        "DLSS-G picks the multiplier per frame to reach the target frame rate.", FrameBoostGui.Nvidia);
                    if (dyn != s.frameGenDynamic)
                    {
                        Defer(st => { st.frameGenDynamic = dyn; }, false);
                    }
                    if (s.frameGenDynamic)
                    {
                        float target = g.Slider("Target", s.frameGenDynamicTargetFps, 0f, 480f, v => v <= 0f ? "display refresh rate" : $"{v:0} fps", true, 1f);
                        if (!Mathf.Approximately(target, s.frameGenDynamicTargetFps))
                        {
                            Defer(st => { st.frameGenDynamicTargetFps = target; }, false);
                        }
                    }
                }

                if (caps.dlssgStatus != 0)
                    g.NoteText("DLSS-G reports: " + DlssgStatusText(caps.dlssgStatus), FrameBoostGui.Warn);
            }
            else if (fsrfg)
            {
                g.NoteText("FSR frame generation presents one generated frame between rendered frames (2×).");
            }

            g.Section("Provider for the next start");
            int provider = (int)FrameBoostRuntime.PendingProvider;
            int np = g.Segmented(provider, new[] { "Off", "Auto", "DLSS FG", "FSR FG" }, null, FrameBoostGui.Accent);
            if (np != provider)
                _deferred.Add(_ => FrameBoostRuntime.SetStartupProvider((FrameGenProvider)np));
            GUILayout.BeginHorizontal();
            g.NoteText("The swap chain is created once at startup, so a provider change applies after restarting the game. Presets do not change it.");
            if (FrameBoostRuntime.RestartRequired)
                g.Badge("RESTART REQUIRED", FrameBoostGui.Warn);
            GUILayout.EndHorizontal();
            g.NoteText("DLSS Frame Generation needs Windows 10 20H1 (build 19041) or newer and Hardware-accelerated GPU scheduling " +
                       "enabled (NVIDIA Streamline DLSS-G guide, section 1.0).");
        }

        void DrawLatency(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            bool reflex = FrameBoostRuntime.ReflexAvailable;

            g.Section("NVIDIA Reflex");
            int r = g.Segmented((int)s.reflex, new[] { "Off", "On", "On + Boost" }, new[] { reflex, reflex, reflex }, FrameBoostGui.Nvidia);
            if (r != (int)s.reflex)
            {
                Defer(st => { st.reflex = (ReflexMode)r; }, false);
            }
            if (!reflex)
                g.NoteText("Reflex needs an NVIDIA GPU with Streamline active on the swap chain.", FrameBoostGui.TextDim);
            else
                g.NoteText("Reduces system latency by keeping the CPU just ahead of the GPU. Boost also keeps GPU clocks high.");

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
            g.NoteText(reflex
                ? "Limits the rendered frame rate through the Reflex limiter (recommended with DLSS Frame Generation)."
                : "Uses Application.targetFrameRate (has no effect while VSync is on).");

            g.Section("VSync");
            bool vsyncAllowed = !(FrameBoostRuntime.EffectiveFrameGeneration && FrameBoostRuntime.DlssgAvailable && caps.dlssgVsyncSupported == 0);
            bool vsync = g.Switch("VSync", QualitySettings.vSyncCount > 0, vsyncAllowed,
                vsyncAllowed ? "QualitySettings.vSyncCount (the game's own setting)." : "DLSS-G reports that VSync is not supported with frame generation on this system.");
            if (vsync != QualitySettings.vSyncCount > 0)
                _deferred.Add(_ => QualitySettings.vSyncCount = vsync ? 1 : 0);
        }


        void DrawStatistics(NativeCaps caps)
        {
            FrameBoostGui g = _gui;
            DrawStatus(caps);

            g.Section("Hardware");
            GUILayout.BeginVertical(g.CardStyle);
            g.InfoRow("GPU", caps.AdapterName);
            g.InfoRow("Vendor", VendorName(caps.vendorId));
            g.InfoRow("Graphics API", caps.structSize == 0 ? "native plugin not loaded" : caps.isD3D12 != 0 ? "Direct3D 12" : SystemInfo.graphicsDeviceType.ToString());
            g.InfoRow("Swap chain", SwapchainName((SwapchainKind)caps.swapchainKind));
            g.InfoRow("Back buffer", caps.backbufferWidth > 0 ? $"{caps.backbufferWidth}×{caps.backbufferHeight}, DXGI format {caps.backbufferFormat}" : "");
            GUILayout.EndVertical();

            g.Section("Runtimes");
            GUILayout.BeginVertical(g.CardStyle);
            g.InfoRow("Streamline", caps.slLoaded != 0 ? Or(caps.SlVersion, "loaded") : "not loaded");
            g.InfoRow("DLSS Super Resolution", Support(caps.dlssSupport, caps.DlssVersion));
            g.InfoRow("DLSS Frame Generation", Support(caps.dlssgSupport, caps.DlssgVersion));
            g.InfoRow("DLSS Ray Reconstruction", Support(caps.dlssRrSupport, caps.DlssRrVersion));
            g.InfoRow("Reflex", Support(caps.reflexSupport, ""));
            g.InfoRow("DLSS 5 (DLSS_NR)", caps.DlssNrAmdText != "" ? caps.DlssNrAmdText : Support(caps.dlssNrSupport, caps.DlssNrVersion));
            g.InfoRow("FSR upscaler", caps.ffxUpscalerReady != 0 || caps.ffxLoaded != 0 ? Or(caps.FfxUpscalerVersion, "loaded") : "not loaded");
            g.InfoRow("FSR Ray Regeneration", caps.ffxDenoiserReady != 0 ? Or(caps.FfxDenoiserVersion, "ready") : "not available");
            g.InfoRow("FSR frame generation", caps.ffxFgReady != 0 ? Or(caps.FfxFgVersion, "ready") : caps.ffxLoaded != 0 ? "loaded" : "not loaded");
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
                g.NoteText("Press a key, holding Shift / Ctrl / Alt with it if wanted. Esc cancels.", FrameBoostGui.Warn);
            GUILayout.Space(g.Px(6));
            float sc = g.Slider("UI scale", uiScale, 0.5f, 2.5f, v => $"{v:0.00}×", true, 0.05f);
            if (!Mathf.Approximately(sc, uiScale))
                _deferred.Add(_ => { uiScale = sc; SaveMenuPrefs(); });
            GUILayout.Space(g.Px(6));
            bool cur = g.Switch("Unlock cursor while open", unlockCursorWhileOpen, true, "Shows and unlocks the mouse cursor while the menu is open (from the next time it opens).");
            if (cur != unlockCursorWhileOpen)
                _deferred.Add(_ => { unlockCursorWhileOpen = cur; SaveMenuPrefs(); });
            g.NoteText("Menu settings are saved for this player and replace the values set on the component.");
            GUILayout.EndVertical();

            g.Section("Advanced");
            int hdr = s.hdrInputOverride + 1;
            GUILayout.Label("Upscaler input", g.Label);
            int nh = g.Segmented(hdr, new[] { "Auto", "LDR", "HDR" });
            if (nh != hdr)
            {
                Defer(st => { st.hdrInputOverride = nh - 1; }, true);
            }
            bool ae = g.Switch("Auto exposure", s.autoExposure, true, "Let the upscaler compute exposure (HDR input without a known exposure).");
            if (ae != s.autoExposure)
            {
                Defer(st => { st.autoExposure = ae; }, true);
            }
            bool dbg = g.Switch("Debug overlay", s.debugView, true, "AMD debug views: FSR upscaler debug view, FSR frame generation tear/pacing lines.");
            if (dbg != s.debugView)
            {
                Defer(st => { st.debugView = dbg; }, false);
            }
            GUILayout.Space(g.Px(6));
            GUILayout.BeginHorizontal();
            if (g.Button("Reset history"))
                FrameBoostRuntime.RequestHistoryReset();
            GUILayout.Space(g.Px(6));
            if (g.Button("Defaults"))
                _deferred.Add(_ => FrameBoostRuntime.ResetToDefaults());
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            g.NoteText("Defaults restores FrameBoost's default settings; presets are kept.");
        }

        void KeyRow(string label, Bind bind, KeyCode key, EventModifiers mods, bool clearable)
        {
            FrameBoostGui g = _gui;
            bool capturing = _capture == bind;
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, g.Label, GUILayout.Height(g.Px(30)));
            GUILayout.FlexibleSpace();
            GUILayout.Label(capturing ? "press a key…" : HotkeyName(key, mods), capturing ? g.Small : g.SmallDim, GUILayout.Height(g.Px(30)));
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
                _graph = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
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

        static string UpscalerName(Upscaler u) => u == Upscaler.DLSS ? "DLSS" : u == Upscaler.FSR ? "FSR" : "Off";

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
                return u == Upscaler.DLSS ? "DLAA: DLSS anti-aliasing at native resolution (no upscaling)." : "Native AA: FSR anti-aliasing at native resolution (no upscaling).";
            return u == Upscaler.DLSS
                ? "The render resolution for each mode is chosen by the DLSS runtime (slDLSSGetOptimalSettings)."
                : "The render resolution for each mode is chosen by the FSR runtime.";
        }

        static int PresetIndex(DLSSPreset p) => p == DLSSPreset.Default ? 0 : Mathf.Clamp((int)p - 9, 1, 4);

        // From sl_dlss.h, Streamline 2.14.1.
        static string PresetHint(DLSSPreset p)
        {
            switch (p)
            {
                case DLSSPreset.J: return "J: similar to K; may show slightly less ghosting at the cost of extra flickering. NVIDIA generally recommends K over J.";
                case DLSSPreset.K: return "K: transformer-based, default for DLAA/Quality/Balanced. Best image quality at a higher performance cost.";
                case DLSSPreset.L: return "L: default for Ultra Performance. Sharper, more stable, less ghosting than J/K, but more expensive.";
                case DLSSPreset.M: return "M: default for Performance. Image quality similar to L at a speed closer to J/K.";
                default: return "Default: the DLSS runtime picks the preset for each mode (may change with driver updates).";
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
                return "the native plugin is not active (Direct3D 12 required).";
            if (c.isEditor != 0)
                return "DLSS, DLSS Frame Generation and Reflex run in Windows player builds (the Editor preview uses FSR).";
            if (c.vendorId != 0x10DE)
                return "requires an NVIDIA GeForce RTX GPU.";
            if (c.slLoaded == 0)
                return "the NVIDIA files are not in this build, or NVIDIA's signature check failed. Add them in Unity: Tools > FrameBoost > Setup.";
            if (c.slInitResult > 0)
                return $"Streamline failed to initialise ({SlResult(c.slInitResult)}).";
            if (!FrameBoostRuntime.StreamlineOwnsPresent)
                return "Streamline is not attached to the swap chain (the plugin must be loaded at startup).";
            if (c.dlssSupport != 0)
                return c.dlssSupport == 2 ? "the NVIDIA driver is too old." : $"not supported on this system ({SlResult(c.dlssSupport)}).";
            return "unknown reason (see log).";
        }

        static string FrameGenReason(NativeCaps c)
        {
            if (!FrameBoostRuntime.NativeReady)
                return "The native plugin is not active (Direct3D 12 required).";
            if (c.isEditor != 0)
                return "Frame generation replaces the game's swap chain and therefore works in Windows player builds only.";
            if (FrameBoostRuntime.StartupProvider == FrameGenProvider.Off)
                return "The frame generation provider is Off for this session. Choose a provider below and restart.";
            if (c.swapchainKind == (int)SwapchainKind.None)
                return "No swap chain was intercepted. Make sure GfxPluginFrameBoost.dll has \"Load on startup\" enabled.";
            if (c.dlssgSupport > 0 && FrameBoostRuntime.StartupProvider == FrameGenProvider.DLSSG)
                return $"DLSS Frame Generation is not supported on this system ({SlResult(c.dlssgSupport)}).";
            if (c.ffxLoaded == 0)
                return "The AMD FidelityFX frame generation runtime was not found or failed signature verification.";
            return "The frame generation swap chain could not be created (see the Log tab).";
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
            Add(1 << 1, "Reflex not detected at runtime");
            Add(1 << 2, "HDR format not supported");
            Add(1 << 3, "common constants invalid");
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
