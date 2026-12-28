// In-game view of the Post Processing v2 stack (Shift+F11): the layers, the volumes, and what each camera gets after blending.
//
// Changes to an effect go to the volume's runtime copy of the profile, never to the profile asset. FrameBoost's own values are
// FrameBoostRuntime.Settings, the same ones as in the Shift+F10 menu. The buttons only call the public static methods below,
// so a script or a test can do the same. As in FrameBoostMenu, changes wait until the window is drawn.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

#pragma warning disable UAL0010, UAL0013 // Unity 6.7: these static values are kept between Play sessions on purpose

namespace FrameBoost.PostProcessing
{
    [AddComponentMenu("Rendering/FrameBoost Post Processing Panel")]
    public sealed class FrameBoostPostProcessPanel : MonoBehaviour
    {
        [Tooltip("Key that opens and closes the panel (with the modifiers below).")]
        public KeyCode toggleKey = KeyCode.F11;
        public EventModifiers toggleModifiers = EventModifiers.Shift;
        public bool startVisible;
        [Range(0.5f, 2.5f)] public float uiScale = 1f;
        public bool unlockCursorWhileOpen = true;
        public bool persistAcrossScenes = true;

        const int WindowId = 0x46425050; // "FBPP"
        const EventModifiers HotkeyModifiers = EventModifiers.Shift | EventModifiers.Control | EventModifiers.Alt | EventModifiers.Command;
        static readonly string[] Tabs = { "Layers", "Volumes", "Blend" };
        static readonly List<PostProcessVolume> s_panelVolumes = new List<PostProcessVolume>();
        static readonly Dictionary<Type, FieldInfo[]> s_fields = new Dictionary<Type, FieldInfo[]>();
        static readonly FieldInfo[] s_settingFields = typeof(FrameBoostSettings).GetFields(BindingFlags.Public | BindingFlags.Instance)
            .OrderBy(f => f.MetadataToken).ToArray();
        // Changes that make the history useless. Same ones as in FrameBoostMenu.
        static readonly HashSet<string> s_resetHistory = new HashSet<string>
            { "autoUpscaler", "upscaler", "quality", "dlssPreset", "dlss5", "hdrInputOverride", "autoExposure" };
        static readonly List<PostProcessVolume> s_tmp = new List<PostProcessVolume>();

        readonly FrameBoostGui _gui = new FrameBoostGui();
        readonly List<Action> _deferred = new List<Action>();
        readonly HashSet<int> _expanded = new HashSet<int>();
        Rect _window;
        bool _placed, _visible, _cursorSaved, _prevCursorVisible;
        CursorLockMode _prevLock;
        Vector2 _scroll;
        int _tab;
        PostProcessVolume[] _volumes = Array.Empty<PostProcessVolume>();
        PostProcessLayer[] _layers = Array.Empty<PostProcessLayer>();
        float _nextScan;

        public bool Visible
        {
            get => _visible;
            set
            {
                if (_visible == value)
                    return;
                _visible = value;
                useGUILayout = value;
                if (value)
                    Refresh();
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

        /// <summary>0 Layers, 1 Volumes, 2 Blend.</summary>
        public int Tab
        {
            get => _tab;
            set => _tab = Mathf.Clamp(value, 0, Tabs.Length - 1);
        }

        public void ExpandAll()
        {
            Refresh();
            foreach (PostProcessLayer l in _layers)
                if (l != null)
                    _expanded.Add(Key(l));
            foreach (PostProcessVolume v in _volumes)
            {
                if (v == null)
                    continue;
                _expanded.Add(Key(v));
                PostProcessProfile p = ProfileOf(v);
                if (p != null)
                    foreach (PostProcessEffectSettings e in p.settings)
                        if (e != null)
                            _expanded.Add(Key(v, e.GetType().FullName));
            }
        }

        public IReadOnlyList<PostProcessVolume> Volumes => _volumes;
        public IReadOnlyList<PostProcessLayer> Layers => _layers;

        void Awake()
        {
            if (persistAcrossScenes && transform.parent == null)
                DontDestroyOnLoad(gameObject);
            useGUILayout = false;
            Visible = startVisible;
        }

        void OnDisable() => Visible = false;
        void OnDestroy() => _gui.Dispose();

        void Update()
        {
            if (_visible && Time.unscaledTime >= _nextScan)
                Refresh();
        }

        public void Refresh()
        {
            _nextScan = Time.unscaledTime + 0.5f;
#if UNITY_6000_4_OR_NEWER // FindObjectsSortMode is deprecated since 6000.4
            PostProcessVolume[] volumes = FindObjectsByType<PostProcessVolume>(FindObjectsInactive.Include);
            PostProcessLayer[] layers = FindObjectsByType<PostProcessLayer>(FindObjectsInactive.Include);
#else
            PostProcessVolume[] volumes = FindObjectsByType<PostProcessVolume>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            PostProcessLayer[] layers = FindObjectsByType<PostProcessLayer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
#endif
            _volumes = volumes.OrderByDescending(v => v.priority).ThenBy(v => v.name).ToArray();
            _layers = layers.OrderBy(l => l.name).ToArray();
        }


        /// <summary>The runtime copy if there is one, otherwise the asset. Don't change it.</summary>
        public static PostProcessProfile ProfileOf(PostProcessVolume v) => v == null ? null : v.HasInstantiatedProfile() ? v.profile : v.sharedProfile;

        /// <summary>Returns the existing effect if the profile already has one of this type.</summary>
        public static PostProcessEffectSettings AddEffect(PostProcessVolume v, Type type)
        {
            PostProcessProfile p = v.profile; // this makes the runtime copy
            return p.HasSettings(type) ? p.settings.First(s => s.GetType() == type) : p.AddSettings(type);
        }

        public static void RemoveEffect(PostProcessVolume v, Type type)
        {
            PostProcessProfile p = v.profile;
            if (p.HasSettings(type))
                p.RemoveSettings(type);
        }

        public static void SetVolumeEnabled(PostProcessVolume v, bool on) => v.enabled = on;

        /// <summary>A null value only changes the override tick.</summary>
        public static bool SetParameter(PostProcessVolume v, Type effectType, string field, bool overrideState, object value)
        {
            PostProcessEffectSettings e = v.profile.settings.FirstOrDefault(s => s.GetType() == effectType);
            FieldInfo f = e == null ? null : effectType.GetField(field);
            if (f == null || !(f.GetValue(e) is ParameterOverride p))
                return false;
            p.overrideState = overrideState;
            if (value != null)
                p.GetType().GetField("value").SetValue(p, value);
            return true;
        }

        public static void SetEffectEnabled(PostProcessVolume v, Type effectType, bool on)
        {
            PostProcessEffectSettings e = v.profile.settings.FirstOrDefault(s => s.GetType() == effectType);
            if (e != null)
                e.enabled.Override(on);
        }

        /// <summary>Adds a global volume with the FrameBoost effect.</summary>
        public static PostProcessVolume AddFrameBoostVolume(int layer = 0)
        {
            var go = new GameObject("FrameBoost Volume (panel)") { layer = layer };
            var v = go.AddComponent<PostProcessVolume>();
            v.isGlobal = true;
            v.priority = 100f;
            var profile = ScriptableObject.CreateInstance<PostProcessProfile>();
            profile.name = "FrameBoost (panel)";
            profile.AddSettings<FrameBoostEffect>();
            v.profile = profile;
            s_panelVolumes.Add(v);
            return v;
        }

        public static void RemoveFrameBoostVolumes()
        {
            foreach (PostProcessVolume v in s_panelVolumes)
                if (v != null)
                    Destroy(v.gameObject);
            s_panelVolumes.Clear();
        }

        /// <summary>
        /// Sets a field of <see cref="FrameBoostSettings"/> by name and saves it. False if there is no such field or the type is wrong.
        /// </summary>
        public static bool SetSetting(string field, object value)
        {
            FieldInfo f = typeof(FrameBoostSettings).GetField(field);
            if (f == null || value == null || !f.FieldType.IsInstanceOfType(value))
                return false;
            f.SetValue(FrameBoostRuntime.Settings, value);
            if (s_resetHistory.Contains(field))
                FrameBoostRuntime.RequestHistoryReset();
            FrameBoostRuntime.Apply();
            return true;
        }

        public static object SettingValue(string field) => typeof(FrameBoostSettings).GetField(field)?.GetValue(FrameBoostRuntime.Settings);

        /// <summary>What the camera gets from this effect after blending.</summary>
        public static PostProcessEffectSettings Blended(PostProcessLayer layer, Type type)
        {
            MethodInfo m = typeof(PostProcessLayer).GetMethod(nameof(PostProcessLayer.GetSettings)).MakeGenericMethod(type);
            return m.Invoke(layer, null) as PostProcessEffectSettings;
        }

        /// <summary>Every parameter except "enabled", in the order they are declared.</summary>
        public static FieldInfo[] ParameterFields(Type type)
        {
            if (!s_fields.TryGetValue(type, out FieldInfo[] fields))
            {
                fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance)
                    .Where(f => typeof(ParameterOverride).IsAssignableFrom(f.FieldType) && f.Name != "enabled")
                    .OrderBy(f => f.MetadataToken).ToArray();
                s_fields[type] = fields;
            }
            return fields;
        }


        void OnGUI()
        {
            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == toggleKey && (e.modifiers & HotkeyModifiers) == (toggleModifiers & HotkeyModifiers))
            {
                Visible = !_visible;
                e.Use();
                return;
            }
            if (!_visible || e.type == EventType.Used)
                return;
            float scale = Mathf.Clamp(Screen.height / 1080f, 0.75f, 3f) * uiScale;
            _gui.Build(Mathf.Round(scale * 20f) / 20f);
            float width = _gui.Px(580), height = Mathf.Min(_gui.Px(860), Screen.height - _gui.Px(32));
            if (!_placed)
            {
                _window = new Rect(Screen.width - width - _gui.Px(24), _gui.Px(24), width, height);
                _placed = true;
            }
            _window.width = width;
            _window.height = height;
            GUISkin prevSkin = GUI.skin;
            GUI.skin = _gui.Skin;
            GUI.depth = -1001;
            _window = GUILayout.Window(WindowId, _window, DrawWindow, GUIContent.none, _gui.Window, GUILayout.Width(width), GUILayout.Height(height));
            _window.x = Mathf.Clamp(_window.x, 0f, Mathf.Max(0f, Screen.width - _window.width));
            _window.y = Mathf.Clamp(_window.y, 0f, Mathf.Max(0f, Screen.height - _window.height));
            GUI.skin = prevSkin;
            if (_deferred.Count > 0)
            {
                foreach (Action a in _deferred)
                {
                    try { a(); }
                    catch (Exception ex) { Debug.LogException(ex); }
                }
                _deferred.Clear();
                Refresh();
            }
        }

        void Defer(Action a) => _deferred.Add(a);

        void DrawWindow(int id)
        {
            FrameBoostGui g = _gui;
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical();
            GUILayout.Label("Post Processing", g.Title);
            GUILayout.Label($"FrameBoost · stack view · {(toggleModifiers & HotkeyModifiers) switch { EventModifiers.None => "", var m => m + "+" }}{toggleKey}", g.Subtitle);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("✕", g.CloseButton, GUILayout.Width(g.Px(28)), GUILayout.Height(g.Px(28))))
                Defer(() => Visible = false);
            GUILayout.EndHorizontal();
            int tab = g.Tabs(_tab, Tabs);
            if (tab != _tab)
                Defer(() => _tab = tab);
            _scroll = GUILayout.BeginScrollView(_scroll);
            switch (_tab)
            {
                case 0: DrawLayers(); break;
                case 1: DrawVolumes(); break;
                default: DrawBlend(); break;
            }
            GUILayout.EndScrollView();
            GUI.DragWindow(new Rect(0, 0, 10000, g.Px(60)));
        }

        bool Expanded(int key) => _expanded.Contains(key);
        void ToggleExpanded(int key) => Defer(() => { if (!_expanded.Remove(key)) _expanded.Add(key); });
        static int Key(UnityEngine.Object o, string extra = "") => o.GetHashCode() * 397 ^ extra.GetHashCode();

        void DrawLayers()
        {
            FrameBoostGui g = _gui;
            g.NoteText("FrameBoost runs on a camera while a volume with the FrameBoost effect reaches it; the stack then adds the FrameBoost " +
                       "Camera component. Without such a volume FrameBoost is off for that camera (unless a FrameBoost Camera was placed by hand).");
            if (_layers.Length == 0)
                g.NoteText("No PostProcessLayer in the loaded scenes.", FrameBoostGui.Warn);
            foreach (PostProcessLayer layer in _layers)
            {
                if (layer == null)
                    continue;
                Camera cam = layer.GetComponent<Camera>();
                var fbc = layer.GetComponent<FrameBoostCamera>();
                bool effect = layer.isActiveAndEnabled && FrameBoostVolumes.HasActiveEffect(layer);
                string summary = $"AA {layer.antialiasingMode} · FrameBoost {(fbc != null && fbc.isActiveAndEnabled ? "ON" : "off")}";
                int key = Key(layer);
                g.EffectRow(layer.name, summary, layer.enabled, true, Expanded(key), FrameBoostGui.Accent, out bool toggled, out bool expand);
                if (toggled) { PostProcessLayer l = layer; bool on = !layer.enabled; Defer(() => l.enabled = on); }
                if (expand) ToggleExpanded(key);
                if (!Expanded(key))
                    continue;

                g.Section("FrameBoost on this camera");
                g.InfoRow("Stack effect", effect ? "active (a volume with the FrameBoost effect reaches the camera)" : "none", effect ? FrameBoostGui.Good : FrameBoostGui.TextDim);
                g.InfoRow("Component", fbc == null ? "none" : (FrameBoostVolumes.IsManagedByStack(fbc) ? "added by the stack" : "placed by hand") +
                                                              (fbc.enabled ? ", enabled" : ", disabled"));
                if (fbc != null)
                    g.InfoRow("Upscaling", fbc.IsUpscaling ? $"{FrameBoostRuntime.EffectiveUpscaler} {QualityName(FrameBoostRuntime.Settings.quality)} {fbc.RenderSize.x}x{fbc.RenderSize.y} -> {fbc.DisplaySize.x}x{fbc.DisplaySize.y}" : "no");
                g.InfoRow("Values (saved)", SettingsSummary(FrameBoostRuntime.Settings));
                GUILayout.BeginHorizontal();
                if (g.Button("Add FrameBoost volume")) { int lay = FirstLayer(layer.volumeLayer); Defer(() => AddFrameBoostVolume(lay)); }
                if (g.Button("Remove panel volumes")) Defer(RemoveFrameBoostVolumes);
                GUILayout.EndHorizontal();

                g.Section("Layer");
                g.InfoRow("Camera", cam != null ? $"{cam.name} ({cam.pixelWidth}x{cam.pixelHeight})" : "—");
                g.InfoRow("Volume trigger", layer.volumeTrigger != null ? layer.volumeTrigger.name : "none (only global volumes)");
                g.InfoRow("Volume layer", LayerNames(layer.volumeLayer));
                string[] aa = Enum.GetNames(typeof(PostProcessLayer.Antialiasing));
                int aaSel = Seg((int)layer.antialiasingMode, aa.Select(Nice).ToArray(), 0f);
                if (aaSel != (int)layer.antialiasingMode) { PostProcessLayer l = layer; Defer(() => l.antialiasingMode = (PostProcessLayer.Antialiasing)aaSel); }
                if (layer.antialiasingMode == PostProcessLayer.Antialiasing.TemporalAntialiasing)
                    g.NoteText("TAA conflicts with FrameBoost's own jitter; use No Anti-aliasing, FXAA or SMAA.", FrameBoostGui.Warn);
                bool nan = g.Switch("Stop NaN propagation", layer.stopNaNPropagation);
                if (nan != layer.stopNaNPropagation) { PostProcessLayer l = layer; Defer(() => l.stopNaNPropagation = nan); }
                bool direct = g.Switch("Directly to camera target", layer.finalBlitToCameraTarget, true,
                    layer.finalBlitToCameraTarget ? "On: FrameBoost's output is discarded. Turn it off." : null);
                if (direct != layer.finalBlitToCameraTarget) { PostProcessLayer l = layer; Defer(() => l.finalBlitToCameraTarget = direct); }
                bool fog = g.Switch("Deferred fog", layer.fog.enabled);
                if (fog != layer.fog.enabled) { PostProcessLayer l = layer; Defer(() => l.fog.enabled = fog); }

                g.Section("Components (in order)");
                var sb = new StringBuilder();
                foreach (Component c in layer.GetComponents<Component>())
                    if (c != null)
                        sb.Append(sb.Length > 0 ? " › " : "").Append(c.GetType().Name);
                g.NoteText(sb.ToString());

                g.Section("Volumes reaching this camera");
                s_tmp.Clear();
                if (layer.isActiveAndEnabled)
                    PostProcessManager.instance.GetActiveVolumes(layer, s_tmp);
                if (s_tmp.Count == 0)
                    g.NoteText("none");
                foreach (PostProcessVolume v in s_tmp)
                    g.InfoRow(v.name, $"{(v.isGlobal ? "global" : "local")} · priority {v.priority:0.##} · weight {v.weight:0.##} · {ProfileName(v)}");
            }
        }

        void DrawVolumes()
        {
            FrameBoostGui g = _gui;
            g.NoteText("Edits change each volume's runtime profile copy, never the asset.");
            if (_volumes.Length == 0)
                g.NoteText("No PostProcessVolume in the loaded scenes.", FrameBoostGui.Warn);
            Type[] known = PostProcessManager.instance.settingsTypes.Keys.OrderBy(t => t.Name).ToArray();
            foreach (PostProcessVolume v in _volumes)
            {
                if (v == null)
                    continue;
                PostProcessProfile p = ProfileOf(v);
                int count = p != null ? p.settings.Count : 0;
                bool hasFb = p != null && p.settings.Any(s => s is FrameBoostEffect);
                string summary = $"{(v.isGlobal ? "global" : "local")} · p {v.priority:0.##} · w {v.weight:0.##} · {count} effects{(hasFb ? " · FrameBoost" : "")}";
                int key = Key(v);
                g.EffectRow(v.name, summary, v.enabled, true, Expanded(key), hasFb ? FrameBoostGui.Nvidia : FrameBoostGui.Accent, out bool toggled, out bool expand);
                if (toggled) { PostProcessVolume vv = v; bool on = !v.enabled; Defer(() => SetVolumeEnabled(vv, on)); }
                if (expand) ToggleExpanded(key);
                if (!Expanded(key))
                    continue;

                bool global = g.Switch("Global", v.isGlobal);
                if (global != v.isGlobal) { PostProcessVolume vv = v; Defer(() => vv.isGlobal = global); }
                float prio = g.Slider("Priority", v.priority, Mathf.Min(-100f, v.priority), Mathf.Max(100f, v.priority), x => x.ToString("0"), true, 1f);
                if (!Mathf.Approximately(prio, v.priority)) { PostProcessVolume vv = v; Defer(() => vv.priority = prio); }
                float weight = g.Slider("Weight", v.weight, 0f, 1f, x => x.ToString("0.00"), true, 0.01f);
                if (!Mathf.Approximately(weight, v.weight)) { PostProcessVolume vv = v; Defer(() => vv.weight = weight); }
                if (!v.isGlobal)
                {
                    float blend = g.Slider("Blend distance", v.blendDistance, 0f, Mathf.Max(50f, v.blendDistance), x => x.ToString("0.0"), true, 0.1f);
                    if (!Mathf.Approximately(blend, v.blendDistance)) { PostProcessVolume vv = v; Defer(() => vv.blendDistance = blend); }
                }
                g.InfoRow("Layer", LayerMask.LayerToName(v.gameObject.layer));
                g.InfoRow("Profile", ProfileName(v));
                if (p == null)
                    continue;

                g.Section("Effects");
                foreach (PostProcessEffectSettings effect in p.settings.OrderByDescending(s => s is FrameBoostEffect).ToArray())
                {
                    if (effect == null)
                        continue;
                    Type t = effect.GetType();
                    FieldInfo[] fields = ParameterFields(t);
                    int ekey = Key(v, t.FullName);
                    bool fb = effect is FrameBoostEffect;
                    string esummary = fb ? "switch · values: saved settings"
                                         : $"{fields.Count(f => ((ParameterOverride)f.GetValue(effect)).overrideState)} of {fields.Length} ticked";
                    g.EffectRow(EffectName(t), esummary, effect.enabled.value, true, Expanded(ekey),
                        fb ? FrameBoostGui.Nvidia : FrameBoostGui.Accent, out bool etog, out bool eexp);
                    if (etog) { PostProcessVolume vv = v; bool on = !effect.enabled.value; Defer(() => SetEffectEnabled(vv, t, on)); }
                    if (eexp) ToggleExpanded(ekey);
                    if (!Expanded(ekey))
                        continue;
                    if (fb)
                        DrawFrameBoostSettings();
                    foreach (FieldInfo f in fields)
                        DrawParameter(v, t, f, (ParameterOverride)f.GetValue(effect));
                    if (g.Button("Remove " + EffectName(t))) { PostProcessVolume vv = v; Defer(() => RemoveEffect(vv, t)); }
                }

                g.Section("Add effect");
                Type[] missing = known.Where(t => !p.HasSettings(t)).ToArray();
                for (int i = 0; i < missing.Length; i += 3)
                {
                    GUILayout.BeginHorizontal();
                    for (int k = i; k < Mathf.Min(i + 3, missing.Length); k++)
                    {
                        Type t = missing[k];
                        if (g.Button("+ " + EffectName(t), 170f)) { PostProcessVolume vv = v; Defer(() => AddEffect(vv, t)); }
                    }
                    GUILayout.EndHorizontal();
                }
                if (missing.Length == 0)
                    g.NoteText("Every effect type is in this profile.");
            }
        }

        void DrawFrameBoostSettings()
        {
            _gui.NoteText("The on box switches FrameBoost for the cameras this volume reaches. The values below are FrameBoost's saved " +
                          "settings: the same values as the Shift+F10 menu, shared by every FrameBoost volume, saved and loaded at the next start.");
            FrameBoostSettings s = FrameBoostRuntime.Settings;
            foreach (FieldInfo f in s_settingFields)
            {
                object value = f.GetValue(s);
                object nv = EditValue(Nice(f.Name), f, value, true);
                if (nv != null && !nv.Equals(value)) { string name = f.Name; Defer(() => SetSetting(name, nv)); }
            }
        }

        void DrawParameter(PostProcessVolume v, Type effectType, FieldInfo f, ParameterOverride p)
        {
            FrameBoostGui g = _gui;
            FieldInfo vf = p.GetType().GetField("value");
            object value = vf.GetValue(p);
            string label = Nice(f.Name);
            GUILayout.BeginHorizontal();
            bool ov = GUILayout.Toggle(p.overrideState, GUIContent.none, GUILayout.Width(g.Px(20)));
            if (ov != p.overrideState) { PostProcessVolume vv = v; Defer(() => SetParameter(vv, effectType, f.Name, ov, null)); }
            GUILayout.BeginVertical();
            object nv = EditValue(label, f, value, p.overrideState);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            if (nv != null && !nv.Equals(value)) { PostProcessVolume vv = v; Defer(() => SetParameter(vv, effectType, f.Name, true, nv)); }
        }

        // Null = nothing to change, or a type we can only show.
        object EditValue(string label, FieldInfo f, object value, bool enabled)
        {
            FrameBoostGui g = _gui;
            switch (value)
            {
                case bool b:
                    return g.Switch(label, b, enabled);
                case float fl:
                {
                    Range(f, fl, out float min, out float max);
                    return g.Slider(label, fl, min, max, x => x.ToString("0.###"), enabled);
                }
                case int i:
                {
                    Range(f, i, out float min, out float max);
                    return Mathf.RoundToInt(g.Slider(label, i, min, max, x => x.ToString("0"), enabled, 1f));
                }
                case Enum en:
                {
                    Array values = Enum.GetValues(en.GetType());
                    string[] names = values.Cast<Enum>().Select(EnumLabel).ToArray();
                    int sel = Array.IndexOf(values, en);
                    GUILayout.Label(label, enabled ? g.Label : g.LabelDim);
                    if (names.Length <= 6)
                        sel = Seg(sel, names, 26f);
                    else if (g.Button($"‹ {names[sel]} ›"))
                        sel = (sel + 1) % names.Length;
                    return values.GetValue(sel);
                }
                case Color c:
                {
                    GUILayout.Label(label, enabled ? g.Label : g.LabelDim);
                    float hdr = Mathf.Max(1f, c.maxColorComponent);
                    return new Color(g.Slider("  R", c.r, 0f, hdr, x => x.ToString("0.###"), enabled), g.Slider("  G", c.g, 0f, hdr, x => x.ToString("0.###"), enabled),
                                     g.Slider("  B", c.b, 0f, hdr, x => x.ToString("0.###"), enabled), g.Slider("  A", c.a, 0f, 1f, x => x.ToString("0.###"), enabled));
                }
                case Vector2 v2:
                    GUILayout.Label(label, enabled ? g.Label : g.LabelDim);
                    return new Vector2(Comp(g, "  X", v2.x, enabled), Comp(g, "  Y", v2.y, enabled));
                case Vector3 v3:
                    GUILayout.Label(label, enabled ? g.Label : g.LabelDim);
                    return new Vector3(Comp(g, "  X", v3.x, enabled), Comp(g, "  Y", v3.y, enabled), Comp(g, "  Z", v3.z, enabled));
                case Vector4 v4:
                    GUILayout.Label(label, enabled ? g.Label : g.LabelDim);
                    return new Vector4(Comp(g, "  X", v4.x, enabled), Comp(g, "  Y", v4.y, enabled), Comp(g, "  Z", v4.z, enabled), Comp(g, "  W", v4.w, enabled));
                case Texture tex:
                    g.InfoRow(label, tex.name);
                    return null;
                case null:
                    g.InfoRow(label, "none");
                    return null;
                default:
                    g.InfoRow(label, value is Spline ? "curve (read-only here)" : value.ToString());
                    return null;
            }
        }

        // Like Segmented, but uses several rows when the labels are too long for one.
        int Seg(int selected, string[] labels, float indent)
        {
            FrameBoostGui g = _gui;
            float avail = _window.width - g.Px(64 + indent); // padding and scroll bar
            float widest = labels.Max(l => g.SegText.CalcSize(new GUIContent(l)).x) + g.Px(16);
            int perRow = Mathf.Clamp(Mathf.FloorToInt(avail / widest), 1, labels.Length);
            if (perRow >= labels.Length)
                return g.Segmented(selected, labels);
            for (int start = 0; start < labels.Length; start += perRow)
            {
                int n = Mathf.Min(perRow, labels.Length - start);
                string[] row = new string[perRow];
                bool[] enabled = new bool[perRow];
                for (int i = 0; i < perRow; i++)
                {
                    row[i] = i < n ? labels[start + i] : "";
                    enabled[i] = i < n;
                }
                int inRow = selected >= start && selected < start + n ? selected - start : -1;
                int picked = g.Segmented(inRow, row, enabled);
                if (picked != inRow && picked >= 0 && picked < n)
                    selected = start + picked;
            }
            return selected;
        }

        static float Comp(FrameBoostGui g, string label, float x, bool enabled)
        {
            float span = Mathf.Max(1f, Mathf.Abs(x) * 2f);
            return g.Slider(label, x, -span, span, v => v.ToString("0.###"), enabled);
        }

        // From the field's attributes, otherwise around the current value.
        static void Range(FieldInfo f, float value, out float min, out float max)
        {
            var range = f.GetCustomAttribute<RangeAttribute>();
            if (range != null) { min = range.min; max = range.max; return; }
            var lo = f.GetCustomAttribute<UnityEngine.Rendering.PostProcessing.MinAttribute>();
            var hi = f.GetCustomAttribute<UnityEngine.Rendering.PostProcessing.MaxAttribute>();
            min = lo != null ? lo.min : Mathf.Min(0f, value * 2f);
            max = hi != null ? hi.max : Mathf.Max(min + 1f, value * 2f, 1f);
        }

        void DrawBlend()
        {
            FrameBoostGui g = _gui;
            g.NoteText("What each camera gets after PPv2 blends every volume that reaches it (updated once per frame).");
            Type[] known = PostProcessManager.instance.settingsTypes.Keys.OrderBy(t => t.Name).ToArray();
            foreach (PostProcessLayer layer in _layers)
            {
                if (layer == null || !layer.isActiveAndEnabled)
                    continue;
                g.Section(layer.name);
                g.InfoRow("FrameBoost", FrameBoostVolumes.HasActiveEffect(layer) ? "on (stack)" : "off (no FrameBoost volume)", FrameBoostGui.Nvidia);
                g.InfoRow("  values (saved)", SettingsSummary(FrameBoostRuntime.Settings));
                var off = new List<string>();
                foreach (Type t in known)
                {
                    PostProcessEffectSettings b = Blended(layer, t);
                    if (b == null || !b.enabled.value)
                    {
                        off.Add(EffectName(t));
                        continue;
                    }
                    GUILayout.Label(EffectName(t), g.Label);
                    foreach (FieldInfo f in ParameterFields(t))
                    {
                        object val = ((ParameterOverride)f.GetValue(b)).GetType().GetField("value").GetValue(f.GetValue(b));
                        g.InfoRow("  " + Nice(f.Name), Format(val));
                    }
                }
                g.NoteText("Off: " + (off.Count > 0 ? string.Join(", ", off) : "none"));
            }
        }


        static string SettingsSummary(FrameBoostSettings s) =>
            $"{(s.autoUpscaler ? "Auto" : s.upscaler.ToString())} {QualityName(s.quality)}, sharpness {s.fsrSharpness:0.00}, " +
            $"FG {(s.frameGeneration ? "on x" + s.frameGenMultiplier : "off")}, Reflex {s.reflex}, DLSS 5 {(s.dlss5 ? $"on ({s.dlss5Passes} pass)" : "off")}";

        static string Format(object v) => v switch
        {
            null => "none",
            Enum e => EnumLabel(e),
            float f => f.ToString("0.###"),
            Color c => $"({c.r:0.##}, {c.g:0.##}, {c.b:0.##}, {c.a:0.##})",
            Texture t => t.name,
            Spline _ => "curve",
            _ => v.ToString(),
        };

        /// <summary>The InspectorName if it has one, otherwise the name with spaces.</summary>
        public static string EnumLabel(Enum value)
        {
            var a = value.GetType().GetField(value.ToString())?.GetCustomAttribute<InspectorNameAttribute>();
            return a != null ? a.displayName : Nice(value.ToString());
        }

        public static string QualityName(UpscaleQuality q) =>
            q != UpscaleQuality.NativeAA ? EnumLabel(q) : FrameBoostRuntime.EffectiveUpscaler == Upscaler.DLSS ? "DLAA" : "Native AA";

        static string EffectName(Type t)
        {
            PostProcessManager.instance.settingsTypes.TryGetValue(t, out PostProcessAttribute a);
            string menu = a != null ? a.menuItem : t.Name;
            int slash = menu.LastIndexOf('/');
            return slash >= 0 ? menu.Substring(slash + 1) : menu;
        }

        static string ProfileName(PostProcessVolume v)
        {
            if (v.HasInstantiatedProfile()) // the copy has no name of its own
                return (v.sharedProfile != null ? v.sharedProfile.name : v.profile != null && v.profile.name.Length > 0 ? v.profile.name : "runtime profile") + " (runtime copy)";
            return v.sharedProfile != null ? v.sharedProfile.name : "none";
        }

        static string LayerNames(LayerMask mask)
        {
            var names = new List<string>();
            for (int i = 0; i < 32; i++)
                if ((mask.value & (1 << i)) != 0)
                    names.Add(string.IsNullOrEmpty(LayerMask.LayerToName(i)) ? i.ToString() : LayerMask.LayerToName(i));
            return names.Count == 0 ? "Nothing" : names.Count == 32 ? "Everything" : string.Join(", ", names);
        }

        static int FirstLayer(LayerMask mask)
        {
            for (int i = 0; i < 32; i++)
                if ((mask.value & (1 << i)) != 0)
                    return i;
            return 0;
        }

        // "dlss5LocalTone" becomes "Dlss5 Local Tone".
        static string Nice(string s)
        {
            if (string.IsNullOrEmpty(s))
                return s;
            if (s.StartsWith("m_"))
                s = s.Substring(2);
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (i > 0 && char.IsUpper(c) && !char.IsUpper(s[i - 1]))
                    sb.Append(' ');
                sb.Append(i == 0 ? char.ToUpperInvariant(c) : c);
            }
            return sb.ToString();
        }
    }
}
