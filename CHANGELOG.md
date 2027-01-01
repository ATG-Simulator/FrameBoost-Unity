# Changelog

## 1.1.0

- **New:** cleaner UI with DLSS Frame Generation. FrameBoost now tells DLSS where your UI is, so the edges of panels and buttons flicker much less over a moving picture. It works with Canvas,
  UI Toolkit and IMGUI, and you do not have to change anything.
- **Fixed:** changing the DLSS quality while the game was running could log the error `0xbad00005`, and the upscaling was missing for a frame.
- **Changed:** AMD's files are now from FSR SDK 2.4.0.

## 1.0.4

- **Fixed:** the frame limit did nothing on AMD cards, and the menu showed Reflex there as if it worked.
- **Fixed:** DLSS Frame Generation adds no pictures without Reflex. FrameBoost now switches Reflex on with it, also when a script switches it on. The menu does not let you switch Reflex off
  as long as DLSS Frame Generation is on.
- **Changed:** DLSS starts with model L. It leaves fewer trails behind moving things than NVIDIA's own choice, and it is a bit slower. Players who have already started your game keep the
  model they have. To go back, choose **Default** in the menu, or set `dlssPreset` to `Default` in a script.
- All licences are in one file now, [LICENSE](LICENSE).

## 1.0.3

- **Projects for several platforms:** FrameBoost can stay installed when you build for Android, iOS, the web, Linux, macOS or a console. Those builds no longer contain its
  shaders and its code for Windows. Before, they contained both, and the camera tried to start there.
- In Play mode, FrameBoost is off while another platform than Windows is chosen in Build Profiles. You see what the other platform gets.
- Setup shows a build target that is not Windows as a hint, not as an error.
- The README and the guide now say that DLSS Frame Generation needs Reflex, and in which order to switch them on.

## 1.0.2

- DLSS: bright shapes on a dark background are no longer drawn too thin on HDR cameras without Post Processing v2.
- DLSS 5: thin bright lamps keep more of their light and glow. They lose up to 4 % now, before it was up to 20 %.
- DLSS 5: dark areas keep their brightness and colour.
- DLSS Frame Generation: it stays off for a moment when the window size changes, as NVIDIA's guide asks. Before, it came back too early.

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
