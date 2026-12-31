using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace FrameBoost.Editor
{
    // Makes a material from downloaded pictures: select them in the Project window, then Assets > Create > FrameBoost > Material from Pictures.
    public static class FrameBoostMaterialMaker
    {
        public enum Kind { Unknown, Color, Normal, NormalDirectX, Roughness, Smoothness, Occlusion, Metal, Packed }

        const string Menu = "Assets/Create/FrameBoost/Material from Pictures";

        // The names that the texture websites use. The first match counts.
        static readonly (Kind kind, string names)[] s_names =
        {
            (Kind.NormalDirectX, "nor_dx|normal_?dx|normal_?directx"),
            (Kind.Normal, "nor_gl|normal_?gl|normal_?opengl|normal|nor|nrm"),
            (Kind.Packed, "arm|orm"),
            (Kind.Roughness, "roughness|rough"),
            (Kind.Smoothness, "smoothness|glossiness|gloss"),
            (Kind.Occlusion, "ambient_?occlusion|occlusion|ao"),
            (Kind.Metal, "metalness|metallic|metal"),
            (Kind.Color, "base_?color|basecolour|color|colour|albedo|diffuse|diff|col"),
        };

        // Only looks at the end of the name, because "metal_plate_diff_2k" is a color picture.
        public static Kind KindOf(string file)
        {
            string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            foreach ((Kind kind, string names) in s_names)
                if (Regex.IsMatch(name, $@"[_\-. ]({names})([_\-. ]?(\d+k|jpg|png))*$"))
                    return kind;
            return Kind.Unknown;
        }

        [MenuItem(Menu, true)]
        static bool CanMake() => Selection.objects.Any(o => o is Texture2D);

        [MenuItem(Menu, false, 301)]
        static void MakeFromSelection()
        {
            Material m = Make(Selection.objects.OfType<Texture2D>().Select(AssetDatabase.GetAssetPath).ToArray());
            if (m != null)
                Selection.activeObject = m;
        }

        public static Material Make(string[] pictures)
        {
            string Find(Kind kind) => pictures.FirstOrDefault(p => KindOf(p) == kind);
            string color = Find(Kind.Color), normal = Find(Kind.Normal) ?? Find(Kind.NormalDirectX);
            string packed = Find(Kind.Packed), rough = Find(Kind.Roughness), smooth = Find(Kind.Smoothness), gaps = Find(Kind.Occlusion), metal = Find(Kind.Metal);
            string first = color ?? normal ?? packed ?? rough ?? smooth ?? gaps ?? metal;
            if (first == null)
            {
                Debug.LogWarning("FrameBoost: none of these pictures has a known name, for example wood_diff.jpg, wood_nor_gl.png or wood_rough.jpg. Nothing was made.");
                return null;
            }

            string name = Regex.Replace(Path.GetFileNameWithoutExtension(first), $@"(?i)[_\-. ]({string.Join("|", s_names.Select(n => n.names))})([_\-. ]?(\d+k|jpg|png))*$", "");
            string start = Path.GetDirectoryName(first).Replace('\\', '/') + "/" + name;
            var material = new Material(Shader.Find(FrameBoostMaterialGUI.Plain));
            if (color != null)
                material.SetTexture("_BaseMap", Import(color, i => i.sRGBTexture = true));
            if (normal != null)
                material.SetTexture("_BumpMap", Import(normal, i =>
                {
                    i.textureType = TextureImporterType.NormalMap;
                    i.flipGreenChannel = KindOf(normal) == Kind.NormalDirectX;
                }));

            Texture2D mask = Pack(Load(packed), Load(rough), Load(smooth), Load(gaps), Load(metal));
            if (mask != null)
            {
                string path = AssetDatabase.GenerateUniqueAssetPath(start + "_Mask.png");
                File.WriteAllBytes(path, mask.EncodeToPNG());
                Object.DestroyImmediate(mask);
                AssetDatabase.ImportAsset(path);
                Texture2D imported = Import(path, i => i.sRGBTexture = false);
                material.SetTexture("_MetallicGlossMap", imported);
                material.SetTexture("_OcclusionMap", imported);
                material.SetFloat("_Smoothness", 1);
            }
            new FrameBoostMaterialGUI().ValidateMaterial(material);
            AssetDatabase.CreateAsset(material, AssetDatabase.GenerateUniqueAssetPath(start + ".mat"));
            return material;
        }

        // Red: metal, green: gaps, alpha: smoothness. "packed" has gaps, roughness and metal in red, green and blue.
        public static Texture2D Pack(Texture2D packed, Texture2D rough, Texture2D smooth, Texture2D gaps, Texture2D metal)
        {
            Texture2D size = packed ?? rough ?? smooth ?? gaps ?? metal;
            if (size == null)
                return null;
            var result = new Texture2D(size.width, size.height, TextureFormat.RGBA32, false, true);
            var pixels = new Color32[size.width * size.height];
            float Read(Texture2D t, int x, int y, int channel) => t.width == size.width && t.height == size.height
                ? t.GetPixel(x, y)[channel] : t.GetPixelBilinear((x + 0.5f) / size.width, (y + 0.5f) / size.height)[channel];
            for (int y = 0; y < size.height; y++)
                for (int x = 0; x < size.width; x++)
                {
                    float m = metal != null ? Read(metal, x, y, 0) : packed != null ? Read(packed, x, y, 2) : 0;
                    float g = gaps != null ? Read(gaps, x, y, 0) : packed != null ? Read(packed, x, y, 0) : 1;
                    float s = smooth != null ? Read(smooth, x, y, 0) : rough != null ? 1 - Read(rough, x, y, 0) : packed != null ? 1 - Read(packed, x, y, 1) : 0.5f;
                    pixels[y * size.width + x] = new Color(m, g, 0, s);
                }
            result.SetPixels32(pixels);
            result.Apply();
            foreach (Texture2D t in new[] { packed, rough, smooth, gaps, metal })
                if (t != null)
                    Object.DestroyImmediate(t);
            return result;
        }

        // Reads the file itself, so the import settings don't matter.
        static Texture2D Load(string path)
        {
            if (path == null)
                return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (Regex.IsMatch(path, @"(?i)\.(jpe?g|png)$") && t.LoadImage(File.ReadAllBytes(path)))
                return t;
            Object.DestroyImmediate(t);
            Debug.LogWarning($"FrameBoost: {path} is left out, because only JPG and PNG can go into a mask.");
            return null;
        }

        static Texture2D Import(string path, System.Action<TextureImporter> set)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            set(importer);
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
    }
}
