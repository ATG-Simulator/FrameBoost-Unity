// The structs and enums here are copies of the ones in src~/src/fb.h: same fields, same order. Change both sides together. Only
// NativeCaps has a size check at run time.
//
// Call the FB_ functions on the main thread. The events run later, on Unity's render thread, so the memory passed with them must
// still exist then.
using System;
using System.Runtime.InteropServices;
using System.Text;

#pragma warning disable UAL0010, UAL0013 // Unity 6.7: these static values are kept between Play sessions on purpose

namespace FrameBoost
{
    public enum Upscaler { Off = 0, DLSS = 1, FSR = 2 }

    /// <summary>NativeAA renders at full size; with DLSS that is DLAA. See <see cref="FrameBoostNative.FB_GetRenderSize"/>.</summary>
    public enum UpscaleQuality
    {
        [UnityEngine.InspectorName("DLAA / Native AA")] NativeAA = 0,
        Quality = 1,
        Balanced = 2,
        Performance = 3,
        [UnityEngine.InspectorName("Ultra Performance")] UltraPerformance = 4,
    }

    /// <summary>Auto = DLSS-G when the card supports it, otherwise FSR.</summary>
    public enum FrameGenProvider { Off = 0, Auto = 1, DLSSG = 2, FSR = 3 }

    /// <summary>None = the plugin did not get hold of Unity's swap chain.</summary>
    public enum SwapchainKind { None = 0, Native = 1, Streamline = 2, FSRFrameGeneration = 3, StreamlineOverFSR = 4 }

    public enum ReflexMode { Off = 0, On = 1, Boost = 2 }

    /// <summary>The presets Streamline 2.14.1 accepts (sl_dlss.h).</summary>
    public enum DLSSPreset { Default = 0, J = 10, K = 11, L = 12, M = 13 }

    /// <summary>fb::Settings, 92 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct NativeSettings
    {
        public int upscaler;
        public int quality;
        public int dlssPreset;
        public float sharpness;         // FSR only (DLSS: FrameBoostBlit.shader), 0 = off
        public int frameGeneration;
        public int framesToGenerate;    // 1 = 2x, 2 = 3x and so on
        public int fgDynamic;
        public float fgDynamicTargetFps; // 0 = display refresh
        public int reflexMode;
        public float frameLimitFps;     // 0 = unlimited
        public int dlss5;
        public int hdr;                 // linear HDR colour, before tonemapping
        public int autoExposure;
        public int debugView;
        public float dlss5Intensity;    // -1 = the model's default for the DLSS 5 values
        public int dlss5Style;
        public float dlss5LocalStructure;
        public float dlss5LocalTone;
        public float dlss5SkinStructure;
        public int dlss5Preset;         // read when DLSS 5 starts
        public int dlss5Passes;         // 1..10
        public float dlss5GlobalTone;
        public int dlss5AutoMask;       // -1 default, 0 off, 1 on
    }

    /// <summary>
    /// Reset: throw away the history. Gameplay: a real game frame, no menu. GenerateFrames is decided on the main thread because
    /// the render thread must not read settings that may change meanwhile.
    /// </summary>
    [Flags]
    public enum FrameFlags : uint { None = 0, Reset = 1, Gameplay = 2, DepthInverted = 4, GenerateFrames = 8 }

    /// <summary>
    /// fb::Frame, 592 bytes: one camera frame for the upscaler and frame generation. The textures are ID3D12Resource pointers,
    /// stored top-down like the back buffer.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct NativeFrame
    {
        public uint frameIndex;
        public uint flags;              // FrameFlags
        // color, depth and motion have the render size, output and hudless the display size.
        // hudless = the picture without UI, zero when no frames are generated.
        // exposure = 1x1, what the tone mapper multiplies the colour with.
        // dlss5 = the picture that DLSS 5 changes, display size, zero without DLSS 5.
        public IntPtr color, depth, motion, output, hudless, exposure, dlss5;
        public uint renderWidth, renderHeight, outputWidth, outputHeight;
        public float jitterX, jitterY;  // in pixels, sign as the upscaler wants it (FrameBoostCamera.WriteFrame)
        public float mvScaleX, mvScaleY; // motion vector * scale = where the pixel was, in UV units
        public float frameTimeMs;
        public float cameraNear, cameraFar, cameraFovY, cameraAspect; // FovY in radians
        public float preExposure;
        // Row vectors like Streamline, so these are transposed Unity matrices. Without jitter.
        public fixed float viewToClip[16];
        public fixed float clipToView[16];
        public fixed float clipToPrevClip[16];
        public fixed float prevClipToClip[16];
        public fixed float cameraPos[3];
        public fixed float cameraUp[3];
        public fixed float cameraRight[3];
        public fixed float cameraFwd[3];
        // Only for DLSS Ray Reconstruction, otherwise zero. All of them have the render size.
        // normalRoughness = world space normal, roughness in w. specularHit = how far reflections see, in world units.
        public IntPtr albedo, specularAlbedo, normalRoughness, specularHit;
        public fixed float worldToView[16];
        public fixed float viewToWorld[16];
        /// <summary>How much of each pixel is UI, display size, one channel. Only for DLSS Frame Generation, otherwise zero.</summary>
        public IntPtr uiAlpha;
    }

    /// <summary>FfxApiDenoiserSignalFlags in ffx_denoiser.h.</summary>
    static class DenoiseSignals
    {
        public const uint AmbientOcclusion = 1, Sun = 8, IndirectDiffuse = 16, IndirectSpecular = 32;
    }

    /// <summary>fb::Denoise, 296 bytes: the rays of one frame for FSR Ray Regeneration.</summary>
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
    /// fb::Caps, 1044 bytes: what the PC supports and what is going on. Set <see cref="structSize"/> before
    /// <see cref="FrameBoostNative.FB_GetCaps"/>, or it refuses. The *Result and *Support fields are sl::Result: 0 = ok,
    /// -1 = not asked.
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
        public uint vendorId;               // 0x10DE NVIDIA
        public int slLoaded;
        public int slInitResult;
        public int slDeviceResult;
        public int dlssSupport;
        public int dlssgSupport;
        public int reflexSupport;
        public int dlssNrSupport;           // through Streamline; see dlssNrBridge for your own DLL
        public int dlssgMaxFramesToGenerate;
        public int dlssgDynamicSupported;
        public int dlssgVsyncSupported;
        public int dlssgStatus;             // sl::DLSSGStatus bits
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
        public fixed byte ffxUpscalerVersion[64]; // these are UTF-8, use the properties below
        public fixed byte ffxFgVersion[64];
        public fixed byte adapterName[128];
        public fixed byte lastError[256];
        public int dlssNrBridge;
        public int dlssNrLastResult;        // NGX result of the last call, 1 = ok
        public uint dlssNrEvaluations;
        public int dlssNrAmdState;          // 0 can't run, 1 getting ready, 2 skipped this frame, 3 running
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
        /// <summary>The versions are "" when unknown.</summary>
        public string SlVersion { get { fixed (uint* v = slVersion) return Ver(v); } }
        public string DlssVersion { get { fixed (uint* v = dlssVersion) return Ver(v); } }
        public string DlssgVersion { get { fixed (uint* v = dlssgVersion) return Ver(v); } }
        public string DlssRrVersion { get { fixed (uint* v = dlssRrVersion) return Ver(v); } }
        public string DlssNrVersion { get { fixed (uint* v = dlssNrVersion) return Ver(v); } }

        /// <summary>What DLSS 5 on AMD is doing, in one line. "" on other cards.</summary>
        public string DlssNrAmdText { get { fixed (byte* p = dlssNrAmdText) return Str(p, 256); } }

        static string Str(byte* p, int cap)
        {
            int n = 0;
            while (n < cap && p[n] != 0) n++;
            return Encoding.UTF8.GetString(p, n);
        }

        static string Ver(uint* v) => v[0] == 0 && v[1] == 0 && v[2] == 0 ? "" : $"{v[0]}.{v[1]}.{v[2]}";
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR
    public static class FrameBoostNative
    {
        // The DLL needs "Load on startup" because it has to be there before Unity creates the swap chain.
        const string Dll = "GfxPluginFrameBoost";

        // Event ids for CommandBuffer.IssuePluginEventAndData, same as EventId in fb_plugin.cpp.
        /// <summary>Reflex marker, data = frame index.</summary>
        public const int EventBeginRender = 0x46420001;
        /// <summary>Reflex marker right before Present, data = frame index.</summary>
        public const int EventEndRender = 0x46420002;
        /// <summary>Runs DLSS or FSR, data = NativeFrame*.</summary>
        public const int EventUpscale = 0x46420003;
        /// <summary>Hands depth, motion and hudless to frame generation, data = NativeFrame*.</summary>
        public const int EventFrameGeneration = 0x46420004;
        /// <summary>No camera wants frame generation in this frame. No data.</summary>
        public const int EventFrameGenerationOff = 0x46420005;
        /// <summary>DLSS 5. Comes after EventUpscale with the same data and changes NativeFrame.dlss5 in place.</summary>
        public const int EventDlss5 = 0x46420006;
        /// <summary>FSR Ray Regeneration, data = NativeDenoise*.</summary>
        public const int EventDenoise = 0x46420007;
        /// <summary>NativeFrame.uiAlpha is drawn, data = NativeFrame*. Comes right before Present.</summary>
        public const int EventUiAlpha = 0x46420008;
        public const int ApiVersion = 9;

        [DllImport(Dll)] public static extern int FB_GetApiVersion();
        [DllImport(Dll)] public static extern IntPtr FB_GetRenderEventFunc();
        [DllImport(Dll)] public static extern int FB_GetCaps(ref NativeCaps caps);
        [DllImport(Dll)] public static extern void FB_SetSettings(ref NativeSettings settings);
        /// <summary>Returns 1 for a size from DLSS or FSR, 2 for our own fixed ratio, 0 for bad arguments (then the size is not set).</summary>
        [DllImport(Dll)] public static extern int FB_GetRenderSize(int upscaler, int quality, uint outW, uint outH, out uint renderW, out uint renderH);
        /// <summary>Call once per frame, as early as possible: this is where Reflex waits. Returns the frame index.</summary>
        [DllImport(Dll)] public static extern uint FB_BeginFrame();
        [DllImport(Dll)] public static extern void FB_EndSimulation(uint frameIndex);
        // Returns 0 when the queue is empty. UTF-8, the first character is the level.
        [DllImport(Dll)] static extern int FB_PopLog(byte[] buffer, int capacity);
        /// <summary>Saved per user in %LOCALAPPDATA%\FrameBoost\, used from the next start. Returns 1 on success.</summary>
        [DllImport(Dll)] public static extern int FB_SaveStartupConfig(int fgProvider, int streamline, int ffx, int allowOTA, int verboseLog);
        [DllImport(Dll)] public static extern void FB_GetStartupConfig(out int fgProvider, out int streamline, out int ffx, out int allowOTA, out int verboseLog);

        // The plugin's lines are at most 1024 characters plus a prefix. Don't use a StringBuilder: IL2CPP shrinks it to the length
        // of each message, so longer ones after that are cut off.
        static readonly byte[] s_logBuffer = new byte[1100];

        /// <summary>Level: 0 info, 1 warning, 2 error.</summary>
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
