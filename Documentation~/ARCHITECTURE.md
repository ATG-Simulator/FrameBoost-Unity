# Architecture

How FrameBoost is built and what happens in a frame. Orientation, jitter and motion vectors have their own page:
[CONVENTIONS.md](CONVENTIONS.md).

## 1. The parts

**C#, `Runtime`** (assembly `FrameBoost.Runtime`)

| File | What it does |
|---|---|
| `FrameBoost.cs` | `FrameBoostRuntime`: settings, what is available, and the hooks into Unity's PlayerLoop |
| `FrameBoostCamera.cs` | the work on the camera: smaller viewport, jitter, texture copies, render events |
| `FrameBoostNative.cs` | the functions and structs of the native plugin |
| `FrameBoostMenu.cs`, `FrameBoostGui.cs` | the in-game menu (Shift+F10) and its IMGUI look |
| `FrameBoostPresets.cs` | named settings, stored in PlayerPrefs under `FrameBoost.Presets` |
| `Resources/FrameBoost/FrameBoostBlit.shader` | copies Unity's textures into the ones the plugin reads, prepares the picture for DLSS 5 |

**C#, `Editor`** (assembly `FrameBoost.Editor`)

| File | What it does |
|---|---|
| `FrameBoostSetup.cs` | the Setup window |
| `FrameBoostBuildHooks.cs` | checks before a build, writes `FrameBoost.boot.cfg` after it |
| `FrameBoostBuildSettings.cs` | `ProjectSettings/FrameBoostBuildSettings.json` |
| `FrameBoostDlss5Amd.cs` | puts DLSS 5 for AMD cards into the build (section 9) |

**C#, `PostProcessing`** (only compiled when `com.unity.postprocessing` is installed)

| File | What it does |
|---|---|
| `FrameBoostEffect.cs` | the volume effect. It is only the on/off switch and draws nothing |
| `FrameBoostVolumes.cs` | adds or enables `FrameBoostCamera` on a camera while a volume with the effect reaches it, and disables it again |
| `FrameBoostPostProcessPanel.cs` | the panel (Shift+F11). It edits runtime copies of the profiles. Its FrameBoost row changes the same settings as the menu |
| `FrameBoostEffectEditor.cs` | the effect's inspector and the menu items |

**Native, `src~/src`** (`GfxPluginFrameBoost.dll`, C++17, built with `src~/build.bat`)

| File | What it does |
|---|---|
| `fb_plugin.cpp` | Unity's entry points, the exported C functions, render events and command lists |
| `fb_dxgi.cpp` | hooks into the DXGI factory, creates the swap chain and wraps it |
| `fb_sl.cpp` | NVIDIA Streamline 2.14.1: DLSS, DLAA, DLSS Frame Generation, Reflex. Also Streamline's own DLSS 5 slot, which an RTX 4090 does not support |
| `fb_ffx.cpp` | AMD's FFX API (DLLs from SDK 2.4.0, headers from 2.3.0): FSR and FSR Frame Generation |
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

The files from AMD and NVIDIA are in `Runtime/Plugins/x86_64`. NVIDIA's eight files may be deleted, FSR works without them. Only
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
4. `FrameBoostRuntime.Initialize` runs before the first scene. It loads the settings, checks `FB_GetApiVersion()` (7), and adds five entries
   to the PlayerLoop (section 3).

The swap chain is created once, so the kind of Frame Generation can't change while the game runs. The menu saves the new choice for the next
start.

## 3. A frame

| When | What |
|---|---|
| start of `Initialization` | `FB_BeginFrame`: Streamline frame token, Reflex sleep, simulation start marker. C# also fetches new log lines and the current state |
| start of `PostLateUpdate` | simulation end marker, then the `BeginRender` event |
| before `FinishFrameRendering` | the Post Processing stack switches `FrameBoostCamera` on or off. Then `FrameBoostCamera` prepares its camera: textures, mip bias, smaller `camera.rect`, jitter |
| `Camera.onPreCull` | the unjittered projection is set again (see below) |
| the camera renders | Unity's own work, at the lower resolution |
| `OnRenderImage` | depth, motion vectors and colour are copied, `Upscale` event, result to the back buffer. With Frame Generation also the hudless copy and the `FrameGeneration` event. If the card can do DLSS Frame Generation, the back buffer's alpha is set to 0 |
| before `PlayerSendFrameComplete` | the UI is drawn. With DLSS Frame Generation its alpha becomes the UI mask, the back buffer's alpha goes back to 1, then the `UiAlpha` event |
| before `PresentAfterDraw` | `FrameGenerationOff` if it was on and no camera used it in this frame, then `EndRender` |
| Present | `SwapChainWrapper`: DLSS Frame Generation options, present markers, and every 30th time a look at DLSS Frame Generation's state |

Why some of this is done the way it is:

- The camera is prepared before any `OnPreCull`, so a `PostProcessLayer` uses the render size for its effects, whatever the order of the
  components. Cameras that are rendered by hand do the same in their own `OnPreCull`.
- Post Processing v2 without TAA overwrites `nonJitteredProjectionMatrix` with the jittered matrix. The jitter would then be in Unity's motion
  vectors and the picture would shake. `FrameBoostCamera.RepinNonJittered` puts the right one back.
- On D3D12, a command list from a plugin runs before the commands that Unity has recorded but not submitted yet (Unity doesn't document this).
  That is why `GL.Flush()` comes before the `Upscale` event, and again between the hudless copy and the `FrameGeneration` event.
  Without the second one the hudless texture is still in `RENDER_TARGET` when Frame Generation expects `COMMON`.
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
| `0x46420006` | Dlss5 | `Frame*` | DLSS 5 on a copy of the upscaler's picture, after Upscale: after DLSS first through Streamline's slot, and if that does not run, through `nvngx.dll`. After FSR always through `nvngx.dll`. On AMD cards see section 9 |
| `0x46420007` | UiAlpha | `Frame*` | hands over the UI mask for DLSS Frame Generation |

The events with GPU work record a command list of our own (12 lists in turn) and submit it with `IUnityGraphicsD3D12v7::ExecuteCommandList`.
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
| `Frame` / `NativeFrame` | 440 bytes | to the plugin, with the events | textures (`ID3D12Resource*`), sizes, jitter, motion vector scale, camera, 4 matrices, flags, upscaler and quality |
| `Caps` / `NativeCaps` | 948 bytes | from the plugin, `FB_GetCaps` | what is loaded and supported, versions, result codes, swap chain, last error, DLSS 5 state |

`static_assert` in `fb.h` checks the sizes of all three, the Edit Mode tests check all three on the C# side, and `FB_GetCaps` refuses
a wrong `structSize`.

The plugin takes the upscaler and the quality from `Frame` and not from the settings. The render thread can be a frame behind, and DLSS refuses an old picture
with the size of the new mode (error `0xbad00005`).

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
- AMD's DLLs need a valid signature from "Advanced Micro Devices". If one of them is there but fails, FSR is off.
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
