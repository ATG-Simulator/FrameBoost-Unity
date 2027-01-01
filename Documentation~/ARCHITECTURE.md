# Architecture

How the code is organized, and the reasons behind the parts that look odd. Signs and directions (jitter, motion vectors, matrices) are in [CONVENTIONS.md](CONVENTIONS.md).

- [Files](#files)
- [Startup](#startup)
- [Frame flow](#frame-flow)
- [C# and C++ interop](#c-and-c-interop)
- [Swap chain](#swap-chain)
- [Config files](#config-files)
- [Third-party DLLs](#third-party-dlls)
- [Threading](#threading)
- [DLSS 5 on AMD](#dlss-5-on-amd)

## Files

**C#, `Runtime`** (assembly `FrameBoost.Runtime`)

| File | Purpose |
|---|---|
| `FrameBoost.cs` | settings, and `FrameBoostRuntime` with the public API and the PlayerLoop callbacks |
| `FrameBoostCamera.cs` | per-camera work: smaller viewport, jitter, texture copies, render events |
| `FrameBoostNative.cs` | P/Invoke declarations and structs for the C++ plugin |
| `FrameBoostMenu.cs`, `FrameBoostGui.cs` | the menu and its IMGUI controls |
| `FrameBoostPresets.cs` | menu presets, stored in PlayerPrefs under `FrameBoost.Presets` |
| `Resources/FrameBoost/FrameBoostBlit.shader` | copies between the camera and the plugin, prepares the image for DLSS 5 |

**C#, `Editor`** (assembly `FrameBoost.Editor`)

| File | Purpose |
|---|---|
| `FrameBoostSetup.cs` | Setup window |
| `FrameBoostBuildHooks.cs`, `FrameBoostBuildSettings.cs` | pre-build checks, writes the config file into the build |
| `FrameBoostDlss5Amd.cs` | adds DLSS 5 for AMD to the build |

**C#, `PostProcessing`** (only compiled if `com.unity.postprocessing` is installed)

| File | Purpose |
|---|---|
| `FrameBoostEffect.cs` | the volume effect. Only an on/off switch, it renders nothing |
| `FrameBoostVolumes.cs` | adds or enables `FrameBoostCamera` while a volume with the effect reaches the camera, and disables it again |
| `FrameBoostPostProcessPanel.cs` | the in-game panel (Shift+F11). Edits runtime copies of the profiles |
| `FrameBoostEffectEditor.cs` | the effect's Inspector and the menu items |

**C++, `src~/src`** (`GfxPluginFrameBoost.dll`, C++17, built with `src~/build.bat`)

| File | Purpose |
|---|---|
| `fb_plugin.cpp` | Unity entry points, exports, render events, command lists |
| `fb_dxgi.cpp` | swap chain hook and wrapper |
| `fb_sl.cpp` | NVIDIA Streamline: DLSS, Frame Generation, Reflex |
| `fb_ffx.cpp` | AMD: FSR, Frame Generation. Uses the SDK 2.3.0 headers with the 2.4.0 DLLs |
| `fb_nr.cpp` | DLSS 5, loads one of the two DLLs below |
| `fb_util.cpp` | logging, paths, config files, signature check |
| `fb.h` | structs shared with C# |
| `fb_nr_abi.h`, `fb_nr_amd_abi.h` | interfaces to the DLSS 5 DLLs |
| `vtable_check.c`, `wintrust_compat.h` | build-time check of the v-table indices, and declarations missing in old MinGW headers |

Two more DLLs are only used for DLSS 5:

- `nvngx.dll` (`src~/src/nvngx_bridge.cpp`) is FrameBoost's own file, despite the name. It loads `nvngx_dlssnr.dll` and the NGX core from NVIDIA's driver, and runs NGX feature 18 with one instance per pass.
- `FrameBoostNrAmd.dll` (`src~/amd/fb_nr_amd.cpp` and `src~/third_party/dlssnr-amd`, built with `src~/amd/build.sh`) runs the network in Vulkan on AMD cards.

Unity copies all native plugins of a Windows build into `<Game>_Data/Plugins/x86_64`, so in a build they are next to each other no matter where they were in the project.

## Startup

1. Unity loads `GfxPluginFrameBoost.dll` before it creates the graphics device. This requires "Load on startup" and the `GfxPlugin` name prefix.
2. `UnityPluginLoad` reads the config files. In a build, the plugin loads the NVIDIA DLLs if there is an NVIDIA card, then AMD's, and hooks `CreateSwapChain` and `CreateSwapChainForHwnd`. In the Editor it only loads AMD's, because the Editor manages its own swap chains.
3. Unity creates the device and sends `kUnityGfxDeviceEventInitialize`. The plugin configures its render events and reads the card's name and vendor.
4. Unity creates its swap chain and ends up in the hook. `CreateManagedSwapChain` tries DLSS Frame Generation, then FSR Frame Generation, then a regular swap chain. If the swap chain isn't Streamline's own, it's still passed through `slUpgradeInterface`, because Streamline has to see every Present.
5. `FrameBoostRuntime.Initialize` runs before the first scene loads. It reads the settings, checks the API version and adds five callbacks to Unity's PlayerLoop.

The swap chain is created only once, which is why changing the Frame Generation type needs a restart.

## Frame flow

| When | What happens |
|---|---|
| start of `Initialization` | `FB_BeginFrame`, where Reflex may sleep. C# collects new log lines and the current state |
| start of `PostLateUpdate` | simulation end marker for Reflex, then `BeginRender` |
| before `FinishFrameRendering` | Post Processing v2 volumes turn `FrameBoostCamera` on or off. Then it prepares its camera: textures, mip bias, smaller `camera.rect`, jitter |
| `Camera.onPreCull` | sets the projection without jitter again |
| camera rendering | regular rendering at the lower resolution |
| `OnRenderImage` | copies depth, motion vectors and color, sends `Upscale` and `Dlss5`, draws the result to the screen. With Frame Generation it also makes the hudless copy and sends `FrameGeneration` |
| before `PlayerSendFrameComplete` | the UI has been drawn. DLSS Frame Generation only: builds the UI mask and sends `UiAlpha` |
| before `PresentAfterDraw` | `FrameGenerationOff` if no camera used it in this frame, then `EndRender` |
| Present | Frame Generation inserts its frames |

Things to know before changing this:

- The camera is prepared before any `OnPreCull`, so Post Processing v2 always sees the render size, whatever the order of the components. Cameras rendered from a script with `Camera.Render()` are prepared in `OnPreCull` instead.
- Without TAA, Post Processing v2 overwrites `nonJitteredProjectionMatrix` with the jittered matrix. The jitter then ends up in the motion vectors and the image shakes. `RepinNonJittered` restores it.
- On D3D12, the plugin's command lists run before commands that Unity has recorded but not submitted yet. Unity doesn't document this. That's the reason for `GL.Flush()` before `Upscale`, and again after the hudless copy. Without the second one the texture is still in `RENDER_TARGET` when Frame Generation expects `COMMON`.
- DLSS Frame Generation needs `GetCurrentBackBufferIndex` to be called every frame. Unity doesn't always do that, so the swap chain wrapper does.
- With Graphics Jobs, frame N+1 can begin before frame N is presented. Present therefore takes the oldest pending frame (`TakePresentFrame`). With the wrong one, DLSS finds no textures and generates nothing.
- FSR doesn't wait for the GPU when a context is destroyed. After a resize, `fb_ffx.cpp` keeps the old context alive until the GPU is done with it (`ReplacedContexts`). Without that it can crash, typically on AMD cards only.
- With the D3D12 debug layer on, Unity 6000.7.1f1 reports "command allocator is being reset before previous executions have completed" (id 552) as soon as any plugin uses `ExecuteCommandList`. The allocators are Unity's own, and no side effects are known.

With `verbose_log` on, the log has a "present stats" line every 120 frames with the number of frames that reached the screen.

### Render events

Sent from C# with `IssuePluginEventAndData`:

| Number | Name | Data | Purpose |
|---|---|---|---|
| `0x46420001` | BeginRender | frame index | start marker |
| `0x46420002` | EndRender | frame index | end marker, queues the frame for Present |
| `0x46420003` | Upscale | `Frame*` | DLSS or FSR |
| `0x46420004` | FrameGeneration | `Frame*` | passes the textures to Frame Generation |
| `0x46420005` | FrameGenerationOff | none | turns it off for this frame |
| `0x46420006` | Dlss5 | `Frame*` | DLSS 5, after Upscale |
| `0x46420007` | UiAlpha | `Frame*` | UI mask for DLSS Frame Generation |

The plugin records its own command lists from a ring of 12 and submits them with `IUnityGraphicsD3D12v7::ExecuteCommandList`. All textures are in the `COMMON` state before and after an event, and Unity adds the barriers around it. Before a list is reused, the plugin waits up to 2 seconds for Unity's frame fence. If that isn't enough, it skips the frame.

C# writes each frame's data into one of 16 slots and passes the pointer. The plugin copies the struct when the event runs. That memory is never freed, since the render thread may still be reading it.

## C# and C++ interop

The structs are declared in both `src~/src/fb.h` and `Runtime/FrameBoostNative.cs`. Change them together and keep the field order.

| C++ | C# | Bytes | Contents |
|---|---|---|---|
| `Settings` | `NativeSettings` | 92 | settings |
| `Frame` | `NativeFrame` | 440 | textures, sizes, jitter, camera, upscaler and quality of one frame |
| `Caps` | `NativeCaps` | 948 | hardware support, versions, result codes, last error |

Sizes are checked by `static_assert` in `fb.h` and by the unit tests in C#. `FB_GetCaps` also rejects a wrong `structSize`.

If a struct or an exported function changes, increment the API version in `FB_GetApiVersion` and in `FrameBoostNative.ApiVersion`.

`Frame.flags`: 1 = reset history, 2 = gameplay frame (not paused), 4 = reversed depth, 8 = generate frames.

The render thread can be a frame behind, so everything that belongs to one frame is in `Frame` and isn't read from the settings. That includes the upscaler and the quality. DLSS rejects an image that doesn't have the size of its current mode (error `0xbad00005`).

`FB_GetRenderSize` returns 1 if the size is from DLSS or FSR, and 2 if it used its own ratios: 1, 1.5, 1.7, 2 and 3, from Native AA to Ultra Performance.

## Swap chain

Unity gets a `SwapChainWrapper` (`fb_dxgi.cpp`) that forwards everything to the real swap chain and adds the following:

- `Present` sends the Reflex markers and toggles Frame Generation. With FSR it also holds the Frame Generation lock.
- DLSS Frame Generation is turned off before a resize, as NVIDIA's guide requires (ProgrammingGuideDLSS_G.md, 12.0). The next Present runs without it, and the one after that turns it back on.
- It reports no waitable object when that object belongs to Streamline (12.1 in the same guide).
- The last `Release` destroys FSR's contexts before the swap chain.

## Config files

| File | Written by | Contents |
|---|---|---|
| `<Game>_Data/Plugins/x86_64/FrameBoost.boot.cfg` | the build | `fg_provider` (0 off, 1 auto, 2 DLSS, 3 FSR), `streamline`, `ffx`, `allow_ota`, `verbose_log`, `project_id`, `engine_version` |
| `%LOCALAPPDATA%\FrameBoost\<game>.cfg` | the menu | same keys without the last two, overrides the build's file |
| `%LOCALAPPDATA%\FrameBoost\<game>.log` | the plugin | log. Streamline's own logs are in the same folder |
| `%LOCALAPPDATA%\FrameBoost\dlss5_amd.txt` | DLSS 5 on AMD | its log |
| `ProjectSettings/FrameBoostBuildSettings.json` | Setup | defaults for `FrameBoost.boot.cfg` |
| `Library/FrameBoost/dlss5-amd` | the build | network extracted from `nvngx_dlssnr.dll` |

NVIDIA normally assigns an application ID to each game. FrameBoost passes Unity's project ID instead, which Streamline accepts.

## Third-party DLLs

- They are always loaded from the plugin's folder by full path.
- `sl.interposer.dll` has to pass NVIDIA's signature check, and Streamline checks its other DLLs itself. AMD's files need a valid AMD signature. If one of them fails, FSR is off.
- `nvngx_dlssnr.dll` is **not verified**. It only works if the calling DLL is named `nvngx.dll`, hence the name of the bridge. The bridge also patches `GetModuleFileNameW` in that DLL's import table.

## Threading

- The `FB_` functions run on the main thread, render events on the render thread.
- `Caps` and `Settings` are protected by `G().lock`, the queue from EndRender to Present by `G().presentLock`. The log has its own lock.
- `g_fgLock` in `fb_ffx.cpp` serializes FSR Frame Generation and Present, as AMD's documentation requires.
- The main thread creates Streamline's frame tokens, and the render thread looks them up by frame index.

## DLSS 5 on AMD

NVIDIA's DLL only runs on NVIDIA cards. [DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD) runs the same network in Vulkan. This path hasn't been tested on an RX 9000 card.

- At build time, `FrameBoostDlss5Amd` extracts the network from `nvngx_dlssnr.dll`. Only the networks of versions 310.9.16 and 310.8.0 are accepted, the rest of the file may differ. If that fails, the build continues with a warning.
- At runtime, the first frame starts a worker thread that prepares the network. Until it's ready, frames pass through unchanged. It gives up after three failed attempts.
- Each frame is copied into textures shared between Direct3D 12 and Vulkan. Semaphores keep the order on the GPU, so the CPU doesn't wait. If any step fails, the frame is shown without DLSS 5.

DLSS 5 has its own render event because Vulkan runs between two D3D12 submissions, and the upscaler's command list has to be submitted before that. The event uses `kUnityD3D12GraphicsQueueAccess_Allow`, `FlushCommandBuffers` and `SyncWorkerThreads`, which allows the plugin to use the queue directly.

`dlssNrAmdState`: 0 = off, 1 = preparing, 2 = frame skipped, 3 = running. The preset and global tone settings have no effect on AMD.
