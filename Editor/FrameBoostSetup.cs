// Tools > FrameBoost > Setup: checks the project, fixes what it can, and holds the build options.
//
// A fix that changes project settings or reimports something calls GUIUtility.ExitGUI(), because the rest of that OnGUI
// call would work with old data.
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace FrameBoost.Editor
{
    public sealed class FrameBoostSetup : EditorWindow
    {
        /// <summary>AMD's FSR files and the DLSS 5 bridge.</summary>
        public static readonly string[] RuntimeFiles =
        {
            "amd_fidelityfx_loader_dx12.dll", "amd_fidelityfx_upscaler_dx12.dll", "amd_fidelityfx_framegeneration_dx12.dll", "nvngx.dll",
        };
        /// <summary>NVIDIA's files. You may delete them (see README.md), FSR works without them.</summary>
        public static readonly string[] NvidiaFiles =
        {
            "sl.interposer.dll", "sl.common.dll", "sl.dlss.dll", "sl.dlss_g.dll", "sl.reflex.dll", "sl.pcl.dll",
            "nvngx_dlss.dll", "nvngx_dlssg.dll",
        };

        /// <summary>The one file that is not in the package. Only DLSS 5 needs it.</summary>
        public const string Dlss5File = "nvngx_dlssnr.dll";
        /// <summary>Where that file is in this project, or null.</summary>
        public static string Dlss5FilePath() => PluginImporter.GetImporters(BuildTarget.StandaloneWindows64).Select(i => i.assetPath)
            .FirstOrDefault(p => System.IO.Path.GetFileName(p).Equals(Dlss5File, System.StringComparison.OrdinalIgnoreCase));
        public static bool HasDlss5File() => Dlss5FilePath() != null;

        Vector2 _scroll;
        bool _hasDlss5File;

        // Not looked up on every repaint.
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

        /// <summary>Null when it isn't in the project. With several copies, the one that goes into Windows x64 builds.</summary>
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
            EditorGUILayout.LabelField("DLSS · DLSS Frame Generation · Reflex · FSR · FSR Frame Generation for the Built-in Render Pipeline",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space();

            EditorGUILayout.LabelField("Project checks", EditorStyles.boldLabel);
            Check(EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64,
                "Build target is Windows x86_64", "Switch the build target to Windows, architecture x86_64 (the plugin is 64-bit only).", null, null);
            Check(GraphicsSettings.currentRenderPipeline == null, "Built-in Render Pipeline",
                "This project uses URP or HDRP. FrameBoost only works with the Built-in Render Pipeline.", null, null);
            Check(IsD3D12First(), "Direct3D12 is the first Graphics API for Windows",
                "DLSS, FSR and frame generation require Direct3D 12.", "Make Direct3D12 first", () =>
                {
                    MakeD3D12First();
                    GUIUtility.ExitGUI(); // Unity may ask for a restart
                });
            PluginImporter importer = FindPluginImporter();
            Check(importer != null, "Native plugin present", "GfxPluginFrameBoost.dll is missing - reimport the package.", null, null);
            if (importer != null)
                Check(importer.isPreloaded, "Native plugin loads on startup",
                    "'Load on startup' must be on so the plugin can take over the swap chain.", "Enable", () =>
                    {
                        importer.isPreloaded = true;
                        importer.SaveAndReimport();
                        GUIUtility.ExitGUI();
                    });
            if (importer != null)
            {
                string dir = System.IO.Path.GetDirectoryName(importer.assetPath);
                string[] NotThere(string[] files) => files.Where(f => !System.IO.File.Exists(System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, f)))).ToArray();
                string[] missing = NotThere(RuntimeFiles), nvidia = NotThere(NvidiaFiles);
                Check(missing.Length == 0, "FSR files present", "Missing: " + string.Join(", ", missing) + ". Reinstall the package.", null, null);
                Check(nvidia.Length == 0, "NVIDIA files present", "FSR works without them. DLSS, DLSS Frame Generation, Reflex and DLSS 5 need them. README.md explains " +
                    "how to put them back. Missing: " + string.Join(", ", nvidia), null, null, warningOnly: true);
            }
            Check(PlayerSettings.colorSpace == ColorSpace.Linear, "Linear color space (recommended)",
                "Gamma color space works, but Linear is recommended for HDR input to the upscalers.", null, null, warningOnly: true);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("DLSS 5 (optional)", EditorStyles.boldLabel);
            Check(_hasDlss5File, Dlss5File + " present",
                "Only DLSS 5 needs this file; everything else works without it. FrameBoost does not include it: paste your own directly into the Assets folder.",
                null, null, warningOnly: true);
            FrameBoostBuildSettings s = FrameBoostBuildSettings.Instance;
            EditorGUI.BeginChangeCheck();
            s.dlss5ForAmd = EditorGUILayout.Toggle(new GUIContent("DLSS 5 for AMD RX 9000", "Experimental, not tested on such a card yet. Used only in " +
                "builds that contain " + Dlss5File + "; adds about 200 MB to them."), s.dlss5ForAmd);
            if (EditorGUI.EndChangeCheck())
                s.Save();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Scene", EditorStyles.boldLabel);
            Camera main = Camera.main;
            // With Post Processing v2 the volume effect switches FrameBoost on, so look for the effect and not for the component.
            if (main != null && HasPostProcessLayer(main))
            {
                Check(StackHasFrameBoostEffect(), "Post Processing stack has the FrameBoost effect",
                    "FrameBoost runs on this camera while a volume with the FrameBoost effect reaches it. Use Tools > FrameBoost > Add FrameBoost " +
                    "to Post Processing Profiles in Scene, or Add effect > FrameBoost > FrameBoost in a profile.", null, null);
                if (main.GetComponent<FrameBoostCamera>() != null)
                    Check(false, "No hand-placed FrameBoost Camera",
                        "A FrameBoost Camera placed by hand runs even without the effect; remove it to let the Post Processing stack decide.",
                        "Remove", () => Undo.DestroyObjectImmediate(main.GetComponent<FrameBoostCamera>()), warningOnly: true);
            }
            else
            {
                Check(main != null && main.GetComponent<FrameBoostCamera>() != null, "Main camera has FrameBoost Camera",
                    "Add the FrameBoostCamera component to the camera that renders the 3D scene (as its last image effect).",
                    main != null ? "Add" : null, main != null ? (System.Action)(() => AddToCamera(main)) : null);
            }
            Check(Object.FindAnyObjectByType<FrameBoostMenu>() != null, "In-game menu in the scene",
                "Optional: adds the IMGUI settings menu (toggle with Shift+F10).", "Add", AddMenuToScene, warningOnly: true);
            if (main != null && HasPostProcessTaa(main))
                EditorGUILayout.HelpBox("PostProcessLayer anti-aliasing is set to TAA. Use No Anti-aliasing (or FXAA/SMAA) with FrameBoost: " +
                                        "the upscalers perform temporal anti-aliasing themselves and TAA jitter would conflict.", MessageType.Warning);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Build defaults (FrameBoost.boot.cfg)", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            s.defaultFrameGenProvider = (FrameGenProvider)EditorGUILayout.EnumPopup(new GUIContent("Frame generation provider",
                "Auto: DLSS Frame Generation when supported, otherwise FSR frame generation."), s.defaultFrameGenProvider);
            s.enableStreamline = EditorGUILayout.Toggle(new GUIContent("NVIDIA Streamline", "DLSS, DLSS Frame Generation and Reflex."), s.enableStreamline);
            s.enableFsr = EditorGUILayout.Toggle(new GUIContent("AMD FidelityFX", "FSR upscaling and FSR frame generation."), s.enableFsr);
            s.allowOta = EditorGUILayout.Toggle(new GUIContent("Streamline OTA updates", "Let Streamline download newer NVIDIA plugins/models."), s.allowOta);
            s.verboseLog = EditorGUILayout.Toggle("Verbose native log", s.verboseLog);
            if (EditorGUI.EndChangeCheck())
                s.Save();
            EditorGUILayout.LabelField("Streamline project id", PlayerSettings.productGUID.ToString("D"));

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "Requirements for players: Windows 10 x64, Direct3D 12, the Microsoft Visual C++ 2015-2022 x64 runtime (imported by the " +
                "NVIDIA Streamline and AMD FidelityFX DLLs). DLSS needs an NVIDIA GeForce RTX GPU; DLSS Frame Generation additionally needs Windows 10 20H1+ with " +
                "Hardware-accelerated GPU scheduling on.\n\nShipping a game with NVIDIA's files means accepting NVIDIA's license, including its " +
                "attribution requirements. The texts are in the package's ThirdParty folder.", MessageType.Info);
            EditorGUILayout.EndScrollView();
        }

        // One row: tick, "!" or cross, and a fix button when it failed.
        static void Check(bool ok, string label, string help, string fixLabel, System.Action fix, bool warningOnly = false)
        {
            EditorGUILayout.BeginHorizontal();
            Color prev = GUI.contentColor;
            GUI.contentColor = ok ? new Color(0.35f, 0.85f, 0.45f) : warningOnly ? new Color(1f, 0.75f, 0.2f) : new Color(1f, 0.35f, 0.35f);
            GUILayout.Label(ok ? "\u2714" : warningOnly ? "!" : "\u2716", EditorStyles.boldLabel, GUILayout.Width(18));
            GUI.contentColor = prev;
            EditorGUILayout.LabelField(label);
            if (!ok && fix != null && GUILayout.Button(fixLabel, GUILayout.Width(150)))
                fix();
            EditorGUILayout.EndHorizontal();
            if (!ok)
                EditorGUILayout.LabelField(help, EditorStyles.wordWrappedMiniLabel);
        }

        // By name, because Post Processing v2 may not be installed.
        static bool HasPostProcessLayer(Camera cam) =>
            cam.GetComponents<MonoBehaviour>().Any(b => b != null && b.GetType().FullName == "UnityEngine.Rendering.PostProcessing.PostProcessLayer");

        static bool StackHasFrameBoostEffect()
        {
#if UNITY_6000_4_OR_NEWER // FindObjectsSortMode is deprecated since 6000.4
            foreach (MonoBehaviour v in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
#else
            foreach (MonoBehaviour v in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
#endif
            {
                if (v == null || v.GetType().FullName != "UnityEngine.Rendering.PostProcessing.PostProcessVolume")
                    continue;
                object profile = v.GetType().GetField("sharedProfile")?.GetValue(v);
                if (profile == null || !(profile.GetType().GetField("settings")?.GetValue(profile) is System.Collections.IEnumerable settings))
                    continue;
                foreach (object s in settings)
                    if (s != null && s.GetType().FullName == "FrameBoost.PostProcessing.FrameBoostEffect")
                        return true;
            }
            return false;
        }

        static bool HasPostProcessTaa(Camera cam)
        {
            foreach (MonoBehaviour b in cam.GetComponents<MonoBehaviour>())
            {
                if (b == null || b.GetType().FullName != "UnityEngine.Rendering.PostProcessing.PostProcessLayer")
                    continue;
                var field = b.GetType().GetField("antialiasingMode");
                return field != null && field.GetValue(b)?.ToString() == "TemporalAntialiasing";
            }
            return false;
        }
    }
}
