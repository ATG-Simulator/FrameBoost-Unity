# Testing

What was tested, what was not, and how to test FrameBoost yourself.

## Results for this version (2.0.0, URP)

December 2026, Unity 6000.7.1f1, URP 17.7.0, Windows 11, NVIDIA GeForce RTX 4090 (driver 616.56). Everything except the Editor line was tested in built games
with Direct3D 12.

"Works" means: the chosen technology ran with no failed frame and the picture was close to the same scene without FrameBoost. How it looks is for you to judge.

### Upscaling

| Test | Result |
|---|---|
| The upscaler gets the picture of the current frame | yes, DLSS and FSR in a built game, FSR in the Editor too |
| Jitter and motion vectors | right, with a still and with a turning camera. Compared with a picture with 16 samples per pixel |
| Edges are where they belong | DLSS Native AA and Quality, FSR Native AA: within 0.5 pixels. **FSR Quality can be a little over (0.6 pixels)** while the camera turns |
| Sharpening after DLSS | exactly RCAS, also in a very bright scene |

### Frame Generation and Reflex

| Test | DLSS Frame Generation | FSR Frame Generation |
|---|---|---|
| Twice as many frames reach the screen | yes. In the first moment after switching on it can be a few less | yes |
| Generated pictures are half-way between two frames | yes | yes |
| Changing the window size and full screen many times | works | works |
| UI stays sharp | yes. In up to 6 of 100 generated pictures a few pixels at the outer edge of a panel are wrong | yes |
| Direct3D 12 debug layer | no errors (changes of the window size not included) | no errors |

Reflex switches on, and its frame limit works (60 gives 60.0 frames per second). How much it lowers the input delay was not measured, and neither was how smooth
generated frames feel.

### Combinations and order

One built game on the RTX 4090 went through 72 combinations, once with DLSS Frame Generation and once with FSR Frame Generation: upscaling with DLSS, FSR or off, Frame Generation, Reflex, DLSS 5, and
no rays, the four ray effects or path tracing. Then it switched things on and off while Frame Generation was running: Reflex, frame limit, VSync, pause, window size, upscaler, DLSS 5 and path tracing.

- No failed frames, no errors, and with Frame Generation twice as many frames on the screen. The one exception is DLSS Frame Generation without Reflex: it adds no pictures and writes an error in every frame.
- When Reflex is switched on later, DLSS Frame Generation starts by itself.
- A frame limit of 60 gives 60 frames on the screen with DLSS Frame Generation, and 120 with FSR Frame Generation.

### Compatibility

We built a small test game for these cases. All of them work with DLSS and with FSR, also with Frame Generation:

| What | Cases |
|---|---|
| Rendering path | Forward, Forward+, Deferred, Deferred+ |
| Colour | HDR on and off in the URP asset |
| GPU Resident Drawer | on, with and without GPU occlusion culling, in Forward+ and Deferred+ |
| Other cameras | a minimap in the corner stays the same, and so does a camera that renders to a texture |
| URP asset | FrameBoost or STP in the list of upscalers. A camera without FrameBoost Camera looks as usual |
| Scripting backend | Mono, IL2CPP and CoreCLR, each with all the cases above |
| Play mode | pressing Play twice without a domain reload (the setting of new projects), with FSR in the Editor |
| Unity's own NVIDIA and AMD modules | installed next to FrameBoost, the game builds and FrameBoost uses its own DLSS file. When the game closes, Streamline writes two lines `NGX release feature failed` into the log |

### Ray tracing

Tested with small scenes where the right answer can be calculated, on the RTX 4090 and on the AMD graphics chip (RDNA 2). Both gave the same numbers.

| Test | Result |
|---|---|
| The rays hit what URP draws: moving, turned, mirrored, static batched, cut-out and animated objects | every pixel. A mesh that a script changes needs new bounds, see [limits](../README.md#limits-of-ray-tracing) |
| Terrain with hills and a hole | the rays find the terrain where the camera sees it. Its shadow agrees with Unity's physics, also after a script changed the heights |
| Painted trees | the shadow ends in the right place, and it is gone when the trees are removed |
| Particles (Ray Tracing Mode: Dynamic Geometry) and see-through objects in a mirror | the colours are close to the ones that the camera sees directly |
| Materials with other shaders in a built game: a shader with its own pattern, Shader Graphs with a checkerboard and with bricks | the rays see the right colour in 95 to 100 % of the pixels. They see a picture of the material, so the thin joints between the bricks are less exact |
| Shadows behind URP's Shadow Distance | as dark as the ones in front of it |
| 400 lights | the light next to the camera is found, and the floor under it is as bright as in URP |
| Baked lights | with path tracing as bright as a realtime light. With bounce light about 6 % darker, because the highlight is missing |
| The shadow of a box | ends in the right place. The soft edge of a big sun has the right width (7 % off) |
| Ambient occlusion next to a high wall | within 2 % |
| Bounce light under an even sky, reflections in a mirror | within 1 % |
| Path tracing: a grey ball under an even sky | 2 % too dark |
| Path tracing: a white room with 8 bounces under an even sky | 5 % too dark. The light that is missing needs more bounces |
| Path tracing: direct light compared with URP (sun, point light, spot light) | within 1 % |
| Our denoiser | 10 times less noise for shadows, 22 to 24 times for the other effects, 4 to 12 times for path tracing. The average brightness stays within 1 %. No broken pixels while the camera moves |
| Builds | Mono and IL2CPP, each with Forward+ and Deferred+. Mono also with Forward and Deferred |
| Everything switched off | the picture is the same as without FrameBoost |
| Objects that come and go in every frame | the rays always see the right ones |
| 3000 objects, one of them moves | its shadow is right in the same frame. When it is switched on or off or gets another mesh, it takes up to 10 frames |
| 600 objects with 60 materials, a third of them see-through and a third cut-out, every effect | no broken pixels, on both cards |
| Direct3D 12 debug layer | no errors |

**DLSS Ray Reconstruction** works. We compared it with a picture with several hundred rays per pixel (path tracing, 1280x720). Its error is 0.007. With DLSS
alone it is 0.016, with our denoiser and DLSS 0.008.

**FSR Ray Regeneration** needs a Radeon RX 9000 card, and we do not have one. It has never run. This is what we could test instead:

| Test | Result |
|---|---|
| The data that AMD's code would get, checked with the formulas in AMD's guide | positions within 0.06 mm in a room of 6 metres, normals within 0.3 degrees, motion within 0.01 pixels |
| Cards that can't run it (RTX 4090, RDNA 2) | it says so, and our own denoiser is used |
| A failure while the game runs | the picture stays, only with noise in that frame |

**Time per frame** in the test room at 1280x720 without upscaling, in milliseconds, on top of the time with everything off:

| | RTX 4090 | AMD graphics chip (RDNA 2) |
|---|---|---|
| Shadows | 0.4 | 47 |
| Ambient occlusion | 0.6 | 64 |
| Bounce light | 1.1 | 163 |
| Reflections | 0.8 | 88 |
| Shadows, bounce light and reflections | 2.4 | 274 |
| Path tracing | 2.0 | 257 |
| Shadows with 2000 objects | 1.6 | 48 |

Ray tracing works on the small chip, but it is far too slow to play with. A real game has more objects and lights than this room, so measure your own scene.

### DLSS 5

With the author's own `nvngx_dlssnr.dll`:

| Test | Result |
|---|---|
| After DLSS and after FSR | runs once per frame |
| Colours of the test scene and of the ten Artifact Bench stations | the average brightness stays within 2.4 % |
| Thin, very bright lamps | get up to 4 % darker |
| Direct3D 12 debug layer | no errors |

DLSS 5 changes the picture on purpose. Whether it looks better is up to you.

### AMD graphics chip (RDNA 2)

The processor of the same computer has a small AMD graphics chip (Radeon, RDNA 2, driver 32.0.21042.62). The test game for [Compatibility](#compatibility) ran on it
too, started with `-force-device-index 1`. All its cases work with FSR upscaling, and FSR Frame Generation shows its frames. DLSS 5 can't run on this chip and
says why. The log has a few Streamline errors, because the computer also has an NVIDIA card that the game does not use then.

### DLSS 5 on AMD RX 9000: not tested on such a card

Nobody has run this part of FrameBoost on an RX 9000 card yet, because we do not have one. This is what we tested instead, with version 1.0.0 for the Built-in Render
Pipeline. This part of the code is the same in 2.0.0, only the picture that goes in and out is prepared in another place:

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

If you have such a card, the [README](../README.md#dlss-5-on-amd-rx-9000-cards-please-help-us-test) explains how to test it and what to send us.

## Not tested

- DLSS 5 and FSR Ray Regeneration on AMD RX 9000 cards (see above)
- ray tracing in big scenes with many different materials and lights
- every AMD graphics card other than the small chip above, every Intel card, and every NVIDIA card other than the RTX 4090
- how much Reflex lowers the input delay (it switches on; the delay was not measured)
- Unity versions other than the ones above

If you test one of these, please open an issue and tell us the result. **Log > Copy diagnostics** in the menu gives you the details we
need.

## Known limits

- One full-screen camera. No split screen, no cameras that render to a texture, no VR.
- The camera needs Post Processing and cannot have a camera stack. FrameBoost says so in the Console and in Setup.
- Particles and see-through objects can leave trails: they have no motion vectors, and FrameBoost does not create a mask for them.
- HDR monitors: Frame Generation runs without the extra UI-free picture, so UI can look less clean on generated frames.
- Which Frame Generation is used can only change at a restart.
- The Editor has FSR upscaling and ray tracing with our own denoiser, nothing else.
- Ray tracing has its [own limits](../README.md#limits-of-ray-tracing).
- Windows x64 with Direct3D 12 only. Builds for other platforms work, but without FrameBoost.
- URP only. For the Built-in Render Pipeline there is the branch `BiRP`. HDRP is not supported.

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
