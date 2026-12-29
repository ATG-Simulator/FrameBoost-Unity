# User guide

How to use FrameBoost after you have installed it. For installing, see the [README](../README.md).

- [In-game menu](#in-game-menu)
- [Post Processing v2](#post-processing-v2)
- [Scripting](#scripting)
- [Rules for your scene](#rules-for-your-scene)
- [Files FrameBoost writes](#files-frameboost-writes)
- [Problems and fixes](#problems-and-fixes)

## In-game menu

Add it with **Tools > FrameBoost > Add Menu to Scene** and press **Shift+F10** in Play mode or in your game. The layout follows
ReShade's overlay.

| Tab | What is in it |
|---|---|
| **Home** | Presets, and one row per feature with a switch and its settings: Upscaling, DLSS 5, Frame Generation, Reflex and frame limit |
| **Statistics** | Frame rate, frame-time graph, which upscaler is running, render and output size, graphics card, versions, last error |
| **Log** | The plugin's log, and **Copy diagnostics** for bug reports |
| **Settings** | Keys, size of the menu, cursor unlock, upscaler input, auto exposure, debug overlay, reset, defaults |

The settings on the Home tab:

- **Upscaling:** Auto, DLSS, FSR or Off. Quality modes: DLAA / Native AA, Quality, Balanced, Performance, Ultra Performance. DLSS model
  preset, FSR sharpness and texture LOD bias.
- **Frame Generation:** the multiplier (up to what the graphics card reports), Dynamic Multi Frame Generation where supported, and which
  kind to use: Auto, DLSS, FSR or Off. If you change the kind, restart the game, because it is set up together with the game window.
  **DLSS Frame Generation needs Reflex: switch on Reflex + frame limit first, then Frame Generation.** FSR Frame Generation does not need it.
- **Reflex and frame limit:** Reflex Off, On or On + Boost, a frame limit and VSync. Leave Reflex on while DLSS Frame Generation runs. The frame limit can be Off.

Options on the `FrameBoostMenu` component: `toggleKey` and `toggleModifiers`, keys for the next and previous preset (none by
default), `startVisible`, `uiScale`, `unlockCursorWhileOpen`, `persistAcrossScenes`. The keys work with the Input Manager and with the
Input System package.

## Post Processing v2

This part is only active when the package `com.unity.postprocessing` is installed.

To switch FrameBoost on, use **Tools > FrameBoost > Add FrameBoost to Post Processing Profiles in Scene**, or add the effect
yourself: **Add effect > FrameBoost > FrameBoost**. FrameBoost then runs on a camera while an active volume with this effect reaches
it. You do not need to add a component to the camera.

The effect is only an on/off switch. FrameBoost's settings are always in one place, `FrameBoostRuntime.Settings`, and the menu, the panel
and your code all change the same values.

There is also a panel. Add it with **Tools > FrameBoost > Add Post Processing Panel to Scene** and press **Shift+F11** in the game. It
shows the whole Post Processing setup: cameras, volumes, every effect and the final blended values. You can try out changes there.
They affect the running game only, never your profile files. FrameBoost's own settings are saved.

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
| `dlssPreset` | `Default` | DLSS model: `Default`, `J`, `K`, `L`, `M` |
| `fsrSharpness` | `0.3` | 0 to 1 |
| `frameGeneration` | `false` | Frame Generation switch. With DLSS, `reflex` must be `On` or `Boost` |
| `frameGenMultiplier` | `2` | 2 to 6 for DLSS, limited to what the card supports. FSR is always 2 |
| `frameGenDynamic`, `frameGenDynamicTargetFps` | `false`, `0` | DLSS Dynamic Multi Frame Generation and its target (0 = display refresh rate) |
| `reflex` | `On` | `Off`, `On`, `Boost` |
| `frameLimitFps` | `0` | 0 = no limit |
| `applyMipBias` | `true` | keeps textures sharp while upscaling |
| `hdrInputOverride` | `-1` | -1 automatic, 0 LDR, 1 HDR upscaler input. Choose 1 if your Post Processing has no tone mapping |
| `autoExposure` | `false` | let the upscaler work out the exposure |
| `debugView` | `false` | AMD's debug views |
| `dlss5` | `true` | DLSS 5, only when your own [`nvngx_dlssnr.dll`](../README.md#dlss-5-optional) is in the build. NVIDIA cards, and [AMD RX 9000 cards](../README.md#dlss-5-on-amd-rx-9000-cards-please-help-us-test) (not tested yet) |
| `dlss5Intensity`, `dlss5Style`, `dlss5LocalStructure`, `dlss5LocalTone`, `dlss5SkinStructure`, `dlss5Preset`, `dlss5Passes`, `dlss5GlobalTone`, `dlss5AutoMask` | model's defaults | DLSS 5 controls. NVIDIA has not published what they do in detail. Every extra pass costs about the same time again |

### `FrameBoostRuntime`

| Member | What it does |
|---|---|
| `Settings`, `Apply()`, `ResetToDefaults()` | the settings; use and save them; restore the defaults |
| `GameplayFrames` | set to false in menus and loading screens to pause Frame Generation |
| `RequestHistoryReset()` | tells the upscaler that the next frame is a cut |
| `NativeReady`, `IsEditor`, `Caps` | the plugin runs on Direct3D 12; running in the Editor; raw details |
| `DlssAvailable`, `FsrAvailable`, `DlssgAvailable`, `FsrFrameGenAvailable`, `FrameGenAvailable`, `ReflexAvailable`, `Dlss5Available`, `Dlss5OnAmd` | what works on this computer right now |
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
  are not supported.
- That camera has no MSAA. FrameBoost switches it off while it is active.
- Don't use TAA in Post Processing v2. No anti-aliasing, FXAA and SMAA are fine there.
- Leave **Directly to Camera Target** off on the Post Process Layer. It throws away FrameBoost's image.
- Moving objects need **Motion Vectors: Per Object Motion** on their renderer. Without it they can leave trails.
- Particles and see-through objects can leave faint trails, because they have no motion vectors.
- If you set your own projection matrix on the camera, it is replaced while upscaling. Physical cameras work.
- UI stays sharp. Canvas (Screen Space - Overlay) and IMGUI are drawn after FrameBoost, at full resolution.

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
| Nothing happens on a camera with Post Processing v2 | No active volume with the FrameBoost effect reaches the camera. The panel (Shift+F11) shows which volumes do. |
| Build error: several plugins with the same name | The same file is in the project twice. FrameBoost already contains NVIDIA's DLSS and Reflex files, so remove the other copy. |

You can ignore these messages. They come from NVIDIA's Streamline and appeared in our tests while everything worked:

- `Feature 'kFeatureDLSS_NR' was not loaded`: Streamline itself does not run DLSS 5 here. FrameBoost runs it in its own way if you added `nvngx_dlssnr.dll`.
- `Invalid backbuffer resource extent`, `unsupported alignment`, `Frame rate over 100.00ms`, `Couldn't lock the mutex on async present`,
  `Out of order frame`: they can appear when DLSS Frame Generation starts or stops.
