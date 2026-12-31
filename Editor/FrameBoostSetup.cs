using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FrameBoost.Editor
{
    public sealed class FrameBoostSetup : EditorWindow
    {
        public static readonly string[] RuntimeFiles =
        {
            "amd_fidelityfx_loader_dx12.dll", "amd_fidelityfx_upscaler_dx12.dll", "amd_fidelityfx_framegeneration_dx12.dll", "nvngx.dll",
        };
        public static readonly string[] NvidiaFiles =
        {
            "sl.interposer.dll", "sl.common.dll", "sl.dlss.dll", "sl.dlss_g.dll", "sl.reflex.dll", "sl.pcl.dll",
            "nvngx_dlss.dll", "nvngx_dlssg.dll",
        };
        public static readonly string[] NvidiaRayFiles = { "sl.dlss_d.dll", "nvngx_dlssd.dll" };
        public const string AmdRayFile = "amd_fidelityfx_denoiser_dx12.dll";

        const string BirpAddress = "https://github.com/ATG-Simulator/FrameBoost-Unity/tree/BiRP";

        public const string Dlss5File = "nvngx_dlssnr.dll";
        public static string Dlss5FilePath() => PluginImporter.GetImporters(BuildTarget.StandaloneWindows64).Select(i => i.assetPath)
            .FirstOrDefault(p => System.IO.Path.GetFileName(p).Equals(Dlss5File, System.StringComparison.OrdinalIgnoreCase));
        public static bool HasDlss5File() => Dlss5FilePath() != null;

        Vector2 _scroll;
        bool _hasDlss5File;

        void OnEnable() => _hasDlss5File = HasDlss5File();
        void OnFocus() => _hasDlss5File = HasDlss5File();
        void OnProjectChange()
        {
            _hasDlss5File = HasDlss5File();
            Repaint();
        }

        [MenuItem("Tools/FrameBoost/Setup", priority = 0)]
        public static void Open()
        {
            var w = GetWindow<FrameBoostSetup>("FrameBoost");
            w.minSize = new Vector2(420, 480);
        }

        [MenuItem("Tools/FrameBoost/Add to Main Camera", priority = 20)]
        public static void AddToMainCamera()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                EditorUtility.DisplayDialog("FrameBoost", "No camera tagged MainCamera in the open scene.", "OK");
                return;
            }
            AddToCamera(cam);
        }

        [MenuItem("Tools/FrameBoost/Add Menu to Scene", priority = 21)]
        public static void AddMenuToScene()
        {
            if (Object.FindAnyObjectByType<FrameBoostMenu>() != null)
                return;
            var go = new GameObject("FrameBoost Menu");
            Undo.RegisterCreatedObjectUndo(go, "Add FrameBoost Menu");
            go.AddComponent<FrameBoostMenu>();
            Selection.activeGameObject = go;
        }

        public static void AddToCamera(Camera cam)
        {
            if (cam.GetComponent<FrameBoostCamera>() == null)
                Undo.AddComponent<FrameBoostCamera>(cam.gameObject);
            Selection.activeGameObject = cam.gameObject;
        }

        public static bool IsD3D12First()
        {
            GraphicsDeviceType[] apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64);
            return apis != null && apis.Length > 0 && apis[0] == GraphicsDeviceType.Direct3D12;
        }

        public static void MakeD3D12First()
        {
            var apis = new List<GraphicsDeviceType>(PlayerSettings.GetGraphicsAPIs(BuildTarget.StandaloneWindows64) ?? new GraphicsDeviceType[0]);
            apis.Remove(GraphicsDeviceType.Direct3D12);
            apis.Insert(0, GraphicsDeviceType.Direct3D12);
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, apis.ToArray());
        }

        public static PluginImporter FindPluginImporter()
        {
            PluginImporter first = null;
            foreach (string guid in AssetDatabase.FindAssets("GfxPluginFrameBoost"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(FrameBoostBuildHooks.PluginFileName, System.StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!(AssetImporter.GetAtPath(path) is PluginImporter importer))
                    continue;
                if (importer.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows64))
                    return importer;
                if (first == null)
                    first = importer;
            }
            return first;
        }

        void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.LabelField("FrameBoost", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("DLSS · DLSS Frame Generation · Reflex · FSR · FSR Frame Generation for the Universal Render Pipeline (URP)",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space();

            EditorGUILayout.LabelField("Project checks", EditorStyles.boldLabel);
            foreach (Row row in ProjectRows())
                Draw(row);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("DLSS 5 (optional)", EditorStyles.boldLabel);
            Draw(new Row(_hasDlss5File, Dlss5File + " present",
                "Only DLSS 5 needs this file; everything else works without it. FrameBoost does not include it: paste your own directly into the Assets folder.",
                warningOnly: true));
            FrameBoostBuildSettings s = FrameBoostBuildSettings.Instance;
            EditorGUI.BeginChangeCheck();
            s.dlss5ForAmd = EditorGUILayout.Toggle(new GUIContent("DLSS 5 for AMD RX 9000", "Experimental, not tested on such a card yet. Used only in " +
                "builds that contain " + Dlss5File + "; adds about 200 MB to them."), s.dlss5ForAmd);
            if (EditorGUI.EndChangeCheck())
                s.Save();

            if (UsesUrp)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Ray tracing (optional)", EditorStyles.boldLabel);
                bool rays = FrameBoostRayTracingSetup.IsOn;
                if (EditorGUILayout.Toggle(new GUIContent("Ray tracing in builds",
                    "Adds the renderer feature FrameBoost Ray Tracing to the renderers of this project. " +
                        "Builds then keep the shader variants for ray traced shadows, bounce light, ambient occlusion and reflections, and get the files for DLSS Ray " +
                        "Reconstruction and FSR Ray Regeneration. They take longer and get about 60 MB bigger."), rays) != rays)
                    FrameBoostRayTracingSetup.Switch(!rays);
                EditorGUILayout.LabelField("The effects themselves are switched on in the in-game menu or with FrameBoostRuntime.Settings.",
                    EditorStyles.wordWrappedMiniLabel);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Scene", EditorStyles.boldLabel);
                foreach (Row row in SceneRows())
                    Draw(row);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Build defaults (FrameBoost.boot.cfg)", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            s.defaultFrameGenProvider = (FrameGenProvider)EditorGUILayout.EnumPopup(new GUIContent("Frame Generation",
                "Auto: DLSS Frame Generation when supported, otherwise FSR frame generation."), s.defaultFrameGenProvider);
            s.enableStreamline = EditorGUILayout.Toggle(new GUIContent("NVIDIA Streamline", "DLSS, DLSS Frame Generation and Reflex."), s.enableStreamline);
            s.enableFsr = EditorGUILayout.Toggle(new GUIContent("AMD FidelityFX", "FSR and FSR Frame Generation."), s.enableFsr);
            s.allowOta = EditorGUILayout.Toggle(new GUIContent("NVIDIA updates", "Lets NVIDIA's files download newer versions of themselves."), s.allowOta);
            s.verboseLog = EditorGUILayout.Toggle("Verbose native log", s.verboseLog);
            if (EditorGUI.EndChangeCheck())
                s.Save();
            EditorGUILayout.LabelField("Streamline project id", PlayerSettings.productGUID.ToString("D"));

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "Requirements for players: Windows 10 x64, Direct3D 12, the Microsoft Visual C++ 2015-2022 x64 runtime (imported by the " +
                "NVIDIA Streamline and AMD FidelityFX DLLs). DLSS needs an NVIDIA GeForce RTX GPU; DLSS Frame Generation additionally needs Windows 10 20H1+ with " +
                "Hardware-accelerated GPU scheduling on.\n\nShipping a game with NVIDIA's files means accepting NVIDIA's license, including its " +
                "attribution requirements. The texts are in the file LICENSE of the package.", MessageType.Info);
            EditorGUILayout.EndScrollView();
        }

        internal readonly struct Row
        {
            public readonly bool ok, warningOnly;
            public readonly string label, help, fixLabel;
            public readonly System.Action fix;

            public Row(bool ok, string label, string help, string fixLabel = null, System.Action fix = null, bool warningOnly = false)
            {
                this.ok = ok;
                this.label = label;
                this.help = help;
                this.fixLabel = fixLabel;
                this.fix = fix;
                this.warningOnly = warningOnly;
            }
        }

        static bool UsesUrp => GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset;

        internal static IEnumerable<Row> ProjectRows()
        {
            yield return new Row(UsesUrp, "Universal Render Pipeline", GraphicsSettings.currentRenderPipeline != null
                ? "This project uses another render pipeline. FrameBoost only works with URP."
                : "This project uses the Built-in Render Pipeline, and this version of FrameBoost is for URP. Remove it and use the BiRP branch: " + BirpAddress,
                "Open BiRP branch", GraphicsSettings.currentRenderPipeline == null ? () => Application.OpenURL(BirpAddress) : (System.Action)null);
            yield return new Row(EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64, "Build target is Windows x86_64",
                "FrameBoost is only part of Windows x86_64 builds. Builds for other platforms work, but without it. So does Play mode while another " +
                "platform is chosen in Build Profiles.", warningOnly: true);
            yield return new Row(IsD3D12First(), "Direct3D12 is the first Graphics API for Windows",
                "DLSS, FSR and frame generation require Direct3D 12.", "Make Direct3D12 first", MakeD3D12First);

            PluginImporter importer = FindPluginImporter();
            yield return new Row(importer != null, "Native plugin present", "GfxPluginFrameBoost.dll is missing - reimport the package.");
            if (importer != null)
            {
                yield return new Row(importer.isPreloaded, "Native plugin loads on startup",
                    "'Load on startup' must be on so the plugin can take over the swap chain.", "Enable", () =>
                    {
                        importer.isPreloaded = true;
                        importer.SaveAndReimport();
                        // Unity keeps an old plugin list in this folder. Without it, the next build makes a new one.
                        FileUtil.DeleteFileOrDirectory("Library/PlayerDataCache");
                    });
                string dir = System.IO.Path.GetDirectoryName(importer.assetPath);
                string[] NotThere(string[] files) => files.Where(f => !System.IO.File.Exists(System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, f)))).ToArray();
                string[] missing = NotThere(RuntimeFiles.Append(AmdRayFile).ToArray()), nvidia = NotThere(NvidiaFiles.Concat(NvidiaRayFiles).ToArray());
                yield return new Row(missing.Length == 0, "FSR files present", "Missing: " + string.Join(", ", missing) + ". Reinstall the package.");
                yield return new Row(nvidia.Length == 0, "NVIDIA files present",
                    "FSR works without them. DLSS, DLSS Frame Generation, Ray Reconstruction, Reflex and DLSS 5 need them. " +
                    "README.md explains how to put them back. Missing: " + string.Join(", ", nvidia), warningOnly: true);
            }
            yield return new Row(PlayerSettings.colorSpace == ColorSpace.Linear, "Linear color space (recommended)",
                "Gamma color space works, but Linear is recommended for HDR input to the upscalers.", warningOnly: true);
            if (!UsesUrp)
                yield break;

            UniversalRenderPipelineAsset[] scaled = Enumerable.Range(0, QualitySettings.count).Select(QualitySettings.GetRenderPipelineAssetAt)
                .Append(GraphicsSettings.defaultRenderPipeline).OfType<UniversalRenderPipelineAsset>().Where(a => a.renderScale > 1f).Distinct().ToArray();
            yield return new Row(scaled.Length == 0, "Render Scale is not above 1",
                "FrameBoost stays off with a Render Scale above 1. URP assets: " + string.Join(", ", scaled.Select(a => a.name)), "Set it to 1", () =>
                {
                    Undo.RecordObjects(scaled, "Set Render Scale to 1");
                    foreach (UniversalRenderPipelineAsset a in scaled)
                    {
                        a.renderScale = 1f;
                        EditorUtility.SetDirty(a);
                    }
                });
            string[] modules = new[] { "com.unity.modules.nvidia",
                "com.unity.modules.amd" }.Where(UnityEditor.PackageManager.PackageInfo.IsPackageRegistered).ToArray();
            yield return new Row(modules.Length == 0, "Unity's own NVIDIA and AMD modules are not installed",
                "They bring DLSS and FSR files with the same names as FrameBoost's. If your game doesn't use them, remove them in the Package Manager: " +
                string.Join(", ", modules), warningOnly: true);
        }

        internal static IEnumerable<Row> SceneRows()
        {
            Camera main = Camera.main;
            yield return new Row(main != null && main.GetComponent<FrameBoostCamera>() != null, "Main camera has FrameBoost Camera",
                "Add the FrameBoostCamera component to the camera that renders the 3D scene."
                    + (main == null ? " No camera in the open scene has the tag MainCamera." : ""),
                "Add", main != null ? () => AddToCamera(main) : (System.Action)null);
            if (main != null)
            {
                main.TryGetComponent(out UniversalAdditionalCameraData data); // GetUniversalAdditionalCameraData would add the component, we only want to look
                yield return new Row(data != null && data.renderPostProcessing, "Post Processing is on (main camera)",
                    "Without it URP skips every upscaler. Only Frame Generation works then.", "Switch on", () =>
                    {
                        data = main.GetUniversalAdditionalCameraData();
                        Undo.RecordObject(data, "Switch on Post Processing");
                        data.renderPostProcessing = true;
                        EditorUtility.SetDirty(data);
                    });
                yield return new Row(!main.allowDynamicResolution, "Allow Dynamic Resolution is off (main camera)",
                    "FrameBoost stays off with it, because it sets the resolution itself.", "Switch off", () =>
                    {
                        Undo.RecordObject(main, "Switch off Allow Dynamic Resolution");
                        main.allowDynamicResolution = false;
                        EditorUtility.SetDirty(main);
                    });
                bool overlay = data != null && data.renderType == CameraRenderType.Overlay;
                yield return new Row(!overlay && (data == null || data.cameraStack == null || data.cameraStack.Count == 0),
                    "No overlay cameras (main camera)", overlay
                    ? "The main camera is an Overlay camera. FrameBoost needs a Base camera."
                    : "FrameBoost stays off when the camera has other cameras in its Stack. URP doesn't upscale camera stacks, not with Unity's own upscalers either. " +
                      "Draw the content of the overlay cameras with the main camera, or as UI.");
            }
            yield return new Row(Object.FindAnyObjectByType<FrameBoostMenu>() != null, "In-game menu in the scene",
                "Optional: adds the IMGUI settings menu (toggle with Shift+F10).", "Add", AddMenuToScene, warningOnly: true);
        }

        static void Draw(Row row)
        {
            bool fix = false;
            EditorGUILayout.BeginHorizontal();
            Color prev = GUI.contentColor;
            GUI.contentColor = row.ok ? new Color(0.35f, 0.85f, 0.45f) : row.warningOnly ? new Color(1f, 0.75f, 0.2f) : new Color(1f, 0.35f, 0.35f);
            GUILayout.Label(row.ok ? "\u2714" : row.warningOnly ? "!" : "\u2716", EditorStyles.boldLabel, GUILayout.Width(18));
            GUI.contentColor = prev;
            EditorGUILayout.LabelField(row.label);
            if (!row.ok && row.fix != null)
                fix = GUILayout.Button(row.fixLabel, GUILayout.Width(150));
            EditorGUILayout.EndHorizontal();
            if (!row.ok)
                EditorGUILayout.LabelField(row.help, EditorStyles.wordWrappedMiniLabel);
            if (!fix)
                return;
            row.fix();
            GUIUtility.ExitGUI(); // the list has changed, so stop drawing here
        }
    }
}
