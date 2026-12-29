# Changelog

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
- DLSS 5 runs after the upscaler and gets the colours it expects. Lamps and dark areas keep their brightness much better.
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
