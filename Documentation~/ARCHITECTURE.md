# Architecture

How the code is organized, and the reasons behind the parts that look odd. Signs and directions (jitter, motion vectors, matrices) are in [CONVENTIONS.md](CONVENTIONS.md).

- [Files](#files)
- [Startup](#startup)
- [Frame flow](#frame-flow)
- [C# and C++ interop](#c-and-c-interop)
- [Adding a setting](#adding-a-setting)
- [Swap chain](#swap-chain)
- [Config files](#config-files)
- [Third-party DLLs](#third-party-dlls)
- [Threading](#threading)
- [DLSS 5 on AMD](#dlss-5-on-amd)
- [Ray tracing](#ray-tracing)
- [Pitfalls](#pitfalls)

## Files

There are three parts: C# in `Runtime` and `Editor`, shaders in `Runtime/Resources/FrameBoost`, and a C++ plugin in `src~`.

**C#, `Runtime`**

| File | Purpose |
|---|---|
| `FrameBoost.cs` | settings, and `FrameBoostRuntime` with the public API |
| `FrameBoostCamera.cs` | camera component, passes the frame's textures to the plugin |
| `FrameBoostUpscaler.cs` | registers FrameBoost as a URP upscaler |
| `FrameBoostNative.cs` | P/Invoke declarations and structs for the C++ plugin |
| `FrameBoostRules.cs` | dependencies between settings. Used by the menu, the Inspector and the renderer |
| `FrameBoostMenu.cs`, `FrameBoostGui.cs` | the menu and its IMGUI controls |
| `FrameBoostPresets.cs` | menu presets |
| `FrameBoostMask.cs`, `FrameBoostMasks.cs` | mask component, and the code that renders all masks into textures |
| `FrameBoostMaterial.cs` | light inside materials |
| `RayTracing/FrameBoostRayTracing.cs` | render passes for ray tracing |
| `RayTracing/FrameBoostRayScene.cs` | acceleration structure: meshes, characters, materials, lights |
| `RayTracing/FrameBoostRayMaterial.cs` | converts materials for the hit shader |
| `RayTracing/FrameBoostRayTerrain.cs` | terrain, trees and grass |
| `RayTracing/FrameBoostRayEffects.cs` | particles, trails and lines |
| `RayTracing/FrameBoostRayCookies.cs` | light cookies |
| `RayTracing/FrameBoostSoftScene.cs`, `RayTracing/FrameBoostSoftRays.cs` | software BVH and compute shader tracing for WebGPU |
| `RayTracing/FrameBoostRayTracingFeature.cs` | renderer feature that only exists to keep shader variants in builds |

**Shaders, `Runtime/Resources/FrameBoost`** (glass is in `Runtime/Shaders`)

| File | Purpose |
|---|---|
| `FrameBoostBlit.shader` | copies between URP and the plugin, sharpening after DLSS |
| `FrameBoostMask.shader` | renders masks and the **Rays up to** distance |
| `RayTracing/FrameBoostRayPrograms.hlsl` | all ray generation shaders and lighting |
| `RayTracing/FrameBoostRays.raytrace` | entry point on Windows |
| `RayTracing/FrameBoostSoftRays.compute`, `RayTracing/FrameBoostSoftRays.hlsl` | entry point and BVH traversal on WebGPU |
| `RayTracing/FrameBoostSoftCopy.shader`, `RayTracing/FrameBoostSoftRead.compute` | texture and mesh copies for WebGPU |
| `RayTracing/FrameBoostRays.hlsl` | payload and shared code |
| `RayTracing/FrameBoostRayHit.shader` | hit shader, reads the material |
| `RayTracing/FrameBoostDenoise.compute` | denoiser |
| `RayTracing/FrameBoostRayCompose.shader` | writes the path traced result into URP's color target |
| `RayTracing/FrameBoostRayMix.shader` | restores URP's lighting where a mask turns an effect off |
| `FrameBoostGlass.shader`, `FrameBoostGlass.hlsl` | glass material |

**C#, `Editor`**

| File | Purpose |
|---|---|
| `FrameBoostSetup.cs` | Setup window |
| `FrameBoostCameraEditor.cs`, `FrameBoostMaskEditor.cs`, `FrameBoostMaterialEditor.cs` | Inspectors |
| `FrameBoostMaterialGUI.cs` | Inspector for `FrameBoostMaterial.shader` and `FrameBoostMaterialCoat.shader`. Both are copies of URP's Lit and Complex Lit and have to be copied again when URP changes. `FrameBoostMaterialShaderTests` fails if their properties no longer match |
| `FrameBoostMaterialMaker.cs` | creates a material from downloaded textures |
| `FrameBoostBuildHooks.cs`, `FrameBoostBuildSettings.cs` | pre-build checks, writes the config file into the build |
| `FrameBoostRayTracingBuild.cs` | protects ray tracing shader variants from stripping |
| `FrameBoostDlss5Amd.cs` | adds DLSS 5 for AMD to the build |

**C++, `src~/src`** (`GfxPluginFrameBoost.dll`, built with `src~/build.bat`)

| File | Purpose |
|---|---|
| `fb_plugin.cpp` | Unity entry points and exports |
| `fb_dxgi.cpp` | swap chain hook |
| `fb_sl.cpp` | NVIDIA: DLSS, Ray Reconstruction, Frame Generation, Reflex |
| `fb_ffx.cpp` | AMD: FSR, Frame Generation, Ray Regeneration |
| `fb_nr.cpp` | DLSS 5 |
| `fb_util.cpp` | logging, paths, config files, signature check |
| `fb.h` | structs shared with C# |
| `nvngx_bridge.cpp` | builds FrameBoost's own `nvngx.dll`, which loads `nvngx_dlssnr.dll` |

`src~/amd` contains the DLL that runs DLSS 5 on AMD cards.

## Startup

1. Unity loads `GfxPluginFrameBoost.dll` before it creates the graphics device. This requires "Load on startup" and the `GfxPlugin` name prefix.
2. In a build, the plugin loads the NVIDIA and AMD DLLs and hooks `CreateSwapChain`. In the Editor it only loads AMD's, because the Editor manages its own swap chains.
3. Unity creates its swap chain and ends up in the hook. The plugin tries DLSS Frame Generation, then FSR Frame Generation, then a regular swap chain.
4. `FrameBoostRuntime.Initialize` runs before the first scene loads. It reads the settings and adds three callbacks to Unity's PlayerLoop.

The swap chain is created only once, which is why changing the Frame Generation type needs a restart.

## Frame flow

| When | What happens |
|---|---|
| start of frame | `FB_BeginFrame`, where Reflex may sleep. C# collects new log lines |
| after scripts | sends the simulation end marker to Reflex |
| before a camera renders | `FrameBoostCamera` checks whether URP can upscale this camera and selects FrameBoost's upscaler |
| camera rendering | regular URP rendering at the lower resolution |
| URP's upscaler step | copies depth, motion vectors and color, runs DLSS or FSR, then DLSS 5 |
| after post-processing, before UI | Frame Generation only: keeps a copy of the image without UI |
| after the camera | restores URP's own upscaler so other cameras aren't affected |
| Present | Frame Generation inserts its frames |

Things to know before changing this:

- `UniversalRenderPipeline.SetUpscaler` is global, so it's set right before our camera renders and restored right after.
- URP sometimes skips its upscaler without a warning, for example when Post Processing is off, and would leave a small image on screen. `FrameBoostCamera.CanRun` checks for those cases.
- Without `FlushCommandBuffers` and `SyncWorkerThreads` in `fb_plugin.cpp`, the plugin's command list can execute before Unity's pending commands, and DLSS would read the previous frame.
- DLSS Frame Generation needs `GetCurrentBackBufferIndex` to be called every frame. Unity doesn't always do that, so the swap chain wrapper does.
- With Graphics Jobs, frame N+1 can begin before frame N is presented. Present therefore takes the oldest pending frame.
- FSR doesn't wait for the GPU when a context is destroyed. After a resize, `fb_ffx.cpp` keeps the old context alive until the GPU is done with it. Without that it can crash, typically on AMD cards only.

### Render events

Sent from C# with `IssuePluginEventAndData`:

| Number | Name | Purpose |
|---|---|---|
| `0x46420001` | BeginRender | start marker |
| `0x46420002` | EndRender | end marker, queues the frame for Present |
| `0x46420003` | Upscale | DLSS or FSR |
| `0x46420004` | FrameGeneration | passes the textures to Frame Generation |
| `0x46420005` | FrameGenerationOff | turns it off for this frame |
| `0x46420006` | Dlss5 | DLSS 5, after Upscale |
| `0x46420007` | Denoise | FSR Ray Regeneration |
| `0x46420008` | UiAlpha | UI mask for DLSS Frame Generation |

The plugin records its own command lists from a ring of 16. All textures are in the `COMMON` state before and after an event.

C# writes each frame's data into one of 16 slots and passes the pointer. That memory is never freed, since the render thread may still be reading it.

## C# and C++ interop

The structs are declared in both `src~/src/fb.h` and `Runtime/FrameBoostNative.cs`. Change them together and keep the field order.

| C++ | C# | Bytes | Contents |
|---|---|---|---|
| `Settings` | `NativeSettings` | 92 | settings |
| `Frame` | `NativeFrame` | 600 | textures, sizes, jitter and camera of one frame |
| `Denoise` | `NativeDenoise` | 296 | inputs for FSR Ray Regeneration |
| `Caps` | `NativeCaps` | 1044 | hardware support, versions, last error |

Sizes are checked by `static_assert` in `fb.h` and by the unit tests in C#.

`Frame.flags`: 1 = reset history, 2 = gameplay frame (not paused), 4 = reversed depth, 8 = generate frames.

## Adding a setting

1. Add a field to `FrameBoostSettings`, with a tooltip.
2. Add a row to the menu and to the table in the [guide](GUIDE.md#settings).
3. If it depends on another setting, add a rule to `FrameBoostRules`. A test compares the guide with the rules.

An effect that is off must not add a pass or allocate a texture.

## Swap chain

Unity gets a `SwapChainWrapper` (`fb_dxgi.cpp`) that forwards everything to the real swap chain and adds the following:

- `Present` sends the Reflex markers and toggles Frame Generation.
- DLSS Frame Generation is turned off before a resize, as NVIDIA's guide requires. Skipping this can crash the driver.
- It reports no waitable object when that object belongs to Streamline.

## Config files

| File | Written by | Contents |
|---|---|---|
| `<Game>_Data/Plugins/x86_64/FrameBoost.boot.cfg` | the build | `fg_provider` (0 off, 1 auto, 2 DLSS, 3 FSR), `streamline`, `ffx`, `allow_ota`, `verbose_log`, `project_id`, `engine_version` |
| `%LOCALAPPDATA%\FrameBoost\<game>.cfg` | the menu | same keys, overrides the build's file |
| `%LOCALAPPDATA%\FrameBoost\<game>.log` | the plugin | log |
| `%LOCALAPPDATA%\FrameBoost\dlss5_amd.txt` | DLSS 5 on AMD | its log |
| `Library/FrameBoost/dlss5-amd` | the build | network extracted from `nvngx_dlssnr.dll` |

NVIDIA normally assigns an application ID to each game. FrameBoost passes Unity's project ID instead, which Streamline accepts.

## Third-party DLLs

- They are always loaded from the plugin's folder by full path.
- `sl.interposer.dll` has to pass NVIDIA's signature check. AMD's files need a valid AMD signature.
- `nvngx_dlssnr.dll` is **not verified**. It only works if the calling DLL is named `nvngx.dll`, hence the name of the bridge. The bridge also patches `GetModuleFileNameW` in that DLL's import table.

## Threading

- The `FB_` functions run on the main thread, render events on the render thread.
- `Caps` and `Settings` are protected by `G().lock`, the queue from EndRender to Present by `G().presentLock`.
- `g_fgLock` in `fb_ffx.cpp` serializes FSR Frame Generation and Present, as AMD's documentation requires.

## DLSS 5 on AMD

NVIDIA's DLL only runs on NVIDIA cards. [DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD) runs the same network in Vulkan. This path hasn't been tested on an RX 9000 card.

- At build time, `FrameBoostDlss5Amd` extracts the network from `nvngx_dlssnr.dll`. Only versions 310.9.16 and 310.8.0 are accepted. If that fails, the build continues with a warning.
- At runtime, the first frame starts a worker thread that prepares the network. Until it's ready, frames pass through unchanged. It gives up after three failed attempts.
- Each frame is copied into textures shared between Direct3D 12 and Vulkan. If any step fails, the frame is shown without DLSS 5.

`dlssNrAmdState`: 0 = off, 1 = preparing, 2 = frame skipped, 3 = running. The preset and global tone settings have no effect on AMD.

## Ray tracing

Ray tracing is C# and HLSL on top of Unity's ray tracing API. The C++ plugin is only involved for the NVIDIA and AMD denoisers. With all effects off, no passes are added and no textures are allocated.

### Scene

URP's shaders can't be used as hit shaders, so `FrameBoostRayScene` builds its own acceleration structure from the same meshes, with converted copies of the materials. All copies use `FrameBoostRayHit.shader`, which only returns surface data. Lighting happens in the ray generation shaders in `FrameBoostRayPrograms.hlsl`, using URP's formulas.

- **Movement** is checked every frame. Other changes (a new mesh, a new material) are checked round-robin in scenes with more than 500 objects and can take up to 10 frames to show up.
- **Skinned meshes:** Unity returns the vertices relative to the root bone without its scale. `Place` builds the matching matrix and flips the winding for mirrored characters.
- **Other shaders:** `Twin` renders the material onto a quad and uses the resulting textures. Lit shaders use their `UniversalGBuffer` pass, all others the Meta pass that lightmapping uses. Unity strips Meta passes from builds, so those need an [extra step](RAY_TRACING.md#custom-shaders).
- **Terrain** is converted to a mesh with up to 1025x1025 vertices. Trees are instances of their prefab.
- **Particles, trails and lines** are baked to meshes every frame.

Instance mask bits: 1 = visible to the camera, 2 = casts shadows, 4 = secondary rays only, 8 = two-sided shadow, 16 = glass, 32 = glass with shadow, 64 = **Only For Rays**.

### Lighting

- **Lights:** primary hits evaluate up to 256 lights. After the first bounce, a ray picks 16 of them at random and weights them accordingly.
- **Emitters:** `AddGlow` keeps the bounding boxes of the 128 most important emissive objects. Bounce rays are randomly sent to one of them or in a BSDF direction, and `Aim` applies the weights for both. `Split` breaks up meshes with many separate lamps, such as string lights, into half-meter boxes. `GroupGlow` clusters 8 neighbors so that a ray tests the groups before the individual lamps.
- **Share of emitter samples:** up to half of the rays with FrameBoost's denoiser, a tenth with Ray Reconstruction and Ray Regeneration (`_FB_GlowMost`). Both show dark dots next to bright lights if the share is higher.
- **Indirect Multiplier** is applied once per path, as in Unity's path tracer. The last bounce reads the previous frame, which already includes direct light, so only the missing part is added.
- **Rough metal** loses energy with single-scattering GGX. `ManyBounces` compensates for it (Turquin 2019).
- **Normal maps** can point rays into the surface. `HitSurface` and `Outside` bend them back, otherwise bumpy metal gets dark edges.
- **Light inside:** each distinct combination of values gets an index from 1 to 31. Translucency needs no extra ray. For scattering, `AddInside` traces two short rays, one for the thickness and one for the entry point, with HDRP's Burley profile.
- **Glass** is detected by the `_Ior` property. Primary rays skip it. `CameraGlass` traces one reflected and one refracted ray, and `FocusedLight` traces rays from the sun through the glass and accumulates where they land.
- **Cracks:** some models have sub-pixel gaps that rays slip through even though URP fills them. If `Guides` misses where URP has drawn something, it retries right next to it.

ReSTIR was tried and removed. Compared with sampling the emitters directly it flickered more, cost about 16 % more time and didn't work well with Ray Reconstruction.

### Rules for the ray shaders

- Keep the number of `TraceRay` calls low, ideally one inside a loop. Each lighting call can increase compile time on AMD's driver.
- The set of material types in the acceleration structure must never change, see [Pitfalls](#pitfalls). A new keyword in `FrameBoostRayHit.shader` also has to be added to `s_kinds` in `FrameBoostRayScene`. A test checks this.
- Write each pixel of a texture only once per dispatch. With two writes, the first value can win.
- Windows and WebGPU share `FrameBoostRayPrograms.hlsl`. Check both if you change it.
- `FrameBoostRayScene` adds an empty second light when path tracing runs with 1 bounce, a sun and exactly one light. Don't remove it, see [Pitfalls](#pitfalls).
- Put new features behind a keyword (`FB_FINE`, `FB_MASK`, `FB_COOKIES`, `FB_GLASS`, `FB_COAT`, `FB_INSIDE`) so scenes that don't use them don't pay for them.

The ray payload is 32 bytes. Some fields hold more than one value, see `PackMore` and `PackCoat` in `FrameBoostRays.hlsl`.

### Passes

| Pass | When | What it does |
|---|---|---|
| Rays | after URP's depth pass | updates the scene, traces, denoises |
| Rays Publish | before lighting | passes shadows and ambient occlusion to URP |
| Rays Restore | before transparents | composites the path traced image, cleans up |

### URP integration

The effects are fed into URP through its own textures and keywords:

| Effect | URP texture | Keyword |
|---|---|---|
| Shadows | `_ScreenSpaceShadowmapTexture` | `_MAIN_LIGHT_SHADOWS_SCREEN` |
| Ambient occlusion | `_ScreenSpaceOcclusionTexture` | `_SCREEN_SPACE_OCCLUSION` |
| Bounce light | `irradianceTexture` | `_SCREEN_SPACE_IRRADIANCE` |
| Reflections | `ssrTexture` | `_SCREEN_SPACE_REFLECTION` |

The last two are internal in URP 17.7.0 and set through reflection. If a future URP version renames them, an error is logged and the other effects keep working.

The alpha channel of the reflections blends between ray traced (1) and URP's reflection probe (0). Surfaces too rough for their own reflection rays use the bounce light instead (`_BounceLight`).

Path tracing bypasses all of this and writes the final lighting to the color target.

URP strips shader variants for these keywords when it considers them unused. `FrameBoostRayTracingStripper` keeps them if the renderer has the **FrameBoost Ray Tracing** feature.

### Distance limit

`FrameBoostMask.shader` writes the **Rays up to** distance into the mask textures, so tracing, mixing and path tracing treat the far part like a mask. The denoiser is the exception. `Guides` marks far pixels as sky, which the denoiser skips anyway. Sampling the mask texture for every neighbor would cost 1.1 to 1.5 ms at 2560x1440 on an RTX 4090.

URP's own ambient occlusion, screen space reflections and Surface Cache still run for the full screen even if ray tracing replaces them. Its passes are full-screen and can't skip pixels by stencil or tile without modifying URP, and tracing only the gaps in screen space reflections leaves flickering seams. Turn off the URP effects you don't need in your volume.

### Denoiser

Shadows, diffuse and specular are filtered separately with albedo divided out, so textures stay sharp. `FrameBoostDenoise.compute` is based on [SVGF](https://research.nvidia.com/publication/2017-07_spatiotemporal-variance-guided-filtering-real-time-reconstruction-path-traced): temporal accumulation followed by an edge-aware blur in several steps.

- `Temporal` never rescales or clamps history toward the new frame, it only shortens it. Clamping loses energy from rare bright samples and leaves dark patches.
- History is 32 frames, up to 128 in noisy areas.
- Lighting changes are detected from the last 6 frames, both in the pixel's neighborhood and averaged over a 32x32 tile. The tile catches light that only arrives through a few samples.
- On thin edges such as leaves, history is searched in a 3x3 neighborhood, because jitter moves them every frame.
- `Blur` uses symmetric weights between pixel pairs, which conserves energy.
- `Calm` suppresses single bright outliers in the displayed image only. Feeding its result back would lose energy every frame.

When you change the denoiser, compare the brightness with the average of many unfiltered frames. A filter can look stable and still be too dark.

With DLSS, Ray Reconstruction replaces all of this. FSR Ray Regeneration runs through the `Denoise` event and falls back to this denoiser if it fails.

## Pitfalls

Problems that were hard to track down, and the code that prevents them. Check this table before you simplify something that looks unnecessary.

| Symptom | Cause | Handled by |
|---|---|---|
| AMD: ray traced shadows or bounce light missing, or glass looks opaque, after the scene changes | Unity rebuilds the ray tracing pipeline when a new material type appears, and AMD's driver confuses the old and new version | one hidden triangle per material type (`s_kinds` in `FrameBoostRayScene`), so the set never changes |
| AMD: crash with `0x887A0020` or minutes of compiling on first use of **Glass** | happens when a pipeline contains only some of the material types, exact cause unknown | the same hidden triangles |
| Characters in the wrong place or at the wrong scale for rays | Unity returns skinned vertices relative to the root bone, without its scale | `Place` |
| Smooth objects that rays can't hit have black reflections | `Reflections` wrote black for them | these pixels are flagged and keep URP's reflection |
| White dots in foliage, fences and thin cracks | the primary ray misses geometry that URP has drawn | `Guides` retries next to the pixel and ignores cutouts |
| RTX 4090: with path tracing, 1 bounce, a sun and exactly one light, that light goes out after a while | unknown, the shader inputs are correct | `UpdateLights` adds an empty second light |
| AMD: one light is missing and another is twice as bright, different after every start | `x / x` isn't exactly 1 in AMD's compiled shader, so a rounded light index could skip one | `DirectLight` only spreads the index when there are more lights than samples |
| Frame limit has no effect on AMD cards | the limit was passed to Reflex, which is NVIDIA only | `ReflexAvailable` checks the vendor |
| Dark dots next to bright lights with Ray Reconstruction | too many rays aimed at emitters, and the denoiser treats the rest as detail | lower `_FB_GlowMost` for the NVIDIA and AMD denoisers |
| Dark patches that don't go away | the denoiser darkened history but never brightened it | history is only shortened, never rescaled |
| Dark edges on bumpy metal | normal maps reflecting rays into the surface | `HitSurface`, `Outside` |
| False shadows on grass and leaves | geometric normal reconstructed from neighboring depth, which fails on thin objects | `Guides` stores the real geometric normal |
| Web: page runs out of memory in large scenes | rays need their own copy of all triangles | cap of 1.5 million triangles, with a Console warning |
| Web: memory grows with every camera change until the page crashes | on the web, the garbage collector doesn't free large managed arrays | large data is in `NativeArray`, and the next camera takes over the ray scene (`Keep` in `FrameBoostRayTracing`) |
| Web: error "'R8G8B8A8_SNorm' is not supported for Render usage", objects with custom shaders missing for rays | browsers can't render to this format | `FrameBoostRayMaterial` uses `R16G16B16A16_SFloat` there |
| Web: surfaces with custom shaders glow red for rays where the normal map tilts them | when drawing the material into textures, Unity sets `unity_SHAr` to 1 in browsers even though the property block sets it to 0 | `FrameBoostRayMaterial` also sets `unity_LightmapST` and `unity_DynamicLightmapST`, then it stays 0 |
| Windows: materials with custom shaders are black for rays if they're visible when the first camera starts rendering | URP only sets `urp_ZBins` later in its first frame, and Unity skips draws with a missing buffer | `Draw` in `FrameBoostRayMaterial` starts one frame later |
| Holes with the background color in tessellated surfaces while rays are on | `DispatchRays` with a camera sets `_WorldSpaceCameraPos` again, rounded differently than URP's value, so the color pass no longer matches the depth prepass | `DispatchRays` gets `null` as camera |
| Web platform in the Editor: `IndexOutOfRangeException`, objects missing for rays | higher float precision in the Editor put a triangle into a 13th SAH bin | `Bin` clamps to 0 to 11 |
| Path tracing slows down with many small lights | every ray tested up to 128 emitters | `GroupGlow` |
