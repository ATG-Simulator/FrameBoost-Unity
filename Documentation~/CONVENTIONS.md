# Conventions

Signs, directions and color spaces used throughout FrameBoost. They depend on each other, and a wrong one often gives an image that looks almost right, so don't change them in isolation.

- [Vertical orientation](#vertical-orientation)
- [Jitter](#jitter)
- [Motion vectors](#motion-vectors)
- [Matrices](#matrices)
- [Depth](#depth)
- [Color](#color)
- [Mip bias](#mip-bias)

## Vertical orientation

On Direct3D, Unity's render textures are stored bottom row first ("Platform-specific rendering differences" in the Unity manual). The back buffer is stored top row first.

Frame Generation works on the back buffer, and Streamline takes only one set of constants per frame for DLSS and DLSS Frame Generation. So every texture passed to the plugin is **top row first**: color, depth, motion vectors, output and hudless (the image without UI).

`FrameBoostBlit.shader` does the flipping:

- The Color, Depth and Motion passes read the rendered part of the source and flip it: `srcUV = float2(uv.x, 1 - uv.y) * _FB_RenderSize.xy * tex_TexelSize.xy`. Because of `_TexelSize` this works for sources with the full screen size and with the render size. Samples land exactly on texel centers, so filtering doesn't blur.
- The last blit flips the upscaled output back for Unity.
- Hudless is copied from the output without a flip, or from the camera's image with a flip if nothing is upscaled.

## Jitter

- Halton(2,3) minus 0.5, with `max(8, ceil(8 * (display / render)²))` phases as recommended by the DLSS guide.
- It's applied to Unity's projection matrix, not to the GPU one: `Translate(2*jx / renderW, 2*jy / renderH, 0) * projection`. FSR3Unity and the TAA in Post Processing v2 do the same.
- `camera.nonJitteredProjectionMatrix` gets the projection without jitter, which keeps jitter out of Unity's motion vectors. Without TAA, Post Processing v2 overwrites it in its `OnPreCull`, so `FrameBoostCamera` sets it again in `Camera.onPreCull`.
- The plugin receives `(jx, -jy)`.

The sign flip on y comes from the row order:

1. AMD applies jitter from the top, with the NDC offset `(+2*jx/w, -2*jy/h)` (`super-resolution-upscaler.md` in the FSR SDK).
2. The GPU projection that matches our textures is `GL.GetGPUProjectionMatrix(proj, false)`, without a y flip. Unity's offset `+2*jy/h` is therefore also the NDC offset.
3. `+2*jy_unity/h = -2*jy_fsr/h` gives `jy_fsr = -jy_unity`.

DLSS matches FSR. FSR3Unity has no sign flip because it reads Unity's textures bottom-up.

## Motion vectors

- Unity writes **current minus previous** in UV units, y up.
- DLSS and FSR expect **previous minus current** in pixels, y down.
- x is therefore negated, while y is negated twice: `mvScale = (-1, +1)`, times the render size. FSR3Unity reads the textures bottom-up and uses `(-1, -1)`.
- Camera motion is included. The Built-in Render Pipeline renders it for static objects when `DepthTextureMode.MotionVectors` is set.

## Matrices

- `viewToClip` is `GL.GetGPUProjectionMatrix(nonJitteredProjection, false)`. `false` means no vertical flip.
- `clipToPrevClip = prevViewProj * viewProj⁻¹`, and `prevClipToClip` is its inverse. After a history reset, previous and current are the same, so there's no motion.
- Streamline uses row vectors and Unity column vectors, so C# writes the matrices transposed (`WriteTransposed`).
- `clipToLensClip` is the identity, since there is no lens distortion.
- `cameraPos`, `cameraUp`, `cameraRight` and `cameraFwd` are taken from the camera's transform, in world space.

## Depth

- Device depth from `_CameraDepthTexture`, stored as `R32_SFloat`.
- Reversed-Z on Direct3D 12: 1 is near, 0 is far. DLSS and FSR get a flag for it, set from `SystemInfo.usesReversedZBuffer`.
- `cameraNear` and `cameraFar` are not swapped. FSR3Unity does swap them, but AMD's FSR 3.1 code sorts them anyway. FSR 4 is closed source, and its header only calls `cameraNear` "the distance to the near plane of the camera" (`ffx_upscale.h`).

## Color

- The upscaler input is `R16G16B16A16_SFloat` at render size. It's treated as HDR if the camera allows HDR and has no `PostProcessLayer`, because Post Processing v2 has already applied its tone mapping at that point. **Settings > Upscaler input** in the menu overrides this.
- The output is `R16G16B16A16_SFloat` at display size with `enableRandomWrite`, because the upscalers write to it as a UAV.
- DLSS and FSR also get a 1x1 exposure texture that is always 1. Without it, DLSS thins out bright details.
- DLSS 5 runs on a copy of the upscaler's output. It expects sRGB in the 0 to 1 range and shifts the color of anything brighter. With HDR input, `Squeeze` compresses values above 0.8 into 0.8 to 1, and `Result` reverses it. Within that range the image fades back to the one from before DLSS 5, because DLSS 5 darkens thin lights. Don't compress the upscaler's own input, that darkens thin lights as well.
- sRGB as the input for DLSS 5 isn't documented by NVIDIA. With linear values, dark areas get brighter and change color.
- Hudless is `R8G8B8A8_UNorm` at display size and has to match the color space of the back buffer. In Linear projects it's encoded to sRGB, in Gamma projects it's a plain copy. It only exists for 8-bit back buffers (DXGI formats 28 and 87). On HDR displays Frame Generation runs without it.
- DLSS Frame Generation also gets a UI mask, `R8_UNorm` at display size. The camera leaves the back buffer with alpha 0, and the UI drawn after it writes its own alpha. Pixels that changed with an alpha of 0 count as UI as well. Afterwards alpha is set back to 1, so that screenshots aren't transparent. If another image effect runs after FrameBoost there is no mask, because that effect writes its own alpha.

## Mip bias

`log2(render / display) - 1`, as recommended by both the DLSS and FSR guides, for every loaded `Texture2D` with mipmaps. Without it, Unity picks mips for the lower resolution and textures look blurry. New scenes are included, and the original values are restored when upscaling stops. **Texture LOD bias** in the menu turns it off.
