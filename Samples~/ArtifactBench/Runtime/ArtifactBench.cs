// Runs the test scene: moves the camera between the stations, draws the "look for" text, and can run a tour that writes the frame
// times of every station to a file. README.md lists the keys and the command line arguments.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace FrameBoost.Samples
{
    [DefaultExecutionOrder(-100)]
    [AddComponentMenu("FrameBoost/Samples/Artifact Bench")]
    public sealed class ArtifactBench : MonoBehaviour
    {
        public enum CameraMotion { Still, Drift, PanSlow, PanFast, Strafe, Dolly, Orbit, Shake }

        public Camera benchCamera;
        public ArtifactBenchStation[] stations;
        public int startStation;
        public bool showOverlay = true;
        [Tooltip("Seconds measured per station by the tour (after one second of warm-up).")]
        public float tourSeconds = 8f;

        int _index;
        CameraMotion _motion;
        float _camTime;

        // Station that is being measured, -1 = no tour
        int _tourStation = -1;
        float _tourClock;
        bool _quitAfterTour;
        readonly List<float> _frameMs = new List<float>(4096);
        StringBuilder _csv;
        string _csvPath;
        string _lastTourResult = "";

        GUIStyle _box;

        public int StationIndex => _index;
        public CameraMotion Motion => _motion;

        void Awake()
        {
            if (benchCamera == null) benchCamera = Camera.main;
            if (stations == null || stations.Length == 0) stations = GetComponentsInChildren<ArtifactBenchStation>();
            ArtifactBenchClock.Driven = true;
            ArtifactBenchClock.Time = 0f;
            ArtifactBenchClock.Frozen = false;

            string[] args = Environment.GetCommandLineArgs();
            int station = startStation;
            string motion = null;
            float tour = 0f;
            for (int i = 0; i < args.Length; i++)
            {
                string next = i + 1 < args.Length ? args[i + 1] : "";
                switch (args[i])
                {
                    case "-abStation": int.TryParse(next, out station); break;
                    case "-abMotion": motion = next; break;
                    case "-abFreeze": ArtifactBenchClock.Frozen = true; break;
                    case "-abHideOverlay": showOverlay = false; break;
                    case "-abTour": float.TryParse(next, NumberStyles.Float, CultureInfo.InvariantCulture, out tour); break;
                    case "-abQuit": _quitAfterTour = true; break;
                }
            }
            SetStation(station);
            if (motion != null && Enum.TryParse(motion, true, out CameraMotion m)) SetMotion(m);
            if (tour > 0f) { tourSeconds = tour; StartTour(); }
        }

        void OnDestroy() => ArtifactBenchClock.Driven = false;

        public void SetStation(int index)
        {
            if (stations == null || stations.Length == 0) return;
            _index = (index % stations.Length + stations.Length) % stations.Length;
            _motion = stations[_index].defaultMotion;
            _camTime = 0f;
            ApplyCamera();
        }

        public void SetMotion(CameraMotion motion)
        {
            _motion = motion;
            _camTime = 0f;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (!ArtifactBenchClock.Frozen) ArtifactBenchClock.Time += dt;
            _camTime += dt;
            ApplyCamera();
            if (_tourStation >= 0) TourUpdate(dt);
        }

        // The offset depends only on _camTime and starts at zero, so every run looks the same.
        void ApplyCamera()
        {
            if (benchCamera == null || stations == null || stations.Length == 0) return;
            Transform s = stations[_index].transform;
            float t = _camTime, twoPi = 2f * Mathf.PI;
            Vector3 pos = s.position;
            Quaternion rot = s.rotation;
            switch (_motion)
            {
                case CameraMotion.Drift:   // less than a pixel at a time
                    pos += s.right * (0.05f * Mathf.Sin(twoPi * 0.05f * t));
                    break;
                case CameraMotion.PanSlow:
                    rot = Quaternion.AngleAxis(8f * Mathf.Sin(twoPi * 0.08f * t), Vector3.up) * rot;
                    break;
                case CameraMotion.PanFast:
                    rot = Quaternion.AngleAxis(35f * Mathf.Sin(twoPi * 0.4f * t), Vector3.up) * rot;
                    break;
                case CameraMotion.Strafe:
                    pos += s.right * (2.5f * Mathf.Sin(twoPi * 0.15f * t));
                    break;
                case CameraMotion.Dolly:
                    pos += s.forward * (4f * Mathf.Sin(twoPi * 0.1f * t));
                    break;
                case CameraMotion.Orbit:
                {
                    Vector3 pivot = s.position + s.forward * stations[_index].focusDistance;
                    Quaternion q = Quaternion.AngleAxis(12f * t, Vector3.up);
                    pos = pivot + q * (s.position - pivot);
                    rot = q * rot;
                    break;
                }
                case CameraMotion.Shake:   // like a hand-held camera
                    rot = rot * Quaternion.Euler(0.8f * Mathf.Sin(twoPi * 3.1f * t), 1.1f * Mathf.Sin(twoPi * 2.3f * t + 1f), 0f);
                    break;
            }
            benchCamera.transform.SetPositionAndRotation(pos, rot);
        }


        public void StartTour()
        {
            string dir = Path.Combine(Application.persistentDataPath, "ArtifactBench");
            Directory.CreateDirectory(dir);
            _csvPath = Path.Combine(dir, $"tour_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            _csv = new StringBuilder("station,title,motion,upscaler,quality,frame_generation,frames,avg_ms,p50_ms,p99_ms,max_ms\n");
            _tourStation = 0;
            BeginTourStation();
        }

        void BeginTourStation()
        {
            SetStation(_tourStation);
            ArtifactBenchClock.Time = 0f;
            _tourClock = -1f; // warm-up
            _frameMs.Clear();
        }

        void TourUpdate(float dt)
        {
            _tourClock += dt;
            if (_tourClock < 0f) return;
            _frameMs.Add(Time.unscaledDeltaTime * 1000f);
            if (_tourClock < tourSeconds) return;

            _frameMs.Sort();
            float sum = 0f;
            foreach (float v in _frameMs) sum += v;
            int n = _frameMs.Count;
            float P(float q) => n == 0 ? 0f : _frameMs[Mathf.Clamp(Mathf.CeilToInt(q * n) - 1, 0, n - 1)];
            FrameBoostSettings fb = FrameBoostRuntime.Settings;
            string line = string.Format(CultureInfo.InvariantCulture, "{0},\"{1}\",{2},{3},{4},{5},{6},{7:F3},{8:F3},{9:F3},{10:F3}",
                _tourStation, stations[_tourStation].title, _motion, FrameBoostRuntime.EffectiveUpscaler, fb.quality,
                FrameBoostRuntime.EffectiveFrameGeneration ? 1 : 0, n, n > 0 ? sum / n : 0f, P(0.5f), P(0.99f), n > 0 ? _frameMs[n - 1] : 0f);
            _csv.AppendLine(line);
            Debug.Log("[ArtifactBench] " + line);

            if (++_tourStation < stations.Length)
            {
                BeginTourStation();
                return;
            }
            File.WriteAllText(_csvPath, _csv.ToString());
            _lastTourResult = "Tour written: " + _csvPath;
            Debug.Log("[ArtifactBench] " + _lastTourResult);
            _tourStation = -1;
            if (_quitAfterTour) Application.Quit();
        }


        void OnGUI()
        {
            Event e = Event.current;
            if (e.type == EventType.KeyDown && GUIUtility.keyboardControl == 0 && HandleKey(e))
            {
                e.Use();
                return;
            }
            if (!showOverlay || e.type != EventType.Repaint || stations == null || stations.Length == 0) return;

            _box ??= new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, wordWrap = true, richText = true, fontSize = 13, normal = { textColor = Color.white } };
            ArtifactBenchStation s = stations[_index];
            string tour = _tourStation >= 0 ? $"   <color=#ffcc44>TOUR {_tourStation + 1}/{stations.Length}</color>" : "";
            string text =
                $"<b>Artifact Bench  [{_index}/{stations.Length - 1}]  {s.title}</b>{tour}\n" +
                $"camera: {_motion}   objects: {(ArtifactBenchClock.Frozen ? "FROZEN" : "moving")}   " +
                $"{FrameBoostRuntime.EffectiveUpscaler} {FrameBoostRuntime.Settings.quality}  FG {(FrameBoostRuntime.EffectiveFrameGeneration ? "on" : "off")}\n" +
                $"<i>Look for:</i> {s.lookFor}\n" +
                "<size=11>[ ] station  0-9 jump  M motion  F freeze  R restart clock  T tour  H hide</size>" +
                (_lastTourResult.Length > 0 ? $"\n<size=11>{_lastTourResult}</size>" : "");
            float w = Mathf.Min(620f, Screen.width - 20f);
            float h = _box.CalcHeight(new GUIContent(text), w);
            var rect = new Rect(10f, 10f, w, h);
            // The default box is see-through, which makes the text unreadable against the sky.
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, new Color(0f, 0f, 0f, 0.7f), 0f, 0f);
            GUI.Box(rect, text, _box);
        }

        bool HandleKey(Event e)
        {
            KeyCode k = e.keyCode;
            if (k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9) { SetStation(k - KeyCode.Alpha0); return true; }
            switch (k)
            {
                case KeyCode.LeftBracket: SetStation(_index - 1); return true;
                case KeyCode.RightBracket: SetStation(_index + 1); return true;
                case KeyCode.M:
                {
                    int count = Enum.GetValues(typeof(CameraMotion)).Length;
                    SetMotion((CameraMotion)(((int)_motion + (e.shift ? count - 1 : 1)) % count));
                    return true;
                }
                case KeyCode.F: ArtifactBenchClock.Frozen = !ArtifactBenchClock.Frozen; return true;
                case KeyCode.R: ArtifactBenchClock.Time = 0f; _camTime = 0f; return true;
                case KeyCode.H: showOverlay = !showOverlay; return true;
                case KeyCode.T:
                    if (_tourStation >= 0) { _tourStation = -1; _lastTourResult = "Tour stopped."; }
                    else StartTour();
                    return true;
            }
            return false;
        }
    }
}
