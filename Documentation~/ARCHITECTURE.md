# Architecture

This page is for people who want to change FrameBoost. It says which file does what, and why some things are done in a strange way. Signs and directions (jitter, motion vectors, matrices) are in [CONVENTIONS.md](CONVENTIONS.md).

- [Files](#files)
- [What happens at the start](#what-happens-at-the-start)
- [What happens in a frame](#what-happens-in-a-frame)
- [Between C# and C++](#between-c-and-c)
- [The swap chain](#the-swap-chain)
- [Config files](#config-files)
- [DLLs from other companies](#dlls-from-other-companies)
- [Threads](#threads)
- [DLSS 5 on AMD](#dlss-5-on-amd)
- [Ray tracing](#ray-tracing)
- [Faults we found](#faults-we-found)

## Files

There are three parts: C# code in `Runtime` and `Editor`, shaders in `Runtime/Resources/FrameBoost`, and a C++ plugin in `src~`.

**C#, `Runtime`**

| File | What it does |
|---|---|
| `FrameBoost.cs` | the settings, and `FrameBoostRuntime` with everything that scripts can call |
| `FrameBoostCamera.cs` | the component on the camera. Sends the pictures to the plugin |
| `FrameBoostUpscaler.cs` | tells URP that FrameBoost is an upscaler |
| `FrameBoostNative.cs` | the functions and structs of the C++ plugin |
| `FrameBoostRules.cs` | which setting needs which other one. The menu, the Inspector and the renderer all ask here |
| `FrameBoostMenu.cs`, `FrameBoostGui.cs` | the menu, and how it looks |
| `FrameBoostPresets.cs` | the presets of the menu |
| `FrameBoostMask.cs`, `FrameBoostMasks.cs` | the mask component, and the code that draws all masks into one texture |
| `RayTracing/FrameBoostRayTracing.cs` | all passes for the rays |
| `RayTracing/FrameBoostRayScene.cs` | the scene as the rays see it: meshes, characters, materials, lamps |
| `RayTracing/FrameBoostRayMaterial.cs` | copies the materials for the rays |
| `FrameBoostMaterial.cs` | light inside materials |
| `RayTracing/FrameBoostRayTerrain.cs` | terrain, trees and grass |
| `RayTracing/FrameBoostRayEffects.cs` | particles, trails and lines |
| `RayTracing/FrameBoostRayCookies.cs` | light cookies |
| `RayTracing/FrameBoostSoftScene.cs`, `RayTracing/FrameBoostSoftRays.cs` | the same for web pages, where the rays run in a compute shader |
| `RayTracing/FrameBoostRayTracingFeature.cs` | a renderer feature that does nothing in the game. It only tells the build to keep the shaders |

**Shaders, `Runtime/Resources/FrameBoost`** (the glass is in `Runtime/Shaders`)

| File | What it does |
|---|---|
| `FrameBoostBlit.shader` | copies pictures between URP and the plugin, sharpens after DLSS |
| `FrameBoostMask.shader` | draws the masks, and the distance for **Rays up to** |
| `RayTracing/FrameBoostRayPrograms.hlsl` | all rays start here, and all light is calculated here |
| `RayTracing/FrameBoostRays.raytrace` | starts the rays on Windows |
| `RayTracing/FrameBoostSoftRays.compute`, `RayTracing/FrameBoostSoftRays.hlsl` | start the rays on a web page, and find what they hit |
| `RayTracing/FrameBoostSoftCopy.shader`, `RayTracing/FrameBoostSoftRead.compute` | copy textures and meshes for the rays on a web page |
| `RayTracing/FrameBoostRays.hlsl` | the code that the ray shaders share |
| `RayTracing/FrameBoostRayHit.shader` | runs when a ray hits something, and reads the material there |
| `RayTracing/FrameBoostDenoise.compute` | the noise filter |
| `RayTracing/FrameBoostRayCompose.shader` | puts the path traced picture into URP's picture |
| `RayTracing/FrameBoostRayMix.shader` | shows URP's own light in the places where a mask switches an effect off |
| `FrameBoostGlass.shader`, `FrameBoostGlass.hlsl` | the glass material |

**C#, `Editor`**

| File | What it does |
|---|---|
| `FrameBoostSetup.cs` | the Setup window |
| `FrameBoostCameraEditor.cs`, `FrameBoostMaskEditor.cs`, `FrameBoostMaterialEditor.cs` | the Inspectors |
| `FrameBoostMaterialGUI.cs` | the Inspector of the shaders `FrameBoostMaterial.shader` and `FrameBoostMaterialCoat.shader`. They are copies of URP's Lit and Complex Lit. With a new URP version, copy them again: `FrameBoostMaterialShaderTests` fails when their properties are different |
| `FrameBoostMaterialMaker.cs` | makes a material from downloaded pictures |
| `FrameBoostBuildHooks.cs`, `FrameBoostBuildSettings.cs` | check your project before a build and write the config file into it |
| `FrameBoostRayTracingBuild.cs` | keeps the shaders that the rays need |
| `FrameBoostDlss5Amd.cs` | puts DLSS 5 for AMD into the build |

**C++, `src~/src`** (becomes `GfxPluginFrameBoost.dll`, build it with `src~/build.bat`)

| File | What it does |
|---|---|
| `fb_plugin.cpp` | what Unity calls |
| `fb_dxgi.cpp` | takes over the swap chain |
| `fb_sl.cpp` | everything from NVIDIA: DLSS, Ray Reconstruction, Frame Generation, Reflex |
| `fb_ffx.cpp` | everything from AMD: FSR, Frame Generation, Ray Regeneration |
| `fb_nr.cpp` | DLSS 5 |
| `fb_util.cpp` | log, paths, config files, signature check |
| `fb.h` | the structs that C# and C++ share |
| `nvngx_bridge.cpp` | becomes our own `nvngx.dll`, which loads `nvngx_dlssnr.dll` |

`src~/amd` has the DLL that runs DLSS 5 on AMD cards.

## What happens at the start

1. Unity loads `GfxPluginFrameBoost.dll` before it creates the graphics device. This only works because the plugin has "Load on startup" and its name starts with `GfxPlugin`.
2. In a game, the plugin loads the DLLs from NVIDIA and AMD and puts a hook on `CreateSwapChain`. In the Editor it only loads AMD's DLLs, because the Editor has swap chains of its own.
3. Unity creates its swap chain and lands in our hook. The plugin tries DLSS Frame Generation first, then FSR Frame Generation, then a normal swap chain.
4. `FrameBoostRuntime.Initialize` runs before the first scene. It loads the settings and adds three functions to Unity's PlayerLoop.

The swap chain is made only once. That's why another kind of Frame Generation needs a restart.

## What happens in a frame

| When | What |
|---|---|
| start of the frame | `FB_BeginFrame`: Reflex waits here if it has to. C# fetches new log lines |
| after your scripts | tells NVIDIA that the simulation is done |
| before a camera renders | `FrameBoostCamera` checks if URP can upscale this camera, and chooses our upscaler for it |
| the camera renders | Unity's normal work, with fewer pixels |
| URP's upscaler step | copies depth, motion vectors and color, then runs DLSS or FSR, then DLSS 5 |
| after post-processing, before the UI | only for Frame Generation: keeps a copy of the picture without UI |
| after the camera | URP gets its own upscaler back, so other cameras are not changed |
| Present | Frame Generation adds its pictures |

Things that look strange but have a reason:

- `UniversalRenderPipeline.SetUpscaler` counts for all cameras. So we set it for our camera only and put it back.
- Sometimes URP skips its upscaler without telling anyone, for example when Post Processing is off. The picture would stay small then. `FrameBoostCamera.CanRun` looks for these cases first.
- The plugin's work could run before the commands that Unity has not sent yet. DLSS would then get the picture of the last frame. The flags `FlushCommandBuffers` and `SyncWorkerThreads` in `fb_plugin.cpp` stop that.
- DLSS Frame Generation needs `GetCurrentBackBufferIndex` in every frame. Unity doesn't always call it, so our swap chain does.
- With Graphics Jobs, frame N+1 can start before frame N is on the screen. So Present takes the oldest frame that is waiting and not the newest.
- FSR doesn't wait for the graphics card when it is destroyed. After a new window size, `fb_ffx.cpp` keeps the old one until the card is done with it. Without this the game can crash on AMD cards, even when it is fine on NVIDIA.

### Render events

C# sends these to the plugin with `IssuePluginEventAndData`:

| Number | Name | What it does |
|---|---|---|
| `0x46420001` | BeginRender | start marker |
| `0x46420002` | EndRender | end marker, and puts the frame into the queue for Present |
| `0x46420003` | Upscale | DLSS or FSR |
| `0x46420004` | FrameGeneration | gives the pictures to Frame Generation |
| `0x46420005` | FrameGenerationOff | switches it off |
| `0x46420006` | Dlss5 | DLSS 5, after Upscale |
| `0x46420007` | Denoise | FSR Ray Regeneration |
| `0x46420008` | UiAlpha | tells DLSS Frame Generation where the UI is |

The plugin records its own command lists, 16 in turn. Every texture is in the state `COMMON` before and after.

C# writes the data of each frame into one of 16 slots and sends the pointer. This memory is never freed, because the render thread may still read it.

## Between C# and C++

The structs are in `src~/src/fb.h` and in `Runtime/FrameBoostNative.cs`. Always change both, in the same order.

| C++ | C# | Bytes | What is in it |
|---|---|---|---|
| `Settings` | `NativeSettings` | 92 | the settings |
| `Frame` | `NativeFrame` | 592 | the pictures of a frame, sizes, jitter, the camera |
| `Denoise` | `NativeDenoise` | 296 | the pictures for FSR Ray Regeneration |
| `Caps` | `NativeCaps` | 1044 | what works on this PC, versions, the last error |

`fb.h` checks the sizes when it compiles, and the tests check them in C#.

`Frame.flags`: 1 = forget the old pictures, 2 = the game is not paused, 4 = depth is reversed, 8 = Frame Generation is on for this frame.

## The swap chain

Unity doesn't get the real swap chain. It gets `SwapChainWrapper` from `fb_dxgi.cpp`, which passes everything on and does a bit more:

- `Present` sends NVIDIA's markers and switches Frame Generation on and off.
- Before the window changes its size, it switches DLSS Frame Generation off. NVIDIA's guide wants that, and the driver could crash without it.
- When Unity asks for a waitable object that belongs to Streamline, it says that there is none.

## Config files

| File | Who writes it | What is in it |
|---|---|---|
| `<Game>_Data/Plugins/x86_64/FrameBoost.boot.cfg` | the build | `fg_provider` (0 off, 1 auto, 2 DLSS, 3 FSR), `streamline`, `ffx`, `allow_ota`, `verbose_log`, `project_id`, `engine_version` |
| `%LOCALAPPDATA%\FrameBoost\<game>.cfg` | the menu | the same, but this file wins |
| `%LOCALAPPDATA%\FrameBoost\<game>.log` | the plugin | the log |
| `%LOCALAPPDATA%\FrameBoost\dlss5_amd.txt` | DLSS 5 on AMD | its log |
| `Library/FrameBoost/dlss5-amd` | the build | the network from `nvngx_dlssnr.dll` |

NVIDIA usually gives each game a number. We don't have one, so we send Unity's project id. Streamline accepts that.

## DLLs from other companies

- They are always loaded from the folder of the plugin, with the full path.
- `sl.interposer.dll` has to pass NVIDIA's own signature check. AMD's files need a valid signature from AMD.
- `nvngx_dlssnr.dll` is **not checked**. It only runs when the DLL that calls it is named `nvngx.dll`. That's why our bridge has this name, and why it changes `GetModuleFileNameW` in the import table of that one file.

## Threads

- The `FB_` functions run on the main thread, the render events on the render thread.
- `Caps` and `Settings` have a lock (`G().lock`). The queue from EndRender to Present has its own (`G().presentLock`).
- `g_fgLock` in `fb_ffx.cpp` keeps FSR Frame Generation and Present apart. AMD's documents ask for that.

## DLSS 5 on AMD

Nobody has run this on a real RX 9000 card. [TESTING.md](TESTING.md#dlss-5-on-amd-rx-9000) says what we tested.

NVIDIA's file only runs on NVIDIA cards. [DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD) runs the same neural network in Vulkan.

- In the build, `FrameBoostDlss5Amd` reads the network out of your `nvngx_dlssnr.dll`. It knows the versions 310.9.16 and 310.8.0 and refuses all others. If something goes wrong you get a warning, and the build goes on.
- In the game, the first frame starts a thread that prepares the network. The player sees the normal picture until it is ready. After three failed tries it stays off.
- Each frame is copied into textures that Direct3D 12 and Vulkan share. If a step fails, the player sees the normal picture.

`dlssNrAmdState`: 0 = off, 1 = preparing, 2 = this frame was left out, 3 = running. The preset and the global tone do nothing on AMD.

## Ray tracing

The rays run in C# and shaders, with Unity's own functions. The C++ plugin is only needed for the noise filters of NVIDIA and AMD. When all effects are off there is no pass and no texture.

### The scene

URP's shaders can't run on rays. So `FrameBoostRayScene` makes a second scene with the same meshes and copies of the materials. All copies use one shader, `FrameBoostRayHit.shader`, which only says what a ray has hit. The light is calculated later, in `FrameBoostRays.raytrace`, with the same formulas as in URP.

- **Moving things** are found in every frame. Other changes (another mesh, another material) are checked in turns when there are more than 500 objects. Then it takes 10 frames at most.
- **Characters:** Unity gives us the vertices in the space of the root bone, without its scale. `Place` makes the right matrix from that. When a character is mirrored, its triangles are turned over.
- **Other shaders:** `Twin` draws the material onto a square and gives that picture to the rays. Lit shaders use their `UniversalGBuffer` pass. The others use their Meta pass, the same one as for baking lightmaps. Unity removes Meta passes from a build, so there is an [extra step](RAY_TRACING.md#your-own-shaders) for them.
- **Terrain** becomes a mesh with up to 1025 x 1025 points. Trees are copies of their prefab.
- **Particles, trails and lines** are turned into meshes by Unity in every frame.

Every object has a mask, so that a ray can skip it: 1 = the camera sees it, 2 = throws a shadow, 4 = only for rays after the first one, 8 = two-sided shadow, 16 = glass, 32 = glass with a shadow, 64 = **Only For Rays**.

### Light

- **Lamps:** what the camera sees gets light from up to 256 lamps. After the first bounce, a ray picks 16 of them by chance and makes them brighter, so the sum stays right.
- **Glowing things:** `AddGlow` keeps the boxes of the 128 most important ones. By chance, a bounce ray flies to one of them or in any direction. `Aim` then weighs the light so that the average stays right. When a mesh has many lamps in it, like a string of lights, `Split` cuts its box into pieces of half a meter. `GroupGlow` puts 8 neighbors into one group, because it takes too long when every ray looks at 128 lamps. A ray looks at the groups first and then only into the ones it needs.
- **Fewer aimed rays for the filters of NVIDIA and AMD:** our own filter gets up to half of the rays aimed, theirs only a tenth (`_FB_GlowMost`). With more, they show dark dots next to bright lamps.
- **Indirect Multiplier** counts once for a whole path, as in Unity's own path tracer. The last bounce takes its light from the last frame, which already has the direct light in it. So the rays only add what is missing.
- **Rough metal** would be too dark, because the usual formula forgets light that jumps between tiny bumps. `ManyBounces` adds it (Turquin 2019).
- **Normal maps:** some rays would fly into the surface. `HitSurface` and `Outside` bend them back. Without that, bumpy metal gets dark edges.
- **Light inside:** each different setting has a number from 1 to 31. Thin things need no extra ray. For solid ones, `AddInside` sends two short rays: one finds out how thick the thing is, the other where the light went in. The formula is the one from HDRP (Burley).
- **Glass:** a material is glass when its shader has the number `_Ior`. The camera's first ray doesn't see it. `CameraGlass` sends one ray for the reflection and one through the glass. `FocusedLight` sends rays from the sun through the glass and adds up where they land.
- **Cracks:** some models have gaps that are thinner than a pixel. URP doesn't show them, but a ray flies through. When `Guides` finds nothing although URP has drawn something there, it tries again right beside it.

### Rules for the ray shader

We learned these the hard way:

- Use as few `TraceRay` calls as you can, best one in a loop. Every call that follows light can make AMD's driver compile longer.
- A ray program must always get the same kinds of materials, see [below](#faults-we-found). If you add a keyword to `FrameBoostRayHit.shader`, add it to `s_kinds` in `FrameBoostRayScene` too. A test checks this.
- Write each pixel of a texture once per program. When we wrote it twice, the first value stayed.
- Path tracing with 1 bounce, a sun and exactly one lamp: on the RTX 4090 that lamp went out after a while. `FrameBoostRayScene` adds an empty second lamp for this case. Leave it in.
- New features go behind a keyword (`FB_FINE`, `FB_MASK`, `FB_COOKIES`, `FB_GLASS`, `FB_COAT`, `FB_INSIDE`), so that scenes without them stay fast.

The struct that a ray carries has 32 bytes. Some numbers in it have two meanings, see `PackMore` and `PackCoat` in `FrameBoostRays.hlsl`.

### The passes

| Pass | When | What |
|---|---|---|
| Rays | after URP's depth pass | updates the scene, traces the rays, removes the noise |
| Rays Publish | before the lights | gives shadows and ambient occlusion to URP |
| Rays Restore | before see-through things | puts the path traced picture in, and tidies up |

### How URP gets the light

URP already has places for effects like these. We put our textures there:

| Effect | URP's texture | Keyword |
|---|---|---|
| Shadows | `_ScreenSpaceShadowmapTexture` | `_MAIN_LIGHT_SHADOWS_SCREEN` |
| Ambient occlusion | `_ScreenSpaceOcclusionTexture` | `_SCREEN_SPACE_OCCLUSION` |
| Bounce light | `irradianceTexture` | `_SCREEN_SPACE_IRRADIANCE` |
| Reflections | `ssrTexture` | `_SCREEN_SPACE_REFLECTION` |

The last two are internal in URP 17.7.0, so we set them with reflection. If a new URP doesn't have them, there is an error in the Console and the other effects still work.

The alpha of the reflections decides who wins: 1 is ours, 0 is URP's reflection probe. Surfaces that are too rough for a reflection of their own show the bounce light instead (`_BounceLight`).

Path tracing doesn't need any of this. It writes the finished light into the picture itself.

URP throws away the shader versions for these keywords when it thinks that nobody uses them. `FrameBoostRayTracingStripper` stops that, but only when the renderer has the feature **FrameBoost Ray Tracing**.

### Rays up to

`FrameBoostMask.shader` writes the distance into the texture of the masks. So the rays, the mixing and path tracing treat the far part like a mask. Only the noise filter doesn't read the texture for it: `Guides` marks far pixels as sky, and the filter skips the sky anyway. If the filter read the texture for every neighbor pixel, that would cost 1.1 to 1.5 ms at 2560x1440 on an RTX 4090.

**Can URP skip the pixels that the rays do?** When the rays do an effect, URP's own version of it is still calculated for the whole picture, and then we replace it. This goes for ambient occlusion, screen space reflections and Surface Cache. We looked for a way to skip it and found no good one:

- **Skip pixels with stencil or depth:** URP's passes always draw the whole screen. We would have to change URP's files.
- **Split the screen into tiles:** URP's passes know no tiles. We would have to write our own effects.
- **URP's reflections first, rays only for the gaps:** the seams flicker, and the noise filter gets holes in its old pictures.

So if you don't need URP's effect, switch it off in your volume.

### The noise filter

Shadows, matte light and reflections are filtered separately and without the color of the surface, so textures stay sharp. `FrameBoostDenoise.compute` is built like [SVGF](https://research.nvidia.com/publication/2017-07_spatiotemporal-variance-guided-filtering-real-time-reconstruction-path-traced). First it mixes old frames, then it blurs in several steps that stop at edges.

- `Temporal` never makes old light darker or brighter. It only forgets it sooner. Every other way that we tried left dark spots, because rare bright rays got lost.
- It mixes 32 frames, and up to 128 where the light is noisy.
- It knows in two ways that the light has changed: from the last 6 frames of the pixels around, and from the last 6 frames of a tile of 32 x 32 pixels. The tile is for light that comes in few rays.
- At the edge of a leaf it looks for old light in 3 x 3 pixels, because the upscaler moves the picture a little in every frame.
- `Blur` gives two pixels the same weight for each other. So light moves, but none gets lost.
- `Calm` stops single bright dots. It only changes the picture on the screen. The next frame starts without it, or light would get lost in every frame.

With DLSS, Ray Reconstruction does all of this. For FSR Ray Regeneration the plugin gets the event `Denoise`. If it fails, our own filter takes over.

## Faults we found

We list them here so that nobody brings them back by accident. All of them are fixed.

| What went wrong | Why | What we do now |
|---|---|---|
| On AMD cards, ray traced shadows or bounce light were missing, or glass looked solid. It started after a change of the scene | Unity builds a ray program again when the scene gets or loses a kind of material, for example the first glass. AMD's driver thinks that both versions are the same program, and takes the wrong one | `FrameBoostRayScene` keeps one hidden triangle for each kind of material (`s_kinds`), so the kinds never change |
| On AMD cards, about half of all games with **Glass** closed when they built the ray programs for the first time (`0x887A0020`). If not, it took up to 6 minutes | We don't know what the driver does there. It happened when a program knew only some kinds of materials | The hidden triangles repaired this too. Now it takes a few seconds |
| The rays saw characters in the wrong place or size | Unity gives us the vertices in the space of the root bone, without its scale | `Place` makes the matrix from the root bone |
| Shiny things that the rays don't see had black reflections | `Reflections` wrote black for them, and URP showed it | The rays mark these pixels, and URP keeps its own reflection there |
| White dots in leaves, fences and thin cracks | The camera saw something there, but the ray flew past it | `Guides` tries again right beside it, and ignores holes in textures for that |
| On an RTX 4090 a lamp went out after a while, with path tracing, 1 bounce, a sun and exactly one lamp | We don't know. The data for the shader was right all the time | `UpdateLights` adds an empty second lamp in this case |
| The frame limit did nothing on AMD cards | FrameBoost gave the limit to Reflex, and only NVIDIA cards have that | `ReflexAvailable` also checks that the card is from NVIDIA |
| Dark dots beside bright lamps, only with Ray Reconstruction | Half of all rays were aimed at lamps. The filter thought that the few other pixels were detail | Only a tenth of the rays is aimed for the filters of NVIDIA and AMD (`_FB_GlowMost`) |
| Dark patches that stayed | Our noise filter made old light darker when it was too bright, but never brighter when it was too dark | The filter never changes old light. It only forgets it sooner |
| Dark edges on bumpy metal | A normal map can send a ray into the surface | `HitSurface` and `Outside` bend it back |
| False shadows on grass and leaves | We guessed the direction of a surface from the pixels around it. On thin things these belong to something else | `Guides` saves the real direction of the surface |
| A web page ran out of memory with a very big scene | The rays need their own copy of all triangles, and a browser gives a page only a few GB | The rays take at most 1.5 million triangles there, and the Console says when a scene has more |
| With the Web platform chosen, some objects were missing for the rays in the Editor, with an `IndexOutOfRangeException` | `Split` sorts the triangles into 12 boxes. The Editor calculates a little more exactly than a `float` can hold, so a triangle could land in box 13 | `Bin` keeps the number between 0 and 11 |
| Path tracing got much slower with many small lamps | Every ray looked at up to 128 lamps | `GroupGlow` puts 8 neighbors into one group, and a ray looks at the groups first |
