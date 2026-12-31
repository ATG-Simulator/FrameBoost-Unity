# Guide

You have [installed](../README.md#install) FrameBoost and want to know more. Everything about rays is on [its own page](RAY_TRACING.md).

- [The menu](#the-menu)
- [Settings](#settings)
- [Start settings in the Inspector](#start-settings-in-the-inspector)
- [Scripts](#scripts)
- [Masks](#masks)
- [Things that only the rays see](#things-that-only-the-rays-see)
- [Rules for your scene](#rules-for-your-scene)
- [Files that FrameBoost writes](#files-that-frameboost-writes)
- [Messages and what they mean](#messages-and-what-they-mean)

## The menu

Add it with **Tools > FrameBoost > Add Menu to Scene**. **Shift+F10** opens it in Play mode and in your game.

| Tab | What you find there |
|---|---|
| Home | your presets, and one row for each feature: Upscaling, DLSS 5, Frame Generation, Reflex + frame limit, Ray tracing |
| Statistics | frames per second, which upscaler runs, sizes, versions, the last error |
| Log | what the plugin writes, and **Copy diagnostics** |
| Settings | keys, size of the menu, some rare settings, and **Defaults** |

Each row on **Home** has a switch. Click on the row itself to see its settings. A gray setting can't be used right now, and the text below it says why.

DLSS Frame Generation needs Reflex. You can't switch Reflex off while it runs. When you change the kind of Frame Generation (Auto, DLSS or FSR), start the game again.

The component **FrameBoost Menu** has a few settings of its own: the keys, the size, and if the menu opens when the game starts. By default there are no keys for the next and the previous preset. It works with the old Input Manager and with the Input System.

## Settings

You can change them in the menu, in the Inspector of your camera, or in a script. The names here are for scripts. FrameBoost never changes a setting that can't be used right now. It just doesn't use it, and it is back when nothing is in the way.

### Upscaling, Frame Generation, Reflex

| Setting | Default | What it does | Not used when |
|---|---|---|---|
| `autoUpscaler` | `true` | DLSS on NVIDIA RTX cards, FSR on all others | |
| `upscaler` | `DLSS` | `Off`, `DLSS` or `FSR`. Only when `autoUpscaler` is false | |
| `quality` | `Quality` | `NativeAA` (best picture), `Quality`, `Balanced`, `Performance`, `UltraPerformance` (fastest) | |
| `dlssPreset` | `L` | the DLSS model: `Default` (NVIDIA chooses), `J`, `K`, `L` or `M` | |
| `fsrSharpness` | `0.3` | 0 to 1, for DLSS too. 0 is off | |
| `frameGeneration` | `false` | adds pictures between the frames | DLSS makes them and `reflex` is `Off` |
| `frameGenMultiplier` | `2` | 2 to 6 for DLSS, if the card can do it. FSR is always 2 | `frameGenDynamic` is on |
| `frameGenDynamic` | `false` | DLSS changes the multiplier all the time to reach the target | |
| `frameGenDynamicTargetFps` | `0` | the target. 0 is the refresh rate of the display | `frameGenDynamic` is off, or VSync is on |
| `reflex` | `On` | `Off`, `On` or `Boost`. Less delay, NVIDIA only | DLSS Frame Generation is on. Then it can't be `Off` |
| `frameLimitFps` | `0` | 0 is no limit. With 60 you see 60 frames with DLSS Frame Generation, and 120 with FSR Frame Generation | |

### DLSS 5

| Setting | Default | What it does | Not used when |
|---|---|---|---|
| `dlss5` | `true` | only does something when your own [`nvngx_dlssnr.dll`](../README.md#dlss-5-optional) is in the game | the upscaler is `Off` |

`dlss5Intensity`, `dlss5Style`, `dlss5LocalStructure`, `dlss5LocalTone`, `dlss5SkinStructure`, `dlss5Preset`, `dlss5Passes`, `dlss5GlobalTone` and `dlss5AutoMask` change how it looks. NVIDIA has never written down what they do exactly, so try them. Every extra pass takes the same time again.

### Rays

| Setting | Default | What it does | Not used when |
|---|---|---|---|
| `rayShadows` | `false` | shadows of the main light | `pathTracing` is on |
| `rayAmbientOcclusion` | `false` | darker corners | `rayGlobalIllumination` or `pathTracing` is on. They have it already |
| `rayGlobalIllumination` | `false` | bounce light. It replaces lightmaps and light probes on solid objects | `pathTracing` is on |
| `rayReflections` | `false` | reflections | `pathTracing` is on |
| `pathTracing` | `false` | all light of solid objects | |
| `rayReconstruction` | `true` | NVIDIA's noise filter, together with DLSS | the upscaler is not DLSS, or `rayFast` is on |
| `rayRegeneration` | `false` | AMD's noise filter, for Radeon RX 9000. Not tested | `rayFast` is on |
| `rayBounces` | `2` | 1 to 8, how often light bounces | bounce light, reflections and path tracing are all off |
| `rayCount` | `1` | 1 to 8 rays per pixel. 4 rays halve the noise | no ray effect is on, or `rayFast` is on |
| `raySunSize` | `0.5` | 0 to 5 degrees. The real sun has 0.5. Bigger is softer, 0 is hard | shadows and path tracing are both off |
| `rayOcclusionRadius` | `1` | in meters, how far ambient occlusion looks | ambient occlusion is not used |
| `rayGlass` | `false` | [glass](RAY_TRACING.md#glass) bends what is behind it | bounce light and path tracing are both off |
| `rayFocusedLight` | `false` | bright spots behind glass balls and lenses | `rayGlass` is not used, or shadows and path tracing are both off |
| `rayFocusedLightRays` | `512` | 128 to 1024. The number squared is how many rays | `rayFocusedLight` is not used |
| `rayLimit` | `0` | in meters. Things further away are [URP's normal picture](RAY_TRACING.md#only-near-the-camera) without rays. 0 is everywhere | no ray effect is on |
| `rayFast` | `false` | one bounce ray for 2 x 2 pixels. Path tracing takes about half the time, with more noise | bounce light and path tracing are both off |
| `raySolidLeaves` | `false` | bounce light doesn't see the holes in leaves and fences | bounce light and path tracing are both off |
| `rayDistance` | `0` | in meters. No bounce light further away. 0 is everywhere | bounce light and path tracing are both off |
| `rayLength` | `0` | in meters. Longer bounce rays count as sky. 0 is no limit | bounce light and path tracing are both off |
| `rayKnownLight` | `false` | no new shadow rays where the last picture already has the light | path tracing is off |
| `rayMinSmoothness` | `0.2` | 0 to 1. Rougher surfaces get no ray traced reflections of their own | reflections are off, or path tracing is on |

[Looks or speed](RAY_TRACING.md#looks-or-speed) shows what they cost.

### More

| Setting | Default | What it does | Not used when |
|---|---|---|---|
| `applyMipBias` | `true` | keeps textures sharp while upscaling | |
| `hdrInputOverride` | `-1` | what the upscaler gets: -1 automatic, 0 LDR, 1 HDR | |
| `autoExposure` | `false` | the upscaler finds out by itself how bright the picture is | |
| `debugView` | `false` | AMD's test views | |

## Start settings in the Inspector

Click your camera. In **FrameBoost Camera**, tick **Use Start Settings** and choose the values that your game should start with.

If the player changes something in the menu, the player's choice wins in the built game. **Defaults** in the menu goes back to your values. In the Editor, your values always win.

You have found good values in the menu while playing? In Play mode, open the three-dot menu of the component and click **Take over what is running**, then **Copy Component**. Stop Play mode and click **Paste Component Values**.

## Scripts

```csharp
using FrameBoost;

// Change something, then call Apply.
FrameBoostSettings s = FrameBoostRuntime.Settings;
s.quality = UpscaleQuality.Balanced;
s.frameGeneration = true;
s.pathTracing = true;
s.SetRayQuality(RayQuality.High);
FrameBoostRuntime.Apply();

// Pause Frame Generation in menus and loading screens.
FrameBoostRuntime.GameplayFrames = false;

// Call this after a camera cut or a teleport.
FrameBoostRuntime.RequestHistoryReset();

// What is really running?
Upscaler now = FrameBoostRuntime.EffectiveUpscaler;
```

`Apply` also saves the settings for this player, in PlayerPrefs.

More in `FrameBoostRuntime`:

| Name | What it is |
|---|---|
| `ResetToDefaults()` | back to your start settings |
| `DlssAvailable`, `FsrAvailable`, `FrameGenAvailable`, `ReflexAvailable`, `Dlss5Available` | does it work on this computer? |
| `RayTracingAvailable` | can the graphics card trace rays? Path tracing needs only this |
| `RayEffectsAvailable` | are the other ray effects in this build? |
| `RayReconstructionAvailable`, `RayRegenerationAvailable` | the noise filters from NVIDIA and AMD |
| `EffectiveUpscaler`, `EffectiveFrameGeneration` | what is really used right now |
| `MaxFrameGenMultiplier` | how many frames DLSS can make from one |
| `SetStartupProvider(p)`, `RestartRequired` | the kind of Frame Generation for the next start |
| `RecentLog`, `NativeLog` | the last messages, and an event for new ones |

`FrameBoostPresets` has the presets from the menu: `Save(name)`, `Load(name)`, `Delete(name)`, `Cycle(step)`, `Names`, `Active` and `IsModified`.

`FrameBoostMaterial` is for [light inside materials](RAY_TRACING.md#light-inside-materials). `Of(material)` reads the values, `ApplyTo(material)` writes them.

All of this also compiles for other platforms. In a browser most of it works, see [FrameBoost on a web page](WEB.md). Everywhere else `EffectiveUpscaler` is `Off`, everything that ends in `Available` is false, and `Apply` does nothing.

## Masks

A mask switches effects off in one part of the picture. Or the other way around: the effects are only on there.

1. Click **GameObject > FrameBoost > Mask**. You get a box.
2. Move and scale it.
3. Tick what should be off inside.

| Setting | What it does |
|---|---|
| Where | **Volume**: everything inside a shape. **This Object**: this object and its children. **Layers** and **Tag**: all objects that have them |
| Mesh | the shape. Empty is a cube. It can be any mesh without holes |
| Only Inside | the ticked effects are only on inside |
| Strength | 0 to 1 |
| Soft Edge | in meters, measured inwards. 0 is a hard edge |

What you see inside the mask:

| You ticked | You get |
|---|---|
| Shadows | URP's shadows |
| Bounce Light | the plain light of the sky. Lightmaps don't come back |
| Ambient Occlusion | none |
| Reflections | URP's reflection probes |
| Path Tracing | URP's picture |
| Noise Filter | the noisy rays. Only for FrameBoost's own filter |
| DLSS 5 | the picture without DLSS 5 |

No rays are traced where a mask is fully on. With half of the picture masked, the rays took 38 to 50 % less time in our test.

Particles, glass and other see-through things count as what is behind them. For terrains and particles, use a volume. New objects with the tag are found within a second.

## Things that only the rays see

Two settings of the **FrameBoost Camera** choose what the rays see:

- **Ray Layers**: objects on other layers don't exist for the rays. For a single object, set **Ray Tracing Mode: Off** on its renderer.
- **Only For Rays**: objects on these layers are in reflections and bounce light, but not in the picture itself.

This is good for things that the rays can't see, like a fire from the Visual Effect Graph. Give them a stand-in:

1. Make a new layer, for example "Rays only", and take it out of the **Culling Mask** of your camera.
2. Choose this layer in **Only For Rays**.
3. Put a small ball with a glowing material where the fire is, on this layer.

The ball lights the room and shows up in mirrors, and nobody sees the ball itself.

## Rules for your scene

- One full-screen camera. If several cameras have FrameBoost, the first one gets it.
- The camera needs **Post Processing**. It can't be an overlay camera, and its **Stack** has to be empty.
- **Allow Dynamic Resolution** is off, and **Render Scale** in the URP asset is not above 1.
- Moving objects have **Motion Vectors: Per Object Motion**.
- You don't have to choose anything in **Upscaling Filter** of the URP asset. FrameBoost switches MSAA off by itself.

Your UI stays sharp, because it is drawn afterwards in full size.

When FrameBoost can't run on your camera, it writes the reason to the Console and changes nothing. **Setup** checks all of this too.

## Files that FrameBoost writes

| File | What it is |
|---|---|
| `%LOCALAPPDATA%\FrameBoost\<game>.log` | the log of the last run |
| `%LOCALAPPDATA%\FrameBoost\<game>.cfg` | which Frame Generation the player has chosen |
| `<Game>_Data/Plugins/x86_64/FrameBoost.boot.cfg` | what you have chosen in Setup |
| `ProjectSettings/FrameBoostBuildSettings.json` | the same, in your project |

## Messages and what they mean

| Message | What to do |
|---|---|
| "FrameBoost only works on 64-bit Windows" | Choose Windows in **File > Build Profiles**. |
| "GfxPluginFrameBoost.dll was not loaded" | The game is not built for 64-bit Windows. |
| "The game doesn't run on Direct3D 12" | Open Setup. It can fix this. |
| "FrameBoost is off for ..." | The rest of the message says why. See [Rules for your scene](#rules-for-your-scene). |
| `eDLSSGStatusFailReflexNotDetectedAtRuntime` | A few of these lines are normal in the moment when Frame Generation starts. |
| Build error: several plugins with the same name | The same file is in your project twice. FrameBoost already has NVIDIA's DLSS and Reflex files, so remove the other ones. |

You can ignore `Invalid backbuffer resource extent`, `unsupported alignment`, `Frame rate over 100.00ms`, `Couldn't lock the mutex on async present` and `Out of order frame`. They come from NVIDIA when Frame Generation starts or stops.

If your built game has two different files called `nvngx_dlss.dll`, Unity's own NVIDIA module is installed too. That's fine, FrameBoost uses its own.
