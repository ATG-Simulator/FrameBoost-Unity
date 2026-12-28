// Adds DLSS 5 for AMD Radeon RX 9000 to a build.
//
// The engine is in DLSS5-AMD~, a folder Unity doesn't import. The network itself belongs to NVIDIA and isn't in the package, so
// DLSSNR-AMD's converter takes it from your own nvngx_dlssnr.dll. The result is kept in Library/FrameBoost/dlss5-amd until that
// file changes. Without nvngx_dlssnr.dll in the project, nothing of this goes into the build.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FrameBoost.Editor.Tests")]

namespace FrameBoost.Editor
{
    static class FrameBoostDlss5Amd
    {
        public const string EngineFile = "FrameBoostNrAmd.dll";
        public const string DataFolder = "dlssnr-amd";
        internal const string Converter = "dlssnr_extract_model.exe";
        // The first one is faster, but only version 310.9.16 has it. Same order as in src~/amd/fb_nr_amd.cpp.
        static readonly string[] Models = { "CC_SMALL_FP8.bin", "CC_SILVER_AARDWOLD.bin" };
        internal static string CacheFolder = "Library/FrameBoost/dlss5-amd"; // in the project folder

        public static string PackageFolder => Path.Combine(
            UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(FrameBoostDlss5Amd).Assembly)?.resolvedPath ?? "", "DLSS5-AMD~");

        /// <summary>Removes what the last build into this folder left behind.</summary>
        public static void RemoveFromBuild(string pluginDir)
        {
            File.Delete(Path.Combine(pluginDir, EngineFile));
            string data = Path.Combine(pluginDir, DataFolder);
            if (Directory.Exists(data))
                Directory.Delete(data, true);
        }

        /// <summary>Returns null when it worked, otherwise the reason.</summary>
        public static string AddToBuild(string dlss5File, string pluginDir)
        {
            string package = PackageFolder;
            if (!File.Exists(Path.Combine(package, EngineFile)))
                return "its files are missing from the package (" + package + "). Reinstall the package.";
            string error = Convert(dlss5File, Path.Combine(package, Converter));
            if (error != null)
                return error;
            string from = Path.Combine(package, DataFolder), to = Path.Combine(pluginDir, DataFolder);
            foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                Copy(file, to + file.Substring(from.Length));
            string model = Models.First(m => File.Exists(Path.Combine(CacheFolder, m)));
            Copy(Path.Combine(CacheFolder, model), Path.Combine(to, model));
            Copy(Path.Combine(package, EngineFile), Path.Combine(pluginDir, EngineFile)); // last, the plugin checks for it first
            return null;
        }

        // Returns null when it worked, otherwise the reason.
        internal static string Convert(string dlss5File, string converter)
        {
            string stamp = Path.Combine(CacheFolder, "source.txt");
            string wanted = Stamp(dlss5File) + "\n" + Stamp(converter);
            if (File.Exists(stamp) && File.ReadAllText(stamp) == wanted && Models.Any(m => File.Exists(Path.Combine(CacheFolder, m))))
                return null;
            if (Directory.Exists(CacheFolder))
                Directory.Delete(CacheFolder, true);
            Directory.CreateDirectory(CacheFolder);
            var start = new ProcessStartInfo(converter, $"\"{Path.GetFullPath(dlss5File)}\" \"{Path.GetFullPath(CacheFolder)}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8,
            };
            string said;
            using (Process p = Process.Start(start))
            {
                said = p.StandardError.ReadToEnd().Trim();
                p.WaitForExit();
                if (p.ExitCode == 0 && Models.Any(m => File.Exists(Path.Combine(CacheFolder, m))))
                {
                    File.WriteAllText(stamp, wanted);
                    return null;
                }
            }
            Directory.Delete(CacheFolder, true);
            return $"the network could not be read from {dlss5File}. This needs nvngx_dlssnr.dll version 310.9.16 or 310.8.0 with NVIDIA's original network inside. " +
                   $"The converter said: {(said == "" ? "nothing" : said)}";
        }

        static string Stamp(string file)
        {
            var info = new FileInfo(file);
            return $"{info.Length} {info.LastWriteTimeUtc.Ticks}";
        }

        static void Copy(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to, true);
            File.SetAttributes(to, FileAttributes.Normal); // files in Unity's package cache are read-only
        }
    }
}
