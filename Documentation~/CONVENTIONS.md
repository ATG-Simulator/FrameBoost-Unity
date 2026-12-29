# Conventions: orientation, jitter, motion vectors, matrices, depth, colour

A wrong sign here gives a picture that looks almost right, so this page lists what FrameBoost does and where it comes from. The conventions depend
on each other. Do not change one sign alone. What was checked on real hardware is in [TESTING.md](TESTING.md).

## 1. Orientation: the plugin's textures are top-down

- On Direct3D, Unity renders into render textures upside down, so that UV (0,0) is the bottom left on every platform (Unity manual,
  "Platform-specific rendering differences"). Row 0 of a render texture in memory is the **bottom** of the picture. URP's textures are like that too.
- The back buffer is not flipped. Row 0 is the top of the screen.
- DLSS-G and FSR Frame Generation work on the back buffer, and Streamline takes only one set of constants per frame (`slSetConstants`) for DLSS and
  DLSS-G. So the inputs of both must have the same orientation.

That is why every texture for the plugin (colour, depth, motion vectors, output, hudless) is stored top-down, like the back buffer. The one exception is
FSR Ray Regeneration (section 8).
`Runtime/Resources/FrameBoost/FrameBoostBlit.shader` does the flipping:

- The pass Inputs reads colour, depth and motion vectors texel by texel (`LOAD_TEXTURE2D`) and writes them with the rows turned around (`Flipped`).
- The upscaled output is top-down as well. The pass Result turns it back for URP.
- The hudless picture is a copy of the back buffer, which is top-down already.

## 2. Jitter

- Halton(2,3) − 0.5 with `max(16, ceil(8 · (display/render)²))` steps. `8 · scale²` is in the DLSS and in the FSR guide, and the DLSS guide asks for at
  least 16. Native AA is better with 16 than with 8, for DLSS and for FSR.
- `FrameBoostUpscaler.CalculateJitter` gives it to URP, which applies it: `projection = Translate(2·jx / renderW, 2·jy / renderH, 0) · projection`
  (`TemporalAA.cs`, `UniversalCameraData.cs`).
- URP's motion vectors have no jitter in them (`UpscalerPostProcessPass.cs`: `jitteredMotionVectors = false`).
- The plugin gets `(jx, −jy)`.

Where the minus comes from:

1. AMD defines the jitter in pixels through the NDC offset `(+2·jx/w, −2·jy/h)` for a normal top-down D3D target
   (`Kits/FidelityFX/docs/techniques/super-resolution-upscaler.md`).
2. The GPU projection that fits our top-down textures is `GL.GetGPUProjectionMatrix(proj, false)`, without the y flip. So Unity's clip space offset
   `+2·jy/h` is also the NDC offset.
3. `+2·jy_unity/h = −2·jy_fsr/h` gives `jy_fsr = −jy_unity`. x stays the same.
4. DLSS uses the same convention as FSR. OptiScaler runs FSR with the inputs of DLSS and passes the jitter on unchanged.

As a check: FSR3Unity reads Unity's flipped render textures directly and passes the jitter unchanged. With `renderIntoTexture = true` the NDC offset
becomes `−2·jy/h`, so the same steps give `jy_fsr = jy_unity`. Unity's own DLSS code (`DLSSIUpscaler.cs`) passes
`invertYAxis = SystemInfo.graphicsUVStartsAtTop` to a closed native module, and we can't see what that does.

## 3. Motion vectors

- URP's motion vectors have UV units, **current − previous**, with v pointing up (`CameraMotionVectors.shader`).
- DLSS and FSR want previous − current in texels. Where pixels are needed, the plugin multiplies `mvScale` by the render size.
- In our top-down textures y grows downwards. With the row `r = (1 − v)·H`, `r_prev − r_cur = (v_cur − v_prev)·H = mv.y·H`, and
  `x_prev − x_cur = −mv.x·W`. So `mvScale = (−1, +1)`.
- As a check: in Unity's flipped layout (`r = v·H`) the same steps give `(−1, −1)`. That is what ndepoel/FSR3Unity uses
  (`MotionVectorScale = −renderSize`), and it reads Unity's textures directly.
- `motionVectorsJittered` is false and `cameraMotionIncluded` is true. URP draws the camera's motion for static objects too.

## 4. Matrices

- `viewToClip = GL.GetGPUProjectionMatrix(camera.projectionMatrix, false)` (URP does not write its jitter into the camera): reversed Z and no flip, to match the top-down textures.
- `clipToPrevClip = prevViewProj · viewProj⁻¹`, and `prevClipToClip` is the inverse. After a reset `prevViewProj` is the current `viewProj`, which
  means no motion.
- Streamline wants row-major matrices for row vectors (`sl_consts.h`). Unity's `Matrix4x4` is for column vectors, so C# writes the transpose
  (`WriteTransposed`).
- `clipToLensClip` is the identity, we have no lens distortion.
- `cameraPos`, `cameraUp`, `cameraRight` and `cameraFwd` are the camera transform's, in world space.

## 5. Depth

- It is the device depth that URP hands to its upscaler (`UpscalingIO.cameraDepth`), stored as `R32_SFloat`.
- D3D12 uses reversed Z, so `DepthInverted` comes from `SystemInfo.usesReversedZBuffer`. FSR gets it as `FFX_UPSCALE_ENABLE_DEPTH_INVERTED` and
  `FFX_FRAMEGENERATION_ENABLE_DEPTH_INVERTED`, Streamline as `depthInverted`.
- `cameraNear` and `cameraFar` are not swapped. ndepoel/FSR3Unity does swap them for reversed Z, but for FSR 3.1 it makes no difference: AMD's code says
  "make sure it has no impact if near and far plane values are swapped" and takes the smaller and the larger one, the flag decides the order
  (`upscalers/fsr3/internal/ffx_fsr3upscaler.cpp` ≈ line 736, `ffx_fsr2.cpp` ≈ 722, `framegeneration/fsr3/internal/ffx_frameinterpolation.cpp` ≈ 821).
- FSR 4 is closed source. Its header describes `cameraNear` as "the distance to the near plane of the camera" (`ffx_upscale.h`).

## 6. Colour

- The upscaler gets `R16G16B16A16_SFloat` at render size, before tone mapping. FrameBoost treats it as HDR when the URP asset and the camera allow HDR.
  **Settings > Upscaler input** in the menu overrides this.
- DLSS and FSR get the **exposure** as a 1x1 texture: the number that URP's tone mapper multiplies the picture with, 2 to the power of *Post Exposure*
  (`UberPostProcessPass.cs`). Both guides ask for it. Without it DLSS makes bright things on a dark background too thin.
- The result goes back to URP as `R16G16B16A16_SFloat`. URP's own 32-bit HDR format (`B10G11R11`) rounds down at every write, blue by up to 3 %.
- After DLSS the picture is sharpened with AMD's RCAS (from the file that URP ships). It works on the colour times the exposure, like in FSR 3.1. One thing
  is different: AMD's fast reciprocal makes flat areas 0.3 % darker, ours is exact. FSR sharpens itself.
- DLSS 5 gives wrong colours for values above 1 (a strong red cast in the Artifact Bench). With HDR input, `FrameBoostBlit.shader` multiplies
  the upscaled picture with the exposure and maps everything above 0.8 into 0.8 to 1 (`Squeeze`) before DLSS 5, and undoes it afterwards (`LoadResult`).
  Values up to 0.8 stay as they are. This happens after the upscaler: before it, thin lamps would be averaged in the wrong range and lose their light. DLSS 5
  also dims thin lamps itself, so from 0.8 to 1 the picture from before DLSS 5 gradually takes over.
  LDR input doesn't need this.
- DLSS 5 gets sRGB values (`LinearToSRGB`), also with LDR input. NVIDIA has published nothing about it, but with linear values dark areas get up to 11 %
  brighter and grass turns bluish. With sRGB the colours stay close to the original.
- The output is `R16G16B16A16_SFloat` at screen size with `enableRandomWrite`, because the upscalers write to it as a UAV.
- The hudless picture is `R8G8B8A8_UNorm` at screen size, an exact copy of the back buffer after URP's last pass and before the UI. So it has the same size,
  colour space and post-processing, as the DLSS-G guide wants.
- It only exists for 8-bit back buffers (DXGI formats 28 R8G8B8A8 and 87 B8G8R8A8). With HDR back buffers (FP16, R10G10B10A2) Frame Generation runs
  without it.
- The opacity of the UI for DLSS Frame Generation is `R8_UNorm` at screen size, 0 where there is no UI. URP's overlay UI (Canvas, UI Toolkit) is drawn onto an empty
  texture, and its alpha is taken. Where that is 0, but the finished picture differs from the hudless one by more than 1.5 of 255, something else has drawn there, for
  example IMGUI. That counts as solid. With it, Streamline calculates the UI and the scene behind it apart from each other (`enableUserInterfaceRecomposition`).

## 7. Texture LOD (mip) bias

While upscaling, textures get a bias of `log2(render / display) − 1`, as the DLSS programming guide (3.5) and AMD's FSR docs recommend.
`FrameBoostUpscaler.CalculateMipBias` returns it and URP applies it. The menu has a switch for it (Upscaling, Texture LOD bias).

## 8. Ray tracing

- The ray tracing textures are in URP's layout: row 0 is the bottom of the picture. Distances are in world units. A light with colour L gives a white surface
  the colour L · cos, without 1/π, as in URP.
- DLSS Ray Reconstruction gets top-down copies like DLSS: diffuse and specular albedo, world normal with roughness, and the length of the reflected ray.
- FSR Ray Regeneration reads our textures directly. For AMD the first row is the top, so its picture is upside down, and three things are adapted (`ffx_denoiser.h`,
  `denoising.md` in AMD's SDK):
  - the y row of the projection matrix is negated
  - the jitter is `(jx, +jy)`, not `(jx, −jy)` as for the upscalers
  - the motion vectors are `−mv` in both directions, and z is the change of the depth
- Its linear depth is z in Unity's view space, so it is negative in front of the camera. The sky gets twice the far plane, which AMD's code leaves alone.
- Normals are packed as in AMD's sample (`common.hlsl`). The formula in AMD's guide loses normals that point exactly along −z.
- The length of a ray that hits nothing is 65504, and −1 means that no ray was traced.
