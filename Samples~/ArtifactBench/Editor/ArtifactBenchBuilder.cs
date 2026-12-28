// Tools > FrameBoost > Samples > Build Artifact Bench Scene. Makes the textures, materials, meshes and the scene from code, so
// nothing in it comes from a third party. The README of the sample describes the stations.
using System;
using System.Collections.Generic;
using System.IO;
using FrameBoost.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = System.Random;

#pragma warning disable UAL0010, UAL0013 // Unity 6.7: static values are kept between Play sessions; every Build() sets them all again

namespace FrameBoost.Samples
{
    public static class ArtifactBenchBuilder
    {
        const float BaySpacing = 60f;
        static string s_root, s_gen;
        static Font s_font;
        static Material s_textMat;

        [MenuItem("Tools/FrameBoost/Samples/Build Artifact Bench Scene", priority = 40)]
        public static void BuildMenu()
        {
            string path = Build();
            if (path != null) Debug.Log("[ArtifactBench] built " + path);
        }

        /// <summary>Returns the path of the scene, or null when an open scene has unsaved changes.</summary>
        public static string Build()
        {
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
                if (EditorSceneManager.GetSceneAt(i).isDirty)
                {
                    Debug.LogError("[ArtifactBench] save the open scenes first; nothing was changed.");
                    return null;
                }

            string[] asm = AssetDatabase.FindAssets("FrameBoost.Samples.ArtifactBench t:AssemblyDefinitionAsset");
            string runtimeAsmdef = Array.Find(Array.ConvertAll(asm, g => AssetDatabase.GUIDToAssetPath(g)), p => p.EndsWith("/Runtime/FrameBoost.Samples.ArtifactBench.asmdef"));
            s_root = Path.GetDirectoryName(Path.GetDirectoryName(runtimeAsmdef)).Replace('\\', '/');
            s_gen = s_root + "/Generated";
            foreach (string sub in new[] { "", "/Textures", "/Materials", "/Meshes" })
                Directory.CreateDirectory(ToDisk(s_gen + sub));
            AssetDatabase.Refresh();
            s_font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            s_textMat = new Material(Shader.Find("FrameBoost/Samples/ArtifactBenchText")) { name = "Text", mainTexture = s_font.material.mainTexture };
            SaveAsset(s_textMat, s_gen + "/Materials/Text.mat");

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string scenePath = s_root + "/ArtifactBench.unity";

            // Environment, light, camera
            RenderSettings.skybox = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.fog = false;

            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.2f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(42f, -35f, 0f);
            RenderSettings.sun = sun;

            var camGo = new GameObject("Bench Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 5000f;
            cam.fieldOfView = 60f;
            cam.allowMSAA = false;   // FrameBoost needs MSAA off
            cam.allowHDR = true;
            camGo.AddComponent<AudioListener>();
            FrameBoostSetup.AddToCamera(cam);
            FrameBoostSetup.AddMenuToScene();

            var benchGo = new GameObject("Artifact Bench");
            var bench = benchGo.AddComponent<ArtifactBench>();
            bench.benchCamera = cam;
            var stations = new List<ArtifactBenchStation>();

            // Textures and materials that several stations use
            Texture2D checker = Tex("checker_2x2", 256, false, (x, y) => ((x / 128 + y / 128) & 1) == 0 ? Gray(0.85f) : Gray(0.12f));
            Texture2D checker1px = Tex("checker_1px", 512, false, (x, y) => ((x + y) & 1) == 0 ? Color.white : Color.black);
            Texture2D zone = Tex("zone_plate", 1024, false, (x, y) =>
            {
                float dx = x - 511.5f, dy = y - 511.5f; // 0.5 cycles per texel (Nyquist) at the edge
                return Gray(0.5f + 0.5f * Mathf.Cos(Mathf.PI * (dx * dx + dy * dy) / 1024f));
            });
            Texture2D star = Tex("siemens_star", 1024, false, (x, y) =>
            {
                float dx = x - 511.5f, dy = y - 511.5f;
                if (dx * dx + dy * dy > 500f * 500f) return Gray(0.5f);
                return Mathf.Sin(36f * Mathf.Atan2(dy, dx)) >= 0f ? Color.white : Color.black; // 72 wedges
            });
            Texture2D gratings = Tex("gratings", 1024, false, (x, y) =>
            {
                int[] periods = { 2, 3, 4, 6 };                 // 1, 1.5, 2 and 3 texels wide. Vertical lines on the left, horizontal on the right
                int p = periods[y / 256];
                int c = x < 512 ? x : y;
                return (c % p) < p / 2f ? Color.white : Color.black;
            });
            Texture2D chain = Tex("chain_link", 256, false, (x, y) =>
            {
                bool wire = (x + y) % 32 < 3 || (x - y + 256) % 32 < 3;
                return wire ? new Color(0.55f, 0.57f, 0.6f, 1f) : new Color(0f, 0f, 0f, 0f);
            }, alpha: true);
            Texture2D grass = GrassTexture();
            Texture2D puff = Tex("puff", 64, false, (x, y) =>
            {
                float r = Mathf.Clamp01(new Vector2(x - 31.5f, y - 31.5f).magnitude / 32f);
                return new Color(1f, 1f, 1f, (1f - r) * (1f - r));
            }, alpha: true);
            Texture2D gradient = Tex("dark_gradient", 1024, false, (x, y) => Gray(0.25f * x / 1023f)); // 8-bit, to see banding
            Texture2D bumps = NormalTexture();

            Material mFloor = Mat("Floor", Color.white, checker, new Vector2(1000f, 1000f));
            Material mWall = Mat("Wall", Gray(0.55f));
            Material mDark = Mat("Dark", Gray(0.03f), smoothness: 0.1f);
            Material mMetal = Mat("Metal", Gray(0.8f), metallic: 1f, smoothness: 0.8f);
            Material mWire = Mat("Wire", Gray(0.08f), smoothness: 0.3f);
            Material mBright = Mat("BrightPaint", new Color(0.9f, 0.35f, 0.1f), smoothness: 0.5f);

            var floor = Prim(PrimitiveType.Plane, "Floor", null, new Vector3(5f * BaySpacing, 0f, 0f), Vector3.zero, new Vector3(200f, 1f, 200f), mFloor);
            floor.isStatic = true;

            // 0: overview
            stations.Add(Station(benchGo, "Overview", "The whole bench. Horizon of the 2 m checker floor: moire, crawling and flicker far away; " +
                "shimmer of thin geometry at distance. Switch stations with 1-9.", new Vector3(5f * BaySpacing, 45f, -80f),
                new Vector3(5f * BaySpacing, 0f, 20f), ArtifactBench.CameraMotion.Still, 90f));

            // 1: thin geometry
            {
                Transform bay = Bay(1, "Thin geometry", mWall, out float x);
                for (int k = 0; k < 12; k++) // 20 cm down to 0.7 mm
                {
                    float d = 0.2f * Mathf.Pow(0.6f, k);
                    Prim(PrimitiveType.Cylinder, $"Pole {d * 1000f:F1}mm", bay, new Vector3(-8f + k * 1.45f, 3f, 5f), Vector3.zero, new Vector3(d, 3f, d), mWire);
                }
                Label(bay, "poles 200 mm -> 0.7 mm", new Vector3(3f, 0.7f, 4.5f), 0.08f);
                for (int k = 0; k < 6; k++) // power lines against the sky
                {
                    float d = 0.04f * Mathf.Pow(0.7f, k);
                    Prim(PrimitiveType.Cylinder, $"Wire {d * 1000f:F1}mm", bay, new Vector3(0f, 9.5f + k * 0.6f, 12f), new Vector3(0f, 0f, 90f), new Vector3(d, 20f, d), mWire);
                }
                Transform tower = Group("Lattice tower", bay, new Vector3(10f, 0f, 7f));
                for (int leg = 0; leg < 4; leg++)
                {
                    float lx = (leg & 1) == 0 ? -0.6f : 0.6f, lz = (leg & 2) == 0 ? -0.6f : 0.6f;
                    Prim(PrimitiveType.Cube, "Leg", tower, new Vector3(lx, 6f, lz), Vector3.zero, new Vector3(0.04f, 12f, 0.04f), mWire);
                }
                for (int k = 0; k < 12; k++)
                {
                    Prim(PrimitiveType.Cube, "Brace", tower, new Vector3(0f, 0.5f + k, -0.6f), new Vector3(0f, 0f, k % 2 == 0 ? 45f : -45f), new Vector3(0.02f, 1.7f, 0.02f), mWire);
                    Prim(PrimitiveType.Cube, "Brace", tower, new Vector3(-0.6f, 0.5f + k, 0f), new Vector3(k % 2 == 0 ? 45f : -45f, 0f, 0f), new Vector3(0.02f, 1.7f, 0.02f), mWire);
                }
                Material mChain = Mat("ChainLink", Color.white, chain, new Vector2(6f, 2f), mode: 1, smoothness: 0.6f, metallic: 0.8f);
                Prim(PrimitiveType.Quad, "Chain-link fence (front)", bay, new Vector3(-4f, 1.5f, 1f), Vector3.zero, new Vector3(9f, 3f, 1f), mChain);
                Prim(PrimitiveType.Quad, "Chain-link fence (back)", bay, new Vector3(-4f, 1.5f, 1f), new Vector3(0f, 180f, 0f), new Vector3(9f, 3f, 1f), mChain);
                stations.Add(Station(benchGo, "Thin geometry", "Poles, wires and braces thinner than a pixel: broken or vanishing lines, stair-stepping, " +
                    "shimmer when (nearly) still, flicker of the chain-link fence (alpha test). Try Drift and PanSlow.",
                    new Vector3(x, 1.7f, -7f), new Vector3(x, 4f, 8f), ArtifactBench.CameraMotion.Drift, 15f));
            }

            // 2: texture detail
            {
                Transform bay = Bay(2, "Texture detail", mWall, out float x);
                Board(bay, "Zone plate", zone, new Vector3(-7.5f, 2.2f, 6f), 3.2f);
                Board(bay, "Siemens star", star, new Vector3(-2.5f, 2.2f, 6f), 3.2f);
                Board(bay, "Gratings 1 / 1.5 / 2 / 3 texels", gratings, new Vector3(2.5f, 2.2f, 6f), 3.2f);
                Board(bay, "1-texel checker", checker1px, new Vector3(7.5f, 2.2f, 6f), 3.2f);
                float size = 0.16f;
                for (int k = 0; k < 7; k++, size *= 0.72f)
                    Label(bay, "The quick brown fox jumps over the lazy dog 0123456789 !@#$%&", new Vector3(0f, 7.6f - k * 0.55f, 13.7f), size, Color.black);
                stations.Add(Station(benchGo, "Texture detail", "Moire and false patterns on the zone plate / star / gratings, blur vs native, fine text " +
                    "legibility, texture LOD (mip bias) on the boards and the floor. Try Dolly and PanSlow.",
                    new Vector3(x, 2.2f, -5f), new Vector3(x, 3.5f, 8f), ArtifactBench.CameraMotion.Still, 12f));
            }

            // 3: specular aliasing
            {
                Transform bay = Bay(3, "Specular aliasing", mWall, out float x);
                for (int row = 0; row < 4; row++)
                    for (int col = 0; col < 6; col++)
                    {
                        float smooth = 0.75f + 0.05f * col, metal = row % 2;
                        Material m = Mat($"Sphere_r{row}_s{smooth:F2}", row < 2 ? Gray(0.9f) : new Color(0.9f, 0.7f, 0.3f), smoothness: smooth, metallic: metal);
                        Prim(PrimitiveType.Sphere, $"Sphere s{smooth:F2} m{metal}", bay, new Vector3(-9f + col * 0.9f, 0.4f + row * 0.9f, 4f), Vector3.zero, Vector3.one * 0.7f, m);
                    }
                Material mBumps = Mat("GlossyBumps", Gray(0.7f), smoothness: 0.95f, metallic: 0.9f, normal: bumps, tiling: new Vector2(3f, 1.5f));
                Prim(PrimitiveType.Quad, "Glossy bump plate", bay, new Vector3(3f, 2f, 6f), Vector3.zero, new Vector3(8f, 4f, 1f), mBumps);
                Prim(PrimitiveType.Cube, "Glossy bump floor", bay, new Vector3(3f, 0.02f, 2f), Vector3.zero, new Vector3(8f, 0.04f, 4f), mBumps);
                var cap = Prim(PrimitiveType.Capsule, "Spinning chrome capsule", bay, new Vector3(9.5f, 1.5f, 4f), new Vector3(0f, 0f, 30f), new Vector3(0.8f, 1.2f, 0.8f), mMetal);
                Motion(cap, ArtifactBenchMotion.Kind.Spin, Vector3.up, 25f, 0f);
                var lamp = new GameObject("Orbiting point light");
                lamp.transform.SetParent(bay, false);
                lamp.transform.localPosition = new Vector3(0f, 2.5f, 3f);
                var pl = lamp.AddComponent<Light>();
                pl.type = LightType.Point;
                pl.range = 10f;
                pl.intensity = 4f;
                pl.color = new Color(1f, 0.9f, 0.8f);
                Motion(lamp, ArtifactBenchMotion.Kind.Orbit, Vector3.up, 0.08f, 5f);
                stations.Add(Station(benchGo, "Specular aliasing", "Sparkling / flickering highlights on smooth spheres and the glossy bump plate while the " +
                    "camera is STILL (press F to freeze the moving light too), crawling highlights on the chrome capsule.",
                    new Vector3(x, 1.8f, -6f), new Vector3(x, 2f, 6f), ArtifactBench.CameraMotion.Still, 12f));
            }

            // 4: motion and ghosting
            {
                Material mCheckerWall = Mat("CheckerWall", Color.white, checker, new Vector2(13f, 4.5f));
                Transform bay = Bay(4, "Motion and ghosting", mCheckerWall, out float x);
                Transform fan = Group("Fan rotor", bay, new Vector3(-8f, 3.2f, 8f));
                Motion(fan.gameObject, ArtifactBenchMotion.Kind.Spin, Vector3.forward, 540f, 0f);
                Prim(PrimitiveType.Cylinder, "Hub", fan, Vector3.zero, new Vector3(90f, 0f, 0f), new Vector3(0.3f, 0.1f, 0.3f), mMetal);
                for (int b = 0; b < 4; b++)
                    Prim(PrimitiveType.Cube, "Blade", fan, Quaternion.Euler(0f, 0f, b * 90f) * new Vector3(0f, 0.8f, 0f), new Vector3(0f, 0f, b * 90f), new Vector3(0.18f, 1.4f, 0.02f), mBright);
                Transform wheel = Group("Wagon wheel", bay, new Vector3(-3f, 3.2f, 8f));
                Motion(wheel.gameObject, ArtifactBenchMotion.Kind.Spin, Vector3.forward, 120f, 0f);
                for (int s = 0; s < 24; s++)
                    Prim(PrimitiveType.Cube, "Spoke", wheel, Vector3.zero, new Vector3(0f, 0f, s * 7.5f), new Vector3(0.02f, 2.6f, 0.02f), mWire);
                var withMv = Prim(PrimitiveType.Cube, "Slider (per-object MV)", bay, new Vector3(4f, 5f, 8f), Vector3.zero, Vector3.one * 0.7f, mBright);
                Motion(withMv, ArtifactBenchMotion.Kind.Oscillate, Vector3.right, 0.35f, 3.5f);
                var noMv = Prim(PrimitiveType.Cube, "Slider (camera MV only)", bay, new Vector3(4f, 2.5f, 8f), Vector3.zero, Vector3.one * 0.7f, mBright);
                noMv.GetComponent<Renderer>().motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
                Motion(noMv, ArtifactBenchMotion.Kind.Oscillate, Vector3.right, 0.35f, 3.5f);
                Label(bay, "per-object motion vectors", new Vector3(4f, 5.8f, 7.9f), 0.08f);
                Label(bay, "control: NO object motion vectors (should ghost)", new Vector3(4f, 3.3f, 7.9f), 0.08f);
                Transform pend = Group("Pendulum", bay, new Vector3(10f, 7f, 8f));
                Motion(pend.gameObject, ArtifactBenchMotion.Kind.Pendulum, Vector3.forward, 0.4f, 50f);
                Prim(PrimitiveType.Cylinder, "Rod", pend, new Vector3(0f, -2.5f, 0f), Vector3.zero, new Vector3(0.03f, 2.5f, 0.03f), mWire);
                Prim(PrimitiveType.Sphere, "Bob", pend, new Vector3(0f, -5.2f, 0f), Vector3.zero, Vector3.one * 0.6f, mMetal);
                var orbiter = Prim(PrimitiveType.Sphere, "Fast orbiter", bay, new Vector3(-3f, 3.2f, 7.5f), Vector3.zero, Vector3.one * 0.25f, mBright);
                Motion(orbiter, ArtifactBenchMotion.Kind.Orbit, Vector3.forward, 1.5f, 1.7f);
                stations.Add(Station(benchGo, "Motion and ghosting", "Trails behind the fan blades, spokes and orbiter; the lower slider has NO object motion " +
                    "vectors and should ghost (control), the upper one should not. Try Strafe and PanFast for camera motion.",
                    new Vector3(x, 3f, -6f), new Vector3(x, 3.5f, 8f), ArtifactBench.CameraMotion.Still, 14f));
            }

            // 5: transparency, particles, moving textures
            {
                Transform bay = Bay(5, "Transparency and particles", mWall, out float x);
                for (int k = 0; k < 5; k++)
                    Label(bay, "BEHIND GLASS  0123456789  fine detail under blended surfaces", new Vector3(-3f, 1.2f + k * 0.9f, 13.7f), 0.14f, Color.black);
                Material mGlass = Mat("Glass", new Color(0.6f, 0.8f, 1f, 0.25f), mode: 3, smoothness: 0.95f);
                Material mTint = Mat("TintedFade", new Color(1f, 0.3f, 0.2f, 0.4f), mode: 2);
                Prim(PrimitiveType.Quad, "Glass pane", bay, new Vector3(-6f, 2.5f, 8f), Vector3.zero, new Vector3(4f, 5f, 1f), mGlass);
                var slidingGlass = Prim(PrimitiveType.Quad, "Sliding tinted pane", bay, new Vector3(-1f, 2.5f, 9f), Vector3.zero, new Vector3(2.5f, 4f, 1f), mTint);
                Motion(slidingGlass, ArtifactBenchMotion.Kind.Oscillate, Vector3.right, 0.2f, 3f);
                Material mSpark = ParticleMat("Sparks", puff, additive: true);
                Material mSmoke = ParticleMat("Smoke", puff, additive: false);
                Particles(bay, "Sparks (no motion vectors)", new Vector3(-8f, 0.5f, 5f), mSpark, 300f, 1.2f, 6f, 0.06f, 1f, 15f, new Color(1f, 0.6f, 0.2f));
                Particles(bay, "Smoke", new Vector3(-3.5f, 0.3f, 5f), mSmoke, 25f, 5f, 0.9f, 1.4f, -0.05f, 20f, new Color(0.6f, 0.6f, 0.6f, 0.5f));
                Material mScreen = Mat("ScrollingScreen", Color.white, gratings, emission: Color.white * 0.8f, emissionTex: gratings);
                var screen = Prim(PrimitiveType.Quad, "Scrolling screen (UV animation)", bay, new Vector3(5f, 3f, 8f), Vector3.zero, new Vector3(4.8f, 2.7f, 1f), mScreen);
                Motion(screen, ArtifactBenchMotion.Kind.ScrollUV, new Vector3(1f, 0f, 0f), 0.05f, 0f);
                Label(bay, "texture scrolls, geometry still: no motion vectors", new Vector3(5f, 4.6f, 7.9f), 0.07f);
                Material mBlink = Mat("Blink", Color.black, emission: new Color(0.2f, 1f, 0.3f));
                for (int k = 0; k < 4; k++)
                {
                    var b = NoShadow(Prim(PrimitiveType.Cube, "Blinking light", bay, new Vector3(9.5f, 1f + k * 1.2f, 8f), Vector3.zero, Vector3.one * 0.35f, mBlink));
                    Motion(b, ArtifactBenchMotion.Kind.Blink, Vector3.up, 1f + k, 6f);
                }
                stations.Add(Station(benchGo, "Transparency and particles", "Smearing / trails of sparks and smoke (no motion vectors, no reactive mask), " +
                    "text blurred or ghosting behind the sliding pane, the scrolling screen smearing, blinking lights lagging or ghosting.",
                    new Vector3(x, 2.2f, -6f), new Vector3(x, 3f, 8f), ArtifactBench.CameraMotion.Still, 14f));
            }

            // 6: disocclusion
            {
                Material mDetailWall = Mat("DetailWall", Color.white, gratings, new Vector2(6f, 2f));
                Transform bay = Bay(6, "Disocclusion", mDetailWall, out float x);
                for (int k = 0; k < 9; k++)
                    Prim(PrimitiveType.Cylinder, "Pillar", bay, new Vector3(-8f + k * 2f, 3f, 5f), Vector3.zero, new Vector3(0.5f, 3f, 0.5f), mWall);
                var walker = Prim(PrimitiveType.Capsule, "Walker", bay, new Vector3(0f, 1f, 2f), Vector3.zero, Vector3.one, mBright);
                Motion(walker, ArtifactBenchMotion.Kind.Oscillate, Vector3.right, 0.12f, 7f);
                var door = Prim(PrimitiveType.Cube, "Revolving panel", bay, new Vector3(6f, 2f, 9f), Vector3.zero, new Vector3(3f, 4f, 0.1f), mDark);
                Motion(door, ArtifactBenchMotion.Kind.Spin, Vector3.up, 30f, 0f);
                stations.Add(Station(benchGo, "Disocclusion", "Newly revealed wall detail behind the pillars and the walker: blur, noise, smear or " +
                    "flicker at the edges while the camera strafes; background edges of the revolving panel.",
                    new Vector3(x, 1.8f, -6f), new Vector3(x, 3f, 8f), ArtifactBench.CameraMotion.Strafe, 11f));
            }

            // 7: foliage (alpha test)
            {
                Transform bay = Bay(7, "Foliage", mWall, out float x);
                Material mGrass = Mat("Grass", Color.white, grass, mode: 1, smoothness: 0.2f);
                var field = Prim(PrimitiveType.Quad, "Grass field", bay, new Vector3(0f, 0f, 3f), Vector3.zero, Vector3.one, mGrass);
                field.GetComponent<MeshFilter>().sharedMesh = CardMesh("GrassField", 1234, 700, new Vector3(22f, 0f, 10f), 0.35f, 0.8f, false);
                Mesh bushMesh = CardMesh("Bush", 99, 60, new Vector3(1.6f, 1.6f, 1.6f), 0.6f, 0.6f, true);
                for (int k = 0; k < 6; k++)
                {
                    var bush = Prim(PrimitiveType.Quad, "Swaying bush", bay, new Vector3(-8f + k * 3.2f, 0f, 8.5f), Vector3.zero, Vector3.one * 1.4f, mGrass);
                    bush.GetComponent<MeshFilter>().sharedMesh = bushMesh;
                    Motion(bush, ArtifactBenchMotion.Kind.Pendulum, Vector3.forward, 0.5f + 0.1f * k, 6f).phase = k * 0.37f;
                }
                stations.Add(Station(benchGo, "Foliage", "Alpha-tested grass and bushes: shimmer, blades thinning or vanishing with distance / lower " +
                    "quality modes, ghosting of the swaying bushes against the sky and the wall.",
                    new Vector3(x, 1.2f, -5f), new Vector3(x, 1f, 8f), ArtifactBench.CameraMotion.PanSlow, 10f));
            }

            // 8: HDR, emissive, banding
            {
                Transform bay = Bay(8, "HDR and emissive", mDark, out float x);
                var rng = new Random(8);
                Material mFirefly = Mat("Firefly", Color.black, emission: new Color(1f, 0.85f, 0.4f) * 30f);
                for (int k = 0; k < 80; k++)
                {
                    var f = NoShadow(Prim(PrimitiveType.Sphere, "Firefly", bay, new Vector3(-10f + 20f * (float)rng.NextDouble(), 0.5f + 7f * (float)rng.NextDouble(), 3f + 9f * (float)rng.NextDouble()),
                        Vector3.zero, Vector3.one * (0.01f + 0.03f * (float)rng.NextDouble()), mFirefly));
                    if (k % 3 == 0) Motion(f, ArtifactBenchMotion.Kind.Orbit, Vector3.up, 0.1f + 0.2f * (float)rng.NextDouble(), 0.3f).phase = k;
                }
                Material mNeonA = Mat("NeonCyan", Color.black, emission: new Color(0.1f, 0.9f, 1f) * 8f);
                Material mNeonB = Mat("NeonMagenta", Color.black, emission: new Color(1f, 0.1f, 0.8f) * 8f);
                for (int k = 0; k < 6; k++)
                    NoShadow(Prim(PrimitiveType.Cube, "Neon strip", bay, new Vector3(-9f + k * 0.35f, 3f, 11f), new Vector3(0f, 0f, 20f), new Vector3(0.02f + 0.01f * k, 5f, 0.02f), k % 2 == 0 ? mNeonA : mNeonB));
                var neonSpin = NoShadow(Prim(PrimitiveType.Cube, "Spinning neon bar", bay, new Vector3(6f, 4f, 10f), Vector3.zero, new Vector3(0.04f, 4f, 0.04f), mNeonB));
                Motion(neonSpin, ArtifactBenchMotion.Kind.Spin, Vector3.forward, 90f, 0f);
                Material mGradient = Mat("DarkGradient", Color.white, gradient);
                Prim(PrimitiveType.Quad, "Dark gradient (banding)", bay, new Vector3(0f, 1f, 13.7f), Vector3.zero, new Vector3(16f, 1.6f, 1f), mGradient);
                Label(bay, "0 -> 25% grey, 8-bit sRGB", new Vector3(0f, 2f, 13.6f), 0.07f, Gray(0.6f));
                stations.Add(Station(benchGo, "HDR and emissive", "Sub-pixel very bright fireflies popping in and out (flicker), thin neon strips " +
                    "breaking up, trails on the spinning neon bar, banding or noise in the dark gradient, exposure / tone changes.",
                    new Vector3(x, 2.5f, -5f), new Vector3(x, 3f, 8f), ArtifactBench.CameraMotion.Drift, 12f));
            }

            // 9: depth range and the sky
            {
                Transform bay = Bay(9, "Depth and sky", null, out float x); // a wall would hide the far blocks
                float[] far = { 300f, 800f, 2000f };
                for (int k = 0; k < far.Length; k++)
                    Prim(PrimitiveType.Cube, $"Far block {far[k]} m", bay, new Vector3(-30f + k * 30f, far[k] * 0.02f, far[k]), new Vector3(0f, 30f, 0f), Vector3.one * far[k] * 0.04f, mWall);
                for (int k = 0; k < 7; k++)
                    Prim(PrimitiveType.Cylinder, "Antenna", bay, new Vector3(-12f + k * 4f, 10f, 20f + k * 6f), Vector3.zero, new Vector3(0.05f, 10f, 0.05f), mWire);
                for (int k = 0; k < 6; k++) // simple trees against the sky
                {
                    Prim(PrimitiveType.Cylinder, "Trunk", bay, new Vector3(-10f + k * 4f, 2f, 30f), Vector3.zero, new Vector3(0.15f, 2f, 0.15f), mWire);
                    Prim(PrimitiveType.Sphere, "Crown", bay, new Vector3(-10f + k * 4f, 5f, 30f), Vector3.zero, Vector3.one * 2.4f, mDark);
                }
                Prim(PrimitiveType.Cube, "Near-plane block", bay, new Vector3(-0.9f, 1.2f, -6.3f), new Vector3(0f, 20f, 0f), new Vector3(0.6f, 0.6f, 0.6f), mBright);
                stations.Add(Station(benchGo, "Depth and sky", "Silhouettes of antennas and trees against the sky, far blocks at 300 / 800 / 2000 m " +
                    "(depth precision, jitter at distance), the block 0.5 m from the camera (near plane), sky edges while panning.",
                    new Vector3(x, 1.7f, -7f), new Vector3(x, 6f, 30f), ArtifactBench.CameraMotion.PanSlow, 30f));
            }

            bench.stations = stations.ToArray();

            // Realtime light only. The bake just makes the ambient light and the default reflection.
            var lighting = new LightingSettings { name = "ArtifactBench_Lighting", bakedGI = false };
#if !UNITY_6000_7_OR_NEWER // deprecated in 6000.7, where it is already off by default
            lighting.realtimeGI = false;
#endif
            SaveAsset(lighting, s_gen + "/ArtifactBench.lighting");
            Lightmapping.lightingSettings = lighting;
            EditorSceneManager.SaveScene(scene, scenePath);
            Lightmapping.Bake();
            EditorSceneManager.SaveScene(scene, scenePath);
            return scenePath;
        }


        static string ToDisk(string assetPath) => Path.Combine(Path.GetDirectoryName(Application.dataPath), assetPath);
        static Color Gray(float v) => new Color(v, v, v, 1f);

        static Transform Bay(int index, string title, Material wall, out float x)
        {
            x = index * BaySpacing;
            var bay = new GameObject($"Bay {index} {title}").transform;
            bay.position = new Vector3(x, 0f, 0f);
            if (wall == null) return bay;
            Prim(PrimitiveType.Cube, "Wall", bay, new Vector3(0f, 4.5f, 14f), Vector3.zero, new Vector3(26f, 9f, 0.4f), wall).isStatic = true;
            Label(bay, $"{index}  {title}", new Vector3(0f, 10.6f, 13.8f), 0.35f).name = "Title";
            return bay;
        }

        static GameObject NoShadow(GameObject go)
        {
            go.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }

        static Transform Group(string name, Transform parent, Vector3 localPos)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = localPos;
            return t;
        }

        static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 euler, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localEulerAngles = euler;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        static void Board(Transform bay, string title, Texture2D tex, Vector3 localPos, float size)
        {
            Prim(PrimitiveType.Quad, title, bay, localPos, Vector3.zero, new Vector3(size, size, 1f), Mat("Board_" + tex.name, Color.white, tex));
            Label(bay, title, localPos + new Vector3(0f, size * 0.5f + 0.25f, -0.01f), 0.06f);
        }

        static GameObject Label(Transform parent, string text, Vector3 localPos, float charSize, Color? color = null)
        {
            var go = new GameObject("Label " + text);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var tm = go.AddComponent<TextMesh>();
            tm.font = s_font;
            tm.text = text;
            tm.fontSize = 64;
            tm.characterSize = charSize;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = color ?? Color.white;
            go.GetComponent<MeshRenderer>().sharedMaterial = s_textMat; // hidden behind geometry, unlike the font's own material
            go.AddComponent<ArtifactBenchLabel>();
            return go;
        }

        static ArtifactBenchMotion Motion(GameObject go, ArtifactBenchMotion.Kind kind, Vector3 axis, float speed, float amplitude)
        {
            var m = go.AddComponent<ArtifactBenchMotion>();
            m.kind = kind;
            m.axis = axis;
            m.speed = speed;
            m.amplitude = amplitude;
            return m;
        }

        static ArtifactBenchStation Station(GameObject bench, string title, string lookFor, Vector3 pos, Vector3 lookAt,
            ArtifactBench.CameraMotion motion, float focus)
        {
            var go = new GameObject("Station " + title);
            go.transform.SetParent(bench.transform, false);
            go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(lookAt - pos));
            var s = go.AddComponent<ArtifactBenchStation>();
            s.title = title;
            s.lookFor = lookFor;
            s.defaultMotion = motion;
            s.focusDistance = focus;
            return s;
        }

        static void Particles(Transform bay, string name, Vector3 localPos, Material mat, float rate, float lifetime, float speed,
            float size, float gravity, float coneAngle, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(bay, false);
            go.transform.localPosition = localPos;
            go.transform.localEulerAngles = new Vector3(-90f, 0f, 0f); // cone points up
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.useAutoRandomSeed = false;
            ps.randomSeed = 1234;
            var main = ps.main;
            main.startLifetime = lifetime;
            main.startSpeed = speed;
            main.startSize = size;
            main.startColor = color;
            main.gravityModifier = gravity;
            main.maxParticles = 5000;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.rateOverTime = rate;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = coneAngle;
            shape.radius = 0.2f;
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = mat;
        }

        // Standard shader. mode: 0 opaque, 1 cutout, 2 fade, 3 transparent. Sets the same things as StandardShaderGUI.
        static Material Mat(string name, Color color, Texture2D tex = null, Vector2? tiling = null, int mode = 0, float smoothness = 0.35f,
            float metallic = 0f, Color? emission = null, Texture2D emissionTex = null, Texture2D normal = null)
        {
            var m = new Material(Shader.Find("Standard")) { name = name, color = color };
            if (tex != null) m.mainTexture = tex;
            m.mainTextureScale = tiling ?? Vector2.one;
            m.SetFloat("_Glossiness", smoothness);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Mode", mode);
            int src = 1, dst = 0, zwrite = 1, queue = -1;
            string tag = "";
            switch (mode)
            {
                case 1: tag = "TransparentCutout"; queue = 2450; m.EnableKeyword("_ALPHATEST_ON"); m.SetFloat("_Cutoff", 0.5f); break;
                case 2: tag = "Transparent"; src = 5; dst = 10; zwrite = 0; queue = 3000; m.EnableKeyword("_ALPHABLEND_ON"); break;
                case 3: tag = "Transparent"; dst = 10; zwrite = 0; queue = 3000; m.EnableKeyword("_ALPHAPREMULTIPLY_ON"); break;
            }
            m.SetOverrideTag("RenderType", tag);
            m.SetFloat("_SrcBlend", src);
            m.SetFloat("_DstBlend", dst);
            m.SetFloat("_ZWrite", zwrite);
            m.renderQueue = queue;
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
                if (emissionTex != null) m.SetTexture("_EmissionMap", emissionTex);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            if (normal != null)
            {
                m.EnableKeyword("_NORMALMAP");
                m.SetTexture("_BumpMap", normal);
            }
            SaveAsset(m, $"{s_gen}/Materials/{name}.mat");
            return m;
        }

        static Material ParticleMat(string name, Texture2D tex, bool additive)
        {
            var m = new Material(Shader.Find("Legacy Shaders/Particles/" + (additive ? "Additive" : "Alpha Blended"))) { name = name, mainTexture = tex };
            SaveAsset(m, $"{s_gen}/Materials/{name}.mat");
            return m;
        }

        static void SaveAsset(Object asset, string path)
        {
            if (AssetDatabase.LoadMainAssetAtPath(path) != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(asset, path);
        }

        static Texture2D Tex(string name, int size, bool linear, Func<int, int, Color> pixel, bool alpha = false, bool normalMap = false)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false, linear);
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    px[y * size + x] = pixel(x, y);
            t.SetPixels(px);
            string path = $"{s_gen}/Textures/{name}.png";
            File.WriteAllBytes(ToDisk(path), t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            imp.sRGBTexture = !linear;
            imp.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            imp.alphaIsTransparency = alpha;
            imp.mipmapEnabled = true;
            imp.mipMapsPreserveCoverage = alpha;
            imp.alphaTestReferenceValue = 0.5f;
            imp.filterMode = FilterMode.Trilinear;
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.textureCompression = TextureImporterCompression.Uncompressed; // the patterns must stay exact
            imp.maxTextureSize = Mathf.Max(size, 32);
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Texture2D GrassTexture()
        {
            var rng = new Random(7);
            var blades = new List<Vector4>(); // x centre, width, height, bend
            for (int k = 0; k < 14; k++)
                blades.Add(new Vector4(20f + 216f * (float)rng.NextDouble(), 4f + 6f * (float)rng.NextDouble(), 140f + 110f * (float)rng.NextDouble(), -40f + 80f * (float)rng.NextDouble()));
            return Tex("grass", 256, false, (x, y) =>
            {
                foreach (Vector4 b in blades)
                {
                    float v = y / b.z;
                    if (v > 1f) continue;
                    float cx = b.x + b.w * v * v, half = b.y * (1f - v);
                    if (Mathf.Abs(x - cx) <= half)
                        return new Color(0.18f + 0.25f * v, 0.45f + 0.3f * v, 0.1f, 1f);
                }
                return new Color(0.2f, 0.4f, 0.1f, 0f);
            }, alpha: true);
        }

        // Tileable bumps: a sum of sine waves with a whole number of periods.
        static Texture2D NormalTexture()
        {
            const int n = 512;
            var rng = new Random(3);
            var waves = new List<Vector4>(); // a, b (cycles per tile), amplitude, phase
            for (int k = 0; k < 10; k++)
            {
                int a = rng.Next(-48, 49), b = rng.Next(-48, 49);
                if (a == 0 && b == 0) a = 17;
                waves.Add(new Vector4(a, b, 1f / Mathf.Sqrt(a * a + b * b), (float)(rng.NextDouble() * 6.283)));
            }
            return Tex("bumps_normal", n, true, (x, y) =>
            {
                float dx = 0f, dy = 0f;
                foreach (Vector4 w in waves)
                {
                    float c = w.z * Mathf.Cos(2f * Mathf.PI * (w.x * x + w.y * y) / n + w.w);
                    dx += c * w.x;
                    dy += c * w.y;
                }
                var nrm = new Vector3(-dx * 0.25f, -dy * 0.25f, 1f).normalized;
                return new Color(nrm.x * 0.5f + 0.5f, nrm.y * 0.5f + 0.5f, nrm.z * 0.5f + 0.5f, 1f);
            }, normalMap: true);
        }

        // Cards for alpha-tested plants. Grass: three crossed cards per tuft, spread over `area`. Bush: cards at random angles in a box.
        static Mesh CardMesh(string name, int seed, int count, Vector3 area, float width, float height, bool cluster)
        {
            var rng = new Random(seed);
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            float R() => (float)rng.NextDouble();
            for (int k = 0; k < count; k++)
            {
                Vector3 c = cluster ? new Vector3((R() - 0.5f) * area.x, R() * area.y, (R() - 0.5f) * area.z)
                                    : new Vector3((R() - 0.5f) * area.x, 0f, (R() - 0.5f) * area.z);
                float s = 0.7f + 0.6f * R(), yaw = R() * 180f;
                int cards = cluster ? 1 : 3;
                for (int j = 0; j < cards; j++)
                {
                    Quaternion q = cluster ? Quaternion.Euler(R() * 360f, R() * 360f, R() * 360f) : Quaternion.Euler(0f, yaw + j * 60f, 0f);
                    Vector3 r = q * Vector3.right * (width * s * 0.5f), u = q * Vector3.up * (height * s);
                    Vector3 b0 = cluster ? c - u * 0.5f : c;
                    Vector3[] quad = { b0 - r, b0 + r, b0 + r + u, b0 - r + u };
                    for (int side = 0; side < 2; side++)
                    {
                        int i0 = verts.Count;
                        verts.AddRange(quad);
                        uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(1f, 0f)); uvs.Add(new Vector2(1f, 1f)); uvs.Add(new Vector2(0f, 1f));
                        if (side == 0) tris.AddRange(new[] { i0, i0 + 2, i0 + 1, i0, i0 + 3, i0 + 2 });
                        else tris.AddRange(new[] { i0, i0 + 1, i0 + 2, i0, i0 + 2, i0 + 3 });
                    }
                }
            }
            var mesh = new Mesh { name = name, indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            SaveAsset(mesh, $"{s_gen}/Meshes/{name}.asset");
            return mesh;
        }
    }
}
