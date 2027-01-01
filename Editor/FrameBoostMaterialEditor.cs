using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace FrameBoost.Editor
{
    // Adds the "FrameBoost: light inside" section to the Inspector of every URP material.
    [InitializeOnLoad]
    static class FrameBoostMaterialEditor
    {
        static readonly GUIContent s_title = new("FrameBoost: light inside",
            "Only the rays of FrameBoost use this. Without them the material looks as before.");
        static readonly GUIContent s_translucency = new("Translucency",
            "For thin things like leaves, cloth, paper and lampshades: how much of the light comes out on the other side.");
        static readonly GUIContent s_translucencyColor = new("Translucency color",
            "The color of the light that comes through. The Base Map adds its color too.");
        static readonly GUIContent s_scattering = new("Scattering distance (mm)",
            "For solid things like skin, wax and marble: how far light spreads inside. The same number as in a Diffusion Profile of HDRP. 0 = off.");
        static readonly GUIContent s_scatteringColor = new("Scattering color", "How far each color gets of that distance. In skin, red gets the furthest.");
        const string Open = "FrameBoost.LightInside";

        static FrameBoostMaterialEditor() => UnityEditor.Editor.finishedDefaultHeaderGUI += Draw;

        static void Draw(UnityEditor.Editor editor)
        {
            if (editor is not MaterialEditor || GraphicsSettings.currentRenderPipeline == null)
                return;
            Material[] all = editor.targets.OfType<Material>().ToArray();
            if (all.Length == 0 || all.Any(m => m.shader == null || m.renderQueue >= (int)RenderQueue.Transparent
                || m.GetTag("RenderPipeline", false) != "UniversalPipeline"))
                return;
            bool mode = EditorGUIUtility.hierarchyMode;
            EditorGUIUtility.hierarchyMode = false; // otherwise the foldout arrow is drawn outside the window
            bool open = EditorGUILayout.Foldout(SessionState.GetBool(Open, false), s_title, true);
            EditorGUIUtility.hierarchyMode = mode;
            SessionState.SetBool(Open, open);
            if (!open)
                return;
            FrameBoostMaterial f = FrameBoostMaterial.Of(all[0]);
            EditorGUI.showMixedValue = all.Any(m => m.GetTag(FrameBoostMaterial.Tag, false, "") != all[0].GetTag(FrameBoostMaterial.Tag, false, ""));
            using (new EditorGUI.DisabledScope(all.Any(m => (m.hideFlags & HideFlags.NotEditable) != 0)))
            using (new EditorGUI.IndentLevelScope())
            {
                EditorGUI.BeginChangeCheck();
                f.translucency = EditorGUILayout.Slider(s_translucency, f.translucency, 0, 1);
                f.translucencyColor = EditorGUILayout.ColorField(s_translucencyColor, f.translucencyColor, true, false, false);
                f.scatteringDistance = Mathf.Max(0, EditorGUILayout.FloatField(s_scattering, f.scatteringDistance));
                f.scatteringColor = EditorGUILayout.ColorField(s_scatteringColor, f.scatteringColor, true, false, false);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObjects(all, "Light inside");
                    foreach (Material m in all)
                    {
                        f.ApplyTo(m);
                        EditorUtility.SetDirty(m);
                    }
                }
            }
            EditorGUI.showMixedValue = false;
        }
    }
}
