using System;
using System.IO;
using UnityEngine;

#pragma warning disable UAL0010, UAL0013 // Unity 6.7: these static values are kept between Play sessions on purpose

namespace FrameBoost.Editor
{
    /// <summary>
    /// The build options from the Setup window. Saved in ProjectSettings/FrameBoostBuildSettings.json and written into
    /// FrameBoost.boot.cfg by every Windows build.
    /// </summary>
    [Serializable]
    public sealed class FrameBoostBuildSettings
    {
        const string FilePath = "ProjectSettings/FrameBoostBuildSettings.json";

        [Tooltip("Frame generation provider used on the first start. Players can change it in the menu (applies after a restart).")]
        public FrameGenProvider defaultFrameGenProvider = FrameGenProvider.Auto;
        [Tooltip("Load NVIDIA Streamline (DLSS, DLSS Frame Generation, Reflex) on NVIDIA GPUs.")]
        public bool enableStreamline = true;
        [Tooltip("Load the AMD FidelityFX runtime (FSR upscaling and FSR frame generation).")]
        public bool enableFsr = true;
        [Tooltip("Allow Streamline to download newer NVIDIA plugins/models over the air (sl::PreferenceFlags::eAllowOTA).")]
        public bool allowOta;
        [Tooltip("Write verbose native logs.")]
        public bool verboseLog;
        [Tooltip("Put DLSS 5 for AMD Radeon RX 9000 (experimental) into builds that contain nvngx_dlssnr.dll. Adds about 200 MB.")]
        public bool dlss5ForAmd = true;      // not in boot.cfg, it decides what gets copied

        static FrameBoostBuildSettings s_instance;

        public static FrameBoostBuildSettings Instance
        {
            get
            {
                if (s_instance != null)
                    return s_instance;
                s_instance = new FrameBoostBuildSettings();
                try
                {
                    if (File.Exists(FilePath))
                        JsonUtility.FromJsonOverwrite(File.ReadAllText(FilePath), s_instance);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[FrameBoost] Could not read " + FilePath + ": " + e.Message);
                }
                return s_instance;
            }
        }

        public void Save()
        {
            File.WriteAllText(FilePath, JsonUtility.ToJson(this, true));
        }
    }
}
