using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FrameBoost.Editor
{
    // Unity throws away shader variants that it thinks nobody uses. Ray tracing needs some of them, so we keep those.
    sealed class FrameBoostRayTracingStripper : IShaderVariantStripper, IShaderVariantStripperScope
    {
        const string Screen = "_MAIN_LIGHT_SHADOWS_SCREEN";
        static readonly string[] s_mapShadows = { "_MAIN_LIGHT_SHADOWS_CASCADE", "_MAIN_LIGHT_SHADOWS" };
        static readonly string[] s_keywords = { "_SCREEN_SPACE_OCCLUSION", "_SCREEN_SPACE_IRRADIANCE", "_SCREEN_SPACE_REFLECTION" };

        IShaderVariantStripper[] _others;

        // Don't move this check into CanRemoveVariant. If we are the only stripper, that would remove every variant.
        public bool active => EditorUserBuildSettings.activeBuildTarget is BuildTarget.StandaloneWindows64 or BuildTarget.WebGL && FrameBoostRayTracingSetup.IsOn;

        public void BeforeShaderStripping(Shader shader)
        {
            _others ??= TypeCache.GetTypesDerivedFrom<IShaderVariantStripper>()
                .Where(t => !t.IsAbstract && t != typeof(FrameBoostRayTracingStripper) && t.GetConstructor(Type.EmptyTypes) != null)
                .Select(t => (IShaderVariantStripper)Activator.CreateInstance(t)).Where(s => s.active).ToArray();
            foreach (IShaderVariantStripper s in _others)
                (s as IShaderVariantStripperScope)?.BeforeShaderStripping(shader);
        }

        public void AfterShaderStripping(Shader shader)
        {
            foreach (IShaderVariantStripper s in _others)
                (s as IShaderVariantStripperScope)?.AfterShaderStripping(shader);
        }

        public bool CanRemoveVariant(Shader shader, ShaderSnippetData pass, ShaderCompilerData variant)
        {
            // For shaders that aren't from URP we draw the material with one of its own passes, see FrameBoostRayMaterial.cs.
            if (pass.passType == PassType.Meta && !Twin.IsUrps(shader))
                return variant.shaderKeywordSet.IsEnabled(new ShaderKeyword("EDITOR_VISUALIZATION"));
            ShaderKeywordSet set = variant.shaderKeywordSet;
            bool Has(string name) => shader.keywordSpace.FindKeyword(name).isValid && set.IsEnabled(shader.keywordSpace.FindKeyword(name));
            // A shader that only has parts for other platforms has no subshader here, like our ray shader in web builds.
            if (!Twin.IsUrps(shader) && pass.pass.SubshaderIndex < shader.subshaderCount && shader.FindPassTagValue((int)pass.pass.SubshaderIndex, (int)pass.pass.PassIndex,
                Twin.LightMode).name == Twin.SurfacePass && !Twin.CameraKeywords.Any(Has))
                return false;
            bool shadows = Has(Screen);
            string[] ours = s_keywords.Where(Has).ToArray();
            if (!shadows && ours.Length == 0)
                return true;
            if (ours.Contains(s_keywords[0]) && ours.Contains(s_keywords[1]))
                return true;
            // This is the real variant and not a copy, so put everything back.
            foreach (string name in ours)
                set.Disable(new ShaderKeyword(shader, name));
            if (shadows)
                set.Disable(new ShaderKeyword(shader, Screen));
            bool remove = Removed(shader, pass, variant);
            foreach (string name in s_mapShadows)
            {
                if (!remove || !shadows || !shader.keywordSpace.FindKeyword(name).isValid)
                    continue;
                set.Enable(new ShaderKeyword(shader, name));
                remove = Removed(shader, pass, variant);
                set.Disable(new ShaderKeyword(shader, name));
            }
            foreach (string name in ours)
                set.Enable(new ShaderKeyword(shader, name));
            if (shadows)
                set.Enable(new ShaderKeyword(shader, Screen));
            return remove;
        }

        bool Removed(Shader shader, ShaderSnippetData pass, ShaderCompilerData variant) =>
            _others.All(s => (s is IShaderVariantStripperSkipper skipper && skipper.SkipShader(shader, pass)) || s.CanRemoveVariant(shader, pass, variant));
    }

    public static class FrameBoostRayTracingSetup
    {
        public static List<UniversalRendererData> Renderers()
        {
            var assets = Enumerable.Range(0, QualitySettings.count).Select(QualitySettings.GetRenderPipelineAssetAt)
                .Append(GraphicsSettings.defaultRenderPipeline).OfType<UniversalRenderPipelineAsset>().Distinct();
            var found = new List<UniversalRendererData>();
            foreach (UniversalRenderPipelineAsset asset in assets)
                foreach (ScriptableRendererData data in asset.rendererDataList)
                    if (data is UniversalRendererData universal && !found.Contains(universal))
                        found.Add(universal);
            return found;
        }

        public static bool HasFeature(ScriptableRendererData data) => data.rendererFeatures.Any(f => f is FrameBoostRayTracingFeature && f.isActive);

        public static bool IsOn => Renderers().Any(HasFeature);

        public static void Switch(bool on)
        {
            foreach (UniversalRendererData data in Renderers())
            {
                FrameBoostRayTracingFeature there = data.rendererFeatures.OfType<FrameBoostRayTracingFeature>().FirstOrDefault();
                if (there != null)
                {
                    Undo.RecordObject(there, "Switch FrameBoost Ray Tracing");
                    there.SetActive(on);
                    EditorUtility.SetDirty(there);
                }
                if (there != null || !on)
                    continue;
                var feature = ScriptableObject.CreateInstance<FrameBoostRayTracingFeature>();
                feature.name = "FrameBoost Ray Tracing";
                feature.hideFlags |= HideFlags.HideInHierarchy;
                Undo.RegisterCreatedObjectUndo(feature, "Add FrameBoost Ray Tracing");
                AssetDatabase.AddObjectToAsset(feature, data);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long id);
                var so = new SerializedObject(data);
                SerializedProperty list = so.FindProperty("m_RendererFeatures"), map = so.FindProperty("m_RendererFeatureMap");
                list.arraySize++;
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = feature;
                map.arraySize++;
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = id;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(data);
            }
            AssetDatabase.SaveAssets();
        }
    }
}
