# FrameBoost for Unity 6 (Built-in Render Pipeline)

FrameBoost makes your Unity 6 game run at higher frame rates. This version is for games that use the Built-in Render Pipeline. It is in the branch `BiRP` of this repository.

It adds:

- NVIDIA DLSS: upscaling, DLAA and Frame Generation
- AMD FSR: upscaling and Frame Generation
- NVIDIA Reflex, for lower input delay
- a menu to change the settings while you play
- DLSS 5 as an experiment, for NVIDIA cards and [AMD RX 9000 cards](#dlss-5-on-amd-rx-9000-cards-please-help-us-test). It [needs one extra file](#dlss-5-optional).

FrameBoost picks what the player's graphics card supports. If DLSS is not available, it uses FSR.

FrameBoost is an independent project by [ImDanoush](#author). It is not made, approved or supported by NVIDIA, AMD or Unity.

## What you need

- Unity 6 with the **Built-in Render Pipeline**. For URP, use [FrameBoost 2](https://github.com/ATG-Simulator/FrameBoost-Unity). HDRP does not work.
  - For a new project, choose the template **3D (Built-In Render Pipeline)** in Unity Hub. **Universal 3D** is URP, so do not take that one.
  - Not sure what your project uses? Install FrameBoost and open **Tools > FrameBoost > Setup**. The row **Built-in Render Pipeline** tells you.
- 64-bit Windows 10 or 11 and a graphics card with Direct3D 12.
  - Your game can have other platforms, too. See [Other platforms](#other-platforms).
- For DLSS: an NVIDIA RTX card with an up-to-date driver.
- For DLSS Frame Generation: an RTX 40 card or newer, "Hardware-accelerated GPU scheduling" switched on in Windows, and Reflex switched on in the menu. See [Step 4](#step-4-switch-on-frame-generation).

## Install

### Step 1: Install the package

There are three ways. Take the one you like better.

**From GitHub.** You need [Git](https://git-scm.com/downloads) on your computer.

1. In Unity, open **Window > Package Manager**. In newer versions it is **Window > Package Management > Package Manager**.
2. Click **+**, then **Install package from git URL**.
3. Paste this and click **Install**:

   ```
   https://github.com/ATG-Simulator/FrameBoost-Unity.git#BiRP
   ```

   The end of the address, `#BiRP`, is important. It means "Built-in Render Pipeline".

**From OpenUPM.** No Git needed. [OpenUPM](https://openupm.com) is a free package server for Unity.

1. In Unity, open **Edit > Project Settings > Package Manager**. Under **Scoped Registries**, fill in this and save it:
   - **Name:** `OpenUPM`
   - **URL:** `https://package.openupm.com`
   - **Scope(s):** `com.atg-simulator.frameboost`
2. Open **Window > Package Manager**. In newer versions it is **Window > Package Management > Package Manager**.
3. Click **+**, then **Install package by name**. Fill in this and click **Install**:
   - **Name:** `com.atg-simulator.frameboost`
   - **Version:** `1.0.3`

The version is important. Without it, you can get version 2, which is for URP. For the same reason, do not update to version 2 in the Package Manager.

Unity 6.3 and newer say that the package has no signature. That is expected, FrameBoost is not signed yet.

**From a folder.** No Git needed.

1. Open the [branch `BiRP`](https://github.com/ATG-Simulator/FrameBoost-Unity/tree/BiRP), click **Code**, then **Download ZIP**. Unpack the zip. Keep the folder, because your project uses it from there.
2. In Unity, open **Window > Package Manager**. In newer versions it is **Window > Package Management > Package Manager**.
3. Click **+**, then **Install package from disk**, and select `package.json` in that folder.

**Did you install 1.0.0 without `#BiRP`?** Then install it again with the address above. The address without `#BiRP` is now the version for URP, which will not work in your project.

### Step 2: Switch it on

1. Open **Tools > FrameBoost > Setup** and fix everything that is red.
2. Switch FrameBoost on for your camera:
   - If your scene uses Post Processing v2, click **Tools > FrameBoost > Add FrameBoost to Post Processing Profiles in Scene**.
   - If it does not, click **Tools > FrameBoost > Add to Main Camera**.
3. Click **Tools > FrameBoost > Add Menu to Scene**.
4. Save the scene, press Play, and press **Shift+F10** to open the menu.

The **Upscaling** row should show **FSR**. If it shows "no camera uses FrameBoost", do point 2 again.

### Step 3: Build and run your game

In the Unity Editor, only FSR upscaling works. That is normal. To use DLSS, Reflex and Frame Generation, build your game:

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
| The 8 NVIDIA files [listed below](#the-8-nvidia-files) | NVIDIA | [NVIDIA Streamline 2.14.1](https://github.com/NVIDIA-RTX/Streamline/releases/tag/v2.14.1), file `streamline-sdk-v2.14.1.zip`, folder `bin/x64` |
| `amd_fidelityfx_loader_dx12.dll`<br>`amd_fidelityfx_upscaler_dx12.dll`<br>`amd_fidelityfx_framegeneration_dx12.dll` | AMD | [AMD FidelityFX SDK 2.3.0](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/tree/v2.3.0/Kits/FidelityFX/signedbin), folder `Kits/FidelityFX/signedbin` |
| `GfxPluginFrameBoost.dll`<br>`nvngx.dll` | FrameBoost | Our own files. The source code is in `src~`. |
| The folder `DLSS5-AMD~/dlssnr-amd` | mochizuki0323 | [DLSSNR-AMD 0.1.2-alpha-hotfix](https://gitlab.com/mochizuki0323/DLSSNR-AMD/-/releases/v0.1.2-alpha-hotfix). We added only `LICENSES.txt`. |
| `FrameBoostNrAmd.dll`<br>`dlssnr_extract_model.exe`<br>(in `DLSS5-AMD~`) | FrameBoost and mochizuki0323 | Built by us from the source code of DLSSNR-AMD. The source code is in `src~/amd` and `src~/third_party/dlssnr-amd`. |

### The 8 NVIDIA files

| File | What it is for |
|---|---|
| `sl.interposer.dll` | all NVIDIA features |
| `sl.common.dll` | all NVIDIA features |
| `sl.dlss.dll` | DLSS and DLAA |
| `nvngx_dlss.dll` | DLSS and DLAA |
| `sl.dlss_g.dll` | DLSS Frame Generation |
| `nvngx_dlssg.dll` | DLSS Frame Generation |
| `sl.reflex.dll` | Reflex |
| `sl.pcl.dll` | Reflex |

### Can I remove the NVIDIA files?

Yes, for example if you only want FSR, or if you do not want to accept NVIDIA's licence.

1. Install FrameBoost [from a folder](#step-1-install-the-package). If you install it from GitHub or OpenUPM, Unity locks the files.
2. Close Unity.
3. In the FrameBoost folder, open `Runtime/Plugins/x86_64`. Delete the 8 NVIDIA files, and also the 8 files with the same names that end in `.meta`.

FSR and FSR Frame Generation still work. DLSS, DLSS Frame Generation, Reflex and DLSS 5 are then not available.

### How do I put them back?

1. Close Unity.
2. Download [streamline-sdk-v2.14.1.zip](https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.1/streamline-sdk-v2.14.1.zip) from NVIDIA (263 MB).
3. Open the zip and go to the folder `bin/x64`. Do **not** use the `development` folder inside it.
4. Copy the 8 files into `Runtime/Plugins/x86_64` in the FrameBoost folder.
5. Open Unity and build your game again. Unity makes new `.meta` files by itself.

Please use version 2.14.1. We did not test other versions.

## Other platforms

FrameBoost only runs on Windows. If you also build your game for Android, iOS, the web, Linux, macOS or a console, leave the package installed. You do not have to
remove it and install it again.

- These builds contain no FrameBoost, NVIDIA or AMD libraries and no FrameBoost shaders. Only the names of the scripts and their saved values are left,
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

We tested on one computer, a Windows 11 PC with an NVIDIA GeForce RTX 4090.

FrameBoost works there with all three scripting backends of Unity: **Mono**, **IL2CPP** and **CoreCLR**. We built a game with each of them and played it, with DLSS 5 too.

| | Unity 6000.7.1f1, this package | Unity 6000.0.81f1, before it became a package |
|---|---|---|
| DLSS and DLAA | Works | Works |
| DLSS Frame Generation | Works | Works |
| FSR upscaling | Works | Works |
| FSR Frame Generation | Works | Works |
| Reflex | Switches on. The delay was not measured. | Switches on. The delay was not measured. |
| DLSS 5, with the author's own file | Works | Works |
| Builds for other platforms | WebGL: runs, with the same picture as without FrameBoost. Android, iOS, Linux and macOS: the scripts compile, but we built no game. | Not tested |

We also ran a short test on the small AMD graphics chip (RDNA 2) inside the same computer's processor. FSR upscaling and FSR Frame Generation work there.

Not tested:

- DLSS 5 on AMD RX 9000 cards. [You can help.](#dlss-5-on-amd-rx-9000-cards-please-help-us-test)
- All other AMD cards, Intel cards and any other NVIDIA card.

If you try one, please tell us how it went. More details are in [Testing](Documentation~/TESTING.md).

## Known limits

- Use FrameBoost on one full-screen camera. Split screen and VR do not work.
- FrameBoost switches MSAA off on its camera. DLSS and FSR smooth the edges themselves.
- Do not use TAA in Post Processing v2 together with FrameBoost.
- Set moving objects to **Motion Vectors: Per Object Motion**. Particles and see-through objects may leave faint trails.
- Pause Frame Generation in menus and loading screens with this line: `FrameBoostRuntime.GameplayFrames = false;`

## Problems and fixes

| Problem | Try this |
|---|---|
| FrameBoost does nothing at all | Open **Tools > FrameBoost > Setup** and fix everything that is red. If the row **Built-in Render Pipeline** is red, your project uses URP or HDRP. FrameBoost does not work there. |
| DLSS is not available | The in-game menu shows the reason. Check that you have an RTX card and that your driver is up to date. |
| DLSS or Frame Generation does nothing in the Editor | This is normal. Build the game and run it. |
| DLSS Frame Generation stops | Click on the game window. NVIDIA pauses it while another window is active. |
| DLSS Frame Generation is on, but the game does not look smoother, or the log says `eDLSSGStatusFailReflexNotDetectedAtRuntime` | Reflex is off. Switch **Reflex + frame limit** on. The extra pictures then start by themselves. |
| Frame Generation is not available | Choose it in the menu, then restart the game. Also check "Hardware-accelerated GPU scheduling" in Windows. |
| DLSS 5 makes the picture red or pink | Your Post Processing has no tone mapping. Switch it on (Color Grading > Tonemapping), or choose **Settings > Upscaler input > HDR** in the menu. |
| DLSS 5 does not run on an AMD card | The DLSS 5 row in the menu shows the reason. It needs an RX 9000 card, a new driver and [the right file](#dlss-5-on-amd-rx-9000-cards-please-help-us-test). |
| DLSS and FSR are missing on some computers | Install the [Microsoft Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe). |
| Something else | In the menu, choose **Log > Copy diagnostics** and paste the text into a new issue. |

## More to read

- [User guide](Documentation~/GUIDE.md): the menu, Post Processing v2, settings and scripting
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
