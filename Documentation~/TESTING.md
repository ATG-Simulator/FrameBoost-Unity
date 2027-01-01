# Testing

What was tested, what was not, and how to test FrameBoost yourself.

## Results for version 1.1.0

January 2027, the same computer. Built games, once with 1.0.4 and once with 1.1.0.

**UI with DLSS Frame Generation.** A still panel with text over a moving picture, 1920 x 1080. We recorded every picture that reached the screen and compared the panel with
the one without Frame Generation. The table shows how many pictures had at least one wrong pixel, in two runs of each version:

| UI | 1.0.4 | 1.1.0 |
|---|---|---|
| Canvas | 249 of 603, 250 of 599 | 23 of 658, 25 of 655 |
| UI Toolkit | 128 of 603, 136 of 599 | 0 of 658, 0 of 655 |
| IMGUI | 180 of 603, 166 of 599 | 7 of 658, 2 of 655 |

The wrong pixels were at the edges of the panels. It works the same in a Gamma project, with Post Processing v2, and with a second camera for the UI. With another image effect after FrameBoost, the UI is as in 1.0.4.

| Other tests | Result |
|---|---|
| DLSS quality changed 24 times while the render thread is slow | 1.0.4: 5 errors `0xbad00005`. 1.1.0: none |
| DLSS and FSR Frame Generation, window size changed 15 times | every frame has its generated one, before and after |
| AMD's files from SDK 2.4.0 instead of 2.3.0, on the RTX 4090 and on the AMD chip | FSR 3.1.6 instead of 3.1.5. Same speed (within 3 %). The picture changes very little, by 0.4 of 255 on average in the worst station of the Artifact Bench |
| Edit Mode tests | all pass |

## Results for version 1.0.4

January 2027, the same computer, Unity 6000.7.1f1. The Artifact Bench ran as a built game, once with 1.0.3 and once with 1.0.4.

| Test | 1.0.3 | 1.0.4 |
|---|---|---|
| Frame limit 30 on the AMD chip | 258 frames per second, so no limit | 30.0 |
| Frame limit 60 on the RTX 4090 | 60.0 | 60.0 |
| A script or saved settings switch DLSS Frame Generation on and Reflex off | Reflex stays off. With saved settings, the log filled with `eDLSSGStatusFailReflexNotDetectedAtRuntime` | Reflex is switched on, no error |
| The same with FSR Frame Generation, on both cards | not tested | Reflex stays off |
| DLSS model without saved settings | Default | L |
| DLSS model with saved settings from 1.0.3 | | stays as it was |

## Results for version 1.0

December 2026, Unity 6000.7.1f1, Windows 11, NVIDIA GeForce RTX 4090 (driver 616.56), 144 Hz monitor. FrameBoost was installed from a Git
address into an empty project.

| Test | Result |
|---|---|
| Install from a Git address and from disk, import the Artifact Bench sample, build a Windows game | no errors, no warnings from FrameBoost |
| Press Play twice in the Editor with the Play mode settings of a new Unity 6.7 project (scripts are not reloaded) | FSR works both times |
| Edit Mode tests | all pass |
| Build without `nvngx_dlssnr.dll` | DLSS, FSR, both kinds of Frame Generation and Reflex are available. DLSS 5 is shown as not available |
| Build with `nvngx_dlssnr.dll` copied into a folder under `Assets` | DLSS 5 is available too |
| NVIDIA's 8 files deleted, as the README describes | FSR and FSR Frame Generation work. DLSS, Reflex and DLSS 5 are shown as not available |
| The 8 files copied back from NVIDIA's zip, as the README describes | DLSS, DLSS Frame Generation and Reflex work again |

In the built game (Artifact Bench, 1920 x 1080):

| Mode | Result |
|---|---|
| FSR Quality | works |
| DLSS Quality, DLSS Performance and DLAA | works (DLSS 310.9.1) |
| DLSS Frame Generation | works |
| FSR Frame Generation, with DLSS upscaling | works |

"Works" means: the chosen technology ran with no failed frame, the picture was correct in a screenshot, and with Frame Generation every
frame was presented with a generated one. It is not a rating of the image quality.

The Direct3D 12 debug layer reported no resource state errors with FSR Frame Generation. One other message remains, and it comes from Unity
(`ARCHITECTURE.md`, section 3).

### Mono, IL2CPP and CoreCLR

FrameBoost works with all three scripting backends of Unity on the RTX 4090 PC. We built the Artifact Bench with each of them, with the author's own
`nvngx_dlssnr.dll` in `Assets`, and ran it:

| Scripting backend | DLSS (DLAA) | FSR upscaling | DLSS Frame Generation | Reflex | DLSS 5 |
|---|---|---|---|---|---|
| Mono | works | works | works | switches on | works |
| IL2CPP | works | works | works | switches on | works |
| CoreCLR | works | works | works | switches on | works |

### DLSS 5

The same game, with the author's own `nvngx_dlssnr.dll`:

| Test | Result |
|---|---|
| With DLSS Quality, DLSS Performance, DLAA and FSR Quality | works, once per frame |
| With DLSS Frame Generation and with FSR Frame Generation | works, generated frames reach the screen |
| DLSS 5 switched off again | it stops, and the picture is the same as before |
| HDR camera without Post Processing | no colour cast. DLSS 5 cannot handle values above 1, so FrameBoost squeezes the highlights for it (`CONVENTIONS.md`, section 6) |
| Artifact Bench, HDR camera without Post Processing, average colour of the picture | within 3 % of the picture without DLSS 5, in all ten stations |
| Thin bright lamps on a dark board (station 8) | they and their glow lose up to 4 % |
| The dark parts of the same board | within 3 % |
| Post Processing v2 with ACES tone mapping | no colour cast |
| Post Processing v2 without tone mapping | strong red cast, until **Settings > Upscaler input** is set to **HDR** |

DLSS 5 changes the picture on purpose. Whether it looks better is up to you.

### AMD graphics chip (RDNA 2)

The processor of the same computer has a small AMD graphics chip: Radeon, RDNA 2, driver 32.0.21042.62. A small test scene ran on it at
1280 x 720, started with `-force-device-index 1`:

| Test | Result |
|---|---|
| FSR upscaling, also with an HDR camera | works |
| FSR Frame Generation, also after the window size changed | works |
| Switching between HDR and normal colours while the game runs | works |
| DLSS 5, which this chip cannot run | FrameBoost says why, and the picture stays as it is without DLSS 5 |

### DLSS 5 on AMD RX 9000: not tested on such a card

Nobody has run this part of FrameBoost on an RX 9000 card yet, because we do not have one. This is what we tested instead:

| Test | Result |
|---|---|
| The 331 files from DLSSNR-AMD | identical to the author's originals, except the converter, which we changed on purpose (next line) |
| The converter with an `nvngx_dlssnr.dll` that has changed code but NVIDIA's network | accepted, all 854 pieces of the two networks match the originals. The same file with a single changed bit in the network is refused |
| NVIDIA RTX 4090 with a test version that accepts this card, and a made-up network instead of NVIDIA's: FSR, DLSS, HDR, Frame Generation, 1 to 10 passes, new window size, quitting at any time | the network runs in every frame, and the motion vectors reach it correctly. No Direct3D 12 debug layer errors |
| NVIDIA's real network on the RTX 4090, compared with NVIDIA's own DLSS 5 in three game pictures. This card cannot run the original shaders correctly, so the test used changed copies that multiply matrices in another way | almost the same picture: 46 to 54 dB. Without DLSS 5 it is 24 to 29 dB (a higher number means more alike) |
| A stand-in that inverts the colours, in a Unity game, on the RTX 4090 and on the AMD chip | the picture on the screen is the exact inverse, so DLSS 5 runs at the right moment |
| The hand-over between Direct3D 12 and Vulkan with AMD's own Windows driver, on the AMD chip, without the network | works, exact colours |
| The version in this package on cards that are not RX 9000 | it refuses with a reason and does not touch the picture |
| Missing, damaged and wrong files | a clear reason, the picture stays as it is, builds do not fail |

What only an RX 9000 card can show:

- whether AMD's Windows driver accepts the network and its ready-made machine code
- whether the picture is also right with the original shaders
- how fast it is

The Vulkan validation layer reported three messages on the RTX 4090. All three are about DLSSNR-AMD's own code: two options that it uses
without asking for them, and a matrix type that NVIDIA's card does not have.

The [README](../README.md#dlss-5-on-amd-rx-9000-cards) explains how to switch it on.

## Unity 6000.0

Version 1.1.0 was tested on Unity 6000.0.81f1 with the same graphics card. The package and the Artifact Bench sample compile, and the Edit Mode tests pass. In a built game (Mono),
DLSS, FSR, DLSS Frame Generation, FSR Frame Generation and DLSS 5 work, and Reflex switches on. We did not build with IL2CPP there.

## Not tested

- DLSS 5 on AMD RX 9000 cards (see above)
- every AMD graphics card other than the small chip above, every Intel card, and every NVIDIA card other than the RTX 4090
- how much Reflex lowers the input delay (it switches on; the delay was not measured)
- Unity versions other than the ones above

## Known limits

- One full-screen camera. No split screen, no cameras that render to a texture, no VR.
- Particles and see-through objects can leave trails: they have no motion vectors, and FrameBoost does not create a mask for them.
- HDR monitors: Frame Generation runs without the extra UI-free picture, so UI can look less clean on generated frames.
- Which Frame Generation is used can only change at a restart.
- The Editor has FSR upscaling only.
- Windows x64 with Direct3D 12 only. Builds for other platforms work, but without FrameBoost.
- Unity has announced that the Built-in Render Pipeline is deprecated. This version of FrameBoost does not support URP or HDRP.

## Test it yourself

### In the Editor

The package has Edit Mode tests. They check the data shared with the native plugin, loading the plugin, the files next to it, and reading the DLSS 5
network for AMD cards. To run them, add this to your project's `Packages/manifest.json` and open **Window > General > Test Runner**:

```json
"testables": [ "com.atg-simulator.frameboost" ]
```

### In a game

Import the **Artifact Bench** sample from the Package Manager, add its scene to the build and build for Windows x86_64. Its README explains the
ten stations and what to look for.

### The native plugin

`src~/build.bat` builds it. `src~/tests` has two small programs that load it without Unity. Build them in an "x64 Native Tools Command Prompt for
VS", in the folder `src~`:

```bat
cl /nologo /std:c++17 /EHsc /MD /DUNICODE /I src /I third_party\unity /Fobin\ /Febin\smoke_host.exe tests\smoke_host.cpp /link dxgi.lib dxguid.lib d3d12.lib user32.lib
cl /nologo /std:c++17 /EHsc /MD /DUNICODE /I src /I third_party\unity /Fobin\ /Febin\render_host.exe tests\render_host.cpp /link dxgi.lib dxguid.lib d3d12.lib user32.lib
```

- `smoke_host.exe` checks the start-up code. Run it in a folder that has `GfxPluginFrameBoost.dll` but **no** AMD or NVIDIA files.
- `render_host.exe` checks FSR upscaling and FSR Frame Generation. It needs AMD's three DLLs next to the plugin, but no NVIDIA files.

### DLSS 5 for AMD cards

`src~/amd/build.sh` builds `FrameBoostNrAmd.dll` and the converter. Its first lines explain how. `amd_host.exe` runs the DLL without Unity, and
`src~/tests/amd_host.cpp` starts with a list of its tests:

```bat
cl /nologo /std:c++17 /EHsc /MD /W3 /DUNICODE /DNOMINMAX /Fobin\ /Febin\amd_host.exe tests\amd_host.cpp /link dxgi.lib dxguid.lib d3d12.lib user32.lib
bin\amd_host.exe ..\DLSS5-AMD~\FrameBoostNrAmd.dll <Game>_Data\Plugins\x86_64 0 run
```

The second line is for an RX 9000 card. The folder is the plugin folder of a game that you built with DLSS 5 for AMD, and `0` is the number of
the graphics card. On any other card use `refuse` instead of `run`. To run a game on another graphics card of the same computer, start it
with `-force-device-index 1`.
