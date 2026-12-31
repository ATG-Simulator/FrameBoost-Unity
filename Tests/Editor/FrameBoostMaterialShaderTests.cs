using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace FrameBoost.Editor.Tests
{
    public class FrameBoostMaterialShaderTests
    {
        Material _material;
        Texture2D _picture;

        [SetUp]
        public void Make()
        {
            _material = new Material(Shader.Find(FrameBoostMaterialGUI.Plain));
            _picture = new Texture2D(4, 4);
        }

        [TearDown]
        public void Remove()
        {
            Object.DestroyImmediate(_material);
            Object.DestroyImmediate(_picture);
        }

        // The rays read these properties by name, and a material keeps its values when you change the shader.
        [TestCase(FrameBoostMaterialGUI.Plain, "Universal Render Pipeline/Lit")]
        [TestCase(FrameBoostMaterialGUI.Coated, "Universal Render Pipeline/Complex Lit")]
        public void SamePropertiesAsUrp(string ours, string urp)
        {
            string[] Names(string shader)
            {
                Shader s = Shader.Find(shader);
                return Enumerable.Range(0, s.GetPropertyCount()).Select(i => s.GetPropertyName(i) + " " + s.GetPropertyType(i)).ToArray();
            }
            CollectionAssert.AreEquivalent(Names(urp), Names(ours));
        }

        [Test]
        public void ClearCoatChangesTheShaderAndNothingElse()
        {
            _material.SetColor("_BaseColor", Color.red);
            _material.SetFloat("_Smoothness", 0.3f);
            _material.SetTexture("_BumpMap", _picture);
            FrameBoostMaterialGUI.SetCoat(_material, 0.7f);
            Assert.AreEqual(FrameBoostMaterialGUI.Coated, _material.shader.name);
            Assert.AreEqual(0.7f, _material.GetFloat("_ClearCoatMask"));
            Assert.IsTrue(_material.IsKeywordEnabled("_CLEARCOAT"));
            FrameBoostMaterialGUI.SetCoat(_material, 0);
            Assert.AreEqual(FrameBoostMaterialGUI.Plain, _material.shader.name);
            Assert.IsFalse(_material.IsKeywordEnabled("_CLEARCOAT"));
            Assert.AreEqual(Color.red, _material.GetColor("_BaseColor"));
            Assert.AreEqual(0.3f, _material.GetFloat("_Smoothness"));
            Assert.IsTrue(_material.IsKeywordEnabled("_NORMALMAP"));
        }

        [TestCase("_BumpMap", "_NORMALMAP")]
        [TestCase("_MetallicGlossMap", "_METALLICSPECGLOSSMAP")]
        [TestCase("_OcclusionMap", "_OCCLUSIONMAP")]
        [TestCase("_ParallaxMap", "_PARALLAXMAP")]
        [TestCase("_DetailAlbedoMap", "_DETAIL_MULX2")]
        public void AMapSwitchesItsPartOn(string map, string keyword)
        {
            var gui = new FrameBoostMaterialGUI();
            gui.ValidateMaterial(_material);
            Assert.IsFalse(_material.IsKeywordEnabled(keyword));
            _material.SetTexture(map, _picture);
            gui.ValidateMaterial(_material);
            Assert.IsTrue(_material.IsKeywordEnabled(keyword));
        }
    }
}
