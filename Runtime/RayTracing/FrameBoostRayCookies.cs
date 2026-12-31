#if UNITY_STANDALONE_WIN || UNITY_EDITOR || UNITY_WEBGL
// Light cookies for the rays. We can't use URP's own list, it only has the lights that the camera sees.
// The matrices are the same as in URP's LightCookieManager.cs.
using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace FrameBoost
{
    sealed class FrameBoostRayCookies : IDisposable
    {
        const int Layers = 16, Size = 256; // up to 16 different cookies

        struct Data
        {
            public Vector4 x, y, w; // rows of the matrix from the world to the light
            public Vector4 kind;    // x: number of the picture, y: 0 = directional, 1 = spot, 2 = point, z: 1 = repeats
            public Vector4 z;
        }

        readonly Material _material;
        readonly MaterialPropertyBlock _props = new();
        readonly Texture[] _textures = new Texture[Layers];
        readonly uint[] _versions = new uint[Layers];
        readonly int[] _used = new int[Layers];
        readonly Data[] _data;
        GraphicsBuffer _buffer;
        RenderTexture _array;
        int _count, _frame;

        static readonly int s_map = Shader.PropertyToID("_FB_CookieMap"), s_cube = Shader.PropertyToID("_FB_CookieCube"),
            s_value = Shader.PropertyToID("_FB_Value");

        public bool Any => _count > 0;
        public GraphicsBuffer Buffer => _buffer;
        public RenderTexture Array => _array;

        public FrameBoostRayCookies(Material material, int lights)
        {
            _material = material;
            _data = new Data[lights];
        }

        public void Dispose()
        {
            _buffer?.Dispose();
            if (_array == null)
                return;
            _array.Release();
            Object.Destroy(_array);
        }

        public void Begin()
        {
            _count = 0;
            _frame++;
        }

        // Returns the number of the cookie, starting at 1. 0 = no cookie.
        public int Add(Light l, bool sun, CommandBuffer cmd)
        {
            Texture cookie = l != null ? l.cookie : null;
            if (cookie == null || _count == _data.Length || !UniversalRenderPipeline.asset.supportsLightCookies
                || l.type is not (LightType.Directional or LightType.Spot or LightType.Point))
                return 0;
            int layer = Layer(cookie, cmd);
            if (layer < 0)
                return 0;
            Matrix4x4 m = Matrix4x4.TRS(l.transform.position, l.transform.rotation, Vector3.one).inverse;
            if (l.type == LightType.Directional)
            {
                Vector2 size = Vector2.one, offset = Vector2.zero;
                if (l.TryGetComponent(out UniversalAdditionalLightData urp))
                    (size, offset) = (urp.lightCookieSize, urp.lightCookieOffset);
                var place = Matrix4x4.Scale(new Vector3(1 / Safe(size.x), 1 / Safe(size.y), 1));
                place.SetColumn(3, new Vector4(-offset.x / Safe(size.x), -offset.y / Safe(size.y), 0, 1));
                m = Matrix4x4.Ortho(-0.5f, 0.5f, -0.5f, 0.5f, -0.5f, 0.5f) * place * m;
            }
            else if (l.type == LightType.Spot)
            {
                Matrix4x4 cone = Matrix4x4.Perspective(l.spotAngle, 1, 0.001f, l.range);
                cone.SetColumn(2, cone.GetColumn(2) * -1);
                m = cone * m;
            }
            // URP always repeats the cookies of directional lights, only the sun follows the settings of the texture.
            bool repeats = l.type == LightType.Directional && (!sun || cookie.wrapMode == TextureWrapMode.Repeat);
            _data[_count] = new Data { x = m.GetRow(0), y = m.GetRow(1), z = m.GetRow(2), w = m.GetRow(3),
                kind = new Vector4(layer, l.type == LightType.Spot ? 1 : l.type == LightType.Point ? 2 : 0, repeats ? 1 : 0) };
            return ++_count;
        }

        static float Safe(float size) => Mathf.Abs(size) < 1e-4f ? 1e-4f : size;

        public void End(CommandBuffer cmd)
        {
            if (_count == 0)
                return;
            _buffer ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured, _data.Length, 80);
            cmd.SetBufferData(_buffer, _data, 0, 0, _count);
        }

        int Layer(Texture cookie, CommandBuffer cmd)
        {
            int layer = System.Array.IndexOf(_textures, cookie);
            bool draw = layer < 0 || _versions[layer] != cookie.updateCount || (cookie is RenderTexture && _used[layer] != _frame);
            for (int i = 0; i < Layers && layer < 0; i++)
                if (_textures[i] == null || _used[i] < _frame - 1)
                    layer = i;
            if (layer < 0)
                return -1;
            _used[layer] = _frame;
            if (!draw)
                return layer;
            _textures[layer] = cookie;
            _versions[layer] = cookie.updateCount;
            if (_array == null)
            {
                _array = new RenderTexture(Size, Size, 0, GraphicsFormat.R16G16B16A16_SFloat) { name = "FrameBoost ray cookies",
                    dimension = TextureDimension.Tex2DArray, volumeDepth = Layers, wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
                _array.Create();
            }
            bool cube = cookie.dimension == TextureDimension.Cube;
            // Cookies have one number per pixel, in red or in alpha. 54 and 55 are alpha formats, they have no name in GraphicsFormat.
            bool alpha = (int)cookie.graphicsFormat is 54 or 55, red = !alpha && GraphicsFormatUtility.GetComponentCount(cookie.graphicsFormat) == 1;
            _props.SetTexture(cube ? s_cube : s_map, cookie);
            _props.SetVector(s_value, new Vector4(alpha ? 1 : 0, red ? 1 : 0,
                Mathf.Max(0, Mathf.Log(Mathf.Max(cookie.width, cookie.height) / (float)Size, 2))));
            cmd.SetRenderTarget(_array, 0, CubemapFace.Unknown, layer);
            cmd.DrawProcedural(Matrix4x4.identity, _material, cube ? 5 : 4, MeshTopology.Triangles, 3, 1, _props);
            return layer;
        }
    }
}
#endif
