// Adds, enables or disables a camera's FrameBoostCamera, depending on whether a volume with the FrameBoost effect reaches it.
// Runs every frame right before the cameras render. A FrameBoostCamera you placed yourself is left alone.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

#pragma warning disable UAL0010, UAL0013 // Unity 6.7: these static values are kept between Play sessions on purpose

namespace FrameBoost.PostProcessing
{
    public static class FrameBoostVolumes
    {
        static readonly List<PostProcessVolume> s_volumes = new List<PostProcessVolume>();
        static readonly HashSet<FrameBoostCamera> s_added = new HashSet<FrameBoostCamera>();     // the ones we added
        static Camera[] s_cameras = new Camera[8];

        /// <summary>False for a FrameBoostCamera that was placed by hand.</summary>
        public static bool IsManagedByStack(FrameBoostCamera cam) => cam != null && s_added.Contains(cam);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            FrameBoostRuntime.BeforeCameras -= Update; // or we would be subscribed twice when domain reload is off
            FrameBoostRuntime.BeforeCameras += Update;
        }

        static void Update()
        {
            s_added.RemoveWhere(c => c == null); // destroyed with their camera
            if (s_cameras.Length < Camera.allCamerasCount)
                s_cameras = new Camera[Camera.allCamerasCount * 2];
            int count = Camera.GetAllCameras(s_cameras);
            for (int i = 0; i < count; i++)
            {
                Camera cam = s_cameras[i];
                s_cameras[i] = null; // don't keep destroyed cameras alive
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

        public static bool HasActiveEffect(PostProcessLayer layer)
        {
            s_volumes.Clear();
            PostProcessManager.instance.GetActiveVolumes(layer, s_volumes);
            foreach (PostProcessVolume v in s_volumes)
            {
                // The runtime copy if a script or the panel made one.
                PostProcessProfile profile = v.HasInstantiatedProfile() ? v.profile : v.sharedProfile;
                if (profile != null && profile.TryGetSettings(out FrameBoostEffect e) && e.active && e.enabled.value)
                    return true;
            }
            return false;
        }
    }
}
