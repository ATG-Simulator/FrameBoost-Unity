# FrameBoost for Unity 6.7+ (URP)

FrameBoost makes your Unity game run faster and look better. It adds DLSS, FSR, Frame Generation, Reflex, ray tracing and path tracing to the Universal Render Pipeline (URP).

It is free, also for games that you sell. All of the code is here.

![A street at night in front of a restaurant, twice. Left: URP. Right: path tracing, with warmer light and shadows of the fence on the ground](Documentation~/images/path.jpg)

*The same street with the same lamps, and no baked light. Left: URP. Right: FrameBoost's path tracing. Look at the ground: every lamp now throws shadows through the fence.*

**Your project uses the Built-in Render Pipeline?** Then take the [branch `BiRP`](https://github.com/ATG-Simulator/FrameBoost-Unity/tree/BiRP). This version is only for URP.

- [What is in it](#what-is-in-it)
- [What you need](#what-you-need)
- [Install](#install)
- [Ray tracing](#ray-tracing)
- [DLSS 5](#dlss-5-optional)
- [Before you release a game](#before-you-release-a-game)
- [Limits](#limits)
- [Problems and fixes](#problems-and-fixes)
- [License](#license)

## What is in it

- NVIDIA DLSS: upscaling, DLAA and Frame Generation
- AMD FSR: upscaling and Frame Generation
- NVIDIA Reflex, for less delay between mouse and screen
- [Ray tracing and path tracing](#ray-tracing) for NVIDIA and AMD cards
- a menu in the game, so you and your players can change everything while playing
- [54 realistic materials](Documentation~/MATERIALS.md) that you can use in your game
- DLSS 5 as an experiment. It [needs one extra file](#dlss-5-optional)

FrameBoost looks at the graphics card and picks what fits. NVIDIA RTX cards get DLSS, all others get FSR.

![A turning wheel, enlarged: drawn in full size, with Unity's plain filter, with FSR and with DLSS](Documentation~/images/upscaling.jpg)

*The game renders 1280x720 pixels and the picture is made bigger to 1920x1080. The first wheel shows how it should look.*

[ImDanoush](#author) makes FrameBoost. NVIDIA, AMD and Unity have nothing to do with it.

## What you need

- Unity 6.7 (6000.7) and a project with URP. For a new project, choose the template **Universal 3D** in Unity Hub.
- 64-bit Windows 10 or 11 and a graphics card with Direct3D 12.
- For DLSS: an NVIDIA RTX card and a new driver.
- For DLSS Frame Generation: an RTX 40 card or newer.
- For ray tracing: NVIDIA RTX, or AMD Radeon RX 6000 or newer.

Older Unity versions and HDRP don't work. You are not sure what your project uses? Open **Edit > Project Settings > Quality** and look at **Render Pipeline Asset**. If it is empty there and in **Graphics** too, you have the Built-in Render Pipeline.

Is your game also on a web page? Most of FrameBoost [runs in the browser too](Documentation~/WEB.md). On Android and on consoles it does nothing, see [Other platforms](#other-platforms).

## Install

### 1. Add the package

You need [Git](https://git-scm.com/downloads) for this.

1. In Unity, open **Window > Package Management > Package Manager**.
2. Click **+** and then **Install package from git URL**.
3. Paste this and click **Install**:

   ```
   https://github.com/ATG-Simulator/FrameBoost-Unity.git
   ```

No Git? Click **Code > Download ZIP** at the top of this page and unpack it. In the Package Manager, click **+ > Install package from disk** and choose `package.json` in that folder. Keep the folder, your project uses it from there.

You can also get it from [OpenUPM](https://openupm.com). Open **Edit > Project Settings > Package Manager** and add a scoped registry with the URL `https://package.openupm.com` and the scope `com.atg-simulator.frameboost`. Then choose **+ > Install package by name** and type `com.atg-simulator.frameboost`. Unity will say that the package has no signature. That's fine, it isn't signed yet.

### 2. Switch it on

1. Open the scene with your main camera.
2. Open **Tools > FrameBoost > Setup**. Click the buttons next to everything that is red.

   ![The Setup window with green check marks, and a red cross next to Post Processing is on](Documentation~/images/setup.png)

3. Click **Tools > FrameBoost > Add Menu to Scene** and save the scene.
4. Press Play, then press **Shift+F10**. The menu opens.

   ![The FrameBoost menu in a running game, with the rows Upscaling, DLSS 5, Frame Generation, Reflex and Ray tracing](Documentation~/images/menu.jpg)

The row **Upscaling** should say FSR now. If it says "no camera uses FrameBoost", look into the Console. The reason is there.

### 3. Build your game

The Unity Editor can only run FSR and ray tracing. For DLSS, Reflex and Frame Generation you have to build the game:

1. Open **File > Build Profiles** and choose **Windows**.
2. Click **Build And Run**.
3. Press **Shift+F10** in the game. On an RTX card, the row **Upscaling** says DLSS now.

You and your players don't have to download anything else.

### 4. Frame Generation

Switch it on in the menu, in the row **Frame Generation**. With DLSS, Reflex has to be on too. It is on from the start, so just leave it on.

Frame Generation does not need a frame limit.

### Which FSR do my players get?

AMD's file decides that. It takes the newest version that runs on the card.

| Graphics card | Upscaler |
|---|---|
| Radeon RX 9000, 7000 and 6000, Ryzen AI Max 300 and 400 | FSR 4 (4.1.2). [AMD says so](https://gpuopen.com/learn/amd-fsr-sdk-2-4-rx-6000-ryzen-apus/), we have none of these cards and could not test it |
| All others, also NVIDIA | FSR 3.1.6 |

The tab **Statistics** in the menu shows which one is running.

## Ray tracing

All of this is off at first, because rays cost time in every frame. Switch it on in three steps:

1. Open **Tools > FrameBoost > Setup** and tick **Ray tracing in builds**. Your next build then takes longer, because Unity has to build more shaders.
2. Press **Shift+F10** in the game and switch on **Ray tracing**.
3. Click the row to open it, and choose the effects.

You can also set everything in the Inspector: click your camera and look for **Ray tracing** in the component **FrameBoost Camera**. Your materials and your scene can stay as they are.

The easiest knob is **Ray quality**. It has four buttons: Fast, Balanced, High and Ultra. FrameBoost starts with Balanced. What each setting costs is in [Looks or speed](Documentation~/RAY_TRACING.md#looks-or-speed).

These are all the effects.

### Path tracing

All light at once: sun, lamps, sky, glowing things, shadows and reflections. It looks best. It takes longer than each effect below, but less time than shadows, bounce light and reflections together. It replaces the next four effects. The picture at the top of this page shows it.

### Shadows

![A living room in the sun. Left: URP's shadows. Right: ray traced shadows, sharp at the object and soft further away](Documentation~/images/shadows.jpg)

Shadows of the main light. They are sharp where things touch, and get softer further away.

![The same shadow with a sun size of 0, 0.5 and 3](Documentation~/images/sunsize.jpg)

**Sun size** decides how soft. The real sun has 0.5.

### Bounce light

![A living room. Left: without bounce light. Right: the sun on the floor lights up the whole room](Documentation~/images/bounce.jpg)

Light that comes back from walls and floors. You don't have to bake anything.

![The same breakfast room with 1, 2 and 4 bounces](Documentation~/images/bounces.jpg)

**Bounces** is how often the light goes on from wall to wall. More bounces make dark corners brighter.

### Ambient occlusion

![A living room. Left: without. Right: the corners and the places under the furniture are darker](Documentation~/images/occlusion.jpg)

Darker corners. You don't need it together with bounce light, which already has them.

### Reflections

![Mirror balls in a living room. Left: URP's blurry reflections. Right: the balls show the room](Documentation~/images/reflections.jpg)

They also show things that the camera doesn't see.

### Glowing materials

![A dark room with a neon ring, a glowing ball and a light strip. Left: they glow but light nothing. Right: they light up the room](Documentation~/images/glow.jpg)

Everything with **Emission** becomes a real lamp. Works with bounce light and path tracing.

### Glass

![A glass ball, a blue glass ring and an orange block in front of a checkered wall. Above as ordinary see-through things, below with bent light and bright spots on the floor](Documentation~/images/refraction.jpg)

Give the object a material with the shader **FrameBoost/Glass**, and switch on **Glass** in the menu. Glass can be clear, colored, frosted, thick or thin. **Focused light** adds the bright spot behind a glass ball. [More about glass](Documentation~/RAY_TRACING.md#glass)

### Light inside materials

![A ball with the color of skin in front of a lamp, a wax candle with a marble ball and a jade ring, and curtains in the sun. Above without light inside, below with it](Documentation~/images/inside.jpg)

Leaves, cloth and paper glow when light is behind them. In skin, wax and marble the light spreads under the surface. Click a material and open **FrameBoost: light inside** at the top of its Inspector. [Good values to start with](Documentation~/RAY_TRACING.md#light-inside-materials)

### Your materials

![Five balls: rough metal, a normal map, a metallic map, an occlusion map and an emission map. Above with URP, below with path tracing](Documentation~/images/materials.jpg)

The rays read your URP materials with all of their maps. Materials from Shader Graph work too.

You need new ones? FrameBoost has [54 realistic materials](Documentation~/MATERIALS.md), and can make one from pictures that you download.

![Balls with all materials of the library, from cloth and wood to metal and glass](Documentation~/images/library.jpg)

![Three dark red balls with a clear coat of 0, 0.5 and 1](Documentation~/images/coat.jpg)

**Clear Coat** from the shader Complex Lit works as well. It is the clear layer on top of car paint.

### Light cookies

![A lamp with a striped cookie in a living room. Left: URP. Right: path tracing, the stripes light up the room](Documentation~/images/cookies.jpg)

The rays know the **Cookie** of your lights.

### Terrain, trees, grass, characters and particles

![A lake in front of hills with trees and a campfire. Left: URP. Right: the lake shows the hills and the trees](Documentation~/images/nature.jpg)

The rays see all of them. For particles, trails and lines you have to [switch it on](Documentation~/RAY_TRACING.md#particles-trails-and-lines) first.

### Noise filters

![A bar at night with one ray per pixel: noisy without a filter, clean with FrameBoost's filter and with DLSS Ray Reconstruction](Documentation~/images/denoisers.jpg)

One ray per pixel gives a noisy picture. FrameBoost has its own filter for that, which runs on every card. With DLSS it uses NVIDIA's Ray Reconstruction instead. For Radeon RX 9000 cards there is AMD's Ray Regeneration, but nobody has tested it yet.

![The same bar with 1 and 4 rays per pixel without a filter, and with 1 ray and the filter](Documentation~/images/rays.jpg)

More **Rays per pixel** give less noise from the start. Every ray costs time, so 1 is right for most games.

### Only in some places

![Two mirror balls and a green box. In the lower picture a mask covers the right half, so the ball there has no ray traced reflections](Documentation~/images/masks.jpg)

A mask switches effects off in one part of the picture, or on only there. Make one with **GameObject > FrameBoost > Mask**. [More about masks](Documentation~/GUIDE.md#masks)

![A dark room. Left: nothing. Right: the light of a ball that you can only see in the mirrors](Documentation~/images/onlyrays.jpg)

**Only For Rays** on the camera is for things that only the rays should see. Here a glowing ball lights the room and shows up in the mirrors, but you don't see the ball itself.

### Faster rays

![The same bar with Fast rays off and on. With it the picture is a little less clean](Documentation~/images/fast.jpg)

With **Fast rays**, path tracing takes about half the time and has more noise. **Solid leaves** helps when your scene has many leaves and fences. **Bounce up to** stops bounce light far away. All of them are under **Fine tuning**. In wide places, [**Rays up to**](Documentation~/RAY_TRACING.md#only-near-the-camera) helps the most: everything further away is URP's normal picture and needs no rays.

[Everything else about ray tracing](Documentation~/RAY_TRACING.md): costs, glass, materials, own shaders and limits.

## DLSS 5 (optional)

DLSS 5 is one more AI step at the end of each frame. It is an experiment. You don't need it for anything else.

It needs a file that is not in this package: `nvngx_dlssnr.dll`. We found no public download from NVIDIA and we may not share it, so you have to bring your own.

1. Put your `nvngx_dlssnr.dll` directly into the folder `Assets` of your project, so that it is `YourProject/Assets/nvngx_dlssnr.dll`.
2. Build your game and run it.
3. Press **Shift+F10** and switch on **DLSS 5**.

Please read this first:

- Only use a copy that you trust. A DLL can do anything on your computer, and FrameBoost doesn't check this one. Don't ask for it or post it in the issues.
- It may not run on your card. People say that the original file runs on RTX 50 cards, and that RTX 20, 30 and 40 cards need a changed one. We don't have a changed one for you.
- NVIDIA does not support this way of using it.
- Unity copies the file into your game. Take it out before you share your game or upload your project, unless NVIDIA allows it.

### DLSS 5 on AMD RX 9000 cards

**Nobody has tested this.** We don't have such a card. If it doesn't run on yours, the code is in `src~/src/fb_nr.cpp`, `src~/amd` and `src~/third_party/dlssnr-amd`.

NVIDIA's file doesn't run on AMD cards. FrameBoost uses [DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD) by mochizuki0323 for that. It is in the package, you don't have to install it.

1. Install the newest AMD driver.
2. Put your `nvngx_dlssnr.dll` into `Assets`, as above. It has to be version 310.9.16 or 310.8.0. The first one is faster.
3. Build your game. The Console says "This build has DLSS 5 for AMD Radeon RX 9000 too", or a yellow message tells you what is wrong.
4. Run the game and press **Shift+F10**. The row **DLSS 5** shows if it runs, or why it doesn't. There is more in the file `%LOCALAPPDATA%\FrameBoost\dlss5_amd.txt`.

Your build gets about 200 MB bigger. If you don't want that, switch off **DLSS 5 for AMD RX 9000** in **Tools > FrameBoost > Setup**. The build also has NVIDIA's neural network from your file in it, so don't share it without NVIDIA's permission. NVIDIA's license allows these tools only on computers with NVIDIA cards. Think about that before you publish a game with it.

## Files from NVIDIA and AMD

They are in `Runtime/Plugins/x86_64`, unchanged, from the companies' own pages on GitHub.

| Files | From |
|---|---|
| `sl.*.dll`, `nvngx_dlss.dll`, `nvngx_dlssg.dll`, `nvngx_dlssd.dll` | [NVIDIA Streamline 2.14.1](https://github.com/NVIDIA-RTX/Streamline/releases/tag/v2.14.1), folder `bin/x64` |
| `amd_fidelityfx_*.dll` | [AMD FSR SDK 2.4.0](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/tree/v2.4.0/Kits/FidelityFX/signedbin), folder `Kits/FidelityFX/signedbin` |
| `GfxPluginFrameBoost.dll`, `nvngx.dll` | FrameBoost. The code is in `src~` |
| `DLSS5-AMD~/dlssnr-amd` | [DLSSNR-AMD 0.1.2-alpha-hotfix](https://gitlab.com/mochizuki0323/DLSSNR-AMD/-/releases/v0.1.2-alpha-hotfix) |
| `DLSS5-AMD~/FrameBoostNrAmd.dll`, `DLSS5-AMD~/dlssnr_extract_model.exe` | built by us from the code of DLSSNR-AMD, in `src~/amd` and `src~/third_party/dlssnr-amd` |

### Can I remove the NVIDIA files?

Yes. FSR and ray tracing still work without them. DLSS, Reflex and DLSS 5 don't.

1. Install FrameBoost from a folder (the ZIP). If it comes from Git or OpenUPM, Unity locks the files.
2. Close Unity.
3. In `Runtime/Plugins/x86_64`, delete the 7 files that start with `sl.` and the 3 files `nvngx_dlss.dll`, `nvngx_dlssg.dll` and `nvngx_dlssd.dll`. Delete their `.meta` files too.

To get them back, download [streamline-sdk-v2.14.1.zip](https://github.com/NVIDIA-RTX/Streamline/releases/download/v2.14.1/streamline-sdk-v2.14.1.zip) and copy the 10 files from `bin/x64` into that folder. Don't take the ones from the folder `development`.

## Other platforms

**Web pages:** upscaling, ray tracing and path tracing also run in a browser with WebGPU. DLSS, FSR and Frame Generation don't. [This page](Documentation~/WEB.md) shows how to switch it on, how fast it is and what is missing.

On Android, iOS, Linux, macOS and consoles FrameBoost does nothing. You can leave it in your project when you build for them. Those builds contain none of its libraries and shaders, and the picture is the same as without it. Your scripts still compile.

Play mode acts like the platform that you choose in **File > Build Profiles**. So if FrameBoost is off in the Editor, look there first.

## Before you release a game

Your game then contains files from NVIDIA and AMD, so their licenses count for your game too. The texts are in [LICENSE](LICENSE). Please read them.

- NVIDIA wants its logo on your splash screen, in your credits and in your "About" box. You also have to [tell NVIDIA](https://developer.nvidia.com/sw-notification) before you sell the game.
- Say somewhere in your game that it uses FrameBoost, and put the file `LICENSE` into it. The texts that AMD, NVIDIA and DLSSNR-AMD want are in there too.

If DLSS and FSR don't start on a player's computer, the [Microsoft Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe) is missing. It is free, and most computers have it.

## Limits

- One camera, full screen. No split screen, no VR. Other cameras, like one for a minimap, stay as they are.
- The camera needs **Post Processing**, and its **Stack** has to be empty. Setup tells you.
- Moving things need **Motion Vectors: Per Object Motion**. Without it they can leave trails. Particles and see-through things can always leave faint ones.
- Pause Frame Generation in menus and loading screens: `FrameBoostRuntime.GameplayFrames = false;`
- Ray tracing has [its own list](Documentation~/RAY_TRACING.md#limits).

We tested on one PC: Windows 11, an NVIDIA RTX 4090, and the small AMD chip (RDNA 2) in its processor. Mono, IL2CPP and CoreCLR work, and so do Forward, Forward+, Deferred and Deferred+. We could not test FSR 4, FSR Ray Regeneration, DLSS 5 on AMD, Intel cards, or any other NVIDIA or AMD card. [Everything we tested](Documentation~/TESTING.md)

## Problems and fixes

| Problem | Try this |
|---|---|
| Nothing happens at all | Open **Tools > FrameBoost > Setup** and fix what is red. |
| No DLSS | The menu says why. You need an RTX card and a new driver. In the Editor there is never DLSS, build the game. |
| No Frame Generation | Choose it in the menu and start the game again. Also switch on "Hardware-accelerated GPU scheduling" in Windows. |
| Frame Generation is on, but the game isn't smoother | Click on the game window. NVIDIA pauses it when another window is in front. |
| I can only switch on path tracing | Tick **Ray tracing in builds** in **Tools > FrameBoost > Setup** and build again. |
| The game stands still when I switch on ray tracing on an AMD card | The driver prepares the ray programs. That happens once for each computer and takes [a few seconds](Documentation~/RAY_TRACING.md#first-start-on-amd-cards). |
| Particles are missing in reflections | Their **Ray Tracing Mode** is off. [How to change it](Documentation~/RAY_TRACING.md#particles-trails-and-lines) |
| No DLSS and no FSR on some computers | Install the [Microsoft Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x64.exe). |
| Something else | In the menu, open **Log** and click **Copy diagnostics**. It shows what runs and what failed. |

## More to read

- [Guide](Documentation~/GUIDE.md): the menu, all settings, scripts and masks
- [Ray tracing](Documentation~/RAY_TRACING.md): costs, materials, glass and limits
- [Materials](Documentation~/MATERIALS.md): the library, the settings and how to make your own
- [FrameBoost on a web page](Documentation~/WEB.md): setup, speed and limits
- [Testing](Documentation~/TESTING.md): what we tested, with all numbers
- [Architecture](Documentation~/ARCHITECTURE.md) and [conventions](Documentation~/CONVENTIONS.md): how the code works
- [Working on FrameBoost](AGENTS.md): start here when you or your coding agent want to change something
- [Changelog](CHANGELOG.md)

The sample **Artifact Bench** is a scene full of things that are hard for upscalers. You find it in the Package Manager, in the tab **Samples** of FrameBoost.

## This project comes as it is

There is no warranty, and nobody promises updates, fixes or answers. If something doesn't work on your card, or something is missing, please build it yourself. You have all the code. Make a fork and share it if you like.

These would be nice to have. Nobody is working on them:

- Tests on other cards: Radeon RX 6000, 7000 and 9000, and any RTX that isn't a 4090.
- Plants that move in the wind, for the rays. Now they stand still.
- Effects from the Visual Effect Graph, for the rays.
- Sharp shadows of many small lamps. Our noise filter makes them soft.
- ReSTIR. We tried it and took it out again, because the picture flickered more in most scenes. [What we found](Documentation~/TESTING.md#restir)

## AI in this project

We use AI to write and test FrameBoost. We would not have the time and the money to make a project of this size without it. It also makes the code better, because it reads and tests everything much more often than we could. People decide what gets built, look at the pictures and publish every version.

## Pictures

The scenes in the pictures are not in the package. We changed some of their materials and lights.

- Street and bar: *Amazon Lumberyard Bistro*, [NVIDIA ORCA](https://developer.nvidia.com/orca/amazon-lumberyard-bistro), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)
- Passage with the curtains: *Sponza* by Frank Meinl and Crytek, with work by Morgan McGuire, Kristijonas Jalnionis and [alexmalyutindev](https://github.com/alexmalyutindev/sponza-unity-urp), [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)
- Living room by Jay, from [Benedikt Bitterli](https://benedikt-bitterli.me/resources/), [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)

## License

FrameBoost's own code has the GNU LGPL, version 3. In short:

- You can use it for free, also in games that you sell.
- The code of your game stays yours.
- If you change FrameBoost and share it, you have to share your changes with the same license.

The real terms are in [LICENSE](LICENSE). The files from NVIDIA, AMD, Unity and DLSSNR-AMD have their own licenses. They are in the same file.

NVIDIA, GeForce RTX, DLSS, Reflex and Streamline belong to NVIDIA Corporation. AMD, FidelityFX and FSR belong to Advanced Micro Devices, Inc. Unity belongs to Unity Technologies.

## Author

ImDanoush, `@ImDanoush` on [YouTube](https://www.youtube.com/@ImDanoush), [Instagram](https://www.instagram.com/ImDanoush) and [Twitter / X](https://x.com/ImDanoush). Website: [atg-simulator.com](https://atg-simulator.com)
