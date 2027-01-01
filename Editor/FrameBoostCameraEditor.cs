using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace FrameBoost.Editor
{
    [CustomEditor(typeof(FrameBoostCamera))]
    sealed class FrameBoostCameraEditor : UnityEditor.Editor
    {
        // Display names, for fields where the C# name isn't clear enough
        static readonly Dictionary<string, string> s_names = new()
        {
            ["dlssPreset"] = "DLSS Model", ["fsrSharpness"] = "Sharpness", ["frameGenMultiplier"] = "Multiplier",
            ["frameGenDynamic"] = "Dynamic Multiplier", ["frameGenDynamicTargetFps"] = "Dynamic Target",
            ["frameLimitFps"] = "Frame Limit", ["dlss5"] = "DLSS 5", ["rayShadows"] = "Shadows", ["rayAmbientOcclusion"] = "Ambient Occlusion",
            ["rayGlobalIllumination"] = "Bounce Light", ["rayReflections"] = "Reflections",
            ["rayReconstruction"] = "DLSS Ray Reconstruction", ["rayRegeneration"] = "FSR Ray Regeneration", ["rayBounces"] = "Bounces",
            ["rayCount"] = "Rays Per Pixel", ["raySunSize"] = "Sun Size", ["rayOcclusionRadius"] = "Occlusion Radius",
            ["rayGlass"] = "Glass", ["rayLimit"] = "Rays Up To", ["rayDistance"] = "Bounce Up To", ["rayFocusedLight"] = "Focused Light", ["rayFocusedLightRays"] = "Focused Light Rays",
            ["rayFast"] = "Fast Rays", ["raySolidLeaves"] = "Solid Leaves", ["rayKnownLight"] = "Reuse Known Light",
            ["rayMinSmoothness"] = "Reflections From", ["hdrInputOverride"] = "HDR Input",
        };

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, "m_Script", nameof(FrameBoostCamera.startSettings));
            if (serializedObject.FindProperty(nameof(FrameBoostCamera.useStartSettings)).boolValue)
                Settings(((FrameBoostCamera)target).startSettings);
            serializedObject.ApplyModifiedProperties();
        }

        void Settings(FrameBoostSettings s)
        {
            SerializedProperty p = serializedObject.FindProperty(nameof(FrameBoostCamera.startSettings)), end = p.GetEndProperty();
            for (bool more = p.NextVisible(true); more && !SerializedProperty.EqualContents(p, end); more = p.NextVisible(false))
            {
                if (p.name == nameof(s.rayBounces))
                {
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.PrefixLabel(new GUIContent("Ray Quality", "Sets Fast Rays, Bounces and Rays Per Pixel together."));
                    int quality = GUILayout.Toolbar(-1, System.Enum.GetNames(typeof(RayQuality)));
                    EditorGUILayout.EndHorizontal();
                    if (quality >= 0)
                    {
                        FrameBoostSettings t = s.Clone();
                        t.SetRayQuality((RayQuality)quality);
                        SerializedProperty all = serializedObject.FindProperty(nameof(FrameBoostCamera.startSettings));
                        all.FindPropertyRelative(nameof(s.rayFast)).boolValue = t.rayFast;
                        all.FindPropertyRelative(nameof(s.rayBounces)).intValue = t.rayBounces;
                        all.FindPropertyRelative(nameof(s.rayCount)).intValue = t.rayCount;
                    }
                }
                string why = p.name == nameof(s.dlss5Preset) ? "Only in the menu, see the tooltip." : FrameBoostRules.WhyNot(p.name, s);
                using (new EditorGUI.DisabledScope(why != null))
                    EditorGUILayout.PropertyField(p,
                        new GUIContent(s_names.TryGetValue(p.name, out string name) ? name : p.displayName.Replace("Dlss", "DLSS"), p.tooltip));
                if (why != null)
                    EditorGUILayout.LabelField(" ", why, EditorStyles.miniLabel);
                if (p.name == nameof(s.reflex) && s.frameGeneration && s.reflex == ReflexMode.Off)
                    EditorGUILayout.HelpBox(FrameBoostRules.ReflexNote, MessageType.Info);
                if (p.name == nameof(s.pathTracing) && !s.pathTracing
                    && (s.rayShadows || s.rayAmbientOcclusion || s.rayGlobalIllumination || s.rayReflections) && !FrameBoostRayTracingSetup.IsOn)
                    EditorGUILayout.HelpBox("These effects also need: Tools > FrameBoost > Setup > Ray tracing.", MessageType.Warning);
            }
        }
    }
}
