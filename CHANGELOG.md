# Changelog

## 2.4.3

### Fixed

- Web: every camera change rebuilt the ray tracing scene and used more memory until the page crashed. The next camera now continues with the same scene. This also removes the stutter on Windows when a game switches cameras.
- Web: objects with some custom shaders were missing for rays, with the error "'R8G8B8A8_SNorm' is not supported for Render usage".
- Windows: objects with custom shaders that were visible in the first frame of the game stayed black for rays.
- Ray tracing on Windows changed the camera position for later passes by a tiny rounding difference. Tessellated surfaces could get holes with the background color.

## 2.4.2

- Corrected two code comments. Nothing else changed.

## 2.4.1

### Changed

- Rewrote the documentation and code comments. Notes for contributors are now in the README.

### Fixed

- Changing the DLSS quality while the game was running could log error `0xbad00005` and drop upscaling for a frame.
- Ray tracing and path tracing on AMD cards could miss one light and count another one twice in scenes with several lights. The affected light changed with every start.

## 2.4.0

### Added

- Library of 54 PBR materials (cloth, leather, wood, metal, plastic, stone, tiles, glass, skin and more). It's a package sample, so it's only added to your project when you click **Import** in the Package Manager. See [Materials](Documentation~/MATERIALS.md).
- **FrameBoost/Material** shader. Renders the same as URP's Lit at the same cost, with a simpler Inspector and optional clear coat.
- **Assets > Create > FrameBoost > Material from Pictures** creates a material from downloaded textures.

### Changed

- The Artifact Bench sample uses the new materials.

### Fixed

- Web builds could fail with "Specified argument was out of the range of valid values. Parameter name: subshaderIndex".

## 2.3.0

### Added

- **Rays up to** limits all ray effects and path tracing to a distance from the camera. Pixels beyond it use URP's normal rendering. Off by default. See [Limiting rays by distance](Documentation~/RAY_TRACING.md#limiting-rays-by-distance).

### Changed

- **Ray distance** is now called **Bounce up to** in the menu, since it only affects bounce light. The script name is still `rayDistance`, and existing presets keep working.

## 2.2.0

### Added

- Web support with WebGPU: upscaling (with Unity's STP), sharpening, ray tracing, path tracing, masks and the menu. See [FrameBoost on the web](Documentation~/WEB.md).

## 2.1.0

Ray tracing looks different after this update: much less flicker, and brighter indirect lighting. New effects are off by default. Nothing changes if you don't use ray tracing.

### Added

- **Glass:** the **FrameBoost/Glass** shader refracts light and can be clear, tinted or frosted. **Focused light** adds caustics.
- **Light inside materials:** translucency and subsurface scattering for leaves, cloth, skin, wax and marble, set in the Inspector of any opaque material.
- **Rays per pixel**, and **Ray quality** presets from Fast to Ultra.
- **Masks** that limit effects to a volume, an object, layers or a tag.
- **Ray Layers** and **Only For Rays** to choose which objects rays can hit.
- Performance settings: Fast rays, Solid leaves, Ray distance, Ray length, Reuse known light, and a smoothness threshold for reflections.
- **Start settings** in the FrameBoost Camera Inspector. Choices the player makes in the menu take priority.
- Support for detail maps, height maps, clear coat and light cookies in ray tracing.

### Changed

- New denoiser, and rays are now aimed at emissive objects. Both reduce flicker in path tracing and bounce light considerably.
- Ray traced materials match URP's Lit shader across all of its settings. Rough metal used to be too dark.
- Lit Shader Graphs work in builds without an extra step.
- With Bounce light and Reflections both on, rough surfaces reflect the room's lighting instead of the sky.
- Updated to FSR SDK 2.4.0. According to AMD, its AI upscaler now also runs on Radeon RX 6000 cards.
- Settings that conflict are grayed out in the menu, with the reason shown.
- DLSS Frame Generation turns Reflex on automatically when it's enabled from a script.
- The default is now 2 bounces instead of 1. Set **Bounces** to 1 to get the old speed back.
- Settings are only saved when something changed.
- All licenses are now in one file, [LICENSE](LICENSE).

### Fixed

- AMD: ray traced shadows, bounce light or refraction could go missing after the scene changed.
- Some skinned characters had the wrong position or scale in shadows, reflections and path tracing.
- Smooth objects that rays can't hit turned black with ray traced reflections on.
- Path tracing: bright dots in distant foliage and fences, and white dots in thin cracks between triangles.
- Path tracing with 1 bounce, a sun and exactly one other light: that light could go out on an RTX 4090.
- The frame limit had no effect on AMD cards, and the menu showed Reflex as available there.

The causes are explained in [Pitfalls](Documentation~/ARCHITECTURE.md#pitfalls).

## 2.0.2

- Bounce light and path tracing now respect the **Indirect Multiplier** of your lights. Lighting changes if you have lights with a value other than 1.
- The default is now 1 bounce instead of 2, which is faster. Raise **Bounces** to 3 or 4 for better quality. Saved settings and presets keep their value.
- Added screenshots to the README.

## 2.0.1

- FrameBoost can stay installed when you build for Android, iOS, the web, Linux, macOS or consoles. Its shaders and Windows code are no longer included in those builds, and the camera no longer tries to start there.
- Ray tracing no longer adds URP shader variants to builds for other platforms.
- Path tracing no longer overwrites what other passes draw after opaques, such as custom snow, mud or decals.
- Fixed the `doesn't have a texture property '_MainTex'` log message for materials without a texture.
- **Changed:** rays now skip particles, trails and lines whose **Ray Tracing Mode** is **Off**, like they do for other objects. Off is Unity's default for these, so they disappear from ray traced reflections and path tracing until you [change it](Documentation~/RAY_TRACING.md#particles-trails-and-lines).
- In Play mode, FrameBoost is off while a platform other than Windows is selected in Build Profiles.
- Setup shows a non-Windows build target as a hint instead of an error.
- Documented that DLSS Frame Generation requires Reflex.

## 2.0.0

**This version is for URP and requires Unity 6.7. For the Built-in Render Pipeline, install the `BiRP` branch:** `https://github.com/ATG-Simulator/FrameBoost-Unity.git#BiRP`

- FrameBoost runs as an upscaler inside URP. Your URP asset doesn't need changes.
- New: ray traced shadows, bounce light, ambient occlusion and reflections, plus path tracing, on NVIDIA and AMD cards. Off by default. Terrain, trees, grass, particles and custom shaders are supported.
- New: DLSS Ray Reconstruction, and experimental support for FSR Ray Regeneration on RX 9000 cards.
- DLSS and FSR receive the scene's exposure. Thin bright details on dark backgrounds keep their shape with DLSS.
- The sharpness slider works with DLSS too.
- DLSS model L is the default. It ghosts less than K.
- DLSS 5 runs after the upscaler with the color range it expects, which preserves the brightness of lights and dark areas much better.
- DLSS Frame Generation gets a UI mask, so the UI stays clean on generated frames.
- DLSS Frame Generation is turned off before the window is resized, as NVIDIA requires. This could crash the driver before.
- Setup checks the URP settings FrameBoost depends on and can fix most of them.
- A warning after the build if Unity didn't add the plugin to its preload list.
- The Artifact Bench sample now uses URP.
- Removed the Post Processing v2 integration, which URP doesn't use.

## 1.0.1

- The Built-in Render Pipeline version now has its own branch, `BiRP`. Install it from `https://github.com/ATG-Simulator/FrameBoost-Unity.git#BiRP`
- No code changes.

## 1.0.0

First public release.

- AMD FSR upscaling and Frame Generation
- NVIDIA DLSS, DLAA, DLSS Frame Generation and Reflex
- DLSS 5 (experimental), with an `nvngx_dlssnr.dll` you provide
- DLSS 5 on AMD Radeon RX 9000 cards (experimental, untested on that hardware) using DLSSNR-AMD by mochizuki0323
- Mono, IL2CPP and CoreCLR builds
- Setup window that checks your project
- In-game menu, and an optional Post Processing v2 panel
- "Artifact Bench" sample scene
