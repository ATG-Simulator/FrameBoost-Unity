using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;

namespace FrameBoost.Editor.Tests
{
    public class FrameBoostRulesTests
    {
        // loses: the setting that gets turned off. dlssg: the extra frames come from DLSS. fields: what you have to turn on for the conflict.
        static readonly (string loses, bool dlssg, string[] fields)[] Conflicts =
        {
            ("rayReconstruction", false, new[] { "rayGlobalIllumination=true", "rayFast=true", "rayReconstruction=true" }),
            ("rayRegeneration", false, new[] { "pathTracing=true", "rayFast=true", "rayRegeneration=true" }),
            ("rayShadows", false, new[] { "pathTracing=true", "rayShadows=true" }),
            ("rayGlobalIllumination", false, new[] { "pathTracing=true", "rayGlobalIllumination=true" }),
            ("rayAmbientOcclusion", false, new[] { "pathTracing=true", "rayAmbientOcclusion=true" }),
            ("rayReflections", false, new[] { "pathTracing=true", "rayReflections=true" }),
            ("rayAmbientOcclusion", false, new[] { "rayGlobalIllumination=true", "rayAmbientOcclusion=true" }),
            ("rayReconstruction", false, new[] { "autoUpscaler=false", "upscaler=2", "rayReconstruction=true" }),
            ("dlss5", false, new[] { "autoUpscaler=false", "upscaler=0", "dlss5=true" }),
            ("frameGenMultiplier", true, new[] { "frameGenDynamic=true", "frameGenMultiplier=4" }),
            ("rayFast", false, new[] { "rayShadows=true", "rayFast=true" }),
            ("raySolidLeaves", false, new[] { "rayReflections=true", "raySolidLeaves=true" }),
            ("rayLimit", false, new[] { "rayLimit=60" }),
            ("rayDistance", false, new[] { "rayReflections=true", "rayDistance=60" }),
            ("rayLength", false, new[] { "rayReflections=true", "rayLength=60" }),
            ("rayGlass", false, new[] { "rayReflections=true", "rayGlass=true" }),
            ("rayFocusedLight", false, new[] { "pathTracing=true", "rayFocusedLight=true" }),
            ("rayFocusedLight", false, new[] { "rayGlobalIllumination=true", "rayGlass=true", "rayFocusedLight=true" }),
            ("rayFocusedLightRays", false, new[] { "pathTracing=true", "rayGlass=true", "rayFocusedLightRays=1024" }),
            ("rayKnownLight", false, new[] { "rayGlobalIllumination=true", "rayKnownLight=true" }),
            ("rayMinSmoothness", false, new[] { "rayGlobalIllumination=true", "rayMinSmoothness=0.5" }),
            ("rayBounces", false, new[] { "rayShadows=true", "rayBounces=3" }),
            ("rayCount", false, new[] { "pathTracing=true", "rayFast=true", "rayCount=4" }),
            ("rayCount", false, new[] { "rayCount=4" }),
            ("raySunSize", false, new[] { "rayReflections=true", "raySunSize=2" }),
            ("rayOcclusionRadius", false, new[] { "rayShadows=true", "rayOcclusionRadius=2" }),
        };

        const string SettingsKey = "FrameBoost.Settings", PresetsKey = "FrameBoost.Presets";
        string _settings, _presets;

        [SetUp]
        public void Keep()
        {
            (_settings, _presets) = (PlayerPrefs.GetString(SettingsKey, null), PlayerPrefs.GetString(PresetsKey, null));
            FrameBoostRuntime.ResetToDefaults();
        }

        [TearDown]
        public void PutBack()
        {
            FrameBoostRuntime.ResetToDefaults();
            foreach ((string key, string value) in new[] { (SettingsKey, _settings), (PresetsKey, _presets) })
                if (string.IsNullOrEmpty(value)) PlayerPrefs.DeleteKey(key); else PlayerPrefs.SetString(key, value);
        }

        [Test]
        public void BalancedIsWhatFrameBoostStartsWith()
        {
            var s = new FrameBoostSettings();
            s.SetRayQuality(RayQuality.Ultra);
            Assert.AreEqual((false, 4, 4), (s.rayFast, s.rayBounces, s.rayCount));
            s.SetRayQuality(RayQuality.Balanced);
            Assert.AreEqual(JsonUtility.ToJson(new FrameBoostSettings()), JsonUtility.ToJson(s));
        }

        static void Set(FrameBoostSettings s, string pair)
        {
            string[] kv = pair.Split('=');
            JsonUtility.FromJsonOverwrite("{\"" + kv[0] + "\":" + kv[1] + "}", s);
        }

        static void Check(FrameBoostSettings s, string loses, bool dlssg, string how)
        {
            Assert.IsNotEmpty(FrameBoostRules.WhyNot(loses, s, dlssg) ?? "", $"{loses} has no reason, {how}");
            RayEffects e = FrameBoostRayTracing.Wanted(s);
            Assert.IsFalse((e & RayEffects.PathTracing) != 0 && e != RayEffects.PathTracing, how);
            Assert.IsFalse((e & RayEffects.GlobalIllumination) != 0 && (e & RayEffects.AmbientOcclusion) != 0, how);
        }

        [Test]
        public void TheLoserIsNotUsedInAnyOrder([ValueSource(nameof(Conflicts))] (string loses, bool dlssg, string[] fields) c)
        {
            foreach (string[] order in new[] { c.fields, c.fields.Reverse().ToArray() })
            {
                FrameBoostRuntime.ResetToDefaults();
                foreach (string f in order)
                {
                    Set(FrameBoostRuntime.Settings, f);
                    FrameBoostRuntime.Apply();
                }
                Check(FrameBoostRuntime.Settings, c.loses, c.dlssg, "fields " + string.Join(" ", order));
            }

            string value = JsonUtility.ToJson(FrameBoostRuntime.Settings);
            FrameBoostPresets.Save("FrameBoost test");
            FrameBoostRuntime.ResetToDefaults();
            Assert.IsTrue(FrameBoostPresets.Load("FrameBoost test"));
            FrameBoostPresets.Delete("FrameBoost test");
            Check(FrameBoostRuntime.Settings, c.loses, c.dlssg, "preset");
            Assert.AreEqual(value, JsonUtility.ToJson(FrameBoostRuntime.Settings), "the loser keeps its own value");

            // a save from 2.0.2 doesn't have the new fields
            var old = new FrameBoostSettings();
            string saved = "{" + string.Join(",", c.fields.Select(f => "\"" + f.Split('=')[0] + "\":" + f.Split('=')[1])) + "}";
            JsonUtility.FromJsonOverwrite(saved, old);
            FrameBoostRules.MakeValid(old, c.dlssg);
            Check(old, c.loses, c.dlssg, "saved text");
        }

        [Test]
        public void DlssFrameGenerationSwitchesReflexOn()
        {
            foreach (string[] order in new[] { new[] { "frameGeneration=true", "reflex=0" }, new[] { "reflex=0", "frameGeneration=true" } })
            {
                var s = new FrameBoostSettings();
                foreach (string f in order) Set(s, f);
                Assert.IsNotNull(FrameBoostRules.WhyNot("frameGeneration", s, true));
                Assert.IsFalse(FrameBoostRules.Runs(s.frameGeneration, "frameGeneration", s, true));
                Assert.IsTrue(FrameBoostRules.MakeValid(s, true));
                Assert.AreEqual(ReflexMode.On, s.reflex);
                Assert.IsTrue(FrameBoostRules.Runs(s.frameGeneration, "frameGeneration", s, true));
                Assert.IsNotNull(FrameBoostRules.WhyNot("reflex", s, true), "Reflex can't be switched off now");
                foreach (string f in order) Set(s, f);
                Assert.IsFalse(FrameBoostRules.MakeValid(s, false), "FSR Frame Generation works without Reflex");
                Assert.AreEqual(ReflexMode.Off, s.reflex);
            }
        }

        [Test]
        public void DefaultsAreAllowed()
        {
            var s = new FrameBoostSettings();
            string before = JsonUtility.ToJson(s);
            Assert.IsFalse(FrameBoostRules.MakeValid(s, true));
            Assert.AreEqual(before, JsonUtility.ToJson(s));
            foreach (string f in new[] { "frameGeneration", "dlss5", "rayShadows", "rayGlobalIllumination", "rayAmbientOcclusion",
                "rayReflections", "pathTracing", "rayReconstruction" })
                Assert.IsNull(FrameBoostRules.WhyNot(f, s, true), f);
        }

        [Test]
        public void InspectorWinsInTheEditor()
        {
            FrameBoostRuntime.Settings.quality = UpscaleQuality.Performance;
            FrameBoostRuntime.Apply();
            var start = new FrameBoostSettings { quality = UpscaleQuality.Balanced };
            try
            {
                FrameBoostRuntime.TakeStartSettings(start, true);
                Assert.AreEqual(UpscaleQuality.Balanced, FrameBoostRuntime.Settings.quality);
                Assert.IsFalse(PlayerPrefs.HasKey(SettingsKey), "nothing changed, so nothing is saved");
                FrameBoostRuntime.Settings.quality = UpscaleQuality.NativeAA;
                FrameBoostRuntime.Apply();
                Assert.IsTrue(PlayerPrefs.HasKey(SettingsKey));
                Assert.AreEqual(UpscaleQuality.Balanced, start.quality, "the menu must not write into the component");
                FrameBoostRuntime.TakeStartSettings(new FrameBoostSettings(), false);
                Assert.AreEqual(UpscaleQuality.NativeAA, FrameBoostRuntime.Settings.quality, "only the first camera decides");
                FrameBoostRuntime.ResetToDefaults();
                Assert.AreEqual(UpscaleQuality.Balanced, FrameBoostRuntime.Settings.quality);
            }
            finally { FrameBoostRuntime.NewSession(); }
        }

        [Test]
        public void MaskEditorFindsHoles()
        {
            foreach (string name in new[] { "Cube.fbx", "Sphere.fbx", "Capsule.fbx", "Cylinder.fbx" })
                Assert.AreEqual(0, FrameBoostMaskEditor.OpenEdges(Resources.GetBuiltinResource<Mesh>(name)), name);
            Assert.AreEqual(4, FrameBoostMaskEditor.OpenEdges(Resources.GetBuiltinResource<Mesh>("Quad.fbx")));
        }

        [Test]
        public void MaskListFollowsTheComponents() // the list stays empty if no game is running
        {
            var go = new GameObject("mask", typeof(FrameBoostMask));
            Assert.AreEqual(0, FrameBoostMask.Active.Count);
            UnityEngine.Object.DestroyImmediate(go);
        }

        [Test]
        public void StringLightsAreSplitIntoLamps([Values(2, 4)] int wide)
        {
            // Two small triangles, 5 meters apart. There is some other data in front of them.
            var points = new[] { Vector3.one * 99, Vector3.one * 99, Vector3.one * 99, new(0.1f, 0.1f, 0.1f), new(0.2f, 0.1f, 0.1f),
                new(0.1f, 0.2f, 0.1f), new(5.1f, 0.1f, 0.1f), new(5.2f, 0.1f, 0.1f), new(5.1f, 0.2f, 0.1f) };
            byte[] vertices = points.SelectMany(p => new byte[12].Concat(BitConverter.GetBytes(p.x)).Concat(BitConverter.GetBytes(p.y)).Concat(BitConverter.GetBytes(p.z))).ToArray();
            byte[] triangles = Enumerable.Range(0, 6).SelectMany(i => wide == 2 ? BitConverter.GetBytes((ushort)i) : BitConverter.GetBytes(i)).ToArray();
            var lamps = new List<Bounds>();
            using (var data = new NativeArray<byte>(vertices, Allocator.Temp))
                FrameBoostRayScene.Split(triangles, wide, 3, data, 24, 12, 0.5f, lamps);
            Assert.AreEqual(2, lamps.Count);
            Bounds near = lamps.OrderBy(b => b.center.x).First(), far = lamps.OrderBy(b => b.center.x).Last();
            Assert.Less(Vector3.Distance(new Vector3(0.15f, 0.15f, 0.1f), near.center), 1e-4f);
            Assert.Less(Vector3.Distance(new Vector3(5.15f, 0.15f, 0.1f), far.center), 1e-4f);
            Assert.Less(Vector3.Distance(new Vector3(0.1f, 0.1f, 0), far.size), 1e-4f);
        }

        [Test]
        public void EveryKindOfMaterialHasAHiddenTriangle() // see s_kinds, AMD cards need it
        {
            var hit = Resources.Load<Shader>("FrameBoost/RayTracing/FrameBoostRayHit");
            var known = FrameBoostRayScene.s_kinds.SelectMany(k => k.Split(' ')).Where(k => k != "").Distinct();
            CollectionAssert.AreEquivalent(hit.keywordSpace.keywordNames.Where(k => k.StartsWith("FB_")), known);
        }

        [Test]
        public void GuideAndRulesNameTheSameFields()
        {
            // the settings in the guide with something in the column "Not used when"
            string guide = File.ReadAllText("Packages/com.atg-simulator.frameboost/Documentation~/GUIDE.md");
            string tables = guide[guide.IndexOf("## Settings\n", StringComparison.Ordinal)..guide.IndexOf("## Start settings", StringComparison.Ordinal)];
            var named = new HashSet<string>(tables.Split('\n').Where(l => l.StartsWith("| `")).Select(l => l.Split('|'))
                .Where(c => c[4].Trim() != "").Select(c => c[1].Trim(' ', '`')));

            // all fields that can lose, or that are not used at first
            var ruled = new HashSet<string>();
            var cases = Conflicts.Select(c => c.fields).Append(new string[0]).Append(new[] { "frameGeneration=true" }).Append(new[] { "reflex=0" });
            foreach (string[] fields in cases)
            {
                var s = new FrameBoostSettings();
                foreach (string f in fields) Set(s, f);
                foreach (FieldInfo f in typeof(FrameBoostSettings).GetFields())
                    if (FrameBoostRules.WhyNot(f.Name, s, true) != null)
                        ruled.Add(f.Name);
            }
            CollectionAssert.AreEquivalent(named, ruled);
        }
    }
}
