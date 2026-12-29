// URP's builds leave out the shader variants that read ray traced shadows, ambient occlusion, bounce light and reflections. A renderer
// with this feature keeps them. It does nothing else: FrameBoostCamera draws everything, and path tracing works without it.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FrameBoost
{
    [SupportedOnRenderer(typeof(UniversalRendererData))]
    [DisallowMultipleRendererFeature("FrameBoost Ray Tracing")]
    [Tooltip("Keeps the shader variants for FrameBoost's ray tracing in builds.")]
#if UNITY_EDITOR
    [UnityEditor.ShaderKeywordFilter.ApplyRulesIfGraphicsAPI(GraphicsDeviceType.Direct3D11, GraphicsDeviceType.Direct3D12)]
#endif
    public sealed class FrameBoostRayTracingFeature : ScriptableRendererFeature
    {
#if UNITY_EDITOR
        // Without the override URP's own "not used" wins.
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
