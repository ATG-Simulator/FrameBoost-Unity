# Architecture

How FrameBoost is built and what happens in a frame. Orientation, jitter and motion vectors have their own page:
[CONVENTIONS.md](CONVENTIONS.md).

## 1. The parts

**C#, `Runtime`** (assembly `FrameBoost.Runtime`)

| File | What it does |
|---|---|
| `FrameBoost.cs` | `FrameBoostRuntime`: settings, what is available, and the hooks into Unity's PlayerLoop |
| `FrameBoostCamera.cs` | the work on the camera: chooses our upscaler in URP, texture copies, render events |
| `FrameBoostUpscaler.cs` | makes FrameBoost known to URP as an upscaler: render size, jitter, mip bias |
| `FrameBoostNative.cs` | the functions and structs of the native plugin |
| `FrameBoostMenu.cs`, `FrameBoostGui.cs` | the in-game menu (Shift+F10) and its IMGUI look |
| `RayTracing/FrameBoostRayTracing.cs` | ray tracing and path tracing: the passes, the denoiser, the way into URP's shaders (section 10) |
| `RayTracing/FrameBoostRayScene.cs` | the scene as the rays see it: meshes, characters, materials, lights |
| `RayTracing/FrameBoostRayMaterial.cs` | the twin of a material, and pictures of shaders that are not URP's own |
| `RayTracing/FrameBoostRayTerrain.cs` | terrain, painted trees and grass for the rays |
| `RayTracing/FrameBoostRayEffects.cs` | particles, trails and lines for the rays |
| `RayTracing/FrameBoostRayTracingFeature.cs` | a renderer feature that only keeps shader variants in builds |
| `FrameBoostPresets.cs` | named settings, stored in PlayerPrefs under `FrameBoost.Presets` |
| `Resources/FrameBoost/FrameBoostBlit.shader` | copies between URP's textures and the plugin's, prepares the picture for DLSS 5, sharpens after DLSS |
| `Resources/FrameBoost/RayTracing` | the ray shaders, the denoiser, and the shader that puts the path traced picture together |

**C#, `Editor`** (assembly `FrameBoost.Editor`)

| File | What it does |
|---|---|
| `FrameBoostSetup.cs` | the Setup window. It explains the `BiRP` branch when the project uses the Built-in Render Pipeline |
| `FrameBoostBuildHooks.cs` | checks before a build, writes `FrameBoost.boot.cfg` after it, and warns when Unity's start list in the build lacks the plugin |
| `FrameBoostBuildSettings.cs` | `ProjectSettings/FrameBoostBuildSettings.json` |
| `FrameBoostRayTracingBuild.cs` | keeps the shader variants for ray tracing (section 10) and switches the renderer feature on and off |
| `FrameBoostDlss5Amd.cs` | puts DLSS 5 for AMD cards into the build (section 9) |

**Native, `src~/src`** (`GfxPluginFrameBoost.dll`, C++17, built with `src~/build.bat`)

| File | What it does |
|---|---|
| `fb_plugin.cpp` | Unity's entry points, the exported C functions, render events and command lists |
| `fb_dxgi.cpp` | hooks into the DXGI factory, creates the swap chain and wraps it |
| `fb_sl.cpp` | NVIDIA Streamline 2.14.1: DLSS, DLAA, DLSS Ray Reconstruction, DLSS Frame Generation, Reflex. Also Streamline's own DLSS 5 slot, which an RTX 4090 does not support |
| `fb_ffx.cpp` | AMD's FFX API (SDK 2.3.0): FSR, FSR Frame Generation, FSR Ray Regeneration |
| `fb_nr.cpp` | DLSS 5: loads `nvngx.dll` or, on AMD cards, `FrameBoostNrAmd.dll` |
| `fb_util.cpp` | log, paths, config files, signature check |
| `fb.h` | shared declarations and the structs that C# mirrors |
| `fb_nr_abi.h`, `fb_nr_amd_abi.h` | the interfaces to the two DLSS 5 DLLs |
| `vtable_check.c`, `wintrust_compat.h` | compile-time check of the v-table slots; missing declarations for old MinGW headers |

**Two more DLLs for DLSS 5**

- `nvngx.dll` (`src~/src/nvngx_bridge.cpp`) is our own file and not NVIDIA's `nvngx.dll`. It loads `nvngx_dlssnr.dll` from its own folder and
  NVIDIA's NGX core from the driver, and runs NGX feature 18, one instance per pass. After a resize it releases the old instances and the
  old output 8 calls later.
- `FrameBoostNrAmd.dll` (`src~/amd/fb_nr_amd.cpp` and `src~/third_party/dlssnr-amd`, built with `src~/amd/build.sh`) runs the network in
  Vulkan on an AMD card (section 9).

The files from AMD and NVIDIA are in `Runtime/Plugins/x86_64`. NVIDIA's ten files may be deleted, FSR works without them. Only
`nvngx_dlssnr.dll` is not included. Unity puts all native plugins of a Windows x64 build into `<Game>_Data/Plugins/x86_64`, so in the game
they are all next to our plugin, wherever they were in the project.

## 2. Start-up

1. Unity loads `GfxPluginFrameBoost.dll` before it creates the D3D12 device, because the plugin is set to "Load on startup" and its name
   starts with `GfxPlugin`. `UnityPluginLoad` reads the config files (section 6).
   - In the Editor (the exe is called `Unity`) it then only loads AMD's DLLs. The Editor owns its swap chains, so there are no hooks and no
     Streamline.
   - In a game it loads Streamline if there is an NVIDIA card, then AMD's DLLs, and hooks `CreateSwapChain` and `CreateSwapChainForHwnd` in
     the DXGI factory's v-table.
2. Unity creates the device and sends `kUnityGfxDeviceEventInitialize`. The plugin gets `IUnityGraphicsD3D12v7`, configures its render
   events and reads the graphics card's name and vendor.
3. Unity creates its swap chain and ends up in our hook. Streamline gets the device (`slSetD3DDevice`) and says what the card supports. Then
   `CreateManagedSwapChain` tries, in this order:
   1. DLSS Frame Generation, if the card supports it and the setting is Auto or DLSS
   2. FSR Frame Generation, if AMD's DLLs are loaded and the setting is Auto or FSR
   3. a normal swap chain

   A swap chain that Streamline did not create is still passed through `slUpgradeInterface`, because Streamline has to see every Present. Unity
   gets the result inside a `SwapChainWrapper` (section 5).
4. `FrameBoostRuntime.Initialize` runs before the first scene. It loads the settings, checks `FB_GetApiVersion()` (9), and adds three entries
   to the PlayerLoop (section 3).

The swap chain is created once, so the kind of Frame Generation can't change while the game runs. The menu saves the new choice for the next
start.

## 3. A frame

| When | What |
|---|---|
| start of `Initialization` | `FB_BeginFrame`: Streamline frame token, Reflex sleep, simulation start marker. C# also fetches new log lines and the current state |
| start of `PostLateUpdate` | simulation end marker, then the `BeginRender` event |
| `RenderPipelineManager.beginCameraRendering` | `FrameBoostCamera` checks whether URP can upscale this camera, chooses our upscaler with `UniversalRenderPipeline.SetUpscaler`, asks for the render size and switches MSAA off |
| URP prepares the camera | it asks `FrameBoostUpscaler` for the render size, the jitter and the mip bias |
| the camera renders | Unity's own work, at the lower resolution |
| URP's upscaler step, before Motion Blur, Bloom and tone mapping | `FrameBoostCamera.Record`: depth, motion vectors and colour are copied, `Upscale` event, with DLSS 5 its picture and the `Dlss5` event, then the result goes back to URP |
| URP's `AfterRendering`, before the UI | only with Frame Generation: the back buffer is copied (hudless) and the `FrameGeneration` event is sent. For DLSS Frame Generation the UI is also drawn a second time onto an empty texture |
| `RenderPipelineManager.endCameraRendering` | URP's own upscaler and MSAA are put back, so other cameras are not affected |
| before `PresentAfterDraw`, only with DLSS Frame Generation | the opacity of the UI is calculated (`CONVENTIONS.md`, section 6) and the `UiAlpha` event is sent |
| before `PresentAfterDraw` | `FrameGenerationOff` if it was on and no camera used it in this frame, then `EndRender` |
| Present | `SwapChainWrapper`: DLSS Frame Generation options, present markers, and every 30th time a look at DLSS Frame Generation's state |

Why some of this is done the way it is:

- `SetUpscaler` is global in URP. That is why it is set for our camera only and put back. If someone chooses FrameBoost in the URP asset, cameras without
  `FrameBoostCamera` render at full size without jitter.
- URP skips its upscaler step without a message in some cases, for example with Post Processing off or with a camera stack. It would still render at the
  lower size then. `FrameBoostCamera.CanRun` checks for these cases first and stays off.
- A command list from a plugin can run before the commands that Unity has recorded but not submitted yet. The events are therefore configured with
  `kUnityD3D12EventConfigFlag_FlushCommandBuffers` and `SyncWorkerThreads` (`fb_plugin.cpp`). Without the two flags the upscaler reads the picture of the
  frame before, or an empty one.
- Before a Present, the wrapper calls `GetCurrentBackBufferIndex` if Unity did not. DLSS Frame Generation needs it every frame, and Unity
  6000.0.81f1 calls it about once per swap chain.
- The present markers use the oldest frame that `EndRender` has queued (`TakePresentFrame`), not the newest one. With Graphics Jobs the render
  thread can start frame N+1 before frame N is presented. With the wrong frame, DLSS Frame Generation finds no textures and generates nothing.
- With `verbose_log` the log has a "present stats" line every 120 frames, with the number of frames that reached the screen.

### Render events

They are sent with `IssuePluginEventAndData`.

| Id | Name | Data | What it does |
|---|---|---|---|
| `0x46420001` | BeginRender | frame index | render start marker |
| `0x46420002` | EndRender | frame index | render end marker, queues the frame for Present |
| `0x46420003` | Upscale | `Frame*` | DLSS or FSR |
| `0x46420004` | FrameGeneration | `Frame*` | gives depth, motion vectors and the hudless picture to DLSS or FSR Frame Generation |
| `0x46420005` | FrameGenerationOff | none | switches it off |
| `0x46420006` | Dlss5 | `Frame*` | DLSS 5, after Upscale. C# prepares its picture in between (`CONVENTIONS.md`, section 6). After DLSS first through Streamline's slot, and if that does not run, through `nvngx.dll`. After FSR always through `nvngx.dll`. AMD cards: section 9 |
| `0x46420007` | Denoise | `Denoise*` | FSR Ray Regeneration (section 10) |
| `0x46420008` | UiAlpha | `Frame*` | gives the opacity of the UI to DLSS Frame Generation |

The events with GPU work record a command list of our own (16 lists in turn) and submit it with `IUnityGraphicsD3D12v7::ExecuteCommandList`.
Every texture is declared as `COMMON` before and after, and Unity adds the barriers around it, like in its NativeRenderingPlugin sample. Before
a list is used again, the plugin waits for Unity's frame fence, for at most 2 seconds. After that it skips the work.

AMD's FFX API does not wait for the GPU when a context is destroyed. When the size or HDR changes, `fb_ffx.cpp` therefore keeps the old context
until Unity's fence says that the last frame with it is done (`ReplacedContexts`). Without this the game can crash on an AMD card, even if it runs
fine on NVIDIA.

With the D3D12 debug layer on, Unity 6000.7.1f1 reports "command allocator is being reset before previous executions have completed" (id 552) as
soon as a plugin uses `ExecuteCommandList`. The calls come from UnityPlayer.dll and the allocators are Unity's own. We saw no effect of it.

### The frame data

`FrameBoostCamera` writes the data of a frame into one of 16 `NativeFrame` slots in unmanaged memory and passes the pointer with the event. The
plugin copies the struct when the event runs. The main thread is only one or two frames ahead, so 16 are enough. The memory is never freed,
because an event on the render thread may still use it.

## 4. Between C# and C++

The structs are in `src~/src/fb.h` and `Runtime/FrameBoostNative.cs`. Change both together.

| C++ / C# | Size | Direction | Content |
|---|---|---|---|
| `Settings` / `NativeSettings` | 92 bytes | to the plugin, `FB_SetSettings` | upscaler, quality, sharpness, Frame Generation, Reflex, frame limit, HDR input, auto exposure, DLSS 5 |
| `Frame` / `NativeFrame` | 592 bytes | to the plugin, with the events | textures (`ID3D12Resource*`, also the exposure), sizes, jitter, motion vector scale, camera, 6 matrices, flags, the surfaces for DLSS Ray Reconstruction, the opacity of the UI |
| `Denoise` / `NativeDenoise` | 296 bytes | to the plugin, with the event | the rays and surfaces for FSR Ray Regeneration |
| `Caps` / `NativeCaps` | 1044 bytes | from the plugin, `FB_GetCaps` | what is loaded and supported, versions, result codes, swap chain, last error, DLSS 5 state |

`static_assert` in `fb.h` checks the sizes, the Edit Mode tests check them on the C# side, and `FB_GetCaps` refuses
a wrong `structSize`.

`Frame.flags`:

| Bit | Name | Meaning |
|---|---|---|
| 1 | `Reset` | the history is no longer valid: camera cut, new size, first frame |
| 2 | `Gameplay` | `FrameBoostRuntime.GameplayFrames`. No Frame Generation without it |
| 4 | `DepthInverted` | `SystemInfo.usesReversedZBuffer`, true on D3D12 |
| 8 | `GenerateFrames` | Frame Generation is on for this frame. The plugin reads it from here and not from the settings, because the main thread is ahead |

Exported functions: `FB_GetApiVersion`, `FB_GetRenderEventFunc`, `FB_GetCaps`, `FB_SetSettings`, `FB_GetRenderSize`, `FB_BeginFrame`,
`FB_EndSimulation`, `FB_PopLog`, `FB_SaveStartupConfig`, `FB_GetStartupConfig`, and Unity's `UnityPluginLoad` and `UnityPluginUnload`.

`FB_GetRenderSize` returns 1 when DLSS or FSR gave the size, and 2 when it used the fixed ratios 1, 1.5, 1.7, 2 and 3 (Native AA, Quality,
Balanced, Performance, Ultra Performance).

## 5. The swap chain wrapper

`SwapChainWrapper` (`fb_dxgi.cpp`) passes every call on to the real swap chain. It does something extra in these:

- `Present` and `Present1`: see section 3. Nothing extra for `DXGI_PRESENT_TEST`. On an FSR swap chain it also holds the Frame Generation lock.
- `ResizeBuffers`, `ResizeBuffers1`, `ResizeTarget` and `SetFullscreenState` switch DLSS Frame Generation off first, as NVIDIA's guide requires
  (ProgrammingGuideDLSS_G.md, 12.0). The next Present runs without it, the one after that switches it on again.
- `GetFrameLatencyWaitableObject` and the two frame latency functions: if the swap chain is Streamline's and Unity did not ask for the waitable
  object, it belongs to Streamline (12.1 in the same guide). The wrapper then answers `nullptr` and `DXGI_ERROR_INVALID_CALL`, like a normal swap
  chain without that flag.
- the last `Release` destroys FSR's contexts before the swap chain goes away.

## 6. Files

| File | Written by | Content |
|---|---|---|
| `<Game>_Data/Plugins/x86_64/FrameBoost.boot.cfg` | the build | `fg_provider` (0 off, 1 auto, 2 DLSS, 3 FSR), `streamline`, `ffx`, `allow_ota`, `verbose_log`, `project_id` (`PlayerSettings.productGUID`), `engine_version` |
| `%LOCALAPPDATA%\FrameBoost\<exe>.cfg` | the menu | the same keys without the last two. Read after `boot.cfg`, so it wins |
| `%LOCALAPPDATA%\FrameBoost\<exe>.log` | the plugin | the log. The last 512 lines also wait for C# (`FB_PopLog`) |
| `%LOCALAPPDATA%\FrameBoost\dlss5_amd.txt` | `FrameBoostNrAmd.dll` | the log of DLSS 5 on AMD cards, new at every start |
| `ProjectSettings/FrameBoostBuildSettings.json` | the Setup window | the defaults for `boot.cfg` |
| `Library/FrameBoost/dlss5-amd` | the build | the network from `nvngx_dlssnr.dll`. Made again when that file or the converter changes |
| PlayerPrefs `FrameBoost.Settings` | `FrameBoostRuntime.Apply()` | the settings as JSON |

We have no NVIDIA application id. Streamline accepts the project id, the engine type and the engine version instead. Its own logs also
go to `%LOCALAPPDATA%\FrameBoost`.

## 7. Loading other companies' DLLs

- All of them are loaded with the full path of the plugin folder.
- `sl.interposer.dll` has to pass NVIDIA's own check from `sl_security.h`. Streamline checks its other DLLs itself.
- AMD's DLLs need a valid signature from "Advanced Micro Devices". If one of them is there but fails, FSR is off. The denoiser file may be missing, only builds with ray tracing have it.
- `nvngx.dll` is loaded at the first DLSS 5 frame, and only if `nvngx_dlssnr.dll` is there.
- `nvngx_dlssnr.dll` is loaded **without a signature check**. It only starts when the DLL that calls it has `nvngx.dll` in its path. Our bridge has
  that name, and it replaces `GetModuleFileNameW` in the import table of `nvngx_dlssnr.dll`, nowhere else. It also loads `_nvngx.dll` from the
  NVIDIA driver.

## 8. Threads

| Code | Thread |
|---|---|
| `UnityPluginLoad` and the DXGI hooks | Unity's start-up thread |
| the `FB_` functions | main thread |
| render events | render thread |
| `SwapChainWrapper::Present`, `SL_OnPresent` | the thread that calls Present |

- `Caps` and `Settings` are guarded by `G().lock`, the log by its own lock, and the queue from `EndRender` to Present by `G().presentLock`.
- `g_fgLock` in `fb_ffx.cpp` keeps FSR Frame Generation and Present apart, as AMD asks in `frame-interpolation-api.md`, "Thread safety".
- The main thread creates Streamline's frame tokens, the render thread looks them up by frame index (`fb_sl.cpp`, 64 slots).

## 9. DLSS 5 on AMD RX 9000

Not tested on an RX 9000 card yet. [TESTING.md](TESTING.md) says what was tested instead.

`nvngx_dlssnr.dll` only runs on NVIDIA cards. On AMD cards FrameBoost runs the same neural network with
[DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD) (MIT), which has its own version of it in Vulkan.

In the build, `FrameBoostDlss5Amd` runs `dlssnr_extract_model.exe` once to read the network from `nvngx_dlssnr.dll`, and copies
`FrameBoostNrAmd.dll` and the folder `dlssnr-amd` next to the plugin. It does nothing when that file is not in the project or **DLSS 5 for AMD RX
9000** is off. The converter knows the networks of versions 310.9.16 and 310.8.0, compares every piece with the original and refuses any other. The
rest of the file may be changed. If something goes wrong here you get a warning, the build doesn't fail.

In the game:

1. On an AMD card with `FrameBoostNrAmd.dll` next to the plugin, `Caps::dlssNrAmdState` becomes 1. On other cards and in the Editor nothing is loaded.
2. The first frame with DLSS 5 on starts a worker thread. It opens a Vulkan device on the same card and prepares the network for this
   size, while the game shows the upscaler's picture. After three failed attempts DLSS 5 stays off until the next start.
3. In every frame, the picture and the motion vectors are copied into textures that D3D12 and Vulkan share, the network runs, and the result is
   copied back. Semaphores keep the order on the GPU, the CPU doesn't wait. Every pass has its own history.
4. All of this is recorded before anything is submitted. If a step fails, the frame keeps the upscaler's picture.

It has its own render event because Vulkan runs between two D3D12 submissions, and the upscaler's list has to be submitted before that.
`ExecuteCommandList` only hands the list to one of Unity's worker threads. The event is configured with
`kUnityD3D12GraphicsQueueAccess_Allow`, `FlushCommandBuffers` and `SyncWorkerThreads`, so when it runs, the list is on the queue and the plugin may
use the queue itself.

`dlssNrAmdState`: 0 = off (on AMD cards `dlssNrAmdText` has the reason), 1 = not started or preparing, 2 = this frame was skipped, 3 = running.

Intensity, style, structure, tone and passes work. The preset and global tone do nothing on AMD.

## 10. Ray tracing

Everything runs in C# and in shaders with Unity's own ray tracing functions. The native plugin is only needed for the two AI denoisers. With all effects off,
`FrameBoostCamera` has no `FrameBoostRayTracing` object, so there is no pass and no texture.

### The scene

URP's shaders have no code for rays. `FrameBoostRayScene` therefore puts every Mesh Renderer and Skinned Mesh Renderer into a
`RayTracingAccelerationStructure` of its own, with twins of the materials that use `FrameBoostRayHit.shader`. The twins get the values of the originals in every
frame, at most 64 materials per frame. A job finds the objects that moved, in every frame. In scenes with more than 500 objects, the rest (mesh, materials, on or
off, level of detail) is checked in turns, every object at least once in 10 frames. The hit shader only returns the surface. All light is calculated in `FrameBoostRays.raytrace`, with URP's formulas.

- Materials with other shaders: `Twin` draws the material once onto a square with the shader's Meta pass, which Unity's lightmapper uses for the same thing. Unlit shaders draw their
  normal pass. Unity removes all Meta passes from a build before any stripper is asked. It only keeps them for realtime lightmaps or URP's Surface Cache, that is why the
  README has a step for it.
- Terrain: the heights become a mesh with up to 1025 x 1025 points and the layers are mixed in the hit shader. Trees are instances of their prefab.
- Particles, trails and lines whose Ray Tracing Mode is not Off: Unity bakes them into meshes in every frame. They throw a shadow when their renderer and their material do.
- Instance masks: 1 is what the camera sees, 2 throws a shadow, 4 is only seen by the rays after the first one, 8 throws a shadow with both sides (**Cast Shadows: Two Sided**). The shadow rays for 8
  are a second trace, which only happens when there is such an object.
- Lights: what the camera sees gets the light of up to 256 lamps. After the first bounce a ray picks 16 of them at random and multiplies them, so the average stays right.

### The passes

Only for the camera with `FrameBoostCamera`:

| Pass | When | What |
|---|---|---|
| Rays | after URP's depth prepass, before the G-buffer | updates the scene, finds the surface of every pixel with a ray (`Guides`), traces the effects, removes the noise |
| Rays Publish | before the lights | gives shadows and ambient occlusion to URP |
| Rays Restore | before the transparent objects. With path tracing right after the opaque objects | puts the path traced picture in, and switches URP's inputs off again |

### The way into URP

The four effects use inputs that URP's shaders already have for its own screen space effects:

| Effect | URP's texture | Keyword |
|---|---|---|
| Shadows | `_ScreenSpaceShadowmapTexture` | `_MAIN_LIGHT_SHADOWS_SCREEN` |
| Ambient occlusion | `_ScreenSpaceOcclusionTexture` | `_SCREEN_SPACE_OCCLUSION` |
| Bounce light | `irradianceTexture` of `UniversalResourceData` | `_SCREEN_SPACE_IRRADIANCE`, set by URP |
| Reflections | `ssrTexture` of `UniversalResourceData` | `_SCREEN_SPACE_REFLECTION`, set by URP |

The last two properties are internal in URP 17.7.0, so their setters are called by reflection. If another version of URP does not have them, there is an error in the
Console, and the other effects still work.

Path tracing does not use them. It writes the light of the opaque objects into the camera's picture itself.

### Shader variants

A build of URP leaves these variants out when none of URP's own features needs them. `FrameBoostRayTracingStripper` keeps a variant when URP would keep
the same one without our keywords. It is only active when a renderer has the feature **FrameBoost Ray Tracing**, which Setup adds.

### Removing the noise

Shadows, diffuse light and reflections are cleaned separately and without the colour of the surface, so textures stay sharp.

- Our denoiser (`FrameBoostDenoise.compute`) adds up old frames where they show the same surface, and then blurs in several steps that stop at edges.
- With DLSS, `FrameBoostBlit.shader` hands the surfaces to Streamline's `sl.dlss_d`, which does the work of DLSS and of the denoiser in one step.
- FSR Ray Regeneration gets the `Denoise` event. Our textures have their first row at the bottom of the picture, so the projection matrix is turned around for
  AMD. If the call fails, the frame keeps the raw rays, and from the next one on our denoiser takes over. It is not tested on a card that can run it.
