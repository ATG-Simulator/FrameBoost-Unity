using System.Linq;
using UnityEditor;
using UnityEditor.Rendering.Universal.ShaderGUI;
using UnityEngine;
using UnityEngine.Rendering;

namespace FrameBoost.Editor
{
    // The Inspector of FrameBoost/Material and FrameBoost/Material Coat.
    // Both have the properties of URP's Lit, this only shows them in a simpler way.
    public class FrameBoostMaterialGUI : ShaderGUI
    {
        public const string Plain = "FrameBoost/Material", Coated = "FrameBoost/Material Coat";
        const string Rare = "FrameBoost.MaterialRare";
        static readonly GUIContent s_color = new("Color", "The picture of the surface, and a color that is multiplied with it.");
        static readonly GUIContent s_normal = new("Bumps", "A normal map. The number says how strong the bumps are.");
        static readonly GUIContent s_mask = new("Mask", "One picture for three things. Red: metal. Green: dark gaps (occlusion). Alpha: smoothness.");
        static readonly GUIContent s_metallic = new("Metal", "1 for bare metal, 0 for everything else. Paint on metal is 0.");
        static readonly GUIContent s_smoothness = new("Smoothness", "0 is matt like chalk, 1 is a mirror. With a mask, the mask is multiplied with this number.");
        static readonly GUIContent s_gaps = new("Dark gaps", "How much the green part of the mask darkens the gaps.");
        static readonly GUIContent s_size = new("Repeat", "How often the pictures repeat over the object. Higher numbers make the pattern smaller.");
        static readonly GUIContent s_coat = new("Clear coat", "A layer of lacquer on top, for car paint, varnished wood and carbon fiber. It costs time, so leave it at 0 if you don't need it.");
        static readonly GUIContent s_coatSmoothness = new("Coat smoothness", "How shiny the lacquer is.");
        static readonly GUIContent s_glow = new("Glow", "The surface gives off light. Path tracing lights the scene with it.");
        static readonly GUIContent s_glowColor = new("Glow color", "A picture and a color. Raise the intensity of the color for more light.");
        static readonly GUIContent s_kind = new("Kind", "Solid: most things. Cut out: leaves and fences, holes come from the alpha of the color picture. See-through: "
            + "for thin plastic. For glass use the shader FrameBoost/Glass.");
        static readonly GUIContent s_cutoff = new("Hole limit", "Everywhere the alpha is lower than this there is a hole.");
        static readonly GUIContent s_rare = new("Rare settings");
        static readonly GUIContent s_offset = new("Move the pictures", "Shifts all pictures on the object.");
        static readonly GUIContent s_sides = new("Show both sides", "For thin things like leaves and cloth. Solid objects don't need it.");
        static readonly GUIContent s_height = new("Height", "A height map. It makes deep gaps look deep, but costs time.");
        static readonly GUIContent s_occlusion = new("Dark gaps picture", "This is normally the mask itself. Put another picture here if the mask has no green part.");
        static readonly GUIContent s_detailMask = new("Detail: where", "The alpha of this picture says where the detail pictures are visible.");
        static readonly GUIContent s_detailColor = new("Detail: color", "A second, finer picture. Gray changes nothing.");
        static readonly GUIContent s_detailNormal = new("Detail: bumps", "A second, finer normal map.");
        static readonly string[] s_kinds = { "Solid", "Cut out", "See-through" };

        public override void OnGUI(MaterialEditor editor, MaterialProperty[] properties)
        {
            MaterialProperty P(string name) => FindProperty(name, properties);
            Material[] all = editor.targets.Cast<Material>().ToArray();
            EditorGUIUtility.labelWidth = 0;
            EditorGUI.BeginChangeCheck();

            MaterialProperty map = P("_BaseMap"), normal = P("_BumpMap"), mask = P("_MetallicGlossMap"), occlusion = P("_OcclusionMap");
            EditorGUILayout.Space(4);
            editor.TexturePropertySingleLine(s_color, map, P("_BaseColor"));
            editor.TexturePropertySingleLine(s_normal, normal, normal.textureValue != null ? P("_BumpScale") : null);
            if (editor.HelpBoxNeeded(normal))
                editor.FixNormal(normal);

            Texture before = mask.textureValue;
            editor.TexturePropertySingleLine(s_mask, mask);
            // The mask is also the occlusion map, except if there is another picture for it.
            if (mask.textureValue != before && (occlusion.textureValue == null || occlusion.textureValue == before))
                occlusion.textureValue = mask.textureValue;
            MaskWarning(mask.textureValue);
            EditorGUI.indentLevel++;
            if (mask.textureValue == null)
                editor.ShaderProperty(P("_Metallic"), s_metallic);
            editor.ShaderProperty(P("_Smoothness"), s_smoothness);
            if (occlusion.textureValue != null)
                editor.ShaderProperty(P("_OcclusionStrength"), s_gaps);
            EditorGUI.indentLevel--;
            Two(s_size, map, 0);

            EditorGUILayout.Space();
            Coat(editor, all);
            Glow(editor, all, P);
            Kind(editor, all, P);

            EditorGUILayout.Space();
            bool open = EditorGUILayout.Foldout(SessionState.GetBool(Rare, false), s_rare, true);
            SessionState.SetBool(Rare, open);
            if (open)
                using (new EditorGUI.IndentLevelScope())
                {
                    Two(s_offset, map, 2);
                    MaterialProperty cull = P("_Cull");
                    Toggle(s_sides, cull, (float)CullMode.Off, (float)CullMode.Back);
                    MaterialProperty height = P("_ParallaxMap");
                    editor.TexturePropertySingleLine(s_height, height, height.textureValue != null ? P("_Parallax") : null);
                    editor.TexturePropertySingleLine(s_occlusion, occlusion);
                    MaterialProperty detail = P("_DetailAlbedoMap"), detailNormal = P("_DetailNormalMap");
                    editor.TexturePropertySingleLine(s_detailMask, P("_DetailMask"));
                    editor.TexturePropertySingleLine(s_detailColor, detail, detail.textureValue != null ? P("_DetailAlbedoMapScale") : null);
                    editor.TexturePropertySingleLine(s_detailNormal, detailNormal, detailNormal.textureValue != null ? P("_DetailNormalMapScale") : null);
                    if (detail.textureValue != null || detailNormal.textureValue != null)
                        editor.TextureScaleOffsetProperty(detail);
                    editor.EnableInstancingField();
                }

            if (EditorGUI.EndChangeCheck())
                foreach (Material m in all)
                    ValidateMaterial(m);
        }

        // Unity also calls this when a script or an import changes a material.
        public override void ValidateMaterial(Material m) => BaseShaderGUI.SetMaterialKeywords(m, LitGUI.SetMaterialKeywords, Detail);

        public override void AssignNewShaderToMaterial(Material m, Shader before, Shader now)
        {
            base.AssignNewShaderToMaterial(m, before, now);
            ValidateMaterial(m);
        }

        // Clear coat needs the other shader. Everything else stays as it is, because both have the same properties.
        public static void SetCoat(Material m, float strength)
        {
            bool on = strength > 0;
            Shader shader = Shader.Find(on ? Coated : Plain);
            if (m.shader != shader)
            {
                int queue = m.renderQueue;
                m.shader = shader;
                m.renderQueue = queue;
            }
            m.SetFloat("_ClearCoatMask", strength);
            if (on)
                m.SetFloat("_ClearCoat", 1);
            BaseShaderGUI.SetMaterialKeywords(m, LitGUI.SetMaterialKeywords, Detail);
        }

        // URP keeps its own version of this to itself.
        static void Detail(Material m)
        {
            bool any = m.GetTexture("_DetailAlbedoMap") != null || m.GetTexture("_DetailNormalMap") != null, scaled = m.GetFloat("_DetailAlbedoMapScale") != 1;
            CoreUtils.SetKeyword(m, "_DETAIL_MULX2", any && !scaled);
            CoreUtils.SetKeyword(m, "_DETAIL_SCALED", any && scaled);
        }

        static void Coat(MaterialEditor editor, Material[] all)
        {
            float now = all[0].GetFloat("_ClearCoatMask");
            EditorGUI.showMixedValue = all.Any(m => m.GetFloat("_ClearCoatMask") != now);
            EditorGUI.BeginChangeCheck();
            float strength = EditorGUILayout.Slider(s_coat, now, 0, 1);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObjects(all, "Clear coat");
                foreach (Material m in all)
                {
                    if (strength > 0 && m.shader.name != Coated && m.GetFloat("_ClearCoatSmoothness") == 0)
                        m.SetFloat("_ClearCoatSmoothness", 0.95f);
                    SetCoat(m, strength);
                    EditorUtility.SetDirty(m);
                }
                // The Inspector has to be built again for the other shader.
                GUIUtility.ExitGUI();
            }
            EditorGUI.showMixedValue = false;
            if (now > 0)
                using (new EditorGUI.IndentLevelScope())
                    editor.RangeProperty(MaterialEditor.GetMaterialProperty(editor.targets, "_ClearCoatSmoothness"), s_coatSmoothness.text);
        }

        static void Glow(MaterialEditor editor, Material[] all, System.Func<string, MaterialProperty> P)
        {
            bool glows = all[0].IsKeywordEnabled("_EMISSION");
            EditorGUI.showMixedValue = all.Any(m => m.IsKeywordEnabled("_EMISSION") != glows);
            EditorGUI.BeginChangeCheck();
            bool on = EditorGUILayout.Toggle(s_glow, glows);
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObjects(all, "Glow");
                foreach (Material m in all)
                {
                    if (on && m.GetColor("_EmissionColor").maxColorComponent <= 0)
                        m.SetColor("_EmissionColor", Color.white);
                    m.globalIlluminationFlags = on ? MaterialGlobalIlluminationFlags.RealtimeDirectEmission : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                }
            }
            if (on)
                using (new EditorGUI.IndentLevelScope())
                    editor.TexturePropertyWithHDRColor(s_glowColor, P("_EmissionMap"), P("_EmissionColor"), false);
        }

        static void Kind(MaterialEditor editor, Material[] all, System.Func<string, MaterialProperty> P)
        {
            MaterialProperty surface = P("_Surface"), clip = P("_AlphaClip");
            EditorGUI.showMixedValue = surface.hasMixedValue || clip.hasMixedValue;
            EditorGUI.BeginChangeCheck();
            int kind = EditorGUILayout.Popup(s_kind, surface.floatValue > 0 ? 2 : clip.floatValue > 0 ? 1 : 0, s_kinds);
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck())
            {
                surface.floatValue = kind == 2 ? 1 : 0;
                clip.floatValue = kind == 1 ? 1 : 0;
            }
            if (kind == 1)
                using (new EditorGUI.IndentLevelScope())
                    editor.ShaderProperty(P("_Cutoff"), s_cutoff);
        }

        // x and y of a texture's repeat (from = 0) or offset (from = 2)
        static void Two(GUIContent label, MaterialProperty map, int from)
        {
            Vector4 v = map.textureScaleAndOffset;
            EditorGUI.showMixedValue = map.hasMixedValue;
            EditorGUI.BeginChangeCheck();
            Vector2 two = EditorGUILayout.Vector2Field(label, new Vector2(v[from], v[from + 1]));
            if (EditorGUI.EndChangeCheck())
            {
                v[from] = two.x;
                v[from + 1] = two.y;
                map.textureScaleAndOffset = v;
            }
            EditorGUI.showMixedValue = false;
        }

        static void Toggle(GUIContent label, MaterialProperty p, float on, float off)
        {
            EditorGUI.showMixedValue = p.hasMixedValue;
            EditorGUI.BeginChangeCheck();
            bool now = EditorGUILayout.Toggle(label, p.floatValue == on);
            if (EditorGUI.EndChangeCheck())
                p.floatValue = now ? on : off;
            EditorGUI.showMixedValue = false;
        }

        static void MaskWarning(Texture mask)
        {
            if (mask == null || AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(mask)) is not TextureImporter { sRGBTexture: true } importer)
                return;
            EditorGUILayout.HelpBox("A mask holds numbers and not colors. Turn off sRGB in its import settings, or metal and gaps look wrong.", MessageType.Warning);
            if (GUILayout.Button("Fix it"))
            {
                importer.sRGBTexture = false;
                importer.SaveAndReimport();
            }
        }
    }

    static class FrameBoostNormalMaps
    {
        public static bool HelpBoxNeeded(this MaterialEditor _, MaterialProperty map) => map.textureValue != null
            && AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(map.textureValue)) is TextureImporter { textureType: not TextureImporterType.NormalMap };

        public static void FixNormal(this MaterialEditor editor, MaterialProperty map)
        {
            if (!editor.HelpBoxWithButton(new GUIContent("This picture is not marked as a normal map."), new GUIContent("Fix it")))
                return;
            var importer = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(map.textureValue));
            importer.textureType = TextureImporterType.NormalMap;
            importer.SaveAndReimport();
        }
    }
}
