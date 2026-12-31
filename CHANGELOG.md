# Changelog

## 2.4.0

### New

- **54 realistic materials.** Cloth, leather, wood, metal, plastic, stone, tiles, glass, skin and more, with their pictures. They are a sample, so you only get them when you click **Import** in the Package Manager. [How to use them](Documentation~/MATERIALS.md)
- **A simpler material.** The shader **FrameBoost/Material** looks exactly like URP's Lit and costs the same, but its Inspector has only a few settings with plain names. Clear coat is one of them.
- **Material from Pictures.** Select the pictures that you downloaded from a texture website and click **Assets > Create > FrameBoost > Material from Pictures**.

### Changed

- The sample Artifact Bench uses the new materials. Its patterns are the same.

### Fixed

- Web builds could stop with the error "Specified argument was out of the range of valid values. Parameter name: subshaderIndex".

Your own materials and scenes look the same as in 2.3.0.

## 2.3.0

### New

- **Rays up to.** A distance in meters for all ray effects and path tracing. Everything further away is URP's normal picture and needs no rays. It saves time in wide places, see [Only near the camera](Documentation~/RAY_TRACING.md#only-near-the-camera). It is off at first, and then the picture is the same as in 2.2.0.

### Changed

- The setting **Ray distance** is now called **Bounce up to**, because it only stops the bounce light. In scripts it is still `rayDistance`, and your presets keep working.

## 2.2.0

### New

- **Web pages.** Upscaling, sharpening, ray tracing, path tracing, masks and the menu now also run in a browser with WebGPU. The upscaler there is Unity's own STP. [This page](Documentation~/WEB.md) shows how to set it up.

On Windows nothing changes.

## 2.1.0

If your game uses ray tracing, the picture changes: it flickers much less, and shaded places are brighter. New effects are off until you switch them on. Without ray tracing nothing looks different.

### New

- **Glass.** The shader **FrameBoost/Glass** bends light and can be clear, colored or frosted. **Focused light** adds the bright spot behind a glass ball.
- **Light inside materials.** Light can go through leaves and cloth, and into skin, wax and marble. You find it in the Inspector of every opaque material.
- **Rays per pixel** and **Ray quality.** More rays make less noise and cost more time. Ray quality has four levels, from Fast to Ultra.
- **Masks.** Put a box, a ball or another shape into the scene and choose which effects work inside it. A mask can also belong to objects, layers or tags.
- **Ray Layers** and **Only For Rays.** You choose which objects the rays see, and you can give them objects that the camera doesn't see.
- **Settings for more speed:** Fast rays, Solid leaves, Ray distance, Ray length, Reuse known light, and the smoothness from which things get ray traced reflections.
- **Start settings** in the Inspector of the FrameBoost Camera. If a player changes a setting in the menu, the player's choice wins.

### Better

- **Much less flicker** in path tracing and bounce light. In our test street at night with many small lamps, 0.2 % of the picture flickers. In 2.0.2 it was 4.4 %. The rays now aim at glowing materials, and the noise filter is new.
- **Materials** look right in path tracing and in reflections with all settings of URP's Lit shader. Before, rough metal was too dark, for example.
- The rays know **detail maps, height maps, clear coat and light cookies**.
- **Lit graphs from Shader Graph** work in a built game without an extra step.
- Rough things reflect the light of the room when Bounce light and Reflections are both on. Before, they reflected the sky, even in a closed room.
- AMD's files are from **FSR SDK 2.4.0**. AMD says that its AI upscaler now runs on Radeon RX 6000 cards too. We could not test that.
- Settings that don't work together are gray in the menu, and it says why. If a script switches on DLSS Frame Generation without Reflex, FrameBoost switches Reflex on.

### Fixed

- On AMD cards, ray traced shadows, bounce light or the look through glass could be missing after a change of the scene. The driver mixed up two versions of the same ray program.
- Some characters were in the wrong place or had the wrong size in shadows, reflections and path tracing.
- Shiny things that the rays don't see turned black when ray traced reflections were on.
- With path tracing, there were bright dots in leaves and fences far away, and single white dots in thin cracks of a model.
- With path tracing, 1 bounce, a sun and exactly one more light, that light could go out on an RTX 4090.
- The frame limit did nothing on AMD cards, and the menu showed Reflex there as if it worked.

The reasons, and what fixed each one, are in [Faults we found](Documentation~/ARCHITECTURE.md#faults-we-found).

### Changed

- Light bounces twice when you start with FrameBoost. In 2.0.2 it was once, and shaded places were too dark. Set **Bounces** to 1 if you want the speed back.
- FrameBoost only saves the settings when something changes.
- We wrote all documents again, shorter and in simple words.
- All licenses are in one file now, [LICENSE](LICENSE).

## 2.0.2

- Ray tracing now uses the **Indirect Multiplier** of your lights. Bounce light and path tracing ignored it before. With 2, a light gives twice as much bounced light, with 0 none. What the light shines on directly does not change.
  If some of your lights have another value than 1, your picture changes.
- **Changed:** light now bounces once instead of twice when you start with FrameBoost. That is faster: in our test room at 1920x1080 on an RTX 4090, bounce light takes 2.0 ms instead of 2.6
  and path tracing 3.8 instead of 4.2. For better looks, set **Bounces** to 3 or 4 in the menu. Settings and presets that a player has already saved keep their value.
- The README has pictures now.

## 2.0.1

- **Projects for several platforms:** FrameBoost can stay installed when you build for Android, iOS, the web, Linux, macOS or a console. Those builds no longer contain its
  shaders and its code for Windows. Before, they contained both, and the camera tried to start there.
- Ray tracing no longer adds shader variants of URP to builds for other platforms.
- Path tracing no longer covers what other render passes draw after the opaque objects, for example snow, mud or decals of your own.
- Ray tracing no longer logs `doesn't have a texture property '_MainTex'` for materials whose shader has no texture.
- **Changed:** the rays now skip particles, trails and lines whose **Ray Tracing Mode** is **Off**, as they already did with other objects. Unity starts with Off for them, so they
  disappear from ray traced reflections and path traced light until you change the setting. The README shows how.
- In Play mode, FrameBoost is off while another platform than Windows is chosen in Build Profiles. You see what the other platform gets.
- Setup shows a build target that is not Windows as a hint, not as an error.
- The README and the guide now say that DLSS Frame Generation needs Reflex, and in which order to switch them on.

## 2.0.0

**This version is for the Universal Render Pipeline (URP) and needs Unity 6.7. If your project uses the Built-in Render Pipeline, install the version from the branch `BiRP` instead:** `https://github.com/ATG-Simulator/FrameBoost-Unity.git#BiRP`

- FrameBoost runs as an upscaler inside URP. You do not have to change your URP asset.
- New: ray traced shadows, bounce light, ambient occlusion and reflections, and path tracing. They work on NVIDIA and AMD cards and are off at first. The rays also see terrain, trees, grass, particles, and materials with your own shaders.
- New: DLSS Ray Reconstruction for the ray traced picture. AMD's FSR Ray Regeneration is built in for RX 9000 cards too, but not tested on one yet.
- DLSS and FSR get the exposure of your scene. Bright, thin things on a dark background keep their shape with DLSS.
- The sharpness slider now works for DLSS too.
- DLSS model L is the default. It leaves fewer trails than K.
- DLSS 5 runs after the upscaler and gets the colors it expects. Lamps and dark areas keep their brightness much better.
- DLSS Frame Generation now knows where your UI is, so the UI stays clean on the pictures that it adds.
- DLSS Frame Generation is switched off before the window size changes, as NVIDIA asks. The graphics driver could crash at that moment.
- Setup checks the URP settings that FrameBoost needs and can fix most of them.
- After a build, FrameBoost warns you if Unity did not put the plugin into its start list.
- The Artifact Bench sample is made for URP.
- Post Processing v2 and its panel are not part of this version. URP has its own post-processing.

## 1.0.1

- The version for the Built-in Render Pipeline now has its own branch, `BiRP`. Install it with this address: `https://github.com/ATG-Simulator/FrameBoost-Unity.git#BiRP`
- Nothing has changed in the code.

## 1.0.0

First public release.

- AMD FSR upscaling and Frame Generation
- NVIDIA DLSS, DLAA, DLSS Frame Generation and Reflex
- DLSS 5 (experimental), with an `nvngx_dlssnr.dll` that you add yourself
- DLSS 5 on AMD Radeon RX 9000 cards (experimental, not tested on such a card yet), with DLSSNR-AMD by mochizuki0323
- Works with Mono, IL2CPP and CoreCLR builds
- Setup window that checks your project
- In-game menu, and an optional Post Processing v2 panel
- "Artifact Bench" sample scene
