# Testing

What we tested, what we could not test, and how you can test FrameBoost yourself.

All tests ran on one PC in December 2026:

- Windows 11, Unity 6000.7.1f1, URP 17.7.0
- NVIDIA GeForce RTX 4090, driver 616.56
- the small AMD Radeon chip (RDNA 2) inside the processor, driver 32.0.21042.62

We used built games with Direct3D 12, except where it says Editor. If a test says "both cards", it ran on the NVIDIA card and on the AMD chip.

## Tested in 2.4.0

This version adds materials, so the tests ask two questions: do the new shaders do the same as URP's, and does an old project stay as it was?

| Test | Result |
|---|---|
| **FrameBoost/Material** against URP's Lit with the same pictures, normal picture and path tracing, both cards | the same, bit by bit. Also with detail maps and holes. Deferred and Deferred+ were tested on the RTX 4090 |
| Clear coat against URP's Complex Lit, both cards | the same, bit by bit |
| Time on the graphics card, RTX 4090 and the small AMD chip | not slower than URP's Lit and Complex Lit |
| An old project: Lit, Complex Lit, detail maps, holes, Shader Graph and glass, 2.3.0 against 2.4.0, both cards | the same picture. The speed is the same too, tested on the RTX 4090. Once, path tracing of a material with holes had 0.1 % of the pixels a tiny bit different. 2.3.0 does that too when it runs several times |
| All big test scenes with the new materials: FSR, DLSS, ray tracing and path tracing | no errors on both cards (DLSS only on the RTX 4090). We wanted at most 0.01 % black pixels where URP is bright. Five of the nine views have more, up to 4 %: closed corners, and dark rooms behind glass. With the old materials it was up to 4 % too |
| The 115 pictures of the library | right size, right color space, compressed, no doubles |
| Edges when a picture repeats | 37 of 44 are clean by our measurement. Seven have a slightly stronger step than we wanted (Leather Perforated, Oak Floor, Mahogany, Aluminum Brushed, Carbon Fiber, Red Brick, Slate Tiles). We could not see a line in any of them |

The sizes of the measured cloth, leather, metal and wood (how wide one picture is in the real world) are estimates. The makers don't publish them.

### Speed of the big scenes

We gave our test scenes the new materials. RTX 4090, 2560x1440, no upscaling, everything at its start value. Milliseconds for one whole frame:

| Scene | Ray tracing off | Shadows, bounce light and reflections | Path tracing | Path tracing with the old materials |
|---|---|---|---|---|
| Street at night | 3.5 | 42.0 | 28.7 | 27.2 |
| Street by day | 0.8 | 43.9 | 29.5 | 27.1 |
| Bar inside | 0.3 | 23.7 | 16.6 | 14.7 |
| Old palace in the sun | 0.3 | 19.3 | 15.4 | 15.7 |
| Old palace at night | 1.4 | 22.5 | 17.7 | 17.5 |
| Living room | 0.2 | 16.0 | 11.4 | 10.5 |
| Kitchen | 0.1 | 12.0 | 9.7 | 9.2 |
| Ball of hair | 0.8 | 6.9 | 5.5 | 5.3 |

Most scenes need more time with the new materials. Probably because they do more: smoothness from a picture, and cloth and leaves that let light through. With the old materials, 2.4.0 is as fast as 2.3.0.

## Tested in 2.3.0

All of this is about **Rays up to**, with the street at night and the hall by day.

| Test | Result |
|---|---|
| Off | the same picture as in 2.1.0, bit by bit, in the first 8 frames of the hall. The street picks its lamps by chance, so there no two starts are the same in any version |
| Time when it is off | the same as in 2.1.0, within 2 % |
| The far part with path tracing | all pixels are URP's picture, at most 1 of 255 away |
| The far part with shadows, bounce light and reflections | 99.98 % of the pixels are URP's picture, at most 2 of 255 away |
| Rays in the far part | none |
| Glass near the camera in front of a far wall | stays ray traced. Glass further away than the distance does not |
| 30 m in the street, RTX 4090 at 2560x1440 | 19 % less time with the three effects, 17 % less with path tracing |
| 30 m in the hall, where nothing is that far away | the same time as without a limit, within 1 % |
| The small AMD chip at 640x360 | 30 m in the street saves 14 % with the three effects and 19 % with path tracing. In the hall it costs nothing |
| In Chrome | the same picture as on Windows |

## Tested in 2.1.0

### Updating from 2.0.2

| Test | Result |
|---|---|
| Ray tracing off, new and old version | the same picture |
| AMD's new files (SDK 2.4.0) | FSR 3.1.6 runs on both cards. The picture is less than 0.3 of 255 different, the speed is within 3 %. We could not test the AI upscaler, because our cards don't have it |

### Switching settings on and off

A test game goes through 72 combinations of settings, then switches things on and off in 22 different orders while Frame Generation runs. It uses upscaling, Frame Generation, Reflex, DLSS 5, the ray effects with every new option, path tracing, glass, masks, VSync, a frame limit, pause and changes of the window size.

| With | Result |
|---|---|
| DLSS Frame Generation | no failed frame, twice as many frames on the screen |
| FSR Frame Generation | no failed frame, twice as many frames on the screen |
| AMD chip, FSR Frame Generation | in a small window no failed frame and twice as many frames on the screen. At 1920x1080 with everything switched on it was too much for the chip, and the test stopped |

A frame limit of 60 gives 60 frames on the screen with DLSS Frame Generation and 120 with FSR Frame Generation.

### The AMD chip against the RTX 4090

| Test | Result |
|---|---|
| 16 pictures of a room with every ray setting, two starts | 15 are the same on both cards. Fast rays with FSR are a bit noisier than we allow, also on the RTX 4090 alone |
| 18 copies of a game that AMD's driver has never seen, with glass and clear coat | all start. Without [the hidden triangles](ARCHITECTURE.md#faults-we-found) the driver stops about half of them |
| An update of a game that changes only a material shader | the driver uses the new one |

### Flicker

The camera stands still, nothing moves, and the game uses path tracing at 1920x1080. The numbers say how much of the picture still gets brighter or darker by 15 % or more:

| Scene | 2.0.2 | 2.1.0 |
|---|---|---|
| Street at night with many small lamps | 4.37 % | 0.21 % |
| The same with DLSS Quality | 7.60 % | 0.42 % |
| The same with FSR Quality | 4.35 % | 0.39 % |
| Old palace in the sun | 10.1 % | 0.07 % |
| The same with DLSS Quality | 10.2 % | 0.09 % |
| The same with FSR Quality | 7.20 % | 0.07 % |

The noise filter needs time for that. When all lamps in the old palace go out at once, 20 % of their light is still there after 60 frames, and 11 % after 120.

### Is the light right?

We compared the matte light of the filtered picture with the average of many hundred unfiltered pictures.

| Scene | Path tracing is |
|---|---|
| Street at night | 2.5 % too dark, with FSR Quality 5.4 % |
| Old palace in the sun | 0.7 % too dark |
| Red and green box | 0.2 % too bright |
| Living room, kitchen, bar, palace at night | up to 0.3 % too bright |
| Ball of very fine hair | 5.5 % too dark |

The AMD chip ran at 640x360. There the street was 6 % too dark, the palace 4 % too dark and the box 0.7 % too bright.

### Speed in big scenes, 2.1.0

RTX 4090, 2560x1440, no upscaling, everything at its start value. Milliseconds for one whole frame:

| Scene | Ray tracing off | Shadows, bounce light and reflections | Path tracing |
|---|---|---|---|
| Street at night | 4.2 | 41.2 | 28.4 |
| Street by day | 0.8 | 40.6 | 27.6 |
| Bar inside | 0.3 | 22.1 | 14.8 |
| Old palace in the sun | 0.3 | 18.5 | 15.2 |
| Old palace at night | 1.3 | 21.1 | 16.8 |
| Living room | 0.1 | 13.2 | 10.3 |
| Kitchen | 0.1 | 11.3 | 8.8 |
| Ball of hair | 0.8 | 6.0 | 5.4 |

The games used 1.8 to 2.8 GB of graphics memory. [Looks or speed](RAY_TRACING.md#looks-or-speed) has the cost of each setting.

### Materials

We calculated the right picture for every setting of URP's Lit material and compared.

| Test | Result |
|---|---|
| Every property alone and all together, both cards | at most 1.2 of 255 away. URP's own picture is up to 4.7 away for bumpy metal |
| The same materials in a mirror | at most 1.2 of 255 away from the direct view |
| White metal, Smoothness 0 to 1 | gives back 98 to 101 % of the light |
| Lit graph from Shader Graph with metallic, smoothness, normals, occlusion and emission | at most 1.2 of 255 away from URP |
| Own shaders that only have a Meta pass | the rays see the right color in 95 to 100 % of the pixels |
| Detail maps and height maps | within 1 of 255 of URP |
| Clear coat | reflections as bright as in URP, path tracing 0.6 to 1.5 % darker |
| Light cookies | the same pattern as in URP |
| Light through a thin sheet, light inside skin and wax | within 1 to 3 % of the calculated value |

### Glass

| Test | Result |
|---|---|
| A glass ball | 99 % of what you see in it is in the right place, also with DLSS and FSR |
| Glass with an index of 1, which must be invisible | invisible, also on a character that moves |
| Colored glass, thin and thick, and the shadow of clear glass | within 1 % |
| Focused light behind a glass ball | the amount of light is within 1 %, the shape fits |
| Glass made with Shader Graph | the same picture as with FrameBoost/Glass |
| A see-through pane behind glass | visible when the rays may see it. A decal behind glass is not visible |

### Masks and objects

| Test | Result |
|---|---|
| Box, ball and ring masks, turned, with the camera inside | the edge is right in 99.97 % of the pixels |
| Masks with the GPU Resident Drawer, in Deferred and Deferred+ | work |
| Animated characters compared with the same pose as a fixed mesh | every pixel the same. If the scale is different in each direction, about 1 % of the pixels differ, as in URP |
| Objects that only the rays see | give light and show up in mirrors, and the camera doesn't see them |
| Shiny objects that the rays don't see | keep URP's reflection |

### What we missed

We write down what a test has to reach before we start it. These did not reach it:

- When lamps go out or a light goes on, the noise filter takes longer to follow than we wanted.
- Path tracing of the street at night with FSR Quality is 5.4 % too dark. The line was 5 %.
- In very dark corners up to 0.12 % of the pixels get no light although a little should be there.
- With 4 rays per pixel the street at night has 44 % less noise. We wanted 45 %.
- Light inside materials takes 13 to 35 % longer on the RTX 4090 and 34 to 78 % on the AMD chip, when half of the picture has it. We wanted 5 to 25 % and 10 to 35 %.
- With 128 small lamps in view, path tracing takes 36 to 57 % longer than without aimed rays. We wanted less than 25 %.

## ReSTIR

ReSTIR is a method that shares good light rays between neighboring pixels. We built it and tested it in eight scenes against the version without it. This is the flicker of path tracing, before we had aimed rays:

| Scene | With ReSTIR | With aimed rays |
|---|---|---|
| Red and green box | 48 % less | 89 % less |
| Old palace at night | 29 % less | 67 % less |
| Bar inside | 19 % less | 62 % less |
| Living room | 15 % less | 51 % less |
| Street at night | 11 % less | see [Flicker](#flicker) |
| Street by day | 2 % more | |
| Kitchen | 15 % more | |
| Old palace in the sun | 58 % more | |

It also made the palace in the sun 7.6 % too bright, cost about 16 % more time, and with DLSS Ray Reconstruction all eight scenes flickered more. So we took it out. Aimed rays do the same job here: they go straight to the glowing things that matter most.

## Tested in 2.0

We did not repeat these tests for 2.1.0.

### Upscaling

| Test | Result |
|---|---|
| Jitter and motion vectors | right, with a still and with a turning camera |
| Edges are where they belong | DLSS Native AA and Quality and FSR Native AA are within 0.5 pixels. FSR Quality can be 0.6 pixels off while the camera turns |
| Sharpening after DLSS | right, also in a very bright scene |

### Frame Generation and Reflex

| Test | DLSS | FSR |
|---|---|---|
| Added pictures are half-way between two frames | yes | yes |
| Changing the window size and full screen many times | works | works |
| UI stays sharp | yes. In up to 6 of 100 added pictures a few pixels at the edge of a panel are wrong | yes |
| Direct3D 12 debug layer | no errors | no errors |

We did not measure how much Reflex lowers the input delay.

### Project settings

All of these work with DLSS and with FSR, also with Frame Generation:

| What | Tested |
|---|---|
| Rendering path | Forward, Forward+, Deferred, Deferred+ |
| Color | HDR on and off in the URP asset |
| GPU Resident Drawer | on, with and without GPU occlusion culling |
| Other cameras | a minimap, and a camera that renders to a texture |
| Scripting backend | Mono, IL2CPP and CoreCLR |
| Play mode | pressing Play twice without a domain reload, with FSR |
| Unity's own NVIDIA and AMD modules | can be installed next to FrameBoost |

### Ray tracing

Small scenes where the right answer can be calculated, on both cards.

| Test | Result |
|---|---|
| The rays hit what URP draws: moving, turned, mirrored, static, cut-out and animated objects | every pixel |
| Terrain with hills and a hole, painted trees | the shadows are in the right place, also after a script changed them |
| Particles and see-through objects in a mirror | the colors are close to the direct view |
| 400 lights | the floor is as bright as in URP |
| The shadow of a box | ends in the right place, and its soft edge has the right width |
| Ambient occlusion next to a wall | within 2 % |
| Bounce light under an even sky, reflections in a mirror | within 1 % |
| Path tracing, direct light compared with URP | within 1 % |
| A red wall next to a white block | the red light on the block is 20 to 25 % too dark with 1 bounce, 3 to 7 % with 3 bounces, at most 3 % with 4 |
| 3000 objects, one moves | its shadow is right in the same frame. If it gets another mesh, it takes up to 10 frames |
| Direct3D 12 debug layer | no errors |

DLSS Ray Reconstruction works. Compared with a picture with several hundred rays per pixel, its error is 0.007. DLSS with our noise filter has 0.008, and DLSS without a filter 0.016.

FSR Ray Regeneration has never run, because we have no Radeon RX 9000 card. We checked the data that AMD's code would get. On other cards FrameBoost says so and uses its own noise filter.

### DLSS 5

| Test | Result |
|---|---|
| After DLSS and after FSR | runs once per frame |
| Colors | the average brightness stays within 2.4 %. Thin, very bright lamps get up to 4 % darker |
| Direct3D 12 debug layer | no errors |

### DLSS 5 on AMD RX 9000

Nobody has run this on an RX 9000 card yet. We tested what we could with other cards:

| Test | Result |
|---|---|
| The files from DLSSNR-AMD | the same as the author's. We only changed the converter |
| The converter | takes the network out of the right `nvngx_dlssnr.dll` files, and refuses a file with a single changed bit |
| The whole way on the RTX 4090 with a made-up network | runs in every frame, no debug layer errors |
| NVIDIA's network on the RTX 4090, compared with NVIDIA's own DLSS 5 | almost the same picture (46 to 54 dB). This card can't run the original shaders, so we used changed copies |
| Sharing pictures between Direct3D 12 and Vulkan on the AMD chip | works, the colors are exact |
| Cards that are not RX 9000, and missing or damaged files | it says why it doesn't run, and the picture stays as it is |

Only an RX 9000 card can show if AMD's driver accepts the network, if the picture is right, and how fast it is. If you have one, the [README](../README.md#dlss-5-on-amd-rx-9000-cards) says how to try it.

## Not tested

- Any other graphics card: other RTX cards, Radeon cards and Intel cards.
- FSR's AI upscaler, FSR Ray Regeneration and DLSS 5 on AMD.
- HDR screens, and more than 2 times Frame Generation.
- Other Unity versions.
- Glass with Direct3D 11 and Vulkan is only tested without rays. The picture is the same there.

## Test it yourself

### Tests in the Editor

Add this to `Packages/manifest.json` of your project. Then open **Window > General > Test Runner** and run the Edit Mode tests.

```json
"testables": [ "com.atg-simulator.frameboost" ]
```

### Test scene

Import the sample **Artifact Bench** from the Package Manager, add its scene to your build and build for Windows. Its README says what to look for.

To start a game on another graphics card of the same PC, add `-force-device-index 1`.

### Native plugin

`src~/build.bat` builds the plugin. `src~/tests` has two small programs that load it without Unity. Open an "x64 Native Tools Command Prompt for VS", go to the folder `src~`, and run:

```bat
cl /nologo /std:c++17 /EHsc /MD /DUNICODE /I src /I third_party\unity /Fobin\ /Febin\smoke_host.exe tests\smoke_host.cpp /link dxgi.lib dxguid.lib d3d12.lib user32.lib
cl /nologo /std:c++17 /EHsc /MD /DUNICODE /I src /I third_party\unity /Fobin\ /Febin\render_host.exe tests\render_host.cpp /link dxgi.lib dxguid.lib d3d12.lib user32.lib
```

- `smoke_host.exe` checks the start. Its folder needs `GfxPluginFrameBoost.dll`, and no files from AMD or NVIDIA.
- `render_host.exe` checks FSR and FSR Frame Generation. It needs AMD's three DLLs next to the plugin.

### DLSS 5 for AMD cards

`src~/amd/build.sh` builds `FrameBoostNrAmd.dll` and the converter. `amd_host.exe` runs the DLL without Unity:

```bat
cl /nologo /std:c++17 /EHsc /MD /W3 /DUNICODE /DNOMINMAX /Fobin\ /Febin\amd_host.exe tests\amd_host.cpp /link dxgi.lib dxguid.lib d3d12.lib user32.lib
bin\amd_host.exe ..\DLSS5-AMD~\FrameBoostNrAmd.dll <Game>_Data\Plugins\x86_64 0 run
```

The folder is the plugin folder of a game that you built with DLSS 5 for AMD, and `0` is the number of the graphics card. On a card that is not an RX 9000, write `refuse` instead of `run`.
