// Everything here has a twin in src~/src/fb.h. If you change a struct, change both files: same fields, same order.
//
// Call the FB_ functions on the main thread. The events run later on the render thread, so their data has to live long enough.
using System;
using System.Runtime.InteropServices;
using System.Text;

#pragma warning disable UAL0010, UAL0013 // static values stay when Play mode starts again

namespace FrameBoost
{
    /// <summary>STP is Unity's own upscaler. FrameBoost only uses it in the browser, where DLSS and FSR can't run.</summary>
    public enum Upscaler { Off = 0, DLSS = 1, FSR = 2, STP = 3 }

    /// <summary>NativeAA doesn't make the picture smaller, it only smooths edges. With DLSS this is called DLAA.</summary>
    public enum UpscaleQuality
    {
        [UnityEngine.InspectorName("DLAA / Native AA")] NativeAA = 0,
        Quality = 1,
        Balanced = 2,
        Performance = 3,
        [UnityEngine.InspectorName("Ultra Performance")] UltraPerformance = 4,
    }

    /// <summary>Auto takes DLSS if the card can do it, otherwise FSR.</summary>
    public enum FrameGenProvider { Off = 0, Auto = 1, DLSSG = 2, FSR = 3 }

    /// <summary>None means that the plugin was loaded too late.</summary>
    public enum SwapchainKind { None = 0, Native = 1, Streamline = 2, FSRFrameGeneration = 3, StreamlineOverFSR = 4 }

    public enum ReflexMode { Off = 0, On = 1, Boost = 2 }

    /// <summary>The presets that DLSS knows, from NVIDIA's sl_dlss.h.</summary>
    public enum DLSSPreset { Default = 0, J = 10, K = 11, L = 12, M = 13 }

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeSettings
    {
        public int upscaler;
        public int quality;
        public int dlssPreset;
        public float sharpness;         // 0 = off, FSR only. For DLSS see FrameBoostBlit.shader
        public int frameGeneration;
        public int framesToGenerate;    // 1 = 2x, 2 = 3x and so on
        public int fgDynamic;
        public float fgDynamicTargetFps; // 0 = refresh rate of the display
        public int reflexMode;
        public float frameLimitFps;     // 0 = no limit
        public int dlss5;
        public int hdr;                 // HDR color, before tone mapping
        public int autoExposure;
        public int debugView;
        public float dlss5Intensity;    // -1 = default, for all DLSS 5 values
        public int dlss5Style;
        public float dlss5LocalStructure;
        public float dlss5LocalTone;
        public float dlss5SkinStructure;
        public int dlss5Preset;         // used when DLSS 5 starts
        public int dlss5Passes;         // 1 to 10
        public float dlss5GlobalTone;
        public int dlss5AutoMask;       // -1 = default, 0 = off, 1 = on
    }

    // Reset: forget the old frames. Gameplay: a real frame of the game, not a menu.
    [Flags]
    public enum FrameFlags : uint { None = 0, Reset = 1, Gameplay = 2, DepthInverted = 4, GenerateFrames = 8 }

    /// <summary>One frame for DLSS, FSR and Frame Generation. The textures are ID3D12Resource pointers, and their first row is the top.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct NativeFrame
    {
        public uint frameIndex;
        public uint flags;              // see FrameFlags
        // color, depth and motion have the small render size, output and hudless have the size of the screen.
        // hudless: the picture without UI, only for Frame Generation
        // exposure: one pixel with the number from tone mapping
        // dlss5: the picture that DLSS 5 changes
        public IntPtr color, depth, motion, output, hudless, exposure, dlss5;
        public uint renderWidth, renderHeight, outputWidth, outputHeight;
        public float jitterX, jitterY;  // in pixels, see FrameBoostCamera.WriteFrame
        public float mvScaleX, mvScaleY; // motion * scale = where the pixel was before, in UV
        public float frameTimeMs;
        public float cameraNear, cameraFar, cameraFovY, cameraAspect; // field of view in radians
        public float preExposure;
        // Unity's matrices with rows and columns swapped, without jitter.
        public fixed float viewToClip[16];
        public fixed float clipToView[16];
        public fixed float clipToPrevClip[16];
        public fixed float prevClipToClip[16];
        public fixed float cameraPos[3];
        public fixed float cameraUp[3];
        public fixed float cameraRight[3];
        public fixed float cameraFwd[3];
        // Only for Ray Reconstruction, otherwise zero.
        // normalRoughness: normal in world space, w = roughness. specularHit: length of the reflected ray
        public IntPtr albedo, specularAlbedo, normalRoughness, specularHit;
        public fixed float worldToView[16];
        public fixed float viewToWorld[16];
        /// <summary>How much of a pixel is UI. Only for DLSS Frame Generation, otherwise zero.</summary>
        public IntPtr uiAlpha;
    }

    // same numbers as FfxApiDenoiserSignalFlags in ffx_denoiser.h
    static class DenoiseSignals
    {
        public const uint AmbientOcclusion = 1, Sun = 8, IndirectDiffuse = 16, IndirectSpecular = 32;
    }

    /// <summary>The rays of one frame for FSR Ray Regeneration.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct NativeDenoise
    {
        public uint frameIndex, reset, width, height, signals, unused;
        public IntPtr linearDepth, motion, normals, specularAlbedo, diffuseAlbedo;
        public IntPtr shadowIn, diffuseIn, specularIn, shadowOut, diffuseOut, specularOut;
        public UnityEngine.Vector2 jitter;
        public UnityEngine.Vector3 cameraDelta, sunDirection, sunColor;
        public float sunRadius, farClip, unused2;
        public UnityEngine.Matrix4x4 view, projection;
    }

    /// <summary>
    /// What the PC can do and what is running. Set <see cref="structSize"/> before you call <see cref="FrameBoostNative.FB_GetCaps"/>.
    /// Result and Support fields: 0 = ok, -1 = not asked yet, all others are NVIDIA's sl::Result.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct NativeCaps
    {
        public int structSize;
        public int isD3D12;
        public int isEditor;
        public int hooksInstalled;
        public int swapchainKind;
        public int fgProviderActive;
        public uint vendorId;               // 0x10DE = NVIDIA
        public int slLoaded;
        public int slInitResult;
        public int slDeviceResult;
        public int dlssSupport;
        public int dlssgSupport;
        public int reflexSupport;
        public int dlssNrSupport;           // NVIDIA's own way. For the file that you add yourself see dlssNrBridge
        public int dlssgMaxFramesToGenerate;
        public int dlssgDynamicSupported;
        public int dlssgVsyncSupported;
        public int dlssgStatus;             // bits of sl::DLSSGStatus
        public uint dlssgFramesPresented;
        public int reflexLowLatencyAvailable;
        public fixed uint slVersion[3];
        public fixed uint dlssVersion[3];   // 0 = not known yet
        public fixed uint dlssgVersion[3];
        public fixed uint dlssNrVersion[3];
        public int ffxLoaded;
        public int ffxUpscalerReady;
        public int ffxFgReady;
        public int fgPresenting;
        public int backbufferFormat;        // DXGI_FORMAT
        public uint backbufferWidth, backbufferHeight;
        public int lastEvaluateOk;
        public uint evaluateFailures;
        public fixed byte ffxUpscalerVersion[64]; // UTF-8, use the properties below to read them
        public fixed byte ffxFgVersion[64];
        public fixed byte adapterName[128];
        public fixed byte lastError[256];
        public int dlssNrBridge;
        public int dlssNrLastResult;        // last answer of DLSS 5, 1 = ok
        public uint dlssNrEvaluations;
        public int dlssNrAmdState;          // 0 = can't run, 1 = getting ready, 2 = skipped this frame, 3 = running
        public fixed byte dlssNrAmdText[256];
        public int dlssRrSupport;
        public fixed uint dlssRrVersion[3];
        public uint dlssRrEvaluations;
        public int ffxDenoiserReady;
        public uint ffxDenoiserRuns, ffxDenoiserFailures;
        public fixed byte ffxDenoiserVersion[64];

        public string FfxUpscalerVersion { get { fixed (byte* p = ffxUpscalerVersion) return Str(p, 64); } }
        public string FfxFgVersion { get { fixed (byte* p = ffxFgVersion) return Str(p, 64); } }
        public string FfxDenoiserVersion { get { fixed (byte* p = ffxDenoiserVersion) return Str(p, 64); } }
        public string AdapterName { get { fixed (byte* p = adapterName) return Str(p, 128); } }
        public string LastError { get { fixed (byte* p = lastError) return Str(p, 256); } }
        // "" if we don't know the version
        public string SlVersion { get { fixed (uint* v = slVersion) return Ver(v); } }
        public string DlssVersion { get { fixed (uint* v = dlssVersion) return Ver(v); } }
        public string DlssgVersion { get { fixed (uint* v = dlssgVersion) return Ver(v); } }
        public string DlssRrVersion { get { fixed (uint* v = dlssRrVersion) return Ver(v); } }
        public string DlssNrVersion { get { fixed (uint* v = dlssNrVersion) return Ver(v); } }

        /// <summary>What DLSS 5 is doing on an AMD card. "" on all other cards.</summary>
        public string DlssNrAmdText { get { fixed (byte* p = dlssNrAmdText) return Str(p, 256); } }

        static string Str(byte* p, int cap)
        {
            int n = 0;
            while (n < cap && p[n] != 0) n++;
            return Encoding.UTF8.GetString(p, n);
        }

        static string Ver(uint* v) => v[0] == 0 && v[1] == 0 && v[2] == 0 ? "" : $"{v[0]}.{v[1]}.{v[2]}";
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
    public static class FrameBoostNative
    {
        // Keep "Load on startup" on for this DLL. It has to be there before Unity opens the window.
        const string Dll = "GfxPluginFrameBoost";

        // Numbers for CommandBuffer.IssuePluginEventAndData. fb_plugin.cpp has the same list.
        /// <summary>For Reflex. Data: frame number</summary>
        public const int EventBeginRender = 0x46420001;
        /// <summary>For Reflex, right before Present. Data: frame number</summary>
        public const int EventEndRender = 0x46420002;
        /// <summary>Runs DLSS or FSR. Data: NativeFrame*</summary>
        public const int EventUpscale = 0x46420003;
        /// <summary>Gives the textures to Frame Generation. Data: NativeFrame*</summary>
        public const int EventFrameGeneration = 0x46420004;
        /// <summary>No Frame Generation in this frame. No data</summary>
        public const int EventFrameGenerationOff = 0x46420005;
        /// <summary>Runs DLSS 5, after EventUpscale. Data: NativeFrame*</summary>
        public const int EventDlss5 = 0x46420006;
        /// <summary>Runs FSR Ray Regeneration. Data: NativeDenoise*</summary>
        public const int EventDenoise = 0x46420007;
        /// <summary>The UI texture is ready, right before Present. Data: NativeFrame*</summary>
        public const int EventUiAlpha = 0x46420008;
        public const int ApiVersion = 9;

        [DllImport(Dll)] public static extern int FB_GetApiVersion();
        [DllImport(Dll)] public static extern IntPtr FB_GetRenderEventFunc();
        [DllImport(Dll)] public static extern int FB_GetCaps(ref NativeCaps caps);
        [DllImport(Dll)] public static extern void FB_SetSettings(ref NativeSettings settings);
        /// <summary>Returns 1 if the size is from DLSS or FSR, 2 if it is our own, 0 if something was wrong with the numbers.</summary>
        [DllImport(Dll)] public static extern int FB_GetRenderSize(int upscaler, int quality, uint outW, uint outH, out uint renderW, out uint renderH);
        /// <summary>Call this once at the start of every frame, Reflex waits in here. Returns the frame number.</summary>
        [DllImport(Dll)] public static extern uint FB_BeginFrame();
        [DllImport(Dll)] public static extern void FB_EndSimulation(uint frameIndex);
        // Returns 0 if there is no message. The first letter is the level.
        [DllImport(Dll)] static extern int FB_PopLog(byte[] buffer, int capacity);
        /// <summary>Saves the choice for the next start of the game. Returns 1 if it worked.</summary>
        [DllImport(Dll)] public static extern int FB_SaveStartupConfig(int fgProvider, int streamline, int ffx, int allowOTA, int verboseLog);
        [DllImport(Dll)] public static extern void FB_GetStartupConfig(out int fgProvider, out int streamline, out int ffx, out int allowOTA,
            out int verboseLog);

        // Messages have up to 1024 letters. Don't use a StringBuilder here, with IL2CPP it cuts off long messages.
        static readonly byte[] s_logBuffer = new byte[1100];

        /// <summary>level: 0 = info, 1 = warning, 2 = error</summary>
        public static bool TryPopLog(out int level, out string message)
        {
            level = 0;
            message = null;
            if (FB_PopLog(s_logBuffer, s_logBuffer.Length) == 0)
                return false;
            level = s_logBuffer[0] - '0';
            message = Encoding.UTF8.GetString(s_logBuffer, 1, Array.IndexOf(s_logBuffer, (byte)0) - 1);
            return true;
        }
    }
#endif
}
