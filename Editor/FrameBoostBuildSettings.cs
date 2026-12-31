using System;
using System.IO;
using UnityEngine;

#pragma warning disable UAL0010, UAL0013 // static values stay when Play mode starts again

namespace FrameBoost.Editor
{
    [Serializable]
    public sealed class FrameBoostBuildSettings
    {
        const string FilePath = "ProjectSettings/FrameBoostBuildSettings.json";

        [Tooltip("Which Frame Generation the game starts with the first time. Players can change it in the menu, it counts after a restart.")]
        public FrameGenProvider defaultFrameGenProvider = FrameGenProvider.Auto;
        [Tooltip("For DLSS, DLSS Frame Generation and Reflex on NVIDIA cards.")]
        public bool enableStreamline = true;
        [Tooltip("For FSR and FSR Frame Generation.")]
        public bool enableFsr = true;
        [Tooltip("Lets NVIDIA's files download newer versions of themselves.")]
        public bool allowOta;
        [Tooltip("Writes much more into the log. For finding problems.")]
        public bool verboseLog;
        [Tooltip("Put DLSS 5 for AMD Radeon RX 9000 (experimental) into builds that contain nvngx_dlssnr.dll. Adds about 200 MB.")]
        public bool dlss5ForAmd = true;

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
