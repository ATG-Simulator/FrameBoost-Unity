# Testing

What was tested, what was not, and how to test FrameBoost yourself.

## Results for this package (1.0.0)

December 2026, Unity 6000.7.1f1, Windows 11, NVIDIA GeForce RTX 4090 (driver 616.56), 144 Hz monitor. FrameBoost was installed from a Git
address into an empty project.

| Test | Result |
|---|---|
| Install from a Git address and from disk, import the Artifact Bench sample, build a Windows game | no errors, no warnings from FrameBoost |
| Press Play twice in the Editor with the Play mode settings of a new Unity 6.7 project (scripts are not reloaded) | FSR works both times |
| Edit Mode tests | 4 of 4 passed |
| Build without `nvngx_dlssnr.dll` | DLSS, FSR, both kinds of Frame Generation and Reflex are available. DLSS 5 is shown as not available |
| Build with `nvngx_dlssnr.dll` copied into a folder under `Assets` | DLSS 5 is available too |
| NVIDIA's 8 files deleted, as the README describes | FSR and FSR Frame Generation work. DLSS, Reflex and DLSS 5 are shown as not available |
| The 8 files copied back from NVIDIA's zip, as the README describes | DLSS, DLSS Frame Generation and Reflex work again |

The built game (1920 x 1080, Artifact Bench) switched through the modes by itself and wrote down what the plugin reported:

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

In IL2CPP builds the messages in the **Log** tab and in **Copy diagnostics** were cut off at first. That is fixed: with all three, they are now the same as
in the plugin's own log file.

### DLSS 5

The same game, with the author's own `nvngx_dlssnr.dll`:

| Test | Result |
|---|---|
| With DLSS Quality, DLSS Performance, DLAA and FSR Quality | 150 successful DLSS 5 calls in 150 frames each |
| With DLSS Frame Generation and with FSR Frame Generation | works, generated frames reach the screen |
| DLSS 5 switched off again | no more calls, and the picture is the same as before |
| HDR camera without Post Processing | no colour cast. DLSS 5 cannot handle values above 1, so FrameBoost squeezes the highlights for it (`CONVENTIONS.md`, section 6) |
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
| Switching between HDR and normal colours while the game runs | works. This crashed on AMD at first: FrameBoost deleted FSR's old data while the graphics card still used it |
| DLSS 5, which this chip cannot run | FrameBoost says why, and the picture stays as it is without DLSS 5 |

### DLSS 5 on AMD RX 9000: not tested on such a card

Nobody has run this part of FrameBoost on an RX 9000 card yet, because we do not have one. This is what we tested instead:

| Test | Result |
|---|---|
| The 331 files from DLSSNR-AMD compared with the author's originals | identical, except the converter, which we changed on purpose (next line) |
| The converter with an `nvngx_dlssnr.dll` that has changed code but NVIDIA's network | accepted, all 854 pieces of the two networks match the originals. The same file with a single changed bit in the network is refused |
| NVIDIA RTX 4090 with a test version that accepts this card, and a made-up network instead of NVIDIA's: FSR, DLSS, HDR, Frame Generation, 1 to 10 passes, new window size, quitting at any time | the network ran in every frame. No Direct3D 12 debug layer errors |
| The same test, moving picture with correct and with reversed motion vectors | with the correct ones the result is 32 to 54 times closer to a still picture, so the motion data is passed on correctly |
| NVIDIA's real network on the RTX 4090, compared with NVIDIA's own DLSS 5: three game pictures, still and moving, 1920x1080. This card cannot run the original shaders correctly, so the test used changed copies that multiply matrices in another way | almost the same picture: 46 to 54 dB after 12 frames. Without DLSS 5 it is 24 to 29 dB (a higher number means more alike). With reversed motion vectors the result is worse, as it should be |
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

If you have such a card, the [README](../README.md#dlss-5-on-amd-rx-9000-cards-please-help-us-test) explains how to test it and what to send us.

## Earlier results

In September 2026, before this was a package, an earlier version of the code ran on Unity 6000.0.81f1 with the same graphics card. FSR, DLSS, DLAA,
DLSS Frame Generation, FSR Frame Generation and DLSS 5 worked, and Reflex switched on. The package itself has not been tried on 6000.0.

## Not tested

- DLSS 5 on AMD RX 9000 cards (see above)
- every AMD graphics card other than the small chip above, every Intel card, and every NVIDIA card other than the RTX 4090
- how much Reflex lowers the input delay (it switches on; the delay was not measured)
- Unity versions other than the ones above

If you test one of these, please open an issue and tell us the result. **Log > Copy diagnostics** in the menu gives you the details we
need.

## Known limits

- One full-screen camera. No split screen, no cameras that render to a texture, no VR.
- Particles and see-through objects can leave trails: they have no motion vectors, and FrameBoost does not create a mask for them.
- HDR monitors: Frame Generation runs without the extra UI-free picture, so UI can look less clean on generated frames.
- Which Frame Generation is used can only change at a restart.
- The Editor has FSR upscaling only.
- Windows x64 with Direct3D 12 only.
- Unity has announced that the Built-in Render Pipeline is deprecated. FrameBoost does not support URP or HDRP.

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
