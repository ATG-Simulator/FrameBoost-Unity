// Order in a frame (see InstallPlayerLoop):
//   OnFrameStart, scripts and physics, OnSimulationEnd, OnPrepareCameras, cameras render, OnRenderEnd, Present.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.Rendering;

#pragma warning disable UAL0010, UAL0013 // Unity 6.7: these static values are kept between Play sessions on purpose
#if !(UNITY_STANDALONE_WIN || UNITY_EDITOR)
#pragma warning disable CS0067, CS0169, CS0414, CS0649 // only the Windows code uses these
#endif

namespace FrameBoost
{
    /// <summary>
    /// Call <see cref="FrameBoostRuntime.Apply"/> after a change. What really runs also depends on the PC, see
    /// <see cref="FrameBoostRuntime.EffectiveUpscaler"/>.
    /// The [Range] values are the slider limits in the menu and the panel.
    /// </summary>
    [Serializable]
    public class FrameBoostSettings
    {
        public bool autoUpscaler = true;
        public Upscaler upscaler = Upscaler.DLSS;      // used when autoUpscaler is false
        public UpscaleQuality quality = UpscaleQuality.Quality;
        public DLSSPreset dlssPreset = DLSSPreset.L; // Default is mostly K, which leaves thin trails behind moving edges
        [Range(0, 1)] public float fsrSharpness = 0.3f; // 0 = off
        public bool frameGeneration = false;
        [Range(2, 6)] public int frameGenMultiplier = 2; // DLSS: limited to what the card can do. FSR: always 2x
        public bool frameGenDynamic = false;
        [Range(0, 480)] public float frameGenDynamicTargetFps = 0f; // 0 = display refresh rate
        public ReflexMode reflex = ReflexMode.On;
        [Range(0, 360)] public float frameLimitFps = 0f; // 0 = unlimited
        public bool dlss5 = true;
        [Range(0, 2)] public float dlss5Intensity = 1f;  // for the DLSS 5 values below, -1 = the model's own default
        [Range(-1, 8)] public int dlss5Style = -1;
        [Range(-1, 4)] public float dlss5LocalStructure = -1f;
        [Range(-1, 4)] public float dlss5LocalTone = -1f;
        [Range(-1, 4)] public float dlss5SkinStructure = -1f; // -1 = same as local structure
        [Range(0, 8)] public int dlss5Preset = 0;        // needs a restart
        [Range(1, 10)] public int dlss5Passes = 1;
        [Range(-1, 2)] public float dlss5GlobalTone = -1f;
        [Range(-1, 1)] public int dlss5AutoMask = -1;    // -1 default, 0 off, 1 on
        public bool applyMipBias = true;
        [Range(-1, 1)] public int hdrInputOverride = -1; // -1 auto, 0 LDR, 1 HDR
        public bool autoExposure = false;
        public bool debugView = false;

        public FrameBoostSettings Clone() => (FrameBoostSettings)MemberwiseClone();
    }

    /// <summary>Settings, availability checks and the frame markers. Main thread only.</summary>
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
        static int s_savedProvider = -1; // -1 = not changed in this session

        /// <summary>Call <see cref="Apply"/> after a change. Don't keep a reference, <see cref="ResetToDefaults"/> creates a new object.</summary>
        public static FrameBoostSettings Settings { get; private set; } = new FrameBoostSettings();
        public static NativeCaps Caps => s_caps;
        /// <summary>For CommandBuffer.IssuePluginEventAndData. Zero without the plugin.</summary>
        public static IntPtr RenderEventFunc => s_renderEvent;
        public static uint FrameIndex => s_frameIndex;

        /// <summary>
        /// Set this to false in menus, loading screens and cut-scenes to pause frame generation. NVIDIA's DLSS-G guide asks for it.
        /// </summary>
        public static bool GameplayFrames { get; set; } = true;

        /// <summary>One line from the native plugin. Level: 0 info, 1 warning, 2 error.</summary>
        public static event Action<int, string> NativeLog;
        /// <summary>The last 200 plugin messages, starting with "I ", "W " or "E ".</summary>
        public static readonly List<string> RecentLog = new List<string>();

        static bool s_resetRequested;
        /// <summary>Call this after a camera cut or a teleport, or the old picture smears into the new one.</summary>
        public static void RequestHistoryReset() => s_resetRequested = true;
        internal static bool ConsumeReset()
        {
            bool r = s_resetRequested;
            s_resetRequested = false;
            return r;
        }

        // In the Editor this follows the build target, so Play mode shows what the other platforms get.
        internal static bool OnWindows =>
#if UNITY_STANDALONE_WIN
            Application.platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor;
#else
            false;
#endif

        public static bool NativeReady => s_nativeLoaded && s_caps.isD3D12 != 0;
        public static bool IsEditor => s_caps.isEditor != 0;
        public static SwapchainKind Swapchain => (SwapchainKind)s_caps.swapchainKind;
        /// <summary>
        /// DLSS, Reflex and DLSS 5 need this. It is false when the plugin was loaded after Unity made its swap chain
        /// ("Load on startup" is off).
        /// </summary>
        public static bool StreamlineOwnsPresent => Swapchain == SwapchainKind.Streamline || Swapchain == SwapchainKind.StreamlineOverFSR;

        // 0 in the *Support fields means supported (sl::Result).
        public static bool DlssAvailable => NativeReady && s_caps.dlssSupport == 0 && StreamlineOwnsPresent;
        public static bool FsrAvailable => NativeReady && s_caps.ffxLoaded != 0;
        public static bool DlssgAvailable => NativeReady && s_caps.fgProviderActive == (int)FrameGenProvider.DLSSG;
        public static bool FsrFrameGenAvailable => NativeReady && s_caps.fgProviderActive == (int)FrameGenProvider.FSR && s_caps.ffxFgReady != 0;
        public static bool FrameGenAvailable => DlssgAvailable || FsrFrameGenAvailable;
        public static bool ReflexAvailable => NativeReady && s_caps.vendorId == 0x10DE && s_caps.reflexSupport == 0 && StreamlineOwnsPresent;
        public static bool Dlss5Available => Dlss5OnAmd || (NativeReady && StreamlineOwnsPresent && (s_caps.dlssNrSupport == 0 || s_caps.dlssNrBridge != 0));
        /// <summary>
        /// DLSS 5 on a Radeon RX 9000. Experimental, not tested on a real card yet. Turns false when the card can't run it;
        /// <see cref="NativeCaps.DlssNrAmdText"/> says why.
        /// </summary>
        public static bool Dlss5OnAmd => NativeReady && s_caps.dlssNrAmdState != 0;
        /// <summary>Rendered plus generated frames: 2 means 2x. 1 without frame generation.</summary>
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
            s_caps.structSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeCaps>(); // FB_GetCaps refuses a wrong size
            RefreshCaps();
            s_markerCmd = new CommandBuffer { name = "FrameBoost markers" };
            InstallPlayerLoop();
            Apply(); // again, now that the capabilities are known
            Application.quitting += () => PlayerPrefs.Save();
        }

        // FromJsonOverwrite leaves fields alone that an older save doesn't have, so new settings start with their default.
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

        /// <summary>Checks the values, sends them to the plugin and saves them. Does nothing on other platforms than Windows.</summary>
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

        // Reflex limits the frame rate, but only on NVIDIA cards. Without it we use Application.targetFrameRate, which Unity ignores while VSync is on.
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

        /// <summary>Saves the frame generation provider for the next start.</summary>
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

        /// <summary>Raised every frame right before the cameras render.</summary>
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
            // Before any OnPreCull, so the order of the components on the camera doesn't matter.
            Insert(ref root, typeof(PostLateUpdate), new PlayerLoopSystem { type = typeof(PrepareCameras), updateDelegate = OnPrepareCameras },
                before: typeof(PostLateUpdate.FinishFrameRendering));
            Insert(ref root, typeof(PostLateUpdate), new PlayerLoopSystem { type = typeof(UiDrawn), updateDelegate = OnUiDrawn },
                before: typeof(PostLateUpdate.PlayerSendFrameComplete));
            // The render end marker has to come before Present.
            Insert(ref root, typeof(PostLateUpdate), new PlayerLoopSystem { type = typeof(RenderEnd), updateDelegate = OnRenderEnd },
                before: typeof(PostLateUpdate.PresentAfterDraw));
            PlayerLoop.SetPlayerLoop(root);
        }

        // before == null: first in the phase. Type not found: last.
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

        // For OnDisable: the plugin must let go of the camera's textures before they are released.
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
