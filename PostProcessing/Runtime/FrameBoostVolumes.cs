using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

#pragma warning disable UAL0010, UAL0013 // Unity 6.7: these static values are kept between Play sessions on purpose

namespace FrameBoost.PostProcessing
{
    public static class FrameBoostVolumes
    {
        static readonly List<PostProcessVolume> s_volumes = new List<PostProcessVolume>();
        static readonly HashSet<FrameBoostCamera> s_added = new HashSet<FrameBoostCamera>();
        static Camera[] s_cameras = new Camera[8];

        /// <summary>False for a FrameBoostCamera that was placed by hand.</summary>
        public static bool IsManagedByStack(FrameBoostCamera cam) => cam != null && s_added.Contains(cam);

#if UNITY_STANDALONE_WIN || UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            FrameBoostRuntime.BeforeCameras -= Update; // or we would be subscribed twice when domain reload is off
            FrameBoostRuntime.BeforeCameras += Update;
        }

        static void Update()
        {
            s_added.RemoveWhere(c => c == null);
            if (s_cameras.Length < Camera.allCamerasCount)
                s_cameras = new Camera[Camera.allCamerasCount * 2];
            int count = Camera.GetAllCameras(s_cameras);
            for (int i = 0; i < count; i++)
            {
                Camera cam = s_cameras[i];
                s_cameras[i] = null;
                if (cam == null || cam.cameraType != CameraType.Game)
                    continue;
                var layer = cam.GetComponent<PostProcessLayer>();
                if (layer == null || !layer.isActiveAndEnabled)
                    continue;
                var fbc = cam.GetComponent<FrameBoostCamera>();
                if (HasActiveEffect(layer))
                {
                    if (fbc == null)
                        s_added.Add(cam.gameObject.AddComponent<FrameBoostCamera>());
                    else if (!fbc.enabled && s_added.Contains(fbc))
                        fbc.enabled = true;
                }
                else if (fbc != null && fbc.enabled && s_added.Contains(fbc))
                {
                    fbc.enabled = false;
                }
            }
        }
#endif

        public static bool HasActiveEffect(PostProcessLayer layer)
        {
            s_volumes.Clear();
            PostProcessManager.instance.GetActiveVolumes(layer, s_volumes);
            foreach (PostProcessVolume v in s_volumes)
            {
                PostProcessProfile profile = v.HasInstantiatedProfile() ? v.profile : v.sharedProfile;
                if (profile != null && profile.TryGetSettings(out FrameBoostEffect e) && e.active && e.enabled.value)
                    return true;
            }
            return false;
        }
    }
}
