#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FrameBoost
{
    sealed class FrameBoostRayEffects : FrameBoostRayScene.IExtra
    {
        // Each effect is baked to a new mesh every frame. That's slow, so only take the nearest ones.
        const int MaxEffects = 32;

        sealed class Effect
        {
            public Renderer renderer;
            public Mesh mesh, trails;
            public int handle = -1, trailsHandle = -1;
            public float distance;
        }

        readonly FrameBoostRayScene _scene;
        readonly List<Effect> _effects = new();
        readonly HashSet<Renderer> _known = new();

        public FrameBoostRayEffects(FrameBoostRayScene scene) => _scene = scene;

        public void Dispose()
        {
            foreach (Effect e in _effects)
                Remove(e, true);
            _effects.Clear();
        }

        public void Update(Camera camera, bool search)
        {
            if (search)
            {
#if FRAMEBOOST_PARTICLES
                foreach (ParticleSystemRenderer r in Object.FindObjectsByType<ParticleSystemRenderer>())
                    Add(r);
#endif
                foreach (TrailRenderer r in Object.FindObjectsByType<TrailRenderer>())
                    Add(r);
                foreach (LineRenderer r in Object.FindObjectsByType<LineRenderer>())
                    Add(r);
            }
            if (_effects.Count == 0)
                return;
            Vector3 eye = camera.transform.position;
            for (int i = _effects.Count - 1; i >= 0; i--)
            {
                Effect e = _effects[i];
                if (e.renderer == null)
                {
                    Remove(e, true);
                    _known.Remove(e.renderer);
                    _effects.RemoveAt(i);
                    continue;
                }
                bool drawn = e.renderer.enabled && e.renderer.gameObject.activeInHierarchy && !e.renderer.forceRenderingOff
                    && e.renderer.rayTracingMode != RayTracingMode.Off && _scene.Exists(e.renderer.gameObject.layer)
                    && (camera.cullingMask & 1 << e.renderer.gameObject.layer) != 0;
                e.distance = drawn ? e.renderer.bounds.SqrDistance(eye) : float.MaxValue;
            }
            if (_effects.Count > MaxEffects)
                _effects.Sort((a, b) => a.distance.CompareTo(b.distance));
            for (int i = 0; i < _effects.Count; i++)
            {
                if (i < MaxEffects && _effects[i].distance < float.MaxValue)
                    Bake(_effects[i], camera);
                else
                    Remove(_effects[i], false);
            }
        }

        void Add(Renderer r)
        {
            if (_known.Add(r))
                _effects.Add(new Effect { renderer = r });
        }

        void Remove(Effect e, bool forever)
        {
            if (e.handle >= 0)
                _scene.Structure.RemoveInstance(e.handle);
            if (e.trailsHandle >= 0)
                _scene.Structure.RemoveInstance(e.trailsHandle);
            e.handle = e.trailsHandle = -1;
            if (!forever)
                return;
            Object.Destroy(e.mesh);
            Object.Destroy(e.trails);
        }

        void Bake(Effect e, Camera camera)
        {
            if (e.mesh == null)
                e.mesh = New();
            switch (e.renderer)
            {
#if FRAMEBOOST_PARTICLES
                case ParticleSystemRenderer particles:
                    if (particles.renderMode != ParticleSystemRenderMode.None)
                        particles.BakeMesh(e.mesh, camera, ParticleSystemBakeMeshOptions.BakeRotationAndScale | ParticleSystemBakeMeshOptions.BakePosition);
                    else
                        e.mesh.Clear();
                    if (particles.trailMaterial != null && particles.TryGetComponent(out ParticleSystem system) && system.trails.enabled)
                    {
                        if (e.trails == null)
                            e.trails = New();
                        particles.BakeTrailsMesh(e.trails, camera,
                            ParticleSystemBakeMeshOptions.BakeRotationAndScale | ParticleSystemBakeMeshOptions.BakePosition);
                        Place(e, e.trails, particles.trailMaterial, ref e.trailsHandle);
                    }
                    break;
#endif
                case TrailRenderer trail:
                    trail.BakeMesh(e.mesh, camera, true);
                    break;
                case LineRenderer line:
                    line.BakeMesh(e.mesh, camera, true);
                    break;
            }
            Place(e, e.mesh, e.renderer.sharedMaterial, ref e.handle);
        }

        static Mesh New() => new() { name = "FrameBoost effect", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };

        void Place(Effect e, Mesh mesh, Material material, ref int handle)
        {
            if (handle >= 0)
                _scene.Structure.RemoveInstance(handle);
            handle = -1;
            if (mesh.vertexCount == 0 || !FrameBoostRayScene.IsUsable(mesh, 0, material))
                return;
            // Some baked meshes are in world space and some aren't. Compare the bounds to find out.
            mesh.RecalculateBounds();
            Vector3 at = e.renderer.transform.position, center = e.renderer.bounds.center;
            bool beside = (mesh.bounds.center + at - center).sqrMagnitude < (mesh.bounds.center - center).sqrMagnitude;
            uint mask = FrameBoostRayScene.Visible | _scene.ShadowMask(e.renderer.shadowCastingMode);
            RayTracingMeshInstanceConfig config = _scene.Config(mesh, 0, material, mask, e.renderer.gameObject.layer,
                UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometry);
            config.enableTriangleCulling = false;
            handle = _scene.Structure.AddInstance(config, beside ? Matrix4x4.Translate(at) : Matrix4x4.identity);
        }
    }
}
#endif
