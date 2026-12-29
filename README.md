# FrameBoost for Unity 6.7 (URP)

**Does your project use the Built-in Render Pipeline?** This version will not work there. Use the [branch `BiRP`](https://github.com/ATG-Simulator/FrameBoost-Unity/tree/BiRP) instead.

FrameBoost makes your Unity game run at higher frame rates. This version is for games that use the Universal Render Pipeline (URP).

It adds:

- NVIDIA DLSS: upscaling, DLAA and Frame Generation
- AMD FSR: upscaling and Frame Generation
- NVIDIA Reflex, for lower input delay
- [ray tracing and path tracing](#ray-tracing-optional), if you want it: shadows, bounce light, ambient occlusion and reflections, for NVIDIA and AMD cards
- a menu to change the settings while you play
- DLSS 5 as an experiment, for NVIDIA cards and [AMD RX 9000 cards](#dlss-5-on-amd-rx-9000-cards-please-help-us-test). It [needs one extra file](#dlss-5-optional).

FrameBoost picks what the player's graphics card supports. If DLSS is not available, it uses FSR.

FrameBoost is an independent project by [ImDanoush](#author). It is not made, approved or supported by NVIDIA, AMD or Unity.

## What you need

- **Unity 6.7** (6000.7) with the **Universal Render Pipeline (URP)**. Older Unity versions and HDRP do not work.
  - For a new project, choose the template **Universal 3D** in Unity Hub.
  - Not sure what your project uses? Open **Edit > Project Settings > Quality**. If **Render Pipeline Asset** is empty there and also in **Graphics**, it is the Built-in Render Pipeline.
- 64-bit Windows 10 or 11 and a graphics card with Direct3D 12.
  - Your game can have other platforms, too. See [Other platforms](#other-platforms).
- For DLSS: an NVIDIA RTX card with an up-to-date driver.
- For ray tracing: a card that can do it, for example NVIDIA RTX or AMD Radeon RX 6000 and newer.
- For DLSS Frame Generation: an RTX 40 card or newer, "Hardware-accelerated GPU scheduling" switched on in Windows, and Reflex switched on in the menu. See [Step 4](#step-4-switch-on-frame-generation).

## Install

### Step 1: Install the package

There are three ways. Take the one you like better.

**From GitHub.** You need [Git](https://git-scm.com/downloads) on your computer.

1. In Unity, open **Window > Package Manager**. In newer versions it is **Window > Package Management > Package Manager**.
2. Click **+**, then **Install package from git URL**.
3. Paste this and click **Install**:

   ```
   https://github.com/ATG-Simulator/FrameBoost-Unity.git
   ```

**From OpenUPM.** No Git needed. [OpenUPM](https://openupm.com) is a free package server for Unity.

1. In Unity, open **Edit > Project Settings > Package Manager**. Under **Scoped Registries**, fill in this and save it:
   - **Name:** `OpenUPM`
   - **URL:** `https://package.openupm.com`
   - **Scope(s):** `com.atg-simulator.frameboost`
2. Open **Window > Package Manager**. In newer versions it is **Window > Package Management > Package Manager**.
3. Click **+**, then **Install package by name**. Fill in this and click **Install**:
   - **Name:** `com.atg-simulator.frameboost`

Unity 6.3 and newer say that the package has no signature. That is expected, FrameBoost is not signed yet.

**From a folder.** No Git needed.

1. Open the [FrameBoost page on GitHub](https://github.com/ATG-Simulator/FrameBoost-Unity), click **Code**, then **Download ZIP**. Unpack the zip. Keep the folder, because your project uses it from there.
2. In Unity, open **Window > Package Manager**. In newer versions it is **Window > Package Management > Package Manager**.
3. Click **+**, then **Install package from disk**, and select `package.json` in that folder.

**Did you use FrameBoost 1.0 in a project with the Built-in Render Pipeline?** Then install it again with this address: `https://github.com/ATG-Simulator/FrameBoost-Unity.git#BiRP`. The address without `#BiRP` is now the URP version.

### Step 2: Switch it on

1. Open the scene with your main camera.
2. Open **Tools > FrameBoost > Setup** and fix everything that is red. Most rows have a button that does it for you.
3. Click **Tools > FrameBoost > Add Menu to Scene**.
4. Save the scene, press Play, and press **Shift+F10** to open the menu.

The **Upscaling** row should show **FSR**. If it shows "no camera uses FrameBoost", look at the Console. FrameBoost writes the reason there.

### Step 3: Build and run your game

In the Unity Editor, only FSR upscaling and [ray tracing](#ray-tracing-optional) work. That is normal. To use DLSS, Reflex and Frame Generation, build your game:

1. Open **File > Build Profiles** and choose **Windows**.
2. Click **Build And Run**.
3. In your game, press **Shift+F10**. On an RTX card, the **Upscaling** row should now show **DLSS**. On other cards it shows **FSR**.

That's it. You do not have to download anything else, and neither do your players.

Only if you also want DLSS 5: paste your own `nvngx_dlssnr.dll` directly into the `Assets` folder of your project and build again. Please read [DLSS 5](#dlss-5-optional) first.

If you want to see the differences first, try the sample **Artifact Bench**. It is a test scene with typical upscaling problems. In the **Package Manager**, select **FrameBoost**, open the **Samples** tab and click **Import**.

### Step 4: Switch on Frame Generation

**With DLSS, Reflex must be on before Frame Generation.** Do it in this order in the menu:

1. Switch on **Reflex + frame limit**. It is on from the start, so you only have to do this if it was switched off.
2. Switch on **Frame Generation**.

Leave Reflex on while Frame Generation runs. Without Reflex, NVIDIA adds no pictures, and the log fills with the error `eDLSSGStatusFailReflexNotDetectedAtRuntime`.

You do not have to choose a frame limit. It can stay at **Off**. FSR Frame Generation does not need Reflex.

## Ray tracing (optional)

FrameBoost can also trace rays in your game. This is switched off at first, because it takes time in every frame.

| Effect | What it does |
|---|---|
| Shadows | Shadows of the main light. They are sharp where an object touches the ground, and softer further away. |
| Bounce light | Light that comes back from walls and floors. It replaces baked light on solid objects. |
| Ambient occlusion | Darker corners. You do not need it together with bounce light, which already has it. |
| Reflections | They also show things that are outside the picture. |
| Path tracing | All light of solid objects at once, instead of the four effects above. |

You do not have to change your materials or your scene.

1. Open **Tools > FrameBoost > Setup** and switch on **Ray tracing in builds**. This adds a small part to your URP renderer, so that Unity keeps the shaders for the effects. Your build gets bigger and takes longer. Path tracing works without this step.
2. Press **Shift+F10** in your game, open the **Home** tab and switch on **Ray tracing**. Click on the row to choose the effects.
3. Only if your game has lit materials with other shaders than URP's own, for example from Shader Graph: open **Edit > Project Settings > Graphics**, find **Shader Stripping** and set **Lightmap Modes** to **Custom**. Keep **Realtime Non-Directional** switched on, and the modes that your baked lights use. Switch the others off, because every mode makes building longer. Unity then keeps the part of these shaders that tells the rays their colours. Without this step, the rays in a built game only know the main texture and the main colour of these materials.

It also works in the Editor, in Play mode.

A few rays per pixel give a noisy picture, so the noise has to be removed. FrameBoost has three ways to do that:

- **Our own denoiser** works on every card.
- **DLSS Ray Reconstruction** is NVIDIA's AI denoiser. FrameBoost uses it by itself when DLSS is on.
- **FSR Ray Regeneration** is AMD's AI denoiser, for Radeon RX 9000 cards. You can switch it on in the menu on such a card. **It is not tested yet**, because we do not have one. If you try it, please [tell us how it went](https://github.com/ATG-Simulator/FrameBoost-Unity/issues).

Please also read the [limits of ray tracing](#limits-of-ray-tracing).

## DLSS 5 (optional)

DLSS 5 is an extra AI step at the end of each frame. It is experimental, and everything else works without it.

It needs one file that is not in this package: **`nvngx_dlssnr.dll`**. We found no public NVIDIA download for it, and we have no permission to share it. You have to bring your own copy.

1. Paste your `nvngx_dlssnr.dll` directly into the `Assets` folder of your project, not into a folder inside it:

   ```
   YourProject/Assets/nvngx_dlssnr.dll
   ```

   Do not paste it next to the `Assets` folder. Unity does not look there.
2. Build your game and run it.
3. Press **Shift+F10**. You can switch **DLSS 5** on and off on the **Home** tab.

Before you do that:

- Only use a copy that you trust. A DLL can run any code on your computer, and FrameBoost does not check this file. Please do not ask for it or post it in the issues.
- It may not work on your card. The original file is reported to work on RTX 50 cards. RTX 20, 30 and 40 cards are reported to need a changed version, which we do not provide. AMD cards: see below.
- NVIDIA does not support this way of running DLSS 5.
- Unity copies the file into your game. Remove it before you share your game or upload your project, unless NVIDIA has given you permission.

### DLSS 5 on AMD RX 9000 cards: please help us test

**This is not tested yet.** We do not have an RX 9000 card, so this part of FrameBoost has never run on one. We tested everything else that we could. If you have such a card, please try it and [tell us how it went](https://github.com/ATG-Simulator/FrameBoost-Unity/issues), also if it works.

NVIDIA's DLSS 5 file does not run on AMD cards. For AMD Radeon RX 9000 cards, FrameBoost uses [DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD) instead, a free open-source project by mochizuki0323. It runs NVIDIA's own neural network on the AMD card. It is not made by AMD. Its author tests it on one card, an RX 9070 XT, mainly with Linux. It is already in this package, so you do not have to install it.

How to test it:

1. Install the newest AMD graphics driver.
2. Paste your `nvngx_dlssnr.dll` directly into the `Assets` folder, as described above. FrameBoost reads the neural network out of this file. It must be **version 310.9.16 or 310.8.0**, and 310.9.16 is faster. A copy that was changed for older RTX cards works too, as long as the network inside is still NVIDIA's original. FrameBoost checks that when you build.
3. Build your game. The Unity Console then says: "This build has DLSS 5 for AMD Radeon RX 9000 too". If you see a yellow message instead, it tells you the reason.
4. Run the game on the RX 9000 card and press **Shift+F10**. The **DLSS 5** row on the **Home** tab shows if it runs. If it does not, it shows the reason.

What to send us:

- the name of your card and your driver version
- the text from **Log > Copy diagnostics** in the menu
- the file `%LOCALAPPDATA%\FrameBoost\dlss5_amd.txt` (paste this path into the address bar of Windows Explorer)
- what you saw: does the picture look right, and how many frames per second do you get with DLSS 5 on and off?

Good to know:

- Only RX 9000 cards can do it. On other AMD cards and on Intel cards, DLSS 5 stays off and the rest of FrameBoost works as usual.
- It takes time in every frame. On an RX 9070 XT, DLSSNR-AMD's author measured 3 to 5 ms at 1080p, 5 to 8 ms at 1440p and 12 to 17 ms at 4K with the 310.9.16 file.
- It makes your build about 200 MB bigger. To leave it out, open **Tools > FrameBoost > Setup** and switch off **DLSS 5 for AMD RX 9000**. DLSS 5 on NVIDIA cards does not need it.
- The build then also contains NVIDIA's neural network from your file. Do not share it unless NVIDIA has given you permission, just like the file itself.
- NVIDIA has not approved this, and its licence for the DLSS tools allows them only for computers with NVIDIA cards. Please keep that in mind before you publish a game with it.

## Where do the NVIDIA and AMD files come from?

The package contains files made by NVIDIA and AMD. They come from the companies' own GitHub pages, and we did not change them. They are in the folder `Runtime/Plugins/x86_64`. The files for DLSS 5 on AMD cards are in the folder `DLSS5-AMD~`.

| Files | Made by | Downloaded from |
|---|---|---|
| The 10 NVIDIA files [listed below](#the-10-nvidia-files) | NVIDIA | [NVIDIA Streamline 2.14.1](https://github.com/NVIDIA-RTX/Streamline/releases/tag/v2.14.1), file `streamline-sdk-v2.14.1.zip`, folder `bin/x64` |
| `amd_fidelityfx_loader_dx12.dll`<br>`amd_fidelityfx_upscaler_dx12.dll`<br>`amd_fidelityfx_framegeneration_dx12.dll`<br>`amd_fidelityfx_denoiser_dx12.dll` | AMD | [AMD FidelityFX SDK 2.3.0](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/tree/v2.3.0/Kits/FidelityFX/signedbin), folder `Kits/FidelityFX/signedbin` |
| `GfxPluginFrameBoost.dll`<br>`nvngx.dll` | FrameBoost | Our own files. The source code is in `src~`. |
| The folder `DLSS5-AMD~/dlssnr-amd` | mochizuki0323 | [DLSSNR-AMD 0.1.2-alpha-hotfix](https://gitlab.com/mochizuki0323/DLSSNR-AMD/-/releases/v0.1.2-alpha-hotfix). We added only `LICENSES.txt`. |
| `FrameBoostNrAmd.dll`<br>`dlssnr_extract_model.exe`<br>(in `DLSS5-AMD~`) | FrameBoost and mochizuki0323 | Built by us from the source code of DLSSNR-AMD. The source code is in `src~/amd` and `src~/third_party/dlssnr-amd`. |

### The 10 NVIDIA files

| File | What it is for |
|---|---|
| `sl.interposer.dll` | all NVIDIA features |
| `sl.common.dll` | all NVIDIA features |
| `sl.dlss.dll` | DLSS and DLAA |
| `nvngx_dlss.dll` | DLSS and DLAA |
| `sl.dlss_g.dll` | DLSS Frame Generation |
| `nvngx_dlssg.dll` | DLSS Frame Generation |
| `sl.dlss_d.dll` | DLSS Ray Reconstruction |
| `nvngx_dlssd.dll` | DLSS Ray Reconstruction |
| `sl.reflex.dll` | Reflex |
| `sl.pcl.dll` | Reflex |

### Can I remove the NVIDIA files?

Yes, for example if you only want FSR, or if you do not want to accept NVIDIA's licence.

1. Install FrameBoost [from a folder](#step-1-install-the-package). If you install it from GitHub or OpenUPM, Unity locks the files.
2. Close Unity.
3. In the FrameBoost folder, open `Runtime/Plugins/x86_64`. Delete the 10 NVIDIA files, and also the 10 files with the same names that end in `.meta`.

FSR and FSR Frame Generation still work. Ray tracing still works too, with our own denoiser. DLSS, DLSS Frame Generation, DLSS Ray Reconstruction, Reflex and DLSS 5 are then not available.

### How do I put them back?

1. Close Unity.
2. Download [streamline-sdk-v2.14.1.zip](https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.1/streamline-sdk-v2.14.1.zip) from NVIDIA (263 MB).
3. Open the zip and go to the folder `bin/x64`. Do **not** use the `development` folder inside it.
4. Copy the 10 files into `Runtime/Plugins/x86_64` in the FrameBoost folder.
5. Open Unity and build your game again. Unity makes new `.meta` files by itself.

Please use version 2.14.1. We did not test other versions.

## Other platforms

FrameBoost only runs on Windows. If you also build your game for Android, iOS, the web, Linux, macOS or a console, leave the package installed. You do not have to
remove it and install it again.

- These builds contain no FrameBoost, NVIDIA or AMD libraries and no FrameBoost shaders, and URP keeps no extra shader variants for ray tracing. Only the names of the scripts and their saved values are left,
  so that your scenes and scripts keep working.
- The picture is the same as without the package. The menu does not open, and no setting of FrameBoost does anything, not even the frame limit.
- Your scripts that use FrameBoost still compile. `FrameBoostRuntime.EffectiveUpscaler` is `Off` there.
- Play mode follows the platform that you choose in **File > Build Profiles**. FrameBoost is off in the Editor until you choose Windows again.

## Before you release a game

Your game then contains NVIDIA's and AMD's files, so their licences also apply to your game. The full texts are in the folder `ThirdParty`. Please read them.

- NVIDIA asks you, among other things, to show its marks on your splash screen, in your credits and in your "About" box, and to [tell NVIDIA](https://developer.nvidia.com/sw-notification) before a commercial release.
- AMD and NVIDIA Streamline ask you to include their licence texts.
- DLSSNR-AMD asks you to include its licence text, if your build has DLSS 5 for AMD cards. FrameBoost puts it into your build for you, as `LICENSES.txt`.
- FrameBoost asks you to say that your game uses it, and to include `LICENSE` and `LICENSE.GPL`.

If DLSS and FSR do not start on a player's computer, the player needs the free [Microsoft Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe). Many computers already have it.

## What has been tested

We tested on one computer, a Windows 11 PC with an NVIDIA GeForce RTX 4090, with Unity 6000.7.1f1 and URP 17.7.0.

FrameBoost works there with all three scripting backends of Unity: **Mono**, **IL2CPP** and **CoreCLR**. It also works with all four rendering paths of URP: **Forward**, **Forward+**, **Deferred** and **Deferred+**.

| | Result in a built game |
|---|---|
| DLSS and DLAA | Works |
| DLSS Frame Generation | Works |
| FSR upscaling | Works, also in the Editor |
| FSR Frame Generation | Works |
| Reflex | Switches on. The delay was not measured. |
| Ray tracing and path tracing | Works with Forward+ and Deferred+, also in the Editor |
| DLSS Ray Reconstruction | Works |
| Builds for other platforms | WebGL: runs, with the same picture as without FrameBoost. Android, iOS, Linux and macOS: the scripts compile, but we built no game. |
| DLSS 5, with the author's own file | Works |

We also ran it on the small AMD graphics chip (RDNA 2) inside the same computer's processor. FSR upscaling, FSR Frame Generation and ray tracing work there.

Not tested:

- DLSS 5 on AMD RX 9000 cards. [You can help.](#dlss-5-on-amd-rx-9000-cards-please-help-us-test)
- FSR Ray Regeneration, which needs an RX 9000 card too.
- All other AMD cards, Intel cards and any other NVIDIA card.

If you try one, please tell us how it went. More details are in [Testing](Documentation~/TESTING.md).

## Known limits

- Use FrameBoost on one full-screen camera. Split screen and VR do not work. Other cameras, for example for a minimap, stay as they are.
- That camera needs **Post Processing** switched on, and it cannot have overlay cameras in its **Stack**. URP does not upscale such cameras. Setup shows both.
- FrameBoost switches MSAA off on its camera. DLSS and FSR smooth the edges themselves.
- Set moving objects to **Motion Vectors: Per Object Motion**. Particles and see-through objects may leave faint trails.
- Pause Frame Generation in menus and loading screens with this line: `FrameBoostRuntime.GameplayFrames = false;`

### Limits of ray tracing

- The effect **Shadows** is for the main light. Other lights keep URP's own shadows. With path tracing, every light throws ray traced shadows.
- The rays see terrain, painted trees and grass. They see particles, trails and lines when you switch that on, see below. They do not see effects from the Visual Effect Graph and movement that a shader makes, for example grass in the wind.
- Terrain: the rays use the first 8 layers, without their mask maps. A heightmap with more than 1025 points per side is read less finely.
- Particles, trails and lines: the 32 nearest ones, in reflections and path tracing, and only when their **Ray Tracing Mode** is not **Off**. Unity starts with **Off** for them and does not show the setting in the normal Inspector. Set it with a script on the same object:

  ```csharp
  GetComponent<Renderer>().rayTracingMode = UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometry;
  ```

- Path tracing and a solid object, trail or line with **Ray Tracing Mode: Off**: it stays visible when its shader has a `DepthNormals` pass, like URP's own shaders. Without that pass it can disappear in front of other objects, when the renderer uses URP's ambient occlusion with normals.
- Other shaders than URP's own are drawn into a picture once, with up to 1024 x 1024 pixels, and again when the material changes. So the rays do not see patterns that depend on the place in the world, on the screen or on the time. In a built game this needs step 3 of [Ray tracing](#ray-tracing-optional).
- When a script changes the vertices of a mesh, it also has to set new bounds (`mesh.RecalculateBounds()`), or the renderer needs **Ray Tracing Mode: Dynamic Geometry**. Otherwise the rays keep the old shape.
- Things that your own render passes draw onto solid objects, for example snow or mud, stay visible with path tracing when the pass runs at **After Rendering Opaques** or later. They keep URP's own light, and the rays do not see them.
- See-through objects keep URP's own light. In reflections, their colours are mixed in a simple way, so glowing effects look a bit darker there.
- With bounce light or path tracing on, solid objects do not use lightmaps and light probes. Baked lights shine as normal lights instead, but without a highlight.

## Problems and fixes

| Problem | Try this |
|---|---|
| FrameBoost does nothing at all | Open **Tools > FrameBoost > Setup** and fix everything that is red. If the row **Universal Render Pipeline** is red, your project uses another render pipeline. For the Built-in Render Pipeline, use the [branch `BiRP`](https://github.com/ATG-Simulator/FrameBoost-Unity/tree/BiRP). |
| DLSS is not available | The in-game menu shows the reason. Check that you have an RTX card and that your driver is up to date. |
| DLSS or Frame Generation does nothing in the Editor | This is normal. Build the game and run it. |
| DLSS Frame Generation stops | Click on the game window. NVIDIA pauses it while another window is active. |
| DLSS Frame Generation is on, but the game does not look smoother, or the log says `eDLSSGStatusFailReflexNotDetectedAtRuntime` | Reflex is off. Switch **Reflex + frame limit** on. The extra pictures then start by themselves. |
| Frame Generation is not available | Choose it in the menu, then restart the game. Also check "Hardware-accelerated GPU scheduling" in Windows. |
| Particles, trails or lines are missing in ray traced reflections | Their **Ray Tracing Mode** is **Off**. [Limits of ray tracing](#limits-of-ray-tracing) shows how to change it. |
| Only path tracing can be switched on in my build | Open **Tools > FrameBoost > Setup**, switch on **Ray tracing in builds** and build again. |
| The game closes with a graphics error when ray tracing is on, on an AMD card | Switch ray tracing off, and please open an issue with your card and driver version. We could only test one AMD chip. |
| DLSS 5 does not run on an AMD card | The DLSS 5 row in the menu shows the reason. It needs an RX 9000 card, a new driver and [the right file](#dlss-5-on-amd-rx-9000-cards-please-help-us-test). |
| DLSS and FSR are missing on some computers | Install the [Microsoft Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe). |
| Something else | In the menu, choose **Log > Copy diagnostics** and paste the text into a new issue. |

## More to read

- [User guide](Documentation~/GUIDE.md): the menu, settings and scripting
- [Testing](Documentation~/TESTING.md): what was tested and how to test it yourself
- [Architecture](Documentation~/ARCHITECTURE.md) and [conventions](Documentation~/CONVENTIONS.md): how the code works
- [Changelog](CHANGELOG.md)

## Licence

FrameBoost's own code uses the GNU LGPL, version 3. In simple words:

- You can use it for free, also in commercial and closed-source games.
- Your game's own code stays yours. You do not have to publish it.
- If you change FrameBoost and share the result, you must share your changes under the same licence.
- You may use it together with the NVIDIA, AMD and Unity files, and you may build it into your game with IL2CPP.

This is only a summary. The real terms are in [LICENSE](LICENSE), [LICENSE.GPL](LICENSE.GPL) and [LICENSE-EXCEPTIONS.md](LICENSE-EXCEPTIONS.md).

The files from NVIDIA, AMD and DLSSNR-AMD keep their own licences. FrameBoost's licence does not cover them. DLSSNR-AMD uses the MIT licence: free to use, also in commercial games, as long as its licence text goes with it. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

NVIDIA, GeForce RTX, DLSS, Reflex and Streamline belong to NVIDIA Corporation. AMD, FidelityFX and FSR belong to Advanced Micro Devices, Inc. Unity belongs to Unity Technologies. We use these names only to say what FrameBoost works with.

## Author

ImDanoush, `@ImDanoush` on [YouTube](https://www.youtube.com/@ImDanoush), [Instagram](https://www.instagram.com/ImDanoush) and [Twitter / X](https://x.com/ImDanoush). Website: [atg-simulator.com](https://atg-simulator.com)
