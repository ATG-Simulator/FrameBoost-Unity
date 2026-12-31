// The settings, and everything your scripts can call.
// Order in a frame: OnFrameStart, your scripts, OnSimulationEnd, cameras render, OnRenderEnd, Present.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.Rendering;

#pragma warning disable UAL0010, UAL0013 // static values stay when Play mode starts again
#if !(UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL)
#pragma warning disable CS0067, CS0169, CS0414, CS0649 // some fields are only used on Windows
#endif

namespace FrameBoost
{
    /// <summary>Used by <see cref="FrameBoostSettings.SetRayQuality"/>.</summary>
    public enum RayQuality { Fast = 0, Balanced = 1, High = 2, Ultra = 3 }

    /// <summary>All settings. Call <see cref="FrameBoostRuntime.Apply"/> after you change one.</summary>
    [Serializable]
    public class FrameBoostSettings
    {
        [Header("Upscaling")]
        [Tooltip("DLSS on NVIDIA RTX cards, FSR on all others.")] public bool autoUpscaler = true;
        [Tooltip("Used when Auto Upscaler is off.")] public Upscaler upscaler = Upscaler.DLSS;
        [Tooltip("Native AA has the best picture, Ultra Performance is the fastest.")] public UpscaleQuality quality = UpscaleQuality.Quality;
        public DLSSPreset dlssPreset = DLSSPreset.L;   // K is NVIDIA's default, but it leaves thin trails behind moving edges
        [Tooltip("For DLSS too. 0 = off.")] [Range(0, 1)] public float fsrSharpness = 0.3f;
        [Header("Frame Generation and Reflex")]
        [Tooltip("Adds pictures between the frames. Only in a built game.")] public bool frameGeneration = false;
        [Tooltip("DLSS: up to what the card can do. FSR is always 2.")] [Range(2, 6)] public int frameGenMultiplier = 2;
        [Tooltip("DLSS chooses the multiplier in every frame to reach the target. Only on cards that can do it.")] public bool frameGenDynamic = false;
        [Tooltip("0 = refresh rate of the display.")] [Range(0, 480)] public float frameGenDynamicTargetFps = 0f;
        [Tooltip("Less delay between mouse and screen, NVIDIA only.")] public ReflexMode reflex = ReflexMode.On;
        [Tooltip("0 = no limit. Frame Generation does not need one.")] [Range(0, 360)] public float frameLimitFps = 0f;
        [Header("DLSS 5 (experimental)")]
        [Tooltip("Only works when your own nvngx_dlssnr.dll is in the game.")] public bool dlss5 = true;
        [Range(0, 2)] public float dlss5Intensity = 1f;  // for all DLSS 5 values below, -1 means the default of DLSS 5
        [Range(-1, 8)] public int dlss5Style = -1;
        [Range(-1, 4)] public float dlss5LocalStructure = -1f;
        [Range(-1, 4)] public float dlss5LocalTone = -1f;
        [Range(-1, 4)] public float dlss5SkinStructure = -1f; // -1 = same as local structure
        [Tooltip("Only counts at the start of the game, before this component is there. So it can't be set here, only in the menu.")] [Range(0, 8)] public int dlss5Preset = 0;        // needs a restart
        [Range(1, 10)] public int dlss5Passes = 1;
        [Range(-1, 2)] public float dlss5GlobalTone = -1f;
        [Range(-1, 1)] public int dlss5AutoMask = -1;    // -1 = default, 0 = off, 1 = on
        [Header("Ray tracing")]
        [Tooltip("Shadows of the main light.")] public bool rayShadows = false;
        [Tooltip("Darker corners.")] public bool rayAmbientOcclusion = false;
        [Tooltip("Light that comes back from walls and floors. Replaces baked light on solid objects.")] public bool rayGlobalIllumination = false;
        [Tooltip("Also of things outside the picture.")] public bool rayReflections = false;
        [Tooltip("All light of solid objects, instead of the four above. It looks best.")] public bool pathTracing = false;
        [Tooltip("NVIDIA's AI removes the noise, together with DLSS.")] public bool rayReconstruction = true;
        [Tooltip("AMD's AI removes the noise. Radeon RX 9000 only, not tested on a real card yet.")] public bool rayRegeneration = false;
        [Tooltip("How often light comes back. 1 is the fastest, but white rooms get too dark. 3 or 4 look best.")] [Range(1, 8)] public int rayBounces = 2;
        [Tooltip("More rays give less noise, and each one costs about as much time again. For all ray tracing effects and path tracing.")] [Range(1, 8)] public int rayCount = 1;
        [Tooltip("In degrees. The real sun has 0.5. 0 gives hard shadows.")] [Range(0, 5)] public float raySunSize = 0.5f;
        [Tooltip("In meters.")] [Range(0.1f, 10)] public float rayOcclusionRadius = 1f;
        [Tooltip("Materials with the shader FrameBoost/Glass bend what is behind them.")] public bool rayGlass = false;
        [Tooltip("The bright spots behind glass balls and lenses. For glass materials with Focuses Light on, up to 4 objects, only from the main light.")] public bool rayFocusedLight = false;
        [Tooltip("This number squared is the number of rays per frame, all objects together. More is slower and has less noise.")] [Range(128, 1024)] public int rayFocusedLightRays = 512;
        [Tooltip("Meters from the camera. Everything further away is URP's normal picture and needs no rays. The last 20 % fade. 0 = everywhere.")] [Range(0, 1000)] public float rayLimit = 0f;
        [Header("Ray tracing, fine tuning")]
        [Tooltip("One bounce ray for 2 x 2 pixels. Path tracing takes about half the time, but has more noise. Switches the AI noise filters off.")] public bool rayFast = false;
        [Tooltip("Bounce rays don't see the holes in leaves, fences and grass. Faster with many of them, a little darker around them.")] public bool raySolidLeaves = false;
        [Tooltip("Meters from the camera. Things further away get the light of the sky instead of bounce light. 0 = everywhere.")] [Range(0, 1000)] public float rayDistance = 0f;
        [Tooltip("In meters. A longer bounce ray counts as sky. For the look, it saves almost no time. 0 = no limit.")] [Range(0, 1000)] public float rayLength = 0f;
        [Tooltip("No new shadow rays where the last picture already has the light. More noise, saves almost no time.")] public bool rayKnownLight = false;
        [Tooltip("Rougher surfaces reflect the bounce light. Without Bounce light they keep URP's own reflections.")] [Range(0, 1)] public float rayMinSmoothness = 0.2f;
        [Header("More")]
        [Tooltip("Keeps textures sharp while upscaling.")] public bool applyMipBias = true;
        [Tooltip("-1 automatic, 0 LDR, 1 HDR.")] [Range(-1, 1)] public int hdrInputOverride = -1;
        public bool autoExposure = false;
        public bool debugView = false;

        /// <summary>Sets Fast rays, Bounces and Rays per pixel at once, like the buttons in the menu.</summary>
        public void SetRayQuality(RayQuality quality)
        {
            rayFast = quality == RayQuality.Fast;
            rayBounces = 1 + (int)quality;
            rayCount = quality == RayQuality.Ultra ? 4 : quality == RayQuality.High ? 2 : 1;
        }

        public FrameBoostSettings Clone() => (FrameBoostSettings)MemberwiseClone();
    }

    /// <summary>The main class. Use it from the main thread only.</summary>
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

        /// <summary>The current settings. Always read them from here, <see cref="ResetToDefaults"/> makes a new object.</summary>
        public static FrameBoostSettings Settings { get; private set; } = new FrameBoostSettings();
        public static NativeCaps Caps => s_caps;
        /// <summary>For CommandBuffer.IssuePluginEventAndData. Zero if the plugin isn't loaded.</summary>
        public static IntPtr RenderEventFunc => s_renderEvent;
        public static uint FrameIndex => s_frameIndex;

        /// <summary>Set this to false in menus, loading screens and cut-scenes. Frame Generation then pauses.</summary>
        public static bool GameplayFrames { get; set; } = true;

        /// <summary>Called for every message of the plugin. Level: 0 = info, 1 = warning, 2 = error.</summary>
        public static event Action<int, string> NativeLog;
        /// <summary>The last 200 messages. They start with "I ", "W " or "E ".</summary>
        public static readonly List<string> RecentLog = new List<string>();

        static bool s_resetRequested;
        /// <summary>Call this after a camera cut or a teleport. Without it the old picture smears into the new one.</summary>
        public static void RequestHistoryReset() => s_resetRequested = true;
        internal static bool ConsumeReset()
        {
            bool r = s_resetRequested;
            s_resetRequested = false;
            return r;
        }

        // In the Editor this looks at the build target, so Play mode acts like the platform you build for.
        internal static bool OnWindows =>
#if UNITY_STANDALONE_WIN
            Application.platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor;
#else
            false;
#endif

        // A web page with WebGPU. Browsers without it use WebGL 2, and nothing of FrameBoost runs there.
        internal static bool OnWeb => Application.platform == RuntimePlatform.WebGLPlayer && SystemInfo.graphicsDeviceType == GraphicsDeviceType.WebGPU;

        public static bool NativeReady => s_nativeLoaded && s_caps.isD3D12 != 0;
        public static bool IsEditor => s_caps.isEditor != 0;
        public static SwapchainKind Swapchain => (SwapchainKind)s_caps.swapchainKind;
        /// <summary>DLSS, Reflex and DLSS 5 need this. It is false if "Load on startup" is off for the plugin.</summary>
        public static bool StreamlineOwnsPresent => Swapchain == SwapchainKind.Streamline || Swapchain == SwapchainKind.StreamlineOverFSR;

        // careful: 0 means supported here
        public static bool DlssAvailable => NativeReady && s_caps.dlssSupport == 0 && StreamlineOwnsPresent;
        public static bool FsrAvailable => NativeReady && s_caps.ffxLoaded != 0;
        public static bool DlssgAvailable => NativeReady && s_caps.fgProviderActive == (int)FrameGenProvider.DLSSG;
        public static bool FsrFrameGenAvailable => NativeReady && s_caps.fgProviderActive == (int)FrameGenProvider.FSR && s_caps.ffxFgReady != 0;
        public static bool FrameGenAvailable => DlssgAvailable || FsrFrameGenAvailable;
        public static bool ReflexAvailable => NativeReady && s_caps.vendorId == 0x10DE && s_caps.reflexSupport == 0 && StreamlineOwnsPresent;
        public static bool Dlss5Available => Dlss5OnAmd
            || (NativeReady && s_caps.vendorId == 0x10DE && StreamlineOwnsPresent && (s_caps.dlssNrSupport == 0 || s_caps.dlssNrBridge != 0));
        /// <summary>
        /// DLSS 5 on a Radeon RX 9000. Experimental, nobody has tested it on a real card yet.
        /// If it is false, <see cref="NativeCaps.DlssNrAmdText"/> tells you why.
        /// </summary>
        public static bool Dlss5OnAmd => NativeReady && s_caps.dlssNrAmdState != 0;
        public static bool RayTracingAvailable =>
#if UNITY_WEBGL && !UNITY_EDITOR
            FrameBoostSoftRays.Supported;
#else
            OnWindows && SystemInfo.supportsRayTracingShaders && SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12;
#endif
        /// <summary>
        /// True if ray traced shadows, ambient occlusion, bounce light and reflections work.
        /// A built game needs the renderer feature "FrameBoost Ray Tracing" for them. Path tracing doesn't need it.
        /// </summary>
        public static bool RayEffectsAvailable => RayTracingAvailable && FrameBoostRayTracingFeature.InBuild;
        public static bool RayReconstructionAvailable => DlssAvailable && s_caps.dlssRrSupport == 0;
        /// <summary>FSR Ray Regeneration. Nobody has tested it on a real card yet. If it fails, our own noise filter takes over.</summary>
        public static bool RayRegenerationAvailable => NativeReady && s_caps.ffxDenoiserReady != 0 && s_caps.ffxDenoiserFailures == 0;
        /// <summary>2 means 2x: one real frame and one generated frame. 1 means there is no Frame Generation.</summary>
        public static int MaxFrameGenMultiplier => DlssgAvailable ? Mathf.Max(2, s_caps.dlssgMaxFramesToGenerate + 1) : FsrFrameGenAvailable ? 2 : 1;

        public static FrameGenProvider StartupProvider => (FrameGenProvider)s_startupProvider;
        public static bool RestartRequired => s_savedProvider >= 0 && s_savedProvider != s_startupProvider;
        public static FrameGenProvider PendingProvider => s_savedProvider >= 0 ? (FrameGenProvider)s_savedProvider : StartupProvider;

        public static Upscaler EffectiveUpscaler
        {
            get
            {
                if (OnWeb)
                    return Settings.autoUpscaler || Settings.upscaler != Upscaler.Off ? Upscaler.STP : Upscaler.Off;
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

        public static bool EffectiveFrameGeneration => FrameGenAvailable && GameplayFrames &&
            FrameBoostRules.Runs(Settings.frameGeneration, nameof(FrameBoostSettings.frameGeneration), Settings, DlssgAvailable);

#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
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
            s_caps.structSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeCaps>(); // the plugin checks this size
            RefreshCaps();
            s_markerCmd = new CommandBuffer { name = "FrameBoost markers" };
            InstallPlayerLoop();
            CheckAndSend(); // send them again, now we know what the PC can do
            Application.quitting += () => PlayerPrefs.Save();
        }

        static FrameBoostSettings s_start; // from the FrameBoostCamera in the scene, null = use our defaults
        static bool s_saved, s_startTaken;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void NewSession() => (s_start, s_startTaken) = (null, false);

        // In a game the choices of the player win. In the Editor the Inspector wins.
        internal static void TakeStartSettings(FrameBoostSettings start, bool changedNow)
        {
            if (s_startTaken && !changedNow)
                return;
            s_startTaken = true;
            s_start = start.Clone();
            if (Application.isEditor || !s_saved)
                ResetToDefaults();
        }

        // Fields that an older save doesn't have keep their default.
        static void LoadSettings()
        {
            string json = PlayerPrefs.GetString(PrefsKey, "");
            s_saved = !string.IsNullOrEmpty(json);
            if (!s_saved)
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

        /// <summary>Goes back to the start settings of the FrameBoostCamera, or to our defaults if it has none.</summary>
        public static void ResetToDefaults()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
            Settings = s_start?.Clone() ?? new FrameBoostSettings();
#else
            Settings = new FrameBoostSettings();
#endif
            RequestHistoryReset();
            Apply();
        }

        /// <summary>Checks the settings, uses them and saves them. Does nothing on platforms other than Windows and the web.</summary>
        public static void Apply()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
            CheckAndSend();
            string json = JsonUtility.ToJson(Settings);
            // Don't save while the player hasn't changed anything. So they get your new start settings when you update the game.
            if (s_start != null && json == JsonUtility.ToJson(s_start))
                PlayerPrefs.DeleteKey(PrefsKey);
            else
                PlayerPrefs.SetString(PrefsKey, json);
            if (OnWeb)
                PlayerPrefs.Save(); // the player can close the tab at any time
#endif
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
        static void CheckAndSend()
        {
            if (FrameBoostRules.MakeValid(Settings, DlssgAvailable))
                Debug.Log("[FrameBoost] DLSS Frame Generation needs Reflex, so Reflex is on now");
            ApplyFrameLimitFallback();
            PushNative(s_lastHdr);
        }
#endif

#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
        static bool s_lastHdr;
        static int s_gameTargetFrameRate = int.MinValue;

        // Reflex can limit the frame rate, but only on NVIDIA cards. For all others we use Unity's own limit. It only works with VSync off.
        static void ApplyFrameLimitFallback()
        {
            bool useFallback = (OnWindows || OnWeb) && Settings.frameLimitFps > 0f && !ReflexAvailable;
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
                dlss5 = FrameBoostRules.Runs(s.dlss5, nameof(s.dlss5), s) && Dlss5Available ? 1 : 0,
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

        /// <summary>Saves which Frame Generation the next start of the game uses.</summary>
        public static void SetStartupProvider(FrameGenProvider provider)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
            if (!s_nativeLoaded)
                return;
            if (FrameBoostNative.FB_SaveStartupConfig((int)provider, s_startupStreamline, s_startupFfx, s_startupOta, s_startupVerbose) != 0)
                s_savedProvider = (int)provider;
#endif
        }

        // how much smaller the picture is with every UpscaleQuality, same numbers as FSR
        static readonly float[] s_smaller = { 1f, 1.5f, 1.7f, 2f, 3f };
        internal static float PixelShare(UpscaleQuality q) => 100f / (s_smaller[(int)q] * s_smaller[(int)q]);

        public static Vector2Int GetRenderSize(Upscaler upscaler, UpscaleQuality quality, Vector2Int display)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
            if (upscaler == Upscaler.STP)
                return Vector2Int.Max(Vector2Int.one, Vector2Int.RoundToInt((Vector2)display / s_smaller[(int)quality]));
            if (upscaler != Upscaler.Off && s_nativeLoaded)
            {
                FrameBoostNative.FB_GetRenderSize((int)upscaler, (int)quality, (uint)display.x, (uint)display.y, out uint w, out uint h);
                return new Vector2Int(Mathf.Clamp((int)w, 1, display.x), Mathf.Clamp((int)h, 1, display.y));
            }
#endif
            return display;
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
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
        struct RenderEnd { }

        static void InstallPlayerLoop()
        {
            PlayerLoopSystem root = PlayerLoop.GetCurrentPlayerLoop();
            Insert(ref root, typeof(Initialization), new PlayerLoopSystem { type = typeof(FrameStart), updateDelegate = OnFrameStart }, before: null);
            Insert(ref root, typeof(PostLateUpdate), new PlayerLoopSystem { type = typeof(SimulationEnd), updateDelegate = OnSimulationEnd }, before: null);
            // this one has to run before Present
            Insert(ref root, typeof(PostLateUpdate), new PlayerLoopSystem { type = typeof(RenderEnd), updateDelegate = OnRenderEnd },
                before: typeof(PostLateUpdate.PresentAfterDraw));
            PlayerLoop.SetPlayerLoop(root);
        }

        // before == null puts it first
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
            // in case a script forgot to call Apply
            if (Settings.frameGeneration && FrameBoostRules.WhyNot(nameof(FrameBoostSettings.frameGeneration), Settings, DlssgAvailable) != null)
                Apply();
        }

        static void OnSimulationEnd()
        {
            FrameBoostNative.FB_EndSimulation(s_frameIndex);
            s_markerCmd.Clear();
            s_markerCmd.IssuePluginEventAndData(s_renderEvent, FrameBoostNative.EventBeginRender, new IntPtr(s_frameIndex));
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
            if (s_frameGenEventFrame == Time.frameCount)
                FrameBoostCamera.FinishUi(s_markerCmd);
            s_markerCmd.IssuePluginEventAndData(s_renderEvent, FrameBoostNative.EventEndRender, new IntPtr(s_frameIndex));
            Graphics.ExecuteCommandBuffer(s_markerCmd);
        }

        static bool s_frameGenOnNative;
        static int s_frameGenEventFrame = -1;

        internal static void NoteFrameGenerationEvent()
        {
            s_frameGenEventFrame = Time.frameCount;
            s_frameGenOnNative = true;
        }

        // The plugin has to let go of our textures before we delete them.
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
