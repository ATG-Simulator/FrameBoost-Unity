# FrameBoost on a web page

Most of FrameBoost also runs in a browser, as long as the browser has WebGPU. DLSS and FSR can't run there, so FrameBoost uses STP instead. That is Unity's own upscaler, and it comes with URP.

![A room in Chrome with path tracing: a lamp lights the ceiling, a gold ball mirrors the room, and the FrameBoost menu is open](images/web.jpg)

- [Set it up](#set-it-up)
- [What works](#what-works)
- [How fast is it?](#how-fast-is-it)
- [Limits](#limits)
- [What we tested](#what-we-tested)

## Set it up

1. Open **File > Build Profiles**, choose **Web** and click **Switch Platform**.
2. Open **Edit > Project Settings > Player** and go to **Other Settings** in the tab for the web. Switch off **Auto Graphics API**, click **+** and add **WebGPU**. Then drag it above WebGL 2.
3. Click your URP asset (for the template it is `Assets/Settings/PC_RPAsset`, or `Mobile_RPAsset` when the web uses that quality level). Add **Spatial-Temporal Post-Processing** to the list **Upscaler Priority**. Without this Unity leaves STP out of the build, and the menu says so.
4. Do you want ray tracing too? Tick **Ray tracing in builds** in **Tools > FrameBoost > Setup**.
5. Build your game and open the page in Chrome, Edge, Firefox or Safari. Unity's manual has a list of [browser versions](https://docs.unity.com/en-us/engine/6000.7/manual/platform-specific/webgl/develop/graphics/web-gpu/enable).

Does somebody have a browser without WebGPU? Then your game runs with WebGL 2 as always, and the menu says why FrameBoost is off.

## What works

| | On a web page |
|---|---|
| Upscaling | yes, with STP. Native AA, Quality, Balanced, Performance and Ultra Performance |
| Sharpness, sharp textures | yes |
| Path tracing | yes |
| Shadows, ambient occlusion, bounce light, reflections | yes |
| Rays per pixel, Bounces, Rays up to, Bounce up to, noise filter | yes |
| Masks, Ray Layers, Only For Rays | yes |
| Clear coat, light cookies, light inside materials | yes |
| Menu, presets, start settings, frame limit | yes. The browser saves the settings for each player |
| Glass that bends light, Focused light | no. Glass is normal see-through glass |
| Fast rays | no |
| DLSS, FSR, Frame Generation, Reflex, DLSS 5 | no. These files only run on Windows |

The menu only shows what works.

## How fast is it?

Graphics cards have special hardware for rays, but a browser can't use it. So FrameBoost does that work in a normal shader. It gets the same picture, and it takes longer.

Milliseconds for one frame of our test room, in Chrome with an RTX 4090 at 1920x1080:

| | Milliseconds |
|---|---|
| No rays | 0.8 |
| Shadows | 3.9 |
| Reflections | 8.1 |
| Bounce light | 9.1 |
| Shadows, bounce light and reflections | 16.8 |
| Path tracing | 12.4 |
| Path tracing with STP Quality | 5.7 |
| Path tracing, with a hill of one million triangles | 15.6 |

For 60 frames per second, a frame may take 16.7 milliseconds.

Use upscaling when you switch on ray tracing. The Quality mode needs less than half of the rays.

The first time a player switches on an effect, the browser has to prepare the shader. The picture stands still for 1 to 6 seconds then. Do it behind a loading screen if you can.

## Limits

- **Terrain, trees and grass** are not there for the rays. They look normal, but they throw no ray traced shadow and don't show up in mirrors.
- **Moving characters** cost time on the processor, because the browser calculates their triangles there. A few are fine, a crowd is not.
- **Textures** are 512 x 512 pixels for the rays. You only notice it in clear mirrors.
- **Detail maps and height maps** are missing in mirrors and in bounced light.
- **Big scenes:** the rays see up to 1.5 million triangles, because the memory of a web page is small. One million needs about 120 MB. If your scene has more, some objects are missing for the rays, and the Console says so. Choose with **Ray Layers** what they should see.
- **Phones:** ray tracing needs 5 textures that a shader can write to and 6 buffers. Many phones have less. The menu then says that ray tracing is not there, and upscaling still works.

## What we tested

Chrome on one PC with Windows 11 and an NVIDIA RTX 4090. The path traced room is as bright as in the Windows game, with a difference of less than 0.1 %. All single effects are just as close, and so are cookies and light inside materials. A moving character is within 0.4 %.

We did not test Edge, Firefox, Safari, phones, or Macs.
