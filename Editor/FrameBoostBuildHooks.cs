// Runs with every Windows x64 build: warns about wrong project settings before it, and writes FrameBoost.boot.cfg afterwards.
//
// The plugin reads FrameBoost.boot.cfg when the game starts (LoadStartupConfig in fb_util.cpp). A player's own choice in
// %LOCALAPPDATA%\FrameBoost\<exe>.cfg wins over it.
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace FrameBoost.Editor
{
    sealed class FrameBoostBuildHooks : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        public const string PluginFileName = "GfxPluginFrameBoost.dll";
        public int callbackOrder => 0;

        /// <summary>Only warns, never stops the build.</summary>
        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.StandaloneWindows64)
                return;
            if (!FrameBoostSetup.IsD3D12First())
                Debug.LogWarning("[FrameBoost] Direct3D12 is not the first Graphics API for Windows. DLSS, FSR and frame generation " +
                                 "only work on Direct3D 12 (Tools > FrameBoost > Setup can fix this).");
            PluginImporter importer = FrameBoostSetup.FindPluginImporter();
            if (importer == null)
                Debug.LogError($"[FrameBoost] {PluginFileName} was not found in the project. Reimport the FrameBoost package.");
            else if (!importer.isPreloaded)
                Debug.LogWarning($"[FrameBoost] {PluginFileName} is not set to 'Load on startup'. The frame generation swap chain and " +
                                 "Streamline cannot be installed without it (Tools > FrameBoost > Setup can fix this).");
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.StandaloneWindows64)
                return;
            string outputPath = report.summary.outputPath;
            string exeName = Path.GetFileNameWithoutExtension(outputPath);
            string pluginDir = Path.Combine(Path.GetDirectoryName(outputPath) ?? "", exeName + "_Data", "Plugins", "x86_64");
            string plugin = Path.Combine(pluginDir, PluginFileName);
            if (!File.Exists(plugin))
            {
                Debug.LogWarning($"[FrameBoost] {plugin} was not found in the build. Check the import settings of {PluginFileName} " +
                                 "(Standalone Windows x86_64); FrameBoost.boot.cfg was not written.");
                return;
            }

            FrameBoostBuildSettings s = FrameBoostBuildSettings.Instance;
            var cfg = new StringBuilder();
            cfg.AppendLine("# FrameBoost start-up defaults written by the Unity build (per-user overrides live in %LOCALAPPDATA%\\FrameBoost)");
            cfg.AppendLine("fg_provider=" + (int)s.defaultFrameGenProvider);
            cfg.AppendLine("streamline=" + (s.enableStreamline ? 1 : 0));
            cfg.AppendLine("ffx=" + (s.enableFsr ? 1 : 0));
            cfg.AppendLine("allow_ota=" + (s.allowOta ? 1 : 0));
            cfg.AppendLine("verbose_log=" + (s.verboseLog ? 1 : 0));
            // Streamline wants a project id because FrameBoost has no NVIDIA application id.
            cfg.AppendLine("project_id=" + PlayerSettings.productGUID.ToString("D"));
            cfg.AppendLine("engine_version=" + Application.unityVersion);

            try
            {
                string path = Path.Combine(pluginDir, "FrameBoost.boot.cfg");
                File.WriteAllText(path, cfg.ToString());
                Debug.Log("[FrameBoost] Wrote " + path);
            }
            catch (IOException e)
            {
                Debug.LogError("[FrameBoost] Could not write FrameBoost.boot.cfg: " + e.Message);
            }
            catch (System.UnauthorizedAccessException e)
            {
                Debug.LogError("[FrameBoost] Could not write FrameBoost.boot.cfg: " + e.Message);
            }

            AddDlss5ForAmd(pluginDir, s.dlss5ForAmd);

            string[] NotBuilt(string[] files) => files.Where(f => !File.Exists(Path.Combine(pluginDir, f))).ToArray();
            string[] missing = NotBuilt(FrameBoostSetup.RuntimeFiles), nvidia = NotBuilt(FrameBoostSetup.NvidiaFiles);
            if (missing.Length > 0)
                Debug.LogWarning("[FrameBoost] Files missing from the build: " + string.Join(", ", missing) + ". Reinstall the package.");
            if (nvidia.Length == FrameBoostSetup.NvidiaFiles.Length)
                Debug.Log("[FrameBoost] This build has FSR only: NVIDIA's files were removed from the package (see README.md).");
            else if (nvidia.Length > 0)
                Debug.LogWarning("[FrameBoost] NVIDIA files missing from the build: " + string.Join(", ", nvidia) + ". README.md explains how to put them back.");
        }

        // Never stops the build. Without these files DLSS 5 just stays NVIDIA only.
        static void AddDlss5ForAmd(string pluginDir, bool wanted)
        {
            string why;
            try
            {
                FrameBoostDlss5Amd.RemoveFromBuild(pluginDir);
                string dlss5File = FrameBoostSetup.Dlss5FilePath();
                if (!wanted || dlss5File == null || !File.Exists(Path.Combine(pluginDir, FrameBoostSetup.Dlss5File)))
                    return;
                why = FrameBoostDlss5Amd.AddToBuild(dlss5File, pluginDir);
            }
            catch (System.Exception e) // file in use, disk full, converter blocked by a virus scanner
            {
                why = e.Message;
            }
            if (why == null)
                Debug.Log("[FrameBoost] This build has DLSS 5 for AMD Radeon RX 9000 too (experimental, not tested on such a card yet).");
            else
                Debug.LogWarning("[FrameBoost] DLSS 5 will not run on AMD cards in this build: " + why +
                                 " Nothing else is affected. To hide this message, switch off DLSS 5 for AMD in Tools > FrameBoost > Setup.");
        }
    }
}
