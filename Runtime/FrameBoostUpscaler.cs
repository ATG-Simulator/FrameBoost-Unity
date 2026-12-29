#if UNITY_STANDALONE_WIN || UNITY_EDITOR
// URP calls RecordRenderGraph where its own upscalers run: before Motion Blur, Bloom and tone mapping.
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
        // URP makes its list when the pipeline starts, so register as early as Unity's own upscalers do.
        static RegisterFrameBoost() => Register();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => UpscalerRegistry.Register<FrameBoostUpscaler>(FrameBoostUpscaler.Id, "FrameBoost");
    }

    // URP has one instance for all cameras. Without a FrameBoostCamera (someone chose it in the URP asset) it does nothing.
#if UNITY_EDITOR
    [UpscalerSupportedBuildTarget(UnityEditor.BuildTarget.StandaloneWindows64, graphicsDeviceTypes = new[] { GraphicsDeviceType.Direct3D12 })]
#endif
    sealed class FrameBoostUpscaler : AbstractUpscaler
    {
        public const string Id = "atg-simulator.frameboost";

        public override string upscalerId => Id;
        public override string name => "FrameBoost";
        public override bool isTemporal => true;
        public override bool supportsSharpening => true; // or URP sharpens a second time

        // URP warns every frame when a temporal upscaler has none. Ours is in the plugin.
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

        // Halton(2,3) with 8 * scale^2 steps, as the DLSS and FSR guides say, and at least 16 (DLSS guide). Starts at 1 because index 0
        // is the corner.
        public override void CalculateJitter(int frameIndex, float upscaleRatio, out Vector2 jitter, out bool allowScaling)
        {
            allowScaling = false;
            int phases = Mathf.Max(16, Mathf.CeilToInt(8f * upscaleRatio * upscaleRatio));
            int i = frameIndex % phases + 1;
            jitter = FrameBoostCamera.Rendering != null ? new Vector2(HaltonSequence.Get(i, 2) - 0.5f, HaltonSequence.Get(i, 3) - 0.5f) : Vector2.zero;
        }

        // The formula from AMD's upscaler guide: log2(render / display) - 1.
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
}
#endif
