# FrameBoost for Unity 6 (Built-in Render Pipeline)

FrameBoost adds DLSS, FSR, Frame Generation and Reflex to Unity's Built-in Render Pipeline. It's free, including for commercial games, and the full source is in this repository.

This is the `BiRP` branch. For URP, use [FrameBoost 2](https://github.com/ATG-Simulator/FrameBoost-Unity), which also has ray tracing and path tracing.

- [Features](#features)
- [Requirements](#requirements)
- [Install](#install)
- [DLSS 5](#dlss-5-optional)
- [Shipping your game](#shipping-your-game)
- [Known limitations](#known-limitations)
- [Troubleshooting](#troubleshooting)
- [License](#license)

## Features

- NVIDIA DLSS upscaling, DLAA and Frame Generation
- AMD FSR upscaling and Frame Generation
- NVIDIA Reflex
- An in-game settings menu that you can ship to your players
- Post Processing v2 integration
- Experimental DLSS 5 support, which [needs a file you provide](#dlss-5-optional)

RTX cards use DLSS by default, everything else uses FSR.

## Requirements

- Unity 6 (6000.0) or newer with the Built-in Render Pipeline. For a new project, pick the **3D (Built-In Render Pipeline)** template in Unity Hub. **Universal 3D** is URP.
- Windows 10 or 11 (64-bit) and a Direct3D 12 graphics card
- DLSS: an NVIDIA RTX card with a recent driver
- DLSS Frame Generation: RTX 40 series or newer, and "Hardware-accelerated GPU scheduling" enabled in Windows

HDRP isn't supported. If you don't know which pipeline your project uses, install FrameBoost and check the **Built-in Render Pipeline** row in **Tools > FrameBoost > Setup**.

## Install

### 1. Add the package

With [Git](https://git-scm.com/downloads) installed:

1. Open **Window > Package Manager** (**Window > Package Management > Package Manager** in newer versions).
2. Click **+ > Install package from git URL**.
3. Paste this URL and click **Install**:

   ```
   https://github.com/ATG-Simulator/FrameBoost-Unity.git#BiRP
   ```

   Without `#BiRP` at the end you get the URP version.

Without Git, use **Code > Download ZIP** on the [`BiRP` branch](https://github.com/ATG-Simulator/FrameBoost-Unity/tree/BiRP), unpack it somewhere permanent (the project references that folder), then choose **+ > Install package from disk** and select its `package.json`.

FrameBoost is also on [OpenUPM](https://openupm.com):

1. In **Project Settings > Package Manager**, add a scoped registry with the URL `https://package.openupm.com` and the scope `com.atg-simulator.frameboost`.
2. In the Package Manager, use **+ > Install package by name** with the name `com.atg-simulator.frameboost` and the version `1.1.0`.

Enter the version, otherwise you may get version 2, which is for URP. Don't update to version 2 in the Package Manager either. Unity 6.3 and newer mention that the package isn't signed, which is expected.

If you installed 1.0.0 from the URL without `#BiRP`, install it again with the URL above.

### 2. Set up your scene

1. Open **Tools > FrameBoost > Setup** and fix anything red.
2. Turn FrameBoost on for your camera:
   - With Post Processing v2: **Tools > FrameBoost > Add FrameBoost to Post Processing Profiles in Scene**
   - Without it: **Tools > FrameBoost > Add to Main Camera**
3. Click **Tools > FrameBoost > Add Menu to Scene** and save the scene.
4. Enter Play mode and press **Shift+F10** to open the menu.

**Upscaling** should say FSR. If it says "no camera uses FrameBoost", repeat step 2.

### 3. Make a build

Only FSR upscaling runs in the Editor. DLSS, Reflex and Frame Generation need a build:

1. In **File > Build Profiles**, choose **Windows** and click **Build And Run**.
2. Press **Shift+F10** in the game. On an RTX card, **Upscaling** now says DLSS.

All DLLs except the one for DLSS 5 come with the package, so there's nothing else to download.

### 4. Frame Generation

Turn it on in the **Frame Generation** row of the menu. DLSS Frame Generation requires Reflex, so FrameBoost turns Reflex on with it. You don't need a frame limit.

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

NVIDIA's file doesn't run on AMD hardware, so FrameBoost uses [DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD) by mochizuki0323, which is included in the package. This path hasn't been tested on an RX 9000 card yet. Other AMD cards and Intel cards can't run it.

1. Install the latest AMD driver.
2. Put `nvngx_dlssnr.dll` in `Assets` as above. It has to be version 310.9.16 (faster) or 310.8.0. Copies modified for older RTX cards work too, as long as the network inside is unchanged.
3. Build the game. The Console confirms with "This build has DLSS 5 for AMD Radeon RX 9000 too", or shows a warning with the reason if something went wrong.
4. Run the game and press **Shift+F10**. The **DLSS 5** row shows whether it's running. Details are logged to `%LOCALAPPDATA%\FrameBoost\dlss5_amd.txt`.

The author of DLSSNR-AMD develops it on an RX 9070 XT, mainly on Linux, and measured these times per frame with 310.9.16:

| Resolution | Time |
|---|---|
| 1080p | 3 to 5 ms |
| 1440p | 5 to 8 ms |
| 4K | 12 to 17 ms |

This adds about 200 MB to the build. To leave it out, turn off **DLSS 5 for AMD RX 9000** in **Tools > FrameBoost > Setup**.

The build also contains NVIDIA's neural network, extracted from your DLL. NVIDIA's license restricts it to computers with NVIDIA cards, so check the terms before distributing a build like this.

The relevant source is in `src~/src/fb_nr.cpp`, `src~/amd` and `src~/third_party/dlssnr-amd`.

## Third-party files

Unmodified copies from each project's own releases, in `Runtime/Plugins/x86_64` unless noted otherwise:

| Files | Source |
|---|---|
| `sl.*.dll`, `nvngx_dlss.dll`, `nvngx_dlssg.dll` | [NVIDIA Streamline 2.14.1](https://github.com/NVIDIA-RTX/Streamline/releases/tag/v2.14.1), `bin/x64` |
| `amd_fidelityfx_*.dll` | [AMD FSR SDK 2.4.0](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/tree/v2.4.0/Kits/FidelityFX/signedbin), `Kits/FidelityFX/signedbin` |
| `DLSS5-AMD~/dlssnr-amd` | [DLSSNR-AMD 0.1.2-alpha-hotfix](https://gitlab.com/mochizuki0323/DLSSNR-AMD/-/releases/v0.1.2-alpha-hotfix), plus a `LICENSES.txt` |

Built from source in this repository:

| Files | Source |
|---|---|
| `GfxPluginFrameBoost.dll`, `nvngx.dll` | `src~` |
| `DLSS5-AMD~/FrameBoostNrAmd.dll`, `DLSS5-AMD~/dlssnr_extract_model.exe` | `src~/amd` and `src~/third_party/dlssnr-amd` |

### Removing the NVIDIA files

FSR works without them. DLSS, Reflex and DLSS 5 don't.

| File | Used by |
|---|---|
| `sl.interposer.dll`, `sl.common.dll` | all NVIDIA features |
| `sl.dlss.dll`, `nvngx_dlss.dll` | DLSS, DLAA |
| `sl.dlss_g.dll`, `nvngx_dlssg.dll` | DLSS Frame Generation |
| `sl.reflex.dll`, `sl.pcl.dll` | Reflex |

1. Install FrameBoost from disk (the ZIP). Unity keeps Git and OpenUPM packages read-only.
2. Close Unity.
3. In `Runtime/Plugins/x86_64`, delete these 8 files along with their `.meta` files.

To put them back, close Unity, download [streamline-sdk-v2.14.1.zip](https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.1/streamline-sdk-v2.14.1.zip) (263 MB) and copy the same 8 files from `bin/x64` (not from the `development` folder). Other Streamline versions are untested.

## Other platforms

FrameBoost only runs on Windows, but you can leave the package installed when you build for Android, iOS, the web, Linux, macOS or consoles. Its libraries and shaders are stripped from those builds, and scripts that use its API still compile. The menu doesn't open there, and no setting has an effect, including the frame limit.

Play mode follows the platform selected in **File > Build Profiles**, so check that first if FrameBoost is off in the Editor.

## Shipping your game

Your build contains files from NVIDIA and AMD, so their licenses apply to it. The full texts are in [LICENSE](LICENSE).

- NVIDIA requires its logo on your splash screen, in the credits and in the About box. You also have to [notify NVIDIA](https://developer.nvidia.com/sw-notification) before a commercial release.
- Mention FrameBoost somewhere in the game and include the `LICENSE` file. It also contains the notices required by AMD, NVIDIA and DLSSNR-AMD.

DLSS and FSR need the [Microsoft Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe) on the player's PC. Most have it already. If neither starts, this is the first thing to install.

## Known limitations

- One full-screen camera. Split screen and VR aren't supported.
- MSAA is turned off on that camera, since DLSS and FSR do the anti-aliasing. Don't use TAA in Post Processing v2 either.
- Moving objects need **Motion Vectors: Per Object Motion**, otherwise they can leave trails. Particles and transparent objects can ghost slightly either way.
- Pause Frame Generation in menus and loading screens with `FrameBoostRuntime.GameplayFrames = false;`

FrameBoost is developed and tested on an RTX 4090 and an integrated AMD RDNA 2 GPU. DLSS 5 on AMD and Intel GPUs are untested. [Testing](Documentation~/TESTING.md) lists the covered configurations.

## Troubleshooting

| Problem | Solution |
|---|---|
| Nothing happens | Open **Tools > FrameBoost > Setup** and fix whatever is red. If the **Built-in Render Pipeline** row is red, your project uses URP or HDRP. |
| No DLSS | The menu shows the reason. DLSS needs an RTX card, a recent driver and a build. It never runs in the Editor. |
| No Frame Generation | Select it in the menu and restart the game. Also enable "Hardware-accelerated GPU scheduling" in Windows. |
| Frame Generation is on, but the game isn't smoother | Click the game window. NVIDIA pauses Frame Generation when the window loses focus. |
| The image turns red or pink with DLSS 5 | Your post-processing has no tone mapping. Turn it on in **Color Grading > Tonemapping**, or set **Settings > Upscaler input** to **HDR** in the menu. |
| DLSS 5 doesn't run on an AMD card | The **DLSS 5** row in the menu shows the reason. It needs an RX 9000 card, a recent driver and [the right file version](#dlss-5-on-amd-rx-9000-cards). |
| DLSS and FSR both missing on some PCs | Install the [Microsoft Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe). |
| Anything else | Open **Log** in the menu and click **Copy diagnostics**. |

## Documentation

- [Guide](Documentation~/GUIDE.md): menu, Post Processing v2, settings, scripting API
- [Testing](Documentation~/TESTING.md): covered configurations and how to run the tests
- [Architecture](Documentation~/ARCHITECTURE.md) and [conventions](Documentation~/CONVENTIONS.md): for working on the code
- [Changelog](CHANGELOG.md)

The **Artifact Bench** sample is a test scene for upscalers. You'll find it in the Package Manager, on FrameBoost's **Samples** tab.

## Contributing

Test results from other cards are especially useful: Radeon RX 6000, 7000 and 9000, and RTX cards other than the 4090.

To work on the package, clone the `BiRP` branch, add it to a Built-in Render Pipeline project with **+ > Install package from disk**, and [enable the tests](Documentation~/TESTING.md#editor-tests). [Architecture](Documentation~/ARCHITECTURE.md) explains the code. Read [Conventions](Documentation~/CONVENTIONS.md) before you touch jitter, motion vectors, depth or matrices.

Never commit `nvngx_dlssnr.dll`.

## License

FrameBoost's own code is licensed under the GNU LGPL v3 with a linking exception:

- Free to use, including in commercial games.
- Your game's code stays yours.
- If you distribute a modified FrameBoost, you have to share your changes under the same license.

The full terms are in [LICENSE](LICENSE), along with the separate licenses for the files from NVIDIA, AMD, Unity and DLSSNR-AMD. FrameBoost comes without warranty.

FrameBoost is an independent project and isn't affiliated with NVIDIA, AMD or Unity. NVIDIA, GeForce RTX, DLSS, Reflex and Streamline are trademarks of NVIDIA Corporation. AMD, FidelityFX and FSR are trademarks of Advanced Micro Devices, Inc. Unity is a trademark of Unity Technologies.

## Author

ImDanoush, `@ImDanoush` on [YouTube](https://www.youtube.com/@ImDanoush), [Instagram](https://www.instagram.com/ImDanoush) and [Twitter / X](https://x.com/ImDanoush). Website: [atg-simulator.com](https://atg-simulator.com)
