using NUnit.Framework;
using UnityEngine;
using Kind = FrameBoost.Editor.FrameBoostMaterialMaker.Kind;

namespace FrameBoost.Editor.Tests
{
    public class FrameBoostMaterialMakerTests
    {
        [TestCase("oak_veneer_01_diff_2k.jpg", Kind.Color)]
        [TestCase("oak_veneer_01_nor_gl_2k.png", Kind.Normal)]
        [TestCase("oak_veneer_01_nor_dx_2k.png", Kind.NormalDirectX)]
        [TestCase("oak_veneer_01_arm_2k.jpg", Kind.Packed)]
        [TestCase("Marble012_2K-JPG_Color.jpg", Kind.Color)]
        [TestCase("Marble012_2K-JPG_NormalGL.jpg", Kind.Normal)]
        [TestCase("Marble012_2K-JPG_NormalDX.jpg", Kind.NormalDirectX)]
        [TestCase("Rust009_2K-JPG_AmbientOcclusion.jpg", Kind.Occlusion)]
        [TestCase("Rust009_2K-JPG_Metalness.jpg", Kind.Metal)]
        [TestCase("metal_plate_rough_2k.jpg", Kind.Roughness)]
        [TestCase("rough_wood_diff_4k.png", Kind.Color)]
        [TestCase("holiday.jpg", Kind.Unknown)]
        public void KnowsThePicturesByTheirNames(string file, Kind kind) => Assert.AreEqual(kind, FrameBoostMaterialMaker.KindOf(file));

        [Test]
        public void RoughnessTurnsIntoSmoothness()
        {
            Texture2D mask = FrameBoostMaterialMaker.Pack(null, Plain(4, 0.25f), null, Plain(2, 0.8f), null);
            Color32 c = mask.GetPixel(1, 2);
            Object.DestroyImmediate(mask);
            Assert.AreEqual(0, c.r);
            Assert.AreEqual(204, c.g, 1);
            Assert.AreEqual(191, c.a, 1);
        }

        static Texture2D Plain(int size, float value)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            for (int i = 0; i < size * size; i++)
                t.SetPixel(i % size, i / size, new Color(value, value, value));
            t.Apply();
            return t;
        }
    }
}
