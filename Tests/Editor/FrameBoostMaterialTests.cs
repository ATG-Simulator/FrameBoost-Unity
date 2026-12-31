using NUnit.Framework;
using UnityEngine;

namespace FrameBoost.Editor.Tests
{
    public class FrameBoostMaterialTests
    {
        Material _material;

        [SetUp]
        public void Make() => _material = new Material(Shader.Find("Universal Render Pipeline/Lit"));

        [TearDown]
        public void Remove() => Object.DestroyImmediate(_material);

        [Test]
        public void ValuesComeBackAsTheyWere()
        {
            var a = new FrameBoostMaterial { translucency = 0.3f, translucencyColor = new Color(0.9f, 1, 0.123456f), scatteringDistance = 12.5f,
                scatteringColor = new Color(1, 0.37f, 0.19f) };
            a.ApplyTo(_material);
            Assert.AreEqual(a, FrameBoostMaterial.Of(new Material(_material)));
        }

        [Test]
        public void NothingInsideLeavesNoTag()
        {
            new FrameBoostMaterial { translucency = 0.5f, translucencyColor = Color.white }.ApplyTo(_material);
            FrameBoostMaterial.None.ApplyTo(_material);
            Assert.IsEmpty(_material.GetTag(FrameBoostMaterial.Tag, false, ""));
            Assert.AreEqual(FrameBoostMaterial.None, FrameBoostMaterial.Of(_material));
        }

        [TestCase("")]
        [TestCase("0.5 1 1 1")]
        [TestCase("0.5 1 1 1 a 1 1 1")]
        [TestCase("NaN 1 1 1 0 1 1 1")]
        [TestCase("0.5 1 1 1 -3 1 1 1")]
        [TestCase("0.5 1 1 1 Infinity 1 1 1")]
        public void ABrokenTagCountsAsNothing(string tag) => Assert.AreEqual(FrameBoostMaterial.None, FrameBoostMaterial.Parse(tag));
    }
}
