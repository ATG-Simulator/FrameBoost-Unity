# Conventions

Up or down, plus or minus, linear or not. One wrong sign gives a picture that looks almost right, so this page says what FrameBoost does and why. The signs depend on each other. Don't change only one.

- [Up and down](#up-and-down)
- [Jitter](#jitter)
- [Motion vectors](#motion-vectors)
- [Matrices](#matrices)
- [Depth](#depth)
- [Color](#color)
- [Mip bias](#mip-bias)
- [Rays](#rays)

## Up and down

Unity's render textures are upside down on Direct3D: the first row in memory is the **bottom** of the picture. The back buffer is not, its first row is the top.

Frame Generation works on the back buffer, and DLSS can only have one direction for everything. So all pictures for the plugin have their **top row first**. `FrameBoostBlit.shader` turns them around: the pass Inputs on the way in, the pass Result on the way out.

Only FSR Ray Regeneration gets pictures that are upside down, see [Rays](#rays).

## Jitter

The camera moves by less than a pixel in every frame. That's how DLSS and FSR get their details.

- The steps are Halton(2,3) minus 0.5. There are `8 * scale²` of them, as the guides of DLSS and FSR say, but at least 16.
- `FrameBoostUpscaler.CalculateJitter` gives the jitter to URP, which puts it into the projection.
- URP's motion vectors don't have the jitter in them.
- The plugin gets `(jx, -jy)`.

The minus comes from the direction of the rows. AMD counts the jitter from the top (`+2*jx/w, -2*jy/h`), Unity from the bottom (`+2*jy/h`). So y changes its sign and x doesn't. DLSS does it like FSR.

If you compare with FSR3Unity: that project reads Unity's textures upside down, so it has no minus.

## Motion vectors

- URP writes them in UV units, as **now minus before**, with y pointing up.
- DLSS and FSR want **before minus now**, in pixels, with y pointing down.
- So x changes its sign. y changes it twice and stays: `mvScale = (-1, +1)`, times the render size.
- The movement of the camera is already in them.

## Matrices

- `viewToClip` is `GL.GetGPUProjectionMatrix(camera.projectionMatrix, false)`. The `false` means: not upside down. There is no jitter in it.
- `clipToPrevClip = prevViewProj * viewProj⁻¹`, and `prevClipToClip` is the inverse. After a cut both frames are the same, so there is no motion.
- NVIDIA's Streamline wants the matrices the other way around than Unity, so C# writes them transposed (`WriteTransposed`).

## Depth

- It is the depth from the graphics card, stored as `R32_SFloat`.
- Direct3D 12 uses reversed depth: 1 is near, 0 is far. FSR and DLSS get a flag for that.
- `cameraNear` and `cameraFar` are not swapped. AMD's code takes the smaller one as near anyway.

## Color

- The upscaler gets the picture before tone mapping, as `R16G16B16A16_SFloat`. It counts as HDR when the URP asset and the camera have HDR on.
- DLSS and FSR also get the exposure, as a texture with one pixel. It is 2 to the power of *Post Exposure*. Without it, DLSS makes bright thin things too thin.
- The result has 16 bits per color too. URP's own HDR format with 32 bits rounds down every time, blue by up to 3 %.
- After DLSS, FrameBoost sharpens with AMD's RCAS. FSR does that by itself.
- DLSS 5 wants sRGB values between 0 and 1. Brighter values get wrong colors. So `Squeeze` maps everything above 0.8 into the range from 0.8 to 1, and `LoadResult` undoes it. In that range the picture from before DLSS 5 slowly takes over, because DLSS 5 makes thin lamps darker.
- Frame Generation gets a copy of the back buffer from before the UI is drawn. This only works with 8 bits per color. On HDR monitors it runs without this copy.
- DLSS Frame Generation also gets a picture that says where the UI is. URP's UI is drawn a second time onto an empty texture for that. Where that texture is empty but the picture has changed anyway, something else has drawn there, for example IMGUI. That counts as UI too.

## Mip bias

With fewer pixels, Unity would take blurrier textures. The bias `log2(render / display) - 1` makes them sharp again. Both guides recommend this value.

## Rays

- All pictures of the rays are upside down, like Unity's. Distances are in meters.
- A lamp with the color L gives a white surface the color `L * cos`, without `1/π`. URP does the same.
- Characters: `SkinnedMeshRenderer.GetVertexBuffer` gives vertices in the space of the root bone, with its position and rotation, but without its scale. If the scale is negative, the vertices already have it, so the triangles have to be turned over. A mesh that only has blend shapes and no bones is in the space of `localToWorldMatrix`. We measured this in Unity 6000.7.1f1.
- DLSS Ray Reconstruction gets pictures with the top row first, like DLSS.
- FSR Ray Regeneration reads our pictures directly. For AMD they are upside down, so three things are different: the y row of the projection has a minus, the jitter is `(jx, +jy)`, and the motion vectors are `-mv` in both directions.
- Its linear depth is negative in front of the camera, as in Unity's view space. The sky gets twice the distance of the far plane.
- A ray that hits nothing has the length 65504. -1 means that there was no ray.
