# Conventions

Signs, directions and color spaces used throughout FrameBoost. They depend on each other, and a wrong one often gives an image that looks almost right, so don't change them in isolation.

- [Vertical orientation](#vertical-orientation)
- [Jitter](#jitter)
- [Motion vectors](#motion-vectors)
- [Matrices](#matrices)
- [Depth](#depth)
- [Color](#color)
- [Mip bias](#mip-bias)
- [Rays](#rays)

## Vertical orientation

On Direct3D, Unity's render textures are stored bottom row first. The back buffer is stored top row first.

Frame Generation works on the back buffer, and DLSS needs one orientation for all of its inputs, so every texture passed to the plugin is **top row first**. `FrameBoostBlit.shader` flips them: the Inputs pass on the way in, the Result pass on the way out.

FSR Ray Regeneration is the exception and reads bottom-up textures, see [Rays](#rays).

## Jitter

- Halton(2,3) minus 0.5, with `8 * scale²` phases as recommended by the DLSS and FSR guides, and at least 16.
- `FrameBoostUpscaler.CalculateJitter` passes it to URP, which applies it to the projection matrix.
- URP's motion vectors don't include jitter.
- The plugin receives `(jx, -jy)`.

The sign flip on y comes from the row order. AMD applies jitter from the top (`+2*jx/w, -2*jy/h`), Unity from the bottom (`+2*jy/h`). DLSS matches FSR.

FSR3Unity has no sign flip because it reads Unity's textures bottom-up.

## Motion vectors

- URP writes **current minus previous** in UV units, y up.
- DLSS and FSR expect **previous minus current** in pixels, y down.
- x is therefore negated, while y is negated twice: `mvScale = (-1, +1)`, times the render size.
- Camera motion is included.

## Matrices

- `viewToClip` is `GL.GetGPUProjectionMatrix(camera.projectionMatrix, false)`. `false` means no vertical flip. It contains no jitter.
- `clipToPrevClip = prevViewProj * viewProj⁻¹`, and `prevClipToClip` is its inverse. After a history reset, previous and current are the same, so there's no motion.
- Streamline uses row vectors and Unity column vectors, so C# writes the matrices transposed (`WriteTransposed`).

## Depth

- Device depth, stored as `R32_SFloat`.
- Reversed-Z on Direct3D 12: 1 is near, 0 is far. DLSS and FSR get a flag for it.
- `cameraNear` and `cameraFar` are not swapped. AMD's code sorts them anyway.

## Color

- The upscaler input is linear color before tone mapping in `R16G16B16A16_SFloat`. It's treated as HDR if both the URP asset and the camera have HDR enabled.
- DLSS and FSR also get a 1x1 exposure texture containing 2^*Post Exposure*. Without it, DLSS thins out bright details.
- The output is 16 bits per channel too. URP's default 32-bit HDR format loses precision with every copy, up to 3 % in blue.
- FrameBoost sharpens with AMD's RCAS after DLSS. FSR has its own sharpening pass.
- DLSS 5 expects sRGB in the 0 to 1 range and shifts the color of anything brighter. `Squeeze` compresses values above 0.8 into 0.8 to 1, and `LoadResult` reverses it. Within that range the image fades back to the one from before DLSS 5, because DLSS 5 darkens thin lights.
- Frame Generation gets a copy of the back buffer from before the UI is drawn. This is limited to 8-bit back buffers. On HDR displays it runs without the copy.
- DLSS Frame Generation also gets a UI alpha mask, made by drawing URP's UI a second time into an empty texture. Pixels that changed without being covered by that texture (IMGUI, for example) count as UI as well.

## Mip bias

`log2(render / display) - 1`, as recommended by both the DLSS and FSR guides. Without it, Unity picks mips for the lower resolution and textures look blurry.

## Rays

- Ray textures are bottom row first like the rest of Unity. Distances are in meters.
- A light with color L gives a white surface the color `L * cos`, without `1/π`, same as URP.
- Skinned meshes: `SkinnedMeshRenderer.GetVertexBuffer` returns vertices relative to the root bone, including position and rotation but not scale. With a negative scale the vertices are already mirrored, so the triangle winding has to be flipped. Meshes with only blend shapes and no bones are relative to `localToWorldMatrix`. Unity doesn't document this. It was checked on 6000.7.1f1.
- DLSS Ray Reconstruction gets its inputs top row first, like DLSS.
- FSR Ray Regeneration reads the bottom-up textures directly, which flips three things: the projection's y row is negated, the jitter is `(jx, +jy)` and the motion vectors are `-mv` on both axes.
- Its linear depth is negative in front of the camera, as in Unity's view space. Sky is at twice the far plane.
- A ray that hits nothing has length 65504. -1 means no ray was traced.
