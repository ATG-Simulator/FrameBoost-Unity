using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace FrameBoost.Editor.Tests
{
    public class FrameBoostTests
    {
        // Same numbers as the static_asserts in src~/src/fb.h.
        [Test]
        public void StructsMatchTheNativePlugin()
        {
            Assert.AreEqual(92, Marshal.SizeOf<NativeSettings>());
            Assert.AreEqual(440, Marshal.SizeOf<NativeFrame>());
            Assert.AreEqual(948, Marshal.SizeOf<NativeCaps>());
        }

        [Test]
        public void OnlyDlssFrameGenerationNeedsReflex()
        {
            var s = new FrameBoostSettings { frameGeneration = true, reflex = ReflexMode.Off };
            Assert.IsTrue(FrameBoostRuntime.NeedsReflex(s, true));
            Assert.IsFalse(FrameBoostRuntime.NeedsReflex(s, false), "FSR");
            s.frameGeneration = false;
            Assert.IsFalse(FrameBoostRuntime.NeedsReflex(s, true));
        }

        [Test]
        public void NativePluginLoads() => Assert.AreEqual(FrameBoostNative.ApiVersion, FrameBoostNative.FB_GetApiVersion());

        [Test]
        public void RuntimeFilesAreNextToThePlugin()
        {
            string plugin = FrameBoostSetup.FindPluginImporter().assetPath;
            foreach (string f in FrameBoostSetup.RuntimeFiles.Concat(FrameBoostSetup.NvidiaFiles))
                FileAssert.Exists(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(plugin), f)));
        }

        [Test]
        public void Dlss5ForAmdConvertsOncePerFile()
        {
            string cache = FrameBoostDlss5Amd.CacheFolder, folder = Path.GetFullPath("Temp/FrameBoost test");
            string dll = Path.Combine(folder, "nvngx_dlssnr.dll"), model = Path.Combine(folder, "cache", "CC_SMALL_FP8.bin");
            string converter = Path.Combine(folder, "converter.cmd");
            try
            {
                Directory.CreateDirectory(folder);
                FrameBoostDlss5Amd.CacheFolder = Path.Combine(folder, "cache");
                File.WriteAllText(dll, "not a real DLL");
                File.WriteAllText(converter, "@echo converted> \"%~2\\CC_SMALL_FP8.bin\"");

                Assert.IsNull(FrameBoostDlss5Amd.Convert(dll, converter));
                StringAssert.StartsWith("converted", File.ReadAllText(model));

                File.WriteAllText(model, "kept");
                Assert.IsNull(FrameBoostDlss5Amd.Convert(dll, converter));
                Assert.AreEqual("kept", File.ReadAllText(model), "same DLL: the earlier result is used");

                File.WriteAllText(dll, "another DLL, so convert again");
                Assert.IsNull(FrameBoostDlss5Amd.Convert(dll, converter));
                StringAssert.StartsWith("converted", File.ReadAllText(model));

                string error = FrameBoostDlss5Amd.Convert(dll, Path.Combine(FrameBoostDlss5Amd.PackageFolder, FrameBoostDlss5Amd.Converter));
                StringAssert.Contains("310.9.16", error);
                Assert.IsFalse(File.Exists(model));
            }
            finally
            {
                FrameBoostDlss5Amd.CacheFolder = cache;
                Directory.Delete(folder, true);
            }
        }
    }
}
