# Conventions: orientation, jitter, motion vectors, matrices, depth, colour

A wrong sign here gives a picture that looks almost right, so this page lists what FrameBoost does and where it comes from. The conventions depend
on each other. Do not change one sign alone. What was checked on real hardware is in [TESTING.md](TESTING.md).

## 1. Orientation: the plugin's textures are top-down

- On Direct3D, Unity renders into render textures upside down, so that UV (0,0) is the bottom left on every platform (Unity manual,
  "Platform-specific rendering differences"). Row 0 of a render texture in memory is the **bottom** of the picture. The parameter
  `renderIntoTexture` of `GL.GetGPUProjectionMatrix` does the same: it negates the y row.
- The back buffer is not flipped. Row 0 is the top of the screen.
- DLSS-G and FSR Frame Generation work on the back buffer, and Streamline takes only one set of constants per frame (`slSetConstants`) for DLSS and
  DLSS-G. So the inputs of both must have the same orientation.

That is why every texture for the plugin (colour, depth, motion vectors, output, hudless) is stored top-down, like the back buffer.
`Runtime/Resources/FrameBoost/FrameBoostBlit.shader` does the flipping:

- The passes Color, Depth and Motion read the rendered part and write it flipped:
  `srcUV = float2(uv.x, 1 - uv.y) * _FB_RenderSize.xy * tex_TexelSize.xy`. With `_TexelSize` this works for textures of the full screen size and of
  the render size. Unity sets `_CameraDepthTexture_TexelSize` and `_CameraMotionVectorsTexture_TexelSize`, and Post Processing v2 uses them too
  (`TemporalAntialiasing.shader`, `MotionBlur.shader`). The samples are exactly on the texel centres, so filtering doesn't blur anything.
- The upscaled output is top-down as well. The last blit flips it back for Unity.
- The hudless picture is copied from the output without a flip, or from Unity's image with a flip when nothing is upscaled.

## 2. Jitter

- Halton(2,3) − 0.5 with `max(8, ceil(8 · (display/render)²))` phases, as the DLSS programming guide recommends. Unity's own DLSS and FSR2
  upscalers do the same.
- It is applied to Unity's projection matrix, not the GPU one: `projection = Translate(2·jx / renderW, 2·jy / renderH, 0) · projection`, like in
  ndepoel/FSR3Unity and in the TAA of Post Processing v2.
- `camera.nonJitteredProjectionMatrix` gets the projection without jitter, so that Unity's motion vectors have none. It is set again in
  `Camera.onPreCull`, after the `OnPreCull` of all components. Otherwise Post Processing v2 without TAA replaces it with the jittered matrix, and the
  picture shakes with every upscaler.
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

- Unity's `_CameraMotionVectorsTexture` has UV units, **current − previous**, with v pointing up (`Internal-MotionVectors.shader`).
- DLSS and FSR want previous − current in texels. Where pixels are needed, the plugin multiplies `mvScale` by the render size.
- In our top-down textures y grows downwards. With the row `r = (1 − v)·H`, `r_prev − r_cur = (v_cur − v_prev)·H = mv.y·H`, and
  `x_prev − x_cur = −mv.x·W`. So `mvScale = (−1, +1)`.
- As a check: in Unity's flipped layout (`r = v·H`) the same steps give `(−1, −1)`. That is what ndepoel/FSR3Unity uses
  (`MotionVectorScale = −renderSize`), and it reads Unity's textures directly.
- `motionVectorsJittered` is false and `cameraMotionIncluded` is true. The Built-in Render Pipeline renders the camera's motion for static objects when
  `DepthTextureMode.MotionVectors` is on.

## 4. Matrices

- `viewToClip = GL.GetGPUProjectionMatrix(nonJitteredProjection, false)`: reversed Z and no flip, to match the top-down textures.
- `clipToPrevClip = prevViewProj · viewProj⁻¹`, and `prevClipToClip` is the inverse. After a reset `prevViewProj` is the current `viewProj`, which
  means no motion.
- Streamline wants row-major matrices for row vectors (`sl_consts.h`). Unity's `Matrix4x4` is for column vectors, so C# writes the transpose
  (`WriteTransposed`).
- `clipToLensClip` is the identity, we have no lens distortion.
- `cameraPos`, `cameraUp`, `cameraRight` and `cameraFwd` are the camera transform's, in world space.

## 5. Depth

- It is the device depth from `_CameraDepthTexture`, stored as `R32_SFloat`.
- D3D12 uses reversed Z, so `DepthInverted` comes from `SystemInfo.usesReversedZBuffer`. FSR gets it as `FFX_UPSCALE_ENABLE_DEPTH_INVERTED` and
  `FFX_FRAMEGENERATION_ENABLE_DEPTH_INVERTED`, Streamline as `depthInverted`.
- `cameraNear` and `cameraFar` are not swapped. ndepoel/FSR3Unity does swap them for reversed Z, but for FSR 3.1 it makes no difference: AMD's code says
  "make sure it has no impact if near and far plane values are swapped" and takes the smaller and the larger one, the flag decides the order
  (`upscalers/fsr3/internal/ffx_fsr3upscaler.cpp` ≈ line 736, `ffx_fsr2.cpp` ≈ 722, `framegeneration/fsr3/internal/ffx_frameinterpolation.cpp` ≈ 821).
- FSR 4 is closed source. Its header describes `cameraNear` as "the distance to the near plane of the camera" (`ffx_upscale.h`).

## 6. Colour

- The upscaler gets `R16G16B16A16_SFloat` at render size. FrameBoost treats it as HDR when the camera allows HDR and has no `PostProcessLayer`, because
  Post Processing v2 has already done its tone mapping before our `OnRenderImage`. **Settings > Upscaler input** in the menu overrides this.
- DLSS 5 works on a copy of the upscaler's picture, `_dlss5`. It gives wrong colours for values above 1 (a strong red cast in the Artifact
  Bench). With HDR input, `Squeeze` in `FrameBoostBlit.shader` maps everything above 0.8 into 0.8 to 1 in that copy, and `Result` undoes it afterwards.
  Values up to 0.8 stay as they are. The upscaler gets the normal picture, because it averages thin lamps too dark when they are squeezed.
- DLSS 5 also dims thin lamps itself, so from 0.8 up `Result` takes more and more of the upscaler's picture.
- In a Linear project the copy has sRGB values. NVIDIA has not published what DLSS 5 wants, but with linear values it makes dark areas brighter and
  changes their colour.
- The output is `R16G16B16A16_SFloat` at screen size with `enableRandomWrite`, because the upscalers write to it as a UAV.
- The hudless picture is `R8G8B8A8_UNorm` at screen size. The DLSS-G guide wants the same size and colour space as the back buffer. In a Linear project
  the back buffer has sRGB values, so the copy is encoded with `LinearToGammaSpaceExact` from UnityCG. In a Gamma project it is a plain copy (plus `Result`,
  see above).
- It only exists for 8-bit back buffers (DXGI formats 28 R8G8B8A8 and 87 B8G8R8A8). With HDR back buffers (FP16, R10G10B10A2) Frame Generation runs
  without it.
- DLSS Frame Generation also gets a mask of the UI, `R8_UNorm` at screen size. The camera leaves the back buffer with alpha 0, and everything that is drawn
  after it writes its own alpha. Pixels with alpha 0 whose colour has changed count as UI, too. Afterwards the back buffer's alpha is 1 again, so that
  screenshots are not see-through. There is no mask when another image effect comes after FrameBoost, because that effect writes its own alpha.

## 7. Texture LOD (mip) bias

While upscaling, every loaded `Texture2D` with mips gets a bias of `log2(render / display) − 1`, as the DLSS programming guide (3.5) and AMD's FSR docs
recommend. New scenes get it too, and the original values come back when upscaling stops. The menu has a switch for it (Upscaling, Texture LOD bias).
