# User guide

How to use FrameBoost after you have installed it. For installing, see the [README](../README.md).

- [In-game menu](#in-game-menu)
- [Scripting](#scripting)
- [Rules for your scene](#rules-for-your-scene)
- [Files FrameBoost writes](#files-frameboost-writes)
- [Problems and fixes](#problems-and-fixes)

## In-game menu

Add it with **Tools > FrameBoost > Add Menu to Scene** and press **Shift+F10** in Play mode or in your game. The layout follows
ReShade's overlay.

| Tab | What is in it |
|---|---|
| **Home** | Presets, and one row per feature with a switch and its settings: Upscaling, DLSS 5, Frame Generation, Reflex and frame limit, Ray tracing |
| **Statistics** | Frame rate, frame-time graph, which upscaler is running, render and output size, graphics card, versions, last error |
| **Log** | The plugin's log, and **Copy diagnostics** for bug reports |
| **Settings** | Keys, size of the menu, cursor unlock, upscaler input, auto exposure, debug overlay, reset, defaults |

The settings on the Home tab:

- **Upscaling:** Auto, DLSS, FSR or Off. Quality modes: DLAA / Native AA, Quality, Balanced, Performance, Ultra Performance. DLSS model
  preset, sharpness (for DLSS and FSR) and texture LOD bias.
- **Frame Generation:** the multiplier (up to what the graphics card reports), Dynamic Multi Frame Generation where supported, and which
  kind to use: Auto, DLSS, FSR or Off. If you change the kind, restart the game, because it is set up together with the game window.
  **DLSS Frame Generation needs Reflex: switch on Reflex + frame limit first, then Frame Generation.** FSR Frame Generation does not need it.
- **Reflex and frame limit:** Reflex Off, On or On + Boost, a frame limit and VSync. Leave Reflex on while DLSS Frame Generation runs. The frame limit can be Off.
- **Ray tracing:** one switch per effect (shadows, bounce light, ambient occlusion, reflections, path tracing), the number of bounces, the size of the sun
  (bigger means softer shadows), the radius of the ambient occlusion, and DLSS Ray Reconstruction or FSR Ray Regeneration. See the
  [README](../README.md#ray-tracing-optional).

Options on the `FrameBoostMenu` component: `toggleKey` and `toggleModifiers`, keys for the next and previous preset (none by
default), `startVisible`, `uiScale`, `unlockCursorWhileOpen`, `persistAcrossScenes`. The keys work with the Input Manager and with the
Input System package.

## Scripting

Namespace `FrameBoost`, assembly `FrameBoost.Runtime`.

```csharp
using FrameBoost;

// Change settings, then call Apply() to use and save them.
FrameBoostSettings s = FrameBoostRuntime.Settings;
s.autoUpscaler = true;                       // DLSS when available, else FSR
s.quality = UpscaleQuality.Balanced;
s.reflex = ReflexMode.On;                    // DLSS Frame Generation needs Reflex
s.frameGeneration = true;
FrameBoostRuntime.Apply();

// Tell FrameBoost what your game is doing.
FrameBoostRuntime.GameplayFrames = !pauseMenuOpen;   // pauses Frame Generation in menus and loading screens
FrameBoostRuntime.RequestHistoryReset();             // call this on camera cuts and teleports

// What is really running.
Upscaler up = FrameBoostRuntime.EffectiveUpscaler;   // Off, DLSS or FSR
bool fg = FrameBoostRuntime.EffectiveFrameGeneration;
```

### `FrameBoostSettings`

Saved as JSON in PlayerPrefs under `FrameBoost.Settings`.

| Field | Default | Meaning |
|---|---|---|
| `autoUpscaler` | `true` | DLSS when available, otherwise FSR |
| `upscaler` | `DLSS` | used when `autoUpscaler` is false: `Off`, `DLSS`, `FSR` |
| `quality` | `Quality` | `NativeAA` (DLAA / Native AA), `Quality`, `Balanced`, `Performance`, `UltraPerformance` |
| `dlssPreset` | `L` | DLSS model: `Default` (NVIDIA chooses per quality level), `J`, `K`, `L`, `M` |
| `fsrSharpness` | `0.3` | 0 to 1, 0 = off. For DLSS too: NVIDIA removed the sharpening inside DLSS, so FrameBoost uses AMD's RCAS after it |
| `frameGeneration` | `false` | Frame Generation switch. With DLSS, `reflex` must be `On` or `Boost` |
| `frameGenMultiplier` | `2` | 2 to 6 for DLSS, limited to what the card supports. FSR is always 2 |
| `frameGenDynamic`, `frameGenDynamicTargetFps` | `false`, `0` | DLSS Dynamic Multi Frame Generation and its target (0 = display refresh rate) |
| `reflex` | `On` | `Off`, `On`, `Boost` |
| `frameLimitFps` | `0` | 0 = no limit. DLSS Frame Generation counts its extra pictures too: 60 means 60 on the screen. With FSR Frame Generation, 60 gives 120 on the screen |
| `applyMipBias` | `true` | keeps textures sharp while upscaling |
| `hdrInputOverride` | `-1` | -1 automatic, 0 LDR, 1 HDR upscaler input. Automatic means HDR when the URP asset and the camera allow it |
| `autoExposure` | `false` | let the upscaler work out the exposure |
| `debugView` | `false` | AMD's debug views |
| `dlss5` | `true` | DLSS 5, only when your own [`nvngx_dlssnr.dll`](../README.md#dlss-5-optional) is in the build. NVIDIA cards, and [AMD RX 9000 cards](../README.md#dlss-5-on-amd-rx-9000-cards-please-help-us-test) (not tested yet) |
| `dlss5Intensity`, `dlss5Style`, `dlss5LocalStructure`, `dlss5LocalTone`, `dlss5SkinStructure`, `dlss5Preset`, `dlss5Passes`, `dlss5GlobalTone`, `dlss5AutoMask` | model's defaults | DLSS 5 controls. NVIDIA has not published what they do in detail. Every extra pass costs about the same time again |

Ray tracing, all of it off at first:

| Field | Default | Meaning |
|---|---|---|
| `rayShadows` | `false` | shadows of the main light |
| `rayGlobalIllumination` | `false` | bounce light. Replaces baked light and light probes on solid objects |
| `rayAmbientOcclusion` | `false` | ambient occlusion. Not used together with bounce light |
| `rayReflections` | `false` | reflections, for surfaces with a smoothness above 0.2 |
| `pathTracing` | `false` | all light of solid objects, instead of the four above |
| `rayBounces` | `2` | 1 to 8, how often light bounces. For bounce light, reflections and path tracing |
| `raySunSize` | `0.5` | degrees, 0 to 5. The real sun has 0.5. 0 gives hard shadows |
| `rayOcclusionRadius` | `1` | metres |
| `rayReconstruction` | `true` | DLSS Ray Reconstruction removes the noise when DLSS runs |
| `rayRegeneration` | `false` | FSR Ray Regeneration removes the noise. Radeon RX 9000 only, not tested yet |

### `FrameBoostRuntime`

| Member | What it does |
|---|---|
| `Settings`, `Apply()`, `ResetToDefaults()` | the settings; use and save them; restore the defaults |
| `GameplayFrames` | set to false in menus and loading screens to pause Frame Generation |
| `RequestHistoryReset()` | tells the upscaler that the next frame is a cut |
| `NativeReady`, `IsEditor`, `Caps` | the plugin runs on Direct3D 12; running in the Editor; raw details |
| `DlssAvailable`, `FsrAvailable`, `DlssgAvailable`, `FsrFrameGenAvailable`, `FrameGenAvailable`, `ReflexAvailable`, `Dlss5Available`, `Dlss5OnAmd` | what works on this computer right now |
| `RayTracingAvailable`, `RayEffectsAvailable`, `RayReconstructionAvailable`, `RayRegenerationAvailable` | the card can trace rays; the four single effects are in this build; the two AI denoisers |
| `EffectiveUpscaler`, `EffectiveFrameGeneration`, `MaxFrameGenMultiplier` | what is really used |
| `StartupProvider`, `PendingProvider`, `RestartRequired`, `SetStartupProvider(p)` | which Frame Generation this start uses, and the next one |
| `NativeLog` (event), `RecentLog` | log lines (0 info, 1 warning, 2 error) |

### `FrameBoostPresets`

`Save(name)`, `Load(name)`, `Delete(name)`, `Cycle(step)`, `Names`, `Active` and `IsModified`: the same presets as in the menu.

### Other platforms

Everything in this chapter compiles on every platform. Outside of Windows, `EffectiveUpscaler` is `Off`, all `...Available` values are false, `Apply()` does nothing and
`GetRenderSize()` returns the size that you give it. `FrameBoostNative`, the direct way into the DLL, exists only in the Editor and in Windows builds.

## Rules for your scene

- Use one full-screen camera. If several cameras have FrameBoost, only the first one uses it. Split screen, rendering to a texture and VR
  are not supported. Other cameras (a minimap, a camera with a render texture) are left alone.
- That camera needs **Post Processing** switched on. URP skips every upscaler without it, only Frame Generation works then.
- It cannot be an overlay camera or have overlay cameras in its **Stack**. URP does not upscale camera stacks, not with Unity's own upscalers
  either. Draw that content with the main camera, or as UI.
- **Allow Dynamic Resolution** is off on the camera, and **Render Scale** in the URP asset is not above 1.
- FrameBoost switches MSAA off while it is active. The camera's **Anti-aliasing** setting does not matter, because URP replaces it.
- You do not have to choose anything under **Upscaling Filter** in the URP asset. FrameBoost chooses itself for its camera, and puts your choice
  back afterwards.
- Moving objects need **Motion Vectors: Per Object Motion** on their renderer. Without it they can leave trails.
- Particles and see-through objects can leave faint trails, because they have no motion vectors.
- Ray tracing has its [own limits](../README.md#limits-of-ray-tracing).
- UI stays sharp. Canvas (Screen Space - Overlay) and IMGUI are drawn after FrameBoost, at full resolution.

When FrameBoost cannot run on a camera, it leaves the camera as it is and writes the reason to the Console once. **Setup** checks the same things.

## Files FrameBoost writes

| File | What it is |
|---|---|
| `<Game>_Data/Plugins/x86_64/FrameBoost.boot.cfg` | start-up defaults, written by the build. You choose them in Setup. |
| `%LOCALAPPDATA%\FrameBoost\<game>.cfg` | the player's choice of Frame Generation |
| `%LOCALAPPDATA%\FrameBoost\<game>.log` | the log of the last run |
| `ProjectSettings/FrameBoostBuildSettings.json` | the build defaults from the Setup window |

## Problems and fixes

Start with **Log > Copy diagnostics** in the menu.

| Problem | Likely reason |
|---|---|
| "FrameBoost runs on Windows (x64) only" | You are in Play mode while another platform is chosen in **File > Build Profiles**. Choose Windows. |
| "The native plugin was not loaded" | The build is not Windows x86_64. |
| "Direct3D 12 is not the active graphics API" | Direct3D12 is not first in **Player Settings > Graphics APIs for Windows**. Setup can fix this. |
| DLSS is not available | The menu shows the reason: no NVIDIA RTX card, the driver is too old, or NVIDIA's files were [removed](../README.md#can-i-remove-the-nvidia-files). |
| Frame Generation is not available | It is set to Off for this start (change it and restart), or Windows' "Hardware-accelerated GPU scheduling" is off. |
| DLSS Frame Generation is on, but the game does not look smoother, or the log says `eDLSSGStatusFailReflexNotDetectedAtRuntime` | Reflex is off, and DLSS Frame Generation needs it. Switch **Reflex + frame limit** on. The extra pictures then start by themselves. |
| Frame Generation is on, but nothing is generated | The game window does not have the focus. NVIDIA switches DLSS Frame Generation off then. |
| DLSS and FSR are missing on some computers only | The [Microsoft Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe) is not installed there. |
| "FrameBoost is off for ..." in the Console | The message says why. See [Rules for your scene](#rules-for-your-scene). |
| Build error: several plugins with the same name | The same file is in the project twice. FrameBoost already contains NVIDIA's DLSS and Reflex files, so remove the other copy. |
| Two different `nvngx_dlss.dll` files in the built game | Unity's own NVIDIA module is installed too. FrameBoost uses its own file and works. If you do not need Unity's NVIDIA and AMD modules, switch them off in the Package Manager under **Built-in**. |

You can ignore these messages. They come from NVIDIA's Streamline and appeared in our tests while everything worked:

- `Invalid backbuffer resource extent`, `unsupported alignment`, `Frame rate over 100.00ms`, `Couldn't lock the mutex on async present`,
  `Out of order frame`: they can appear when DLSS Frame Generation starts or stops.
