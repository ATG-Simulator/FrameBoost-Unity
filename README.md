# FrameBoost for Unity 6.7+ (URP)

FrameBoost adds DLSS, FSR, Frame Generation, Reflex, ray tracing and path tracing to Unity's Universal Render Pipeline. It's free, including for commercial games, and the full source is in this repository.

![A street at night in front of a restaurant, twice. Left: URP. Right: path tracing, with warmer light and fence shadows on the ground](Documentation~/images/path.jpg)

*Same street, same lights, nothing baked. Left: URP. Right: path tracing.*

Using the Built-in Render Pipeline? Take the [`BiRP` branch](https://github.com/ATG-Simulator/FrameBoost-Unity/tree/BiRP) instead.

- [Features](#features)
- [Requirements](#requirements)
- [Install](#install)
- [Ray tracing](#ray-tracing)
- [DLSS 5](#dlss-5-optional)
- [Shipping your game](#shipping-your-game)
- [Known limitations](#known-limitations)
- [Troubleshooting](#troubleshooting)
- [License](#license)

## Features

- NVIDIA DLSS upscaling, DLAA and Frame Generation
- AMD FSR upscaling and Frame Generation
- NVIDIA Reflex
- [Ray tracing and path tracing](#ray-tracing) on NVIDIA and AMD cards
- An in-game settings menu that you can ship to your players
- [54 PBR materials](Documentation~/MATERIALS.md)
- Experimental DLSS 5 support, which [needs a file you provide](#dlss-5-optional)

RTX cards use DLSS by default, everything else uses FSR.

![Close-up of a spinning wheel: native resolution, Unity's TAA, FSR and DLSS](Documentation~/images/upscaling.jpg)

*Rendered at 1280x720 and upscaled to 1920x1080. The first image is native 1080p for reference.*

## Requirements

- Unity 6.7 (6000.7) or newer with URP. For a new project, pick the **Universal 3D** template in Unity Hub.
- Windows 10 or 11 (64-bit) and a Direct3D 12 graphics card
- DLSS: an NVIDIA RTX card with a recent driver
- DLSS Frame Generation: RTX 40 series or newer
- Ray tracing: NVIDIA RTX, or Radeon RX 6000 and newer

HDRP isn't supported. To check which pipeline your project uses, look at **Render Pipeline Asset** in **Project Settings > Quality** and **Project Settings > Graphics**. If both are empty, you're on the Built-in Render Pipeline.

Upscaling and ray tracing also [run in the browser](Documentation~/WEB.md) with WebGPU. See [Other platforms](#other-platforms) for everything else.

## Install

### 1. Add the package

With [Git](https://git-scm.com/downloads) installed:

1. Open **Window > Package Management > Package Manager**.
2. Click **+ > Install package from git URL**.
3. Paste this URL and click **Install**:

   ```
   https://github.com/ATG-Simulator/FrameBoost-Unity.git
   ```

Without Git, use **Code > Download ZIP** on this page, unpack it somewhere permanent (the project references that folder), then choose **+ > Install package from disk** and select its `package.json`.

FrameBoost is also on [OpenUPM](https://openupm.com). In **Project Settings > Package Manager**, add a scoped registry with the URL `https://package.openupm.com` and the scope `com.atg-simulator.frameboost`, then use **+ > Install package by name** with `com.atg-simulator.frameboost`. Unity will mention that the package isn't signed, which is expected.

### 2. Set up your scene

1. Open the scene with your main camera.
2. Open **Tools > FrameBoost > Setup** and click the fix button next to anything red.

   ![The Setup window with green check marks, and a red cross next to Post Processing is on](Documentation~/images/setup.png)

3. Click **Tools > FrameBoost > Add Menu to Scene** and save the scene.
4. Enter Play mode and press **Shift+F10** to open the menu.

   ![The FrameBoost menu in a running game, with the rows Upscaling, DLSS 5, Frame Generation, Reflex and Ray tracing](Documentation~/images/menu.jpg)

**Upscaling** should say FSR. If it says "no camera uses FrameBoost", the Console has the reason.

### 3. Make a build

Only FSR upscaling and ray tracing run in the Editor. DLSS, Reflex and Frame Generation need a build:

1. In **File > Build Profiles**, choose **Windows** and click **Build And Run**.
2. Press **Shift+F10** in the game. On an RTX card, **Upscaling** now says DLSS.

All DLLs except the one for DLSS 5 come with the package, so there's nothing else to download.

### 4. Frame Generation

Turn it on in the **Frame Generation** row of the menu. DLSS Frame Generation requires Reflex, which is on by default. You don't need a frame limit.

### FSR versions

AMD's loader picks the newest version the card supports:

| Graphics card | Upscaler |
|---|---|
| Radeon RX 9000, 7000 and 6000, Ryzen AI Max 300 and 400 | FSR 4 (4.1.2), [according to AMD](https://gpuopen.com/learn/amd-fsr-sdk-2-4-rx-6000-ryzen-apus/) |
| Everything else, including NVIDIA | FSR 3.1.6 |

The **Statistics** tab of the menu shows which one is running.

## Ray tracing

Everything here is off by default. To turn it on:

1. Open **Tools > FrameBoost > Setup** and tick **Ray tracing in builds**. Builds take longer after this because more shader variants are kept.
2. Press **Shift+F10** in the game and turn on **Ray tracing**.
3. Expand the row and pick the effects you want.

The same settings are in the Inspector, on the camera's **FrameBoost Camera** component. Your materials and scene don't need changes.

**Ray quality** (Fast, Balanced, High, Ultra) is the setting to start with. Balanced is the default. For what each option costs, see [Quality and performance](Documentation~/RAY_TRACING.md#quality-and-performance).

### Path tracing

Computes all lighting in one pass: sun, lamps, sky, emissive surfaces, shadows and reflections. It gives the best image, and it's cheaper than running shadows, bounce light and reflections together. It replaces those three and ambient occlusion. The image at the top of this page uses it.

### Shadows

![A living room in the sun. Left: URP's shadows. Right: ray traced shadows, sharp at the object and soft further away](Documentation~/images/shadows.jpg)

Main light shadows that are sharp at the contact point and soften with distance.

![The same shadow with a sun size of 0, 0.5 and 3](Documentation~/images/sunsize.jpg)

**Sun size** sets the softness. The real sun is about 0.5 degrees.

### Bounce light

![A living room. Left: without bounce light. Right: the sun on the floor lights up the whole room](Documentation~/images/bounce.jpg)

Real-time global illumination, no baking required.

![The same breakfast room with 1, 2 and 4 bounces](Documentation~/images/bounces.jpg)

More **Bounces** brighten corners and other areas that only get indirect light.

### Ambient occlusion

![A living room. Left: without. Right: the corners and the areas under the furniture are darker](Documentation~/images/occlusion.jpg)

Bounce light already includes it, so use this one on its own.

### Reflections

![Mirror balls in a living room. Left: URP's blurry reflections. Right: the balls show the room](Documentation~/images/reflections.jpg)

Unlike screen space reflections, these include objects outside the camera's view.

### Emissive materials

![A dark room with a neon ring, a glowing ball and a light strip. Left: they light nothing. Right: they light up the room](Documentation~/images/glow.jpg)

Anything with **Emission** lights the scene. Needs bounce light or path tracing.

### Glass

![A glass ball, a blue glass ring and an orange block in front of a checkered wall. Top: plain transparency. Bottom: refraction, with caustics on the floor](Documentation~/images/refraction.jpg)

Assign a material with the **FrameBoost/Glass** shader and turn on **Glass** in the menu. It can be clear, tinted, frosted, solid or a thin sheet. **Focused light** adds caustics. [More about glass](Documentation~/RAY_TRACING.md#glass)

### Light inside materials

![A skin-colored ball in front of a lamp, a wax candle with a marble ball and a jade ring, and curtains in the sun. Top: without light inside. Bottom: with it](Documentation~/images/inside.jpg)

Translucency for leaves, cloth and paper, and subsurface scattering for skin, wax and marble. Select a material and open **FrameBoost: light inside** at the top of its Inspector. [Suggested values](Documentation~/RAY_TRACING.md#light-inside-materials)

### Materials

![Five balls: rough metal, a normal map, a metallic map, an occlusion map and an emission map. Top: URP. Bottom: path tracing](Documentation~/images/materials.jpg)

URP materials work with all of their maps, and so do Lit graphs from Shader Graph.

The package also has a [library of 54 materials](Documentation~/MATERIALS.md) and a tool that builds a material from downloaded textures.

![Balls with all materials of the library, from cloth and wood to metal and glass](Documentation~/images/library.jpg)

![Three dark red balls with a clear coat of 0, 0.5 and 1](Documentation~/images/coat.jpg)

**Clear Coat** from Complex Lit is supported.

### Light cookies

![A lamp with a striped cookie in a living room. Left: URP. Right: path tracing, the stripes light up the room](Documentation~/images/cookies.jpg)

The **Cookie** of a light also affects its bounced light.

### Terrain, vegetation, characters and particles

![A lake in front of hills with trees and a campfire. Left: URP. Right: the lake reflects the hills and the trees](Documentation~/images/nature.jpg)

All of these are visible to rays. Particles, trails and lines [have to be enabled per renderer](Documentation~/RAY_TRACING.md#particles-trails-and-lines).

### Denoising

![A bar at night with one ray per pixel: noisy without a filter, clean with FrameBoost's filter and with DLSS Ray Reconstruction](Documentation~/images/denoisers.jpg)

FrameBoost has its own denoiser that runs on every card. With DLSS it uses Ray Reconstruction instead. AMD's Ray Regeneration for Radeon RX 9000 is available as an experimental option.

![The same bar with 1 and 4 rays per pixel without a filter, and with 1 ray and the filter](Documentation~/images/rays.jpg)

Raising **Rays per pixel** reduces noise at the source, but the cost grows with every ray. 1 is fine for most games.

### Masks

![Two mirror balls and a green box. In the lower image a mask covers the right half, so the ball there has no ray traced reflections](Documentation~/images/masks.jpg)

A mask turns effects off in part of the image, or on only there. Create one with **GameObject > FrameBoost > Mask**. [More about masks](Documentation~/GUIDE.md#masks)

![A dark room. Left: nothing. Right: lit by a ball that is only visible in the mirrors](Documentation~/images/onlyrays.jpg)

**Only For Rays** on the camera picks layers that rays can hit but the camera doesn't draw. In this example a glowing ball lights the room and shows up in the mirrors without being visible itself.

### Faster rays

![The same bar with Fast rays off and on. With it the image is slightly noisier](Documentation~/images/fast.jpg)

These are under **Fine tuning**:

- **Fast rays** cuts path tracing time roughly in half, with more noise.
- **Solid leaves** helps in scenes with a lot of foliage or fences.
- **Bounce up to** limits how far from the camera bounce light is traced.
- [**Rays up to**](Documentation~/RAY_TRACING.md#limiting-rays-by-distance) limits all rays by distance. In large open scenes this one saves the most.

Costs, glass, custom shaders and limitations are covered in the [ray tracing docs](Documentation~/RAY_TRACING.md).

## DLSS 5 (optional)

DLSS 5 is an extra AI pass at the end of the frame. Support for it is experimental, and nothing else depends on it.

It needs `nvngx_dlssnr.dll`, which can't be redistributed and has no public download from NVIDIA that we know of. If you have a copy:

1. Put it directly in your project's `Assets` folder (`YourProject/Assets/nvngx_dlssnr.dll`).
2. Build and run the game.
3. Press **Shift+F10** and turn on **DLSS 5**.

A few things to know first:

- FrameBoost doesn't verify this DLL, so only use a copy from a source you trust.
- The original file reportedly runs on RTX 50 cards only. RTX 20, 30 and 40 cards need a modified version.
- NVIDIA doesn't support using it this way.
- Unity copies the DLL into your build. Remove it before sharing the build or the project, unless NVIDIA has given you permission.

### DLSS 5 on AMD RX 9000 cards

NVIDIA's file doesn't run on AMD hardware, so FrameBoost uses [DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD) by mochizuki0323, which is included in the package. This path hasn't been tested on an RX 9000 card yet.

1. Install the latest AMD driver.
2. Put `nvngx_dlssnr.dll` in `Assets` as above. It has to be version 310.9.16 (faster) or 310.8.0.
3. Build the game. The Console confirms with "This build has DLSS 5 for AMD Radeon RX 9000 too", or shows a warning with the reason if something went wrong.
4. Run the game and press **Shift+F10**. The **DLSS 5** row shows whether it's running. Details are logged to `%LOCALAPPDATA%\FrameBoost\dlss5_amd.txt`.

This adds about 200 MB to the build. To leave it out, turn off **DLSS 5 for AMD RX 9000** in **Tools > FrameBoost > Setup**.

The build also contains NVIDIA's neural network, extracted from your DLL. NVIDIA's license restricts it to computers with NVIDIA cards, so check the terms before distributing a build like this.

The relevant source is in `src~/src/fb_nr.cpp`, `src~/amd` and `src~/third_party/dlssnr-amd`.

## Third-party files

Unmodified copies from each project's own releases, in `Runtime/Plugins/x86_64` unless noted otherwise:

| Files | Source |
|---|---|
| `sl.*.dll`, `nvngx_dlss.dll`, `nvngx_dlssg.dll`, `nvngx_dlssd.dll` | [NVIDIA Streamline 2.14.1](https://github.com/NVIDIA-RTX/Streamline/releases/tag/v2.14.1), `bin/x64` |
| `amd_fidelityfx_*.dll` | [AMD FSR SDK 2.4.0](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/tree/v2.4.0/Kits/FidelityFX/signedbin), `Kits/FidelityFX/signedbin` |
| `DLSS5-AMD~/dlssnr-amd` | [DLSSNR-AMD 0.1.2-alpha-hotfix](https://gitlab.com/mochizuki0323/DLSSNR-AMD/-/releases/v0.1.2-alpha-hotfix) |

Built from source in this repository:

| Files | Source |
|---|---|
| `GfxPluginFrameBoost.dll`, `nvngx.dll` | `src~` |
| `DLSS5-AMD~/FrameBoostNrAmd.dll`, `DLSS5-AMD~/dlssnr_extract_model.exe` | `src~/amd` and `src~/third_party/dlssnr-amd` |

### Removing the NVIDIA files

FSR and ray tracing work without them. DLSS, Reflex and DLSS 5 don't.

1. Install FrameBoost from disk (the ZIP). Unity keeps Git and OpenUPM packages read-only.
2. Close Unity.
3. In `Runtime/Plugins/x86_64`, delete the 7 files starting with `sl.`, plus `nvngx_dlss.dll`, `nvngx_dlssg.dll` and `nvngx_dlssd.dll`, along with their `.meta` files.

To put them back, download [streamline-sdk-v2.14.1.zip](https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.1/streamline-sdk-v2.14.1.zip) and copy the same 10 files from `bin/x64` (not from the `development` folder).

## Other platforms

**Web:** upscaling, ray tracing and path tracing run in browsers with WebGPU. DLSS, FSR and Frame Generation don't. See [FrameBoost on the web](Documentation~/WEB.md) for setup, performance and limits.

**Android, iOS, Linux, macOS, consoles:** FrameBoost stays inactive. You can leave the package installed. Its libraries and shaders are stripped from those builds, and scripts that use its API still compile.

Play mode follows the platform selected in **File > Build Profiles**, so check that first if FrameBoost is off in the Editor.

## Shipping your game

Your build contains files from NVIDIA and AMD, so their licenses apply to it. The full texts are in [LICENSE](LICENSE).

- NVIDIA requires its logo on your splash screen, in the credits and in the About box. You also have to [notify NVIDIA](https://developer.nvidia.com/sw-notification) before a commercial release.
- Mention FrameBoost somewhere in the game and include the `LICENSE` file. It also contains the notices required by AMD, NVIDIA and DLSSNR-AMD.

DLSS and FSR need the [Microsoft Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe) on the player's PC. Most have it already. If neither starts, this is the first thing to install.

## Known limitations

- One full-screen camera. Split screen and VR aren't supported. Other cameras, such as a minimap, aren't affected.
- The camera needs **Post Processing** on and an empty camera **Stack**. Setup checks both.
- Moving objects need **Motion Vectors: Per Object Motion**, otherwise they can leave trails. Particles and transparent objects can ghost slightly either way.
- Pause Frame Generation in menus and loading screens with `FrameBoostRuntime.GameplayFrames = false;`
- Ray tracing has [its own list](Documentation~/RAY_TRACING.md#limitations).

FrameBoost is developed and tested on an RTX 4090 and an integrated AMD RDNA 2 GPU. FSR 4, FSR Ray Regeneration, DLSS 5 on AMD and Intel GPUs are untested. [Testing](Documentation~/TESTING.md) lists the covered configurations.

## Troubleshooting

| Problem | Solution |
|---|---|
| Nothing happens | Open **Tools > FrameBoost > Setup** and fix whatever is red. |
| No DLSS | The menu shows the reason. DLSS needs an RTX card, a recent driver and a build. It never runs in the Editor. |
| No Frame Generation | Select it in the menu and restart the game. Also enable "Hardware-accelerated GPU scheduling" in Windows. |
| Frame Generation is on, but the game isn't smoother | Click the game window. NVIDIA pauses Frame Generation when the window loses focus. |
| Path tracing is the only ray tracing option | Tick **Ray tracing in builds** in **Tools > FrameBoost > Setup** and rebuild. |
| The game freezes briefly when ray tracing is turned on (AMD) | The driver is compiling shaders. This happens once per PC and takes [a few seconds](Documentation~/RAY_TRACING.md#first-start-on-amd-cards). |
| Particles are missing in reflections | Their **Ray Tracing Mode** is off. [How to change it](Documentation~/RAY_TRACING.md#particles-trails-and-lines) |
| DLSS and FSR both missing on some PCs | Install the [Microsoft Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe). |
| Anything else | Open **Log** in the menu and click **Copy diagnostics**. |

## Documentation

- [Guide](Documentation~/GUIDE.md): menu, settings, scripting API, masks
- [Ray tracing](Documentation~/RAY_TRACING.md): performance, materials, glass, limitations
- [Materials](Documentation~/MATERIALS.md): the library and making your own
- [Web](Documentation~/WEB.md): WebGPU setup and limits
- [Testing](Documentation~/TESTING.md): covered configurations and how to run the tests
- [Architecture](Documentation~/ARCHITECTURE.md) and [conventions](Documentation~/CONVENTIONS.md): for working on the code
- [Changelog](CHANGELOG.md)

The **Artifact Bench** sample is a test scene for upscalers. You'll find it in the Package Manager, on FrameBoost's **Samples** tab.

## Contributing

Help is especially useful with:

- Testing on Radeon RX 6000, 7000 and 9000, and on RTX cards other than the 4090
- Wind animation for vegetation in the ray tracing scene, which is currently static
- Visual Effect Graph support in the ray tracing scene
- Sharper shadows from many small lights, which the denoiser currently blurs

### Development setup

1. Create a URP project with Unity 6000.7 on Windows, with Direct3D 12 as the first graphics API.
2. Clone this repository and add it with **+ > Install package from disk** in the Package Manager.
3. [Enable the tests](Documentation~/TESTING.md#editor-tests) in the project's manifest.

[Architecture](Documentation~/ARCHITECTURE.md) explains the code. Read [Conventions](Documentation~/CONVENTIONS.md) before you touch jitter, motion vectors, depth or matrices. The C++ plugin is in `src~` and has [its own build steps](Documentation~/TESTING.md#native-plugin).

### Pull requests

- Run the EditMode tests, then try your change in the Editor and in a build. DLSS, Reflex, Frame Generation and DLSS 5 only run in a build.
- Move the camera and check the edges. Most mistakes only show up in motion.
- Test ray tracing changes on both an AMD and an NVIDIA card, at the same resolution, with everything enabled, and while the scene changes at runtime. Read [Pitfalls](Documentation~/ARCHITECTURE.md#pitfalls) first.
- Add a line to the [changelog](CHANGELOG.md).
- Every file needs its `.meta` file, except in folders ending with `~`.
- Don't modify files from URP, NVIDIA or AMD, and never commit `nvngx_dlssnr.dll`.
- List the graphics cards you tested on and anything you couldn't test.

## Image credits

The scenes in the screenshots aren't part of the package. Some of their materials and lights were changed.

- Street and bar: *Amazon Lumberyard Bistro*, [NVIDIA ORCA](https://developer.nvidia.com/orca/amazon-lumberyard-bistro), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)
- Passage with the curtains: *Sponza* by Frank Meinl and Crytek, with work by Morgan McGuire, Kristijonas Jalnionis and [alexmalyutindev](https://github.com/alexmalyutindev/sponza-unity-urp), [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)
- Living room by Jay, from [Benedikt Bitterli](https://benedikt-bitterli.me/resources/), [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)

## License

FrameBoost's own code is licensed under the GNU LGPL v3 with a linking exception:

- Free to use, including in commercial games.
- Your game's code stays yours.
- If you distribute a modified FrameBoost, you have to share your changes under the same license.

The full terms are in [LICENSE](LICENSE), along with the separate licenses for the files from NVIDIA, AMD, Unity and DLSSNR-AMD. FrameBoost comes without warranty.

FrameBoost is an independent project and isn't affiliated with NVIDIA, AMD or Unity. NVIDIA, GeForce RTX, DLSS, Reflex and Streamline are trademarks of NVIDIA Corporation. AMD, FidelityFX and FSR are trademarks of Advanced Micro Devices, Inc. Unity is a trademark of Unity Technologies.

## Author

ImDanoush, `@ImDanoush` on [YouTube](https://www.youtube.com/@ImDanoush), [Instagram](https://www.instagram.com/ImDanoush) and [Twitter / X](https://x.com/ImDanoush). Website: [atg-simulator.com](https://atg-simulator.com)
