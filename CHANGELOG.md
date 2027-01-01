# Changelog

## Unreleased

- Rewrote the documentation and code comments. No code changes.

## 1.1.0

### Added

- DLSS Frame Generation gets a UI mask, so the edges of panels and buttons flicker much less on generated frames. Works with Canvas, UI Toolkit and IMGUI without any setup.

### Changed

- Updated AMD's files to FSR SDK 2.4.0.

### Fixed

- Changing the DLSS quality while the game was running could log error `0xbad00005` and drop upscaling for a frame.

## 1.0.4

### Changed

- DLSS model L is the default. It ghosts less than NVIDIA's default but is slightly slower. Saved settings keep their model. To go back, choose **Default** in the menu or set `dlssPreset` to `Default`.
- DLSS Frame Generation turns Reflex on automatically, also when it's enabled from a script. Reflex can't be turned off in the menu while it's running.
- All licenses are now in one file, [LICENSE](LICENSE).

### Fixed

- The frame limit had no effect on AMD cards, and the menu showed Reflex as available there.
- DLSS Frame Generation generated no frames when Reflex was off.

## 1.0.3

- FrameBoost can stay installed when you build for Android, iOS, the web, Linux, macOS or consoles. Its shaders and Windows code are no longer included in those builds, and the camera no longer tries to start there.
- In Play mode, FrameBoost is off while a platform other than Windows is selected in Build Profiles.
- Setup shows a non-Windows build target as a hint instead of an error.
- Documented that DLSS Frame Generation requires Reflex.

## 1.0.2

- DLSS: bright details on dark backgrounds keep their shape on HDR cameras without Post Processing v2.
- DLSS 5: thin bright lamps lose up to 4 % of their light instead of up to 20 %.
- DLSS 5: dark areas keep their brightness and color.
- DLSS Frame Generation stays off for a moment after the window is resized, as NVIDIA requires. It used to come back too early.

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
