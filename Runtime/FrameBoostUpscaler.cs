#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
// Adds DLSS and FSR to URP's own list of upscalers. On a web page it is STP. URP runs them before Motion Blur, Bloom and tone mapping.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace FrameBoost
{
#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoad]
#endif
    static class RegisterFrameBoost
    {
        // URP reads its list at the very start, so we have to be early.
        static RegisterFrameBoost() => Register();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => UpscalerRegistry.Register<FrameBoostUpscaler>(FrameBoostUpscaler.Id, "FrameBoost");
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    // DLSS and FSR can't run in a browser. STP can, it comes with URP. We add the size and the sharpening.
    sealed class FrameBoostUpscaler : STPIUpscaler
    {
        public const string Id = "atg-simulator.frameboost";

        public override string upscalerId => Id;
        public override string name => "FrameBoost";

        public override UpscalerResolutionInfo GetResolutionInfo(Vector2Int displayResolution, UpscalerOptions options) =>
            UpscalerResolutionInfo.Fixed(FrameBoostCamera.Rendering != null ? FrameBoostCamera.Rendering.RenderSize : displayResolution);

        public override float CalculateMipBias(Vector2Int preUpscaleResolution, Vector2Int postUpscaleResolution) =>
            FrameBoostRuntime.Settings.applyMipBias ? Mathf.Log((float)preUpscaleResolution.x / postUpscaleResolution.x, 2f) : 0f;

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var io = frameData.Get<UpscalingIO>();
            FrameBoostCamera.Rendering?.BeforeStp(io);
            base.RecordRenderGraph(renderGraph, frameData);
            FrameBoostCamera.Rendering?.Sharpen(renderGraph, io);
        }
    }
#else
    // Does nothing if a camera has no FrameBoostCamera.
#if UNITY_EDITOR
    [UpscalerSupportedBuildTarget(UnityEditor.BuildTarget.WebGL, graphicsDeviceTypes = new[] { GraphicsDeviceType.WebGPU })]
    [UpscalerSupportedBuildTarget(UnityEditor.BuildTarget.StandaloneWindows64, graphicsDeviceTypes = new[] { GraphicsDeviceType.Direct3D12 })]
#endif
    sealed class FrameBoostUpscaler : AbstractUpscaler
    {
        public const string Id = "atg-simulator.frameboost";

        public override string upscalerId => Id;
        public override string name => "FrameBoost";
        public override bool isTemporal => true;
        public override bool supportsSharpening => true; // or URP sharpens the picture again

        // Empty, but URP logs a warning in every frame without it.
        sealed class Context : IUpscalerContext
        {
            public Vector2Int createdForDisplayResolution { get; set; }
            public int lastUsedFrame { get; set; }
            public bool IsValidForOptions(UpscalerOptions options) => true;
            public void Cleanup(CommandBuffer cmd) { }
        }

        public override IUpscalerContext CreateContext(UpscalerOptions options, Vector2Int displayResolution) =>
            new Context { createdForDisplayResolution = displayResolution };

        public override UpscalerResolutionInfo GetResolutionInfo(Vector2Int displayResolution, UpscalerOptions options) =>
            UpscalerResolutionInfo.Fixed(FrameBoostCamera.Rendering != null ? FrameBoostCamera.Rendering.RenderSize : displayResolution);

        // Moves the picture by less than a pixel, a bit different in every frame (Halton sequence). NVIDIA wants at least 16 steps.
        // We start at 1, because 0 would be the corner of the pixel.
        public override void CalculateJitter(int frameIndex, float upscaleRatio, out Vector2 jitter, out bool allowScaling)
        {
            allowScaling = false;
            int phases = Mathf.Max(16, Mathf.CeilToInt(8f * upscaleRatio * upscaleRatio));
            int i = frameIndex % phases + 1;
            jitter = FrameBoostCamera.Rendering != null ? new Vector2(HaltonSequence.Get(i, 2) - 0.5f, HaltonSequence.Get(i, 3) - 0.5f) : Vector2.zero;
        }

        // from AMD's guide: log2(render / display) - 1
        public override float CalculateMipBias(Vector2Int preUpscaleResolution, Vector2Int postUpscaleResolution) =>
            FrameBoostCamera.Rendering != null && FrameBoostRuntime.Settings.applyMipBias
                ? Mathf.Log((float)preUpscaleResolution.x / postUpscaleResolution.x, 2f) - 1f
                : 0f;

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (FrameBoostCamera.Rendering != null)
                FrameBoostCamera.Rendering.Record(renderGraph, frameData.Get<UpscalingIO>());
        }
    }
#endif
}
#endif
