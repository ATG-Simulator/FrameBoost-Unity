# Guide

Covers the menu, Post Processing v2, every setting and the scripting API. For installation see the [README](../README.md#install).

- [The menu](#the-menu)
- [Post Processing v2](#post-processing-v2)
- [Settings](#settings)
- [Scripting](#scripting)
- [Scene requirements](#scene-requirements)
- [Files written by FrameBoost](#files-written-by-frameboost)
- [Messages](#messages)

## The menu

Add it with **Tools > FrameBoost > Add Menu to Scene**, then open it with **Shift+F10** in Play mode or in a build.

| Tab | Contents |
|---|---|
| Home | presets, plus one row per feature: Upscaling, DLSS 5, Frame Generation, Reflex + frame limit |
| Statistics | frame rate, frame time graph, active upscaler, resolutions, graphics card, versions, last error |
| Log | plugin log and **Copy diagnostics** |
| Settings | hotkeys, menu size, cursor unlock, upscaler input, auto exposure, debug view, reset and defaults |

Each row on **Home** has a switch. Click the row to expand its settings.

DLSS Frame Generation needs Reflex, so you can't turn Reflex off while it's running. Switching the Frame Generation type (Auto, DLSS, FSR, Off) requires a restart, because it's tied to the swap chain.

The **FrameBoostMenu** component has these options: `toggleKey`, `toggleModifiers`, hotkeys for the next and previous preset (unassigned by default), `startVisible`, `uiScale`, `unlockCursorWhileOpen` and `persistAcrossScenes`. Both the old Input Manager and the Input System work.

## Post Processing v2

Only available if the `com.unity.postprocessing` package is installed.

Turn FrameBoost on with **Tools > FrameBoost > Add FrameBoost to Post Processing Profiles in Scene**, or add the effect to a profile yourself with **Add effect > FrameBoost > FrameBoost**. FrameBoost then runs on every camera that an active volume with this effect reaches. The camera doesn't need a component.

The effect is only an on/off switch. All settings are in `FrameBoostRuntime.Settings`, no matter whether they are changed in the menu, in the panel or from a script.

**Tools > FrameBoost > Add Post Processing Panel to Scene** adds a second in-game panel, opened with **Shift+F11**. It shows cameras, volumes, all effects and the final blended values, and lets you change them while the game runs. Changes to effects are temporary and never touch your profile assets. Changes to FrameBoost's own settings are saved.

## Settings

Settings can be changed in the menu or from a script. The table uses the script names.

| Setting | Default | What it does |
|---|---|---|
| `autoUpscaler` | `true` | DLSS on NVIDIA RTX cards, FSR on everything else |
| `upscaler` | `DLSS` | `Off`, `DLSS` or `FSR`. Only read when `autoUpscaler` is false |
| `quality` | `Quality` | `NativeAA` (best image, called DLAA with DLSS), `Quality`, `Balanced`, `Performance`, `UltraPerformance` (fastest) |
| `dlssPreset` | `L` | DLSS model: `Default` (NVIDIA's choice), `J`, `K`, `L` or `M` |
| `fsrSharpness` | `0.3` | 0 to 1, 0 is off. FSR only |
| `frameGeneration` | `false` | inserts generated frames. With DLSS it also turns on `reflex` |
| `frameGenMultiplier` | `2` | 2 to 6 with DLSS, depending on the card. FSR is always 2 |
| `frameGenDynamic` | `false` | DLSS adjusts the multiplier to reach the target frame rate |
| `frameGenDynamicTargetFps` | `0` | target frame rate. 0 uses the display's refresh rate |
| `reflex` | `On` | `Off`, `On` or `Boost`. Lowers input latency, NVIDIA only |
| `frameLimitFps` | `0` | 0 is no limit. Uses Reflex on NVIDIA cards and Unity's limiter on others, which needs VSync off |
| `applyMipBias` | `true` | keeps textures sharp while upscaling |
| `hdrInputOverride` | `-1` | upscaler input: -1 automatic, 0 LDR, 1 HDR. Use 1 if your post-processing has no tone mapping |
| `autoExposure` | `false` | lets the upscaler estimate the exposure itself |
| `debugView` | `false` | AMD's debug views |
| `dlss5` | `true` | only has an effect if [`nvngx_dlssnr.dll`](../README.md#dlss-5-optional) is in the build. On AMD it needs an [RX 9000 card](../README.md#dlss-5-on-amd-rx-9000-cards) |

`dlss5Intensity`, `dlss5Style`, `dlss5LocalStructure`, `dlss5LocalTone`, `dlss5SkinStructure`, `dlss5Preset`, `dlss5Passes`, `dlss5GlobalTone` and `dlss5AutoMask` control the look of DLSS 5. NVIDIA hasn't documented them, so expect to experiment. The cost scales with the number of passes.

## Scripting

```csharp
using FrameBoost;

// Change settings, then call Apply.
FrameBoostSettings s = FrameBoostRuntime.Settings;
s.quality = UpscaleQuality.Balanced;
s.frameGeneration = true;
FrameBoostRuntime.Apply();

// Pause Frame Generation in menus and loading screens.
FrameBoostRuntime.GameplayFrames = false;

// Call after a camera cut or teleport.
FrameBoostRuntime.RequestHistoryReset();

// The upscaler that is actually running.
Upscaler now = FrameBoostRuntime.EffectiveUpscaler;
```

`Apply` also saves the settings as JSON to PlayerPrefs, under `FrameBoost.Settings`. If you use assembly definitions, reference `FrameBoost.Runtime`.

Other members of `FrameBoostRuntime`:

| Name | Description |
|---|---|
| `ResetToDefaults()` | restores the default settings |
| `DlssAvailable`, `FsrAvailable`, `FrameGenAvailable`, `ReflexAvailable`, `Dlss5Available` | whether the feature works on this PC |
| `DlssgAvailable`, `FsrFrameGenAvailable`, `Dlss5OnAmd` | the same, for one specific type |
| `EffectiveUpscaler`, `EffectiveFrameGeneration` | what is active right now |
| `MaxFrameGenMultiplier` | highest multiplier supported on this card |
| `StartupProvider`, `PendingProvider` | the Frame Generation type of this start and of the next one |
| `SetStartupProvider(p)`, `RestartRequired` | change the type for the next start, and check whether a change is waiting |
| `NativeReady`, `IsEditor`, `Caps` | whether the plugin runs on Direct3D 12, whether it runs in the Editor, and the raw capabilities |
| `RecentLog`, `NativeLog` | recent messages, and an event for new ones (0 = info, 1 = warning, 2 = error) |

`FrameBoostPresets` manages the menu's presets: `Save(name)`, `Load(name)`, `Delete(name)`, `Cycle(step)`, `Names`, `Active` and `IsModified`.

The API compiles on every platform. Outside of Windows `EffectiveUpscaler` is `Off`, every `...Available` property is false, `Apply` does nothing and `GetRenderSize` returns the size you pass in. The exception is `FrameBoostNative`, which only exists in the Editor and in Windows builds.

## Scene requirements

- One full-screen camera. If several cameras have FrameBoost, the first one is used. Split screen, render textures and VR aren't supported.
- No TAA in Post Processing v2. FXAA, SMAA and no anti-aliasing are fine. FrameBoost disables MSAA on its own.
- **Directly to Camera Target** is off on the Post Process Layer, otherwise FrameBoost's output is discarded.
- FrameBoost is the last image effect on the camera. With another one after it, DLSS Frame Generation can't detect the UI and its edges flicker more.
- Moving objects use **Motion Vectors: Per Object Motion**.
- A custom projection matrix is replaced while upscaling. Physical cameras work.

UI from Canvas (Screen Space - Overlay), UI Toolkit and IMGUI is drawn after upscaling at full resolution, so it stays sharp.

## Files written by FrameBoost

| File | Contents |
|---|---|
| `%LOCALAPPDATA%\FrameBoost\<game>.log` | log of the last run |
| `%LOCALAPPDATA%\FrameBoost\<game>.cfg` | the player's Frame Generation type |
| `<Game>_Data/Plugins/x86_64/FrameBoost.boot.cfg` | build defaults from Setup |
| `ProjectSettings/FrameBoostBuildSettings.json` | the same, stored in your project |

## Messages

| Message | What to do |
|---|---|
| "FrameBoost runs on Windows (x64) only" | Choose Windows in **File > Build Profiles**. |
| "The native plugin GfxPluginFrameBoost.dll was not loaded" | Build for 64-bit Windows. |
| "Direct3D 12 is not the active graphics API" | Open Setup, which can fix this. |
| DLSS is not available | The menu shows the reason: no RTX card, an old driver, or NVIDIA's files were [removed](../README.md#removing-the-nvidia-files). |
| Nothing happens on a camera with Post Processing v2 | No active volume with the FrameBoost effect reaches it. The panel (**Shift+F11**) shows which ones do. |
| Build error: several plugins with the same name | The same DLL is in your project twice. FrameBoost already includes NVIDIA's DLSS and Reflex files, so remove the other copies. |

`Invalid backbuffer resource extent`, `unsupported alignment`, `Frame rate over 100.00ms`, `Couldn't lock the mutex on async present` and `Out of order frame` come from NVIDIA's code when Frame Generation starts or stops. They're harmless.

`Feature 'kFeatureDLSS_NR' was not loaded` is harmless too. FrameBoost runs DLSS 5 without Streamline.
