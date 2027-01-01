# FrameBoost on the web

Most of FrameBoost also runs in browsers with WebGPU. DLSS and FSR aren't available there, so upscaling uses STP, which ships with URP.

![A room in Chrome with path tracing: a lamp lights the ceiling, a gold ball mirrors the room, and the FrameBoost menu is open](images/web.jpg)

- [Setup](#setup)
- [Supported features](#supported-features)
- [Performance](#performance)
- [Limitations](#limitations)

## Setup

1. In **File > Build Profiles**, choose **Web** and click **Switch Platform**.
2. In **Edit > Project Settings > Player > Other Settings** (Web tab), turn off **Auto Graphics API**, add **WebGPU** and drag it above WebGL 2.
3. Select the URP asset your web build uses (in the template that's `Assets/Settings/PC_RPAsset` or `Mobile_RPAsset`, depending on the quality level) and add **Spatial-Temporal Post-Processing** to **Upscaler Priority**. Otherwise Unity strips STP from the build, and the menu will tell you so.
4. For ray tracing, tick **Ray tracing in builds** in **Tools > FrameBoost > Setup**.
5. Build and open the page in Chrome, Edge, Firefox or Safari. Unity's manual lists the [required browser versions](https://docs.unity.com/en-us/engine/6000.7/manual/platform-specific/webgl/develop/graphics/web-gpu/enable).

In browsers without WebGPU the game falls back to WebGL 2 and FrameBoost stays off. The menu shows the reason.

## Supported features

| Feature | Web |
|---|---|
| Upscaling | yes, with STP: Native AA, Quality, Balanced, Performance, Ultra Performance |
| Sharpening, mip bias | yes |
| Path tracing | yes |
| Shadows, ambient occlusion, bounce light, reflections | yes |
| Rays per pixel, Bounces, Rays up to, Bounce up to, denoiser | yes |
| Masks, Ray Layers, Only For Rays | yes |
| Clear coat, light cookies, light inside materials | yes |
| Menu, presets, start settings, frame limit | yes, settings are saved in the browser |
| Refractive glass, Focused light | no, glass is plain alpha blending |
| Fast rays | no |
| DLSS, FSR, Frame Generation, Reflex, DLSS 5 | no, these are Windows DLLs |

The menu hides what isn't available.

## Performance

WebGPU has no access to ray tracing hardware, so FrameBoost traces rays in a compute shader. The result looks the same but takes longer.

Milliseconds per frame for a small room in Chrome, RTX 4090, 1920x1080:

| | ms |
|---|---|
| No rays | 0.8 |
| Shadows | 3.9 |
| Reflections | 8.1 |
| Bounce light | 9.1 |
| Shadows, bounce light and reflections | 16.8 |
| Path tracing | 12.4 |
| Path tracing with STP Quality | 5.7 |
| Path tracing, plus a hill with one million triangles | 15.6 |

Use upscaling together with ray tracing. Even Quality mode traces less than half the rays.

The first time an effect is turned on, the browser compiles its shader and the page freezes for 1 to 6 seconds. Do that behind a loading screen if you can.

## Limitations

- **Terrain, trees and grass** render normally but aren't visible to rays. They cast no ray traced shadows and don't appear in reflections.
- **Skinned meshes** are skinned on the CPU for ray tracing. A few characters are fine, a crowd isn't.
- **Textures** are reduced to 512x512 for rays. You'd only notice it in sharp reflections.
- **Detail and height maps** are missing in reflections and bounced light.
- **Large scenes** are capped at 1.5 million triangles for rays, to stay within a web page's memory. One million takes about 120 MB. If the scene has more, some objects are left out and the Console logs a warning. Use **Ray Layers** to choose which ones matter.
- **Phones** often don't support the 5 storage textures and 6 storage buffers that ray tracing needs. Upscaling still works on those.

Tested in Chrome on Windows 11. Edge, Firefox, Safari, macOS and mobile browsers are untested.
