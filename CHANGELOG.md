# Changelog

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
