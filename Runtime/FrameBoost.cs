// Settings and public API.
// Frame order: OnFrameStart, scripts, OnSimulationEnd, OnPrepareCameras, camera rendering, OnUiDrawn, OnRenderEnd, Present.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.Rendering;

#pragma warning disable UAL0010, UAL0013 // static values stay when Play mode starts again
#if !(UNITY_STANDALONE_WIN || UNITY_EDITOR)
#pragma warning disable CS0067, CS0169, CS0414, CS0649 // some fields are only used on Windows
#endif

namespace FrameBoost
{
    /// <summary>
    /// All settings. Call <see cref="FrameBoostRuntime.Apply"/> after you change one. The [Range] values are the slider limits in the menu and the panel.
    /// </summary>
    [Serializable]
    public class FrameBoostSettings
    {
        public bool autoUpscaler = true;
        public Upscaler upscaler = Upscaler.DLSS;      // used when autoUpscaler is false
        public UpscaleQuality quality = UpscaleQuality.Quality;
        public DLSSPreset dlssPreset = DLSSPreset.L; // K is NVIDIA's default but ghosts on thin moving edges
        [Range(0, 1)] public float fsrSharpness = 0.3f; // 0 = off
        public bool frameGeneration = false;
        [Range(2, 6)] public int frameGenMultiplier = 2; // DLSS: limited by the graphics card, FSR: always 2x
        public bool frameGenDynamic = false;
        [Range(0, 480)] public float frameGenDynamicTargetFps = 0f; // 0 = refresh rate of the display
        public ReflexMode reflex = ReflexMode.On;
        [Range(0, 360)] public float frameLimitFps = 0f; // 0 = no limit
        public bool dlss5 = true;
        [Range(0, 2)] public float dlss5Intensity = 1f;  // -1 = DLSS 5's own default, for all values below
        [Range(-1, 8)] public int dlss5Style = -1;
        [Range(-1, 4)] public float dlss5LocalStructure = -1f;
        [Range(-1, 4)] public float dlss5LocalTone = -1f;
        [Range(-1, 4)] public float dlss5SkinStructure = -1f; // -1 = same as local structure
        [Range(0, 8)] public int dlss5Preset = 0;        // needs a restart
        [Range(1, 10)] public int dlss5Passes = 1;
        [Range(-1, 2)] public float dlss5GlobalTone = -1f;
        [Range(-1, 1)] public int dlss5AutoMask = -1;    // -1 = default, 0 = off, 1 = on
        public bool applyMipBias = true;
        [Range(-1, 1)] public int hdrInputOverride = -1; // -1 = auto, 0 = LDR, 1 = HDR
        public bool autoExposure = false;
        public bool debugView = false;

        public FrameBoostSettings Clone() => (FrameBoostSettings)MemberwiseClone();
    }

    /// <summary>Public API. Main thread only.</summary>
    public static class FrameBoostRuntime
    {
        const string PrefsKey = "FrameBoost.Settings";

        static bool s_initialized;
        static bool s_nativeLoaded;
        static NativeCaps s_caps;
        static IntPtr s_renderEvent;
        static uint s_frameIndex;
        static CommandBuffer s_markerCmd;
        static int s_startupProvider = (int)FrameGenProvider.Auto;
        static int s_startupStreamline = 1, s_startupFfx = 1, s_startupOta, s_startupVerbose;
        static int s_savedProvider = -1; // -1 = not changed yet

        /// <summary>The active settings. Don't cache the reference, <see cref="ResetToDefaults"/> replaces the object.</summary>
        public static FrameBoostSettings Settings { get; private set; } = new FrameBoostSettings();
        public static NativeCaps Caps => s_caps;
        /// <summary>For CommandBuffer.IssuePluginEventAndData. Zero if the plugin isn't loaded.</summary>
        public static IntPtr RenderEventFunc => s_renderEvent;
        public static uint FrameIndex => s_frameIndex;

        /// <summary>Set to false in menus, loading screens and cutscenes to pause Frame Generation.</summary>
        public static bool GameplayFrames { get; set; } = true;

        /// <summary>Raised for every plugin message. Level: 0 = info, 1 = warning, 2 = error.</summary>
        public static event Action<int, string> NativeLog;
        /// <summary>The last 200 messages, prefixed with "I ", "W " or "E ".</summary>
        public static readonly List<string> RecentLog = new List<string>();

        static bool s_resetRequested;
        /// <summary>Call after a camera cut or teleport. Otherwise the previous frames smear into the new one.</summary>
        public static void RequestHistoryReset() => s_resetRequested = true;
        internal static bool ConsumeReset()
        {
            bool r = s_resetRequested;
            s_resetRequested = false;
            return r;
        }

        // In the Editor this checks the build target, so Play mode behaves like the selected platform.
        internal static bool OnWindows =>
#if UNITY_STANDALONE_WIN
            Application.platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor;
#else
            false;
#endif

        public static bool NativeReady => s_nativeLoaded && s_caps.isD3D12 != 0;
        public static bool IsEditor => s_caps.isEditor != 0;
        public static SwapchainKind Swapchain => (SwapchainKind)s_caps.swapchainKind;
        /// <summary>True if NVIDIA Streamline owns the swap chain, which DLSS, Reflex and DLSS 5 require. Needs "Load on startup" on the plugin.</summary>
        public static bool StreamlineOwnsPresent => Swapchain == SwapchainKind.Streamline || Swapchain == SwapchainKind.StreamlineOverFSR;

        // 0 means supported
        public static bool DlssAvailable => NativeReady && s_caps.dlssSupport == 0 && StreamlineOwnsPresent;
        public static bool FsrAvailable => NativeReady && s_caps.ffxLoaded != 0;
        public static bool DlssgAvailable => NativeReady && s_caps.fgProviderActive == (int)FrameGenProvider.DLSSG;
        public static bool FsrFrameGenAvailable => NativeReady && s_caps.fgProviderActive == (int)FrameGenProvider.FSR && s_caps.ffxFgReady != 0;
        public static bool FrameGenAvailable => DlssgAvailable || FsrFrameGenAvailable;
        public static bool ReflexAvailable => NativeReady && s_caps.vendorId == 0x10DE && s_caps.reflexSupport == 0 && StreamlineOwnsPresent;
        public static bool Dlss5Available => Dlss5OnAmd || (NativeReady && StreamlineOwnsPresent && (s_caps.dlssNrSupport == 0 || s_caps.dlssNrBridge != 0));
        /// <summary>
        /// DLSS 5 on a Radeon RX 9000. Experimental.
        /// If false, <see cref="NativeCaps.DlssNrAmdText"/> has the reason.
        /// </summary>
        public static bool Dlss5OnAmd => NativeReady && s_caps.dlssNrAmdState != 0;
        /// <summary>2 = one generated frame per rendered frame, 1 = no Frame Generation.</summary>
        public static int MaxFrameGenMultiplier => DlssgAvailable ? Mathf.Max(2, s_caps.dlssgMaxFramesToGenerate + 1) : FsrFrameGenAvailable ? 2 : 1;

        public static FrameGenProvider StartupProvider => (FrameGenProvider)s_startupProvider;
        public static bool RestartRequired => s_savedProvider >= 0 && s_savedProvider != s_startupProvider;
        public static FrameGenProvider PendingProvider => s_savedProvider >= 0 ? (FrameGenProvider)s_savedProvider : StartupProvider;

        public static Upscaler EffectiveUpscaler
        {
            get
            {
                if (!NativeReady)
                    return Upscaler.Off;
                Upscaler wanted = Settings.autoUpscaler ? (DlssAvailable ? Upscaler.DLSS : Upscaler.FSR) : Settings.upscaler;
                if (wanted == Upscaler.DLSS && !DlssAvailable)
                    wanted = FsrAvailable ? Upscaler.FSR : Upscaler.Off;
                if (wanted == Upscaler.FSR && !FsrAvailable)
                    wanted = Upscaler.Off;
                return wanted;
            }
        }

        public static bool EffectiveFrameGeneration => Settings.frameGeneration && FrameGenAvailable && GameplayFrames;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Initialize()
        {
            if (s_initialized)
                return;
            s_initialized = true;
            LoadSettings();
            ApplyFrameLimitFallback();
            if (!OnWindows)
                return;
            try
            {
                if (FrameBoostNative.FB_GetApiVersion() != FrameBoostNative.ApiVersion)
                {
                    Debug.LogError("[FrameBoost] Native plugin API version mismatch - reimport the package");
                    return;
                }
                s_renderEvent = FrameBoostNative.FB_GetRenderEventFunc();
                FrameBoostNative.FB_GetStartupConfig(out s_startupProvider, out s_startupStreamline, out s_startupFfx, out s_startupOta, out s_startupVerbose);
                s_nativeLoaded = true;
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
            {
                Debug.LogWarning("[FrameBoost] GfxPluginFrameBoost.dll not available: " + e.Message);
                return;
            }
            s_caps.structSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeCaps>(); // checked by the plugin
            RefreshCaps();
            s_markerCmd = new CommandBuffer { name = "FrameBoost markers" };
            InstallPlayerLoop();
            Apply(); // send again, now that the hardware support is known
            Application.quitting += () => PlayerPrefs.Save();
        }

        // Fields missing from older saves keep their default.
        static void LoadSettings()
        {
            string json = PlayerPrefs.GetString(PrefsKey, "");
            if (string.IsNullOrEmpty(json))
                return;
            try
            {
                JsonUtility.FromJsonOverwrite(json, Settings);
            }
            catch (Exception)
            {
                Settings = new FrameBoostSettings();
            }
        }
#endif

        public static void ResetToDefaults()
        {
            Settings = new FrameBoostSettings();
            RequestHistoryReset();
            Apply();
        }

        /// <summary>Validates, applies and saves the settings. Only does something on Windows.</summary>
        public static void Apply()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR
            FrameBoostSettings s = Settings;
            s.frameGenMultiplier = Mathf.Clamp(s.frameGenMultiplier, 2, 6);
            s.fsrSharpness = Mathf.Clamp01(s.fsrSharpness);
            s.frameLimitFps = Mathf.Max(0f, s.frameLimitFps);
            if (NeedsReflex(s, DlssgAvailable) && s.reflex == ReflexMode.Off)
            {
                s.reflex = ReflexMode.On;
                Debug.Log("[FrameBoost] DLSS Frame Generation needs Reflex, so Reflex is on now");
            }
            PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(s));
            ApplyFrameLimitFallback();
            PushNative(s_lastHdr);
#endif
        }

        internal static bool NeedsReflex(FrameBoostSettings s, bool dlssFrameGeneration) => s.frameGeneration && dlssFrameGeneration;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR
        static bool s_lastHdr;
        static int s_gameTargetFrameRate = int.MinValue;

        // Reflex has a frame limiter, but only on NVIDIA. Everywhere else use Unity's, which needs VSync off.
        static void ApplyFrameLimitFallback()
        {
            bool useFallback = OnWindows && Settings.frameLimitFps > 0f && !ReflexAvailable;
            if (useFallback)
            {
                if (s_gameTargetFrameRate == int.MinValue)
                    s_gameTargetFrameRate = Application.targetFrameRate;
                Application.targetFrameRate = Mathf.RoundToInt(Settings.frameLimitFps);
            }
            else if (s_gameTargetFrameRate != int.MinValue)
            {
                Application.targetFrameRate = s_gameTargetFrameRate;
                s_gameTargetFrameRate = int.MinValue;
            }
        }

        internal static void PushNative(bool hdr)
        {
            s_lastHdr = hdr;
            if (!s_nativeLoaded)
                return;
            FrameBoostSettings s = Settings;
            var n = new NativeSettings
            {
                upscaler = (int)EffectiveUpscaler,
                quality = (int)s.quality,
                dlssPreset = (int)s.dlssPreset,
                sharpness = s.fsrSharpness,
                frameGeneration = EffectiveFrameGeneration ? 1 : 0,
                framesToGenerate = Mathf.Clamp(s.frameGenMultiplier - 1, 1, 5),
                fgDynamic = s.frameGenDynamic ? 1 : 0,
                fgDynamicTargetFps = s.frameGenDynamicTargetFps,
                reflexMode = (int)s.reflex,
                frameLimitFps = s.frameLimitFps,
                dlss5 = s.dlss5 && Dlss5Available ? 1 : 0,
                hdr = hdr ? 1 : 0,
                autoExposure = s.autoExposure ? 1 : 0,
                debugView = s.debugView ? 1 : 0,
                dlss5Intensity = s.dlss5Intensity,
                dlss5Style = s.dlss5Style,
                dlss5LocalStructure = s.dlss5LocalStructure,
                dlss5LocalTone = s.dlss5LocalTone,
                dlss5SkinStructure = s.dlss5SkinStructure,
                dlss5Preset = s.dlss5Preset,
                dlss5Passes = s.dlss5Passes,
                dlss5GlobalTone = s.dlss5GlobalTone,
                dlss5AutoMask = s.dlss5AutoMask,
            };
            FrameBoostNative.FB_SetSettings(ref n);
        }
#endif

        /// <summary>Saves the Frame Generation type for the next start.</summary>
        public static void SetStartupProvider(FrameGenProvider provider)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR
            if (!s_nativeLoaded)
                return;
            if (FrameBoostNative.FB_SaveStartupConfig((int)provider, s_startupStreamline, s_startupFfx, s_startupOta, s_startupVerbose) != 0)
                s_savedProvider = (int)provider;
#endif
        }

        public static Vector2Int GetRenderSize(Upscaler upscaler, UpscaleQuality quality, Vector2Int display)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR
            if (upscaler != Upscaler.Off && s_nativeLoaded)
            {
                FrameBoostNative.FB_GetRenderSize((int)upscaler, (int)quality, (uint)display.x, (uint)display.y, out uint w, out uint h);
                return new Vector2Int(Mathf.Clamp((int)w, 1, display.x), Mathf.Clamp((int)h, 1, display.y));
            }
#endif
            return display;
        }

        /// <summary>Raised every frame, right before the cameras render.</summary>
        public static event Action BeforeCameras;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR
        static void RefreshCaps()
        {
            if (s_nativeLoaded)
                FrameBoostNative.FB_GetCaps(ref s_caps);
        }

        static void PumpLog()
        {
            while (FrameBoostNative.TryPopLog(out int level, out string msg))
            {
                if (level >= 2) Debug.LogError(msg);
                else if (level == 1) Debug.LogWarning(msg);
                else Debug.Log(msg);
                if (RecentLog.Count >= 200)
                    RecentLog.RemoveAt(0);
                RecentLog.Add((level >= 2 ? "E " : level == 1 ? "W " : "I ") + msg);
                NativeLog?.Invoke(level, msg);
            }
        }

        struct FrameStart { }
        struct SimulationEnd { }
        struct PrepareCameras { }
        struct UiDrawn { }
        struct RenderEnd { }

        static void InstallPlayerLoop()
        {
            PlayerLoopSystem root = PlayerLoop.GetCurrentPlayerLoop();
            Insert(ref root, typeof(Initialization), new PlayerLoopSystem { type = typeof(FrameStart), updateDelegate = OnFrameStart }, before: null);
            Insert(ref root, typeof(PostLateUpdate), new PlayerLoopSystem { type = typeof(SimulationEnd), updateDelegate = OnSimulationEnd }, before: null);
            // has to run before any OnPreCull, whatever the order of the components on the camera
            Insert(ref root, typeof(PostLateUpdate), new PlayerLoopSystem { type = typeof(PrepareCameras), updateDelegate = OnPrepareCameras },
                before: typeof(PostLateUpdate.FinishFrameRendering));
            Insert(ref root, typeof(PostLateUpdate), new PlayerLoopSystem { type = typeof(UiDrawn), updateDelegate = OnUiDrawn },
                before: typeof(PostLateUpdate.PlayerSendFrameComplete));
            // has to run before Present
            Insert(ref root, typeof(PostLateUpdate), new PlayerLoopSystem { type = typeof(RenderEnd), updateDelegate = OnRenderEnd },
                before: typeof(PostLateUpdate.PresentAfterDraw));
            PlayerLoop.SetPlayerLoop(root);
        }

        // before == null inserts it first, an unknown type last
        static void Insert(ref PlayerLoopSystem root, Type phase, PlayerLoopSystem system, Type before)
        {
            for (int i = 0; i < root.subSystemList.Length; i++)
            {
                if (root.subSystemList[i].type != phase)
                    continue;
                var list = new List<PlayerLoopSystem>(root.subSystemList[i].subSystemList ?? Array.Empty<PlayerLoopSystem>());
                int at = before == null ? 0 : list.FindIndex(s => s.type == before);
                list.Insert(at < 0 ? list.Count : at, system);
                root.subSystemList[i].subSystemList = list.ToArray();
                return;
            }
        }

        static void OnFrameStart()
        {
            s_frameIndex = FrameBoostNative.FB_BeginFrame();
            RefreshCaps();
            PumpLog();
        }

        static void OnSimulationEnd()
        {
            FrameBoostNative.FB_EndSimulation(s_frameIndex);
            s_markerCmd.Clear();
            s_markerCmd.IssuePluginEventAndData(s_renderEvent, FrameBoostNative.EventBeginRender, new IntPtr(s_frameIndex));
            Graphics.ExecuteCommandBuffer(s_markerCmd);
        }

        static void OnPrepareCameras()
        {
            try
            {
                BeforeCameras?.Invoke();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            FrameBoostCamera.PrepareAll();
        }

        static void OnUiDrawn()
        {
            if (!s_frameGenOnNative || s_frameGenEventFrame != Time.frameCount)
                return;
            s_markerCmd.Clear();
            FrameBoostCamera.FinishUi(s_markerCmd);
            Graphics.ExecuteCommandBuffer(s_markerCmd);
        }

        static void OnRenderEnd()
        {
            s_markerCmd.Clear();
            if (s_frameGenOnNative && s_frameGenEventFrame != Time.frameCount)
            {
                s_markerCmd.IssuePluginEventAndData(s_renderEvent, FrameBoostNative.EventFrameGenerationOff, IntPtr.Zero);
                s_frameGenOnNative = false;
            }
            s_markerCmd.IssuePluginEventAndData(s_renderEvent, FrameBoostNative.EventEndRender, new IntPtr(s_frameIndex));
            Graphics.ExecuteCommandBuffer(s_markerCmd);
        }

        static bool s_frameGenOnNative;
        static int s_frameGenEventFrame = -1;

        internal static void NoteFrameGenerationEvent(bool generating)
        {
            s_frameGenEventFrame = Time.frameCount;
            s_frameGenOnNative = generating;
        }

        // The plugin has to release our textures before we destroy them.
        internal static void FrameGenerationOffNow()
        {
            if (!s_frameGenOnNative || s_renderEvent == IntPtr.Zero)
                return;
            var cmd = new CommandBuffer { name = "FrameBoost FG off" };
            cmd.IssuePluginEventAndData(s_renderEvent, FrameBoostNative.EventFrameGenerationOff, IntPtr.Zero);
            Graphics.ExecuteCommandBuffer(cmd);
            cmd.Release();
            s_frameGenOnNative = false;
        }
#endif
    }
}
