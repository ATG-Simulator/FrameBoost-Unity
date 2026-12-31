// Add this to your renderer if you want ray traced shadows, bounce light or reflections in a build. Setup does it for you.
// It draws nothing. It only tells Unity to keep the shaders for them. Path tracing doesn't need it.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FrameBoost
{
    [SupportedOnRenderer(typeof(UniversalRendererData))]
    [DisallowMultipleRendererFeature("FrameBoost Ray Tracing")]
    [Tooltip("Keeps the shader variants for FrameBoost's ray tracing in builds.")]
#if UNITY_EDITOR
    [UnityEditor.ShaderKeywordFilter.ApplyRulesIfGraphicsAPI(GraphicsDeviceType.Direct3D11, GraphicsDeviceType.Direct3D12, GraphicsDeviceType.WebGPU)]
#endif
    public sealed class FrameBoostRayTracingFeature : ScriptableRendererFeature
    {
#if UNITY_EDITOR
        // SelectIf alone is not enough, URP would still remove them
        [UnityEditor.ShaderKeywordFilter.SelectIf(true, keywordNames: "_MAIN_LIGHT_SHADOWS_SCREEN")]
        const bool Shadows = true;
        [UnityEditor.ShaderKeywordFilter.SelectIf(true, overridePriority: true, keywordNames: new[] { "", "_SCREEN_SPACE_OCCLUSION" })]
        const bool Occlusion = true;
        [UnityEditor.ShaderKeywordFilter.SelectIf(true, overridePriority: true, keywordNames: new[] { "", "_SCREEN_SPACE_IRRADIANCE" })]
        const bool Irradiance = true;
        [UnityEditor.ShaderKeywordFilter.SelectIf(true, overridePriority: true, keywordNames: new[] { "", "_SCREEN_SPACE_REFLECTION" })]
        const bool Reflection = true;
#endif

        internal static bool InBuild { get; private set; } = Application.isEditor;

        public override void Create() => InBuild |= isActive;
        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData) { }
    }
}
