# Guide

Covers the menu, every setting, the scripting API and masks. For installation see the [README](../README.md#install), for ray tracing see [Ray tracing](RAY_TRACING.md).

- [The menu](#the-menu)
- [Settings](#settings)
- [Start settings in the Inspector](#start-settings-in-the-inspector)
- [Scripting](#scripting)
- [Masks](#masks)
- [Objects only rays can see](#objects-only-rays-can-see)
- [Scene requirements](#scene-requirements)
- [Files written by FrameBoost](#files-written-by-frameboost)
- [Messages](#messages)

## The menu

Add it with **Tools > FrameBoost > Add Menu to Scene**, then open it with **Shift+F10** in Play mode or in a build.

| Tab | Contents |
|---|---|
| Home | presets, plus one row per feature: Upscaling, DLSS 5, Frame Generation, Reflex + frame limit, Ray tracing |
| Statistics | frame rate, active upscaler, resolutions, versions, last error |
| Log | plugin log and **Copy diagnostics** |
| Settings | hotkeys, menu size, a few rarely used options and **Defaults** |

Each row on **Home** has a switch. Click the row to expand its settings. Settings that can't be used right now are grayed out, with the reason below.

DLSS Frame Generation needs Reflex, so you can't turn Reflex off while it's running. Switching the Frame Generation type (Auto, DLSS, FSR) requires a restart.

Hotkeys, size and whether the menu opens on start are set on the **FrameBoost Menu** component. The hotkeys for the next and previous preset are unassigned by default. Both the old Input Manager and the Input System work.

## Settings

Settings can be changed in the menu, in the camera's Inspector or from a script. The tables use the script names. A setting that conflicts with another one is ignored, not overwritten, and takes effect again once the conflict is gone.

### Upscaling, Frame Generation, Reflex

| Setting | Default | What it does | Not used when |
|---|---|---|---|
| `autoUpscaler` | `true` | DLSS on NVIDIA RTX cards, FSR on everything else | |
| `upscaler` | `DLSS` | `Off`, `DLSS` or `FSR`. Only read when `autoUpscaler` is false | |
| `quality` | `Quality` | `NativeAA` (best image), `Quality`, `Balanced`, `Performance`, `UltraPerformance` (fastest) | |
| `dlssPreset` | `L` | DLSS model: `Default` (NVIDIA's choice), `J`, `K`, `L` or `M` | |
| `fsrSharpness` | `0.3` | 0 to 1, 0 is off. Applies to DLSS too | |
| `frameGeneration` | `false` | inserts generated frames | DLSS generates the frames and `reflex` is `Off` |
| `frameGenMultiplier` | `2` | 2 to 6 with DLSS, depending on the card. FSR is always 2 | `frameGenDynamic` is on |
| `frameGenDynamic` | `false` | DLSS adjusts the multiplier to reach the target frame rate | |
| `frameGenDynamicTargetFps` | `0` | target frame rate. 0 uses the display's refresh rate | `frameGenDynamic` is off, or VSync is on |
| `reflex` | `On` | `Off`, `On` or `Boost`. Lowers input latency, NVIDIA only | DLSS Frame Generation is on. It can't be `Off` then |
| `frameLimitFps` | `0` | 0 is no limit. A limit of 60 shows 60 fps with DLSS Frame Generation and 120 fps with FSR Frame Generation | |

### DLSS 5

| Setting | Default | What it does | Not used when |
|---|---|---|---|
| `dlss5` | `true` | only has an effect if [`nvngx_dlssnr.dll`](../README.md#dlss-5-optional) is in the build | the upscaler is `Off` |

`dlss5Intensity`, `dlss5Style`, `dlss5LocalStructure`, `dlss5LocalTone`, `dlss5SkinStructure`, `dlss5Preset`, `dlss5Passes`, `dlss5GlobalTone` and `dlss5AutoMask` control the look. NVIDIA hasn't documented them, so expect to experiment. The cost scales with the number of passes.

### Rays

| Setting | Default | What it does | Not used when |
|---|---|---|---|
| `rayShadows` | `false` | main light shadows | `pathTracing` is on |
| `rayAmbientOcclusion` | `false` | ambient occlusion | `rayGlobalIllumination` or `pathTracing` is on, both include it |
| `rayGlobalIllumination` | `false` | bounce light. Replaces lightmaps and light probes on opaque objects | `pathTracing` is on |
| `rayReflections` | `false` | reflections | `pathTracing` is on |
| `pathTracing` | `false` | all lighting on opaque objects | |
| `rayReconstruction` | `true` | NVIDIA's denoiser, used together with DLSS | the upscaler is not DLSS, or `rayFast` is on |
| `rayRegeneration` | `false` | AMD's denoiser for Radeon RX 9000, experimental | `rayFast` is on |
| `rayBounces` | `2` | number of light bounces, 1 to 8 | bounce light, reflections and path tracing are all off |
| `rayCount` | `1` | rays per pixel, 1 to 8. 4 rays halve the noise | no ray effect is on, or `rayFast` is on |
| `raySunSize` | `0.5` | angular size of the sun, 0 to 5 degrees. The real sun is 0.5. Larger is softer, 0 is hard | shadows and path tracing are both off |
| `rayOcclusionRadius` | `1` | ambient occlusion radius in meters | ambient occlusion is not used |
| `rayGlass` | `false` | refraction for [glass](RAY_TRACING.md#glass) materials | bounce light and path tracing are both off |
| `rayFocusedLight` | `false` | caustics behind glass objects | `rayGlass` is not used, or shadows and path tracing are both off |
| `rayFocusedLightRays` | `512` | 128 to 1024. The ray count is this number squared | `rayFocusedLight` is not used |
| `rayLimit` | `0` | distance in meters beyond which [URP renders without rays](RAY_TRACING.md#limiting-rays-by-distance). 0 is unlimited | no ray effect is on |
| `rayFast` | `false` | one bounce ray per 2x2 pixels. Roughly halves path tracing time, with more noise | bounce light and path tracing are both off |
| `raySolidLeaves` | `false` | bounce rays ignore alpha cutouts in foliage and fences | bounce light and path tracing are both off |
| `rayDistance` | `0` | distance in meters beyond which there is no bounce light. 0 is unlimited | bounce light and path tracing are both off |
| `rayLength` | `0` | bounce rays longer than this (in meters) count as sky. 0 is unlimited | bounce light and path tracing are both off |
| `rayKnownLight` | `false` | skips shadow rays where the previous frame already has the lighting | path tracing is off |
| `rayMinSmoothness` | `0.2` | 0 to 1. Rougher surfaces don't get their own reflection rays | reflections are off, or path tracing is on |

For the cost of each one, see [Quality and performance](RAY_TRACING.md#quality-and-performance).

### More

| Setting | Default | What it does | Not used when |
|---|---|---|---|
| `applyMipBias` | `true` | keeps textures sharp while upscaling | |
| `hdrInputOverride` | `-1` | upscaler input: -1 automatic, 0 LDR, 1 HDR | |
| `autoExposure` | `false` | lets the upscaler estimate the exposure itself | |
| `debugView` | `false` | AMD's debug views | |

## Start settings in the Inspector

On the camera's **FrameBoost Camera** component, tick **Use Start Settings** and choose the values your game should start with.

In a build, changes the player makes in the menu take priority, and **Defaults** in the menu restores your values. In the Editor your values always apply.

To keep settings you found while playing, open the component's three-dot menu in Play mode, click **Take over what is running**, then **Copy Component**. Leave Play mode and use **Paste Component Values**.

## Scripting

```csharp
using FrameBoost;

// Change settings, then call Apply.
FrameBoostSettings s = FrameBoostRuntime.Settings;
s.quality = UpscaleQuality.Balanced;
s.frameGeneration = true;
s.pathTracing = true;
s.SetRayQuality(RayQuality.High);
FrameBoostRuntime.Apply();

// Pause Frame Generation in menus and loading screens.
FrameBoostRuntime.GameplayFrames = false;

// Call after a camera cut or teleport.
FrameBoostRuntime.RequestHistoryReset();

// The upscaler that is actually running.
Upscaler now = FrameBoostRuntime.EffectiveUpscaler;
```

`Apply` also saves the settings to PlayerPrefs.

Other members of `FrameBoostRuntime`:

| Name | Description |
|---|---|
| `ResetToDefaults()` | restores your start settings |
| `DlssAvailable`, `FsrAvailable`, `FrameGenAvailable`, `ReflexAvailable`, `Dlss5Available` | whether the feature works on this PC |
| `RayTracingAvailable` | whether the GPU supports ray tracing. Path tracing only needs this |
| `RayEffectsAvailable` | whether this build includes the other ray effects |
| `RayReconstructionAvailable`, `RayRegenerationAvailable` | the NVIDIA and AMD denoisers |
| `EffectiveUpscaler`, `EffectiveFrameGeneration` | what is active right now |
| `MaxFrameGenMultiplier` | highest multiplier DLSS supports on this card |
| `SetStartupProvider(p)`, `RestartRequired` | the Frame Generation type for the next start |
| `RecentLog`, `NativeLog` | recent messages, and an event for new ones |

`FrameBoostPresets` manages the menu's presets: `Save(name)`, `Load(name)`, `Delete(name)`, `Cycle(step)`, `Names`, `Active` and `IsModified`.

`FrameBoostMaterial` controls [light inside materials](RAY_TRACING.md#light-inside-materials). `Of(material)` reads the values, `ApplyTo(material)` writes them.

The API compiles on every platform. Most of it works [in the browser](WEB.md). On unsupported platforms `EffectiveUpscaler` is `Off`, every `...Available` property is false and `Apply` does nothing.

## Masks

A mask turns effects off in part of the image, or restricts them to it.

1. Click **GameObject > FrameBoost > Mask** to create a box.
2. Move and scale it.
3. Tick the effects to turn off inside.

| Setting | Description |
|---|---|
| Where | **Volume**: everything inside a shape. **This Object**: this object and its children. **Layers** and **Tag**: all matching objects |
| Mesh | the volume's shape. Any closed mesh works, empty is a cube |
| Only Inside | inverts the mask, so the ticked effects run only inside |
| Strength | 0 to 1 |
| Soft Edge | fade width in meters, measured inwards. 0 is a hard edge |

What replaces a masked effect:

| Ticked | Inside the mask |
|---|---|
| Shadows | URP's shadows |
| Bounce Light | ambient light from the sky. Lightmaps don't come back |
| Ambient Occlusion | none |
| Reflections | URP's reflection probes |
| Path Tracing | URP's image |
| Noise Filter | the raw, noisy rays. Applies to FrameBoost's own denoiser only |
| DLSS 5 | the image without DLSS 5 |

Fully masked pixels don't trace rays, so masks also save time.

Particles, glass and other transparent objects are masked based on what's behind them. Use a volume for terrain and particles. New objects with a matching tag are picked up within a second.

## Objects only rays can see

Two settings on **FrameBoost Camera** control what rays can hit:

- **Ray Layers**: rays ignore objects on any other layer. To exclude a single object, set **Ray Tracing Mode: Off** on its renderer.
- **Only For Rays**: objects on these layers appear in reflections and bounce light, but the camera doesn't draw them.

Use this to add stand-ins for things rays can't hit, such as a Visual Effect Graph fire:

1. Create a layer, for example "Rays only", and remove it from your camera's **Culling Mask**.
2. Select it in **Only For Rays**.
3. Place a small sphere with an emissive material where the fire is, on that layer.

## Scene requirements

- One full-screen camera. If several cameras have FrameBoost, the first one is used.
- **Post Processing** is on. The camera isn't an overlay camera and its **Stack** is empty.
- **Allow Dynamic Resolution** is off and the URP asset's **Render Scale** is 1 or lower.
- Moving objects use **Motion Vectors: Per Object Motion**.
- **Upscaling Filter** in the URP asset can stay as it is. FrameBoost disables MSAA on its own.

UI is drawn after upscaling at full resolution, so it stays sharp.

If FrameBoost can't run on a camera, it logs the reason to the Console and leaves the camera alone. **Setup** checks these points too.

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
| "FrameBoost only works on 64-bit Windows" | Choose Windows in **File > Build Profiles**. |
| "GfxPluginFrameBoost.dll was not loaded" | Build for 64-bit Windows. |
| "The game doesn't run on Direct3D 12" | Open Setup, which can fix this. |
| "FrameBoost is off for ..." | The rest of the message has the reason. See [Scene requirements](#scene-requirements). |
| `eDLSSGStatusFailReflexNotDetectedAtRuntime` | A few of these are normal while Frame Generation starts. |
| Build error: several plugins with the same name | The same DLL is in your project twice. FrameBoost already includes NVIDIA's DLSS and Reflex files, so remove the other copies. |

`Invalid backbuffer resource extent`, `unsupported alignment`, `Frame rate over 100.00ms`, `Couldn't lock the mutex on async present` and `Out of order frame` come from NVIDIA's code when Frame Generation starts or stops. They're harmless.

Two different `nvngx_dlss.dll` files in a build mean that Unity's own NVIDIA module is installed too. FrameBoost uses its own copy, so this isn't a problem.
