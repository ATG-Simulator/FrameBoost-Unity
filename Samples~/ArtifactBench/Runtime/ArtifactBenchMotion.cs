// Every position depends only on ArtifactBenchClock.Time, so a frozen clock gives the same picture every time.
using UnityEngine;

#pragma warning disable UAL0010, UAL0013 // Unity 6.7: static values are kept between Play sessions; ArtifactBench.Awake sets them all again

namespace FrameBoost.Samples
{
    public static class ArtifactBenchClock
    {
        public static bool Driven;
        public static bool Frozen;
        static float s_time;

        public static float Time { get => Driven ? s_time : UnityEngine.Time.time; set => s_time = value; }
    }

    [AddComponentMenu("FrameBoost/Samples/Artifact Bench Motion")]
    public sealed class ArtifactBenchMotion : MonoBehaviour
    {
        public enum Kind
        {
            Spin,       // speed = degrees per second
            Oscillate,  // amplitude = metres, speed = Hz
            Orbit,      // amplitude = radius, speed = Hz
            Pendulum,   // amplitude = degrees, speed = Hz
            ScrollUV,   // speed = UV per second. Has no motion vectors, on purpose
            Blink,      // amplitude = brightness, speed = Hz
            Particles,
        }

        public Kind kind = Kind.Spin;
        public Vector3 axis = Vector3.up;
        public float speed = 90f;
        public float amplitude = 1f;
        public float phase;          // seconds

        Vector3 _pos;
        Quaternion _rot;
        Renderer _renderer;
        MaterialPropertyBlock _mpb;
        Vector4 _st;
        Color _emission;
        ParticleSystem _particles;
        float _shown = -1f;
        static readonly int s_baseMapST = Shader.PropertyToID("_BaseMap_ST");
        static readonly int s_emission = Shader.PropertyToID("_EmissionColor");

        void Awake()
        {
            _pos = transform.localPosition;
            _rot = transform.localRotation;
            _renderer = GetComponent<Renderer>();
            _particles = GetComponent<ParticleSystem>();
            if (_renderer != null && _renderer.sharedMaterial != null)
            {
                Material m = _renderer.sharedMaterial;
                _st = new Vector4(m.mainTextureScale.x, m.mainTextureScale.y, m.mainTextureOffset.x, m.mainTextureOffset.y);
                _emission = m.HasProperty(s_emission) ? m.GetColor(s_emission) : Color.white;
            }
        }

        void Update()
        {
            float t = ArtifactBenchClock.Time + phase;
            Vector3 a = axis.sqrMagnitude > 0f ? axis.normalized : Vector3.up;
            switch (kind)
            {
                case Kind.Spin:
                    transform.localRotation = _rot * Quaternion.AngleAxis(speed * t, a);
                    break;
                case Kind.Oscillate:
                    transform.localPosition = _pos + a * (amplitude * Mathf.Sin(2f * Mathf.PI * speed * t));
                    break;
                case Kind.Orbit:
                {
                    Vector3 u = Vector3.Cross(a, Mathf.Abs(a.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                    Vector3 v = Vector3.Cross(a, u);
                    float w = 2f * Mathf.PI * speed * t;
                    transform.localPosition = _pos + amplitude * (Mathf.Cos(w) * u + Mathf.Sin(w) * v);
                    break;
                }
                case Kind.Pendulum:
                    transform.localRotation = _rot * Quaternion.AngleAxis(amplitude * Mathf.Sin(2f * Mathf.PI * speed * t), a);
                    break;
                case Kind.ScrollUV:
                    SetBlock(s_baseMapST, new Vector4(_st.x, _st.y, _st.z + axis.x * speed * t, _st.w + axis.y * speed * t));
                    break;
                case Kind.Blink:
                    SetBlock(s_emission, (Mathf.Repeat(speed * t, 1f) < 0.5f ? amplitude : 0f) * _emission);
                    break;
                case Kind.Particles:
                    if (_shown < 0f || t < _shown || t > _shown + 1f)
                        _particles.Simulate(t + 6f, true, true);
                    else if (t > _shown)
                        _particles.Simulate(t - _shown, true, false, false);
                    _shown = t;
                    break;
            }
        }

        void SetBlock(int id, Vector4 value)
        {
            if (_renderer == null) return;
            _mpb ??= new MaterialPropertyBlock();
            _renderer.GetPropertyBlock(_mpb);
            _mpb.SetVector(id, value);
            _renderer.SetPropertyBlock(_mpb);
        }
    }
}
