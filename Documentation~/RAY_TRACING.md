# Ray tracing

The [README](../README.md#ray-tracing) shows every effect with a picture and how to switch it on. This page has the details.

- [Looks or speed](#looks-or-speed)
- [Only near the camera](#only-near-the-camera)
- [Noise filters](#noise-filters)
- [Lamps and glowing things](#lamps-and-glowing-things)
- [Materials](#materials)
- [Light inside materials](#light-inside-materials)
- [Glass](#glass)
- [Your own shaders](#your-own-shaders)
- [Particles, trails and lines](#particles-trails-and-lines)
- [First start on AMD cards](#first-start-on-amd-cards)
- [Limits](#limits)

## Looks or speed

You find all of these in the menu under **Ray tracing**, and in the Inspector of your camera. **Ray quality** sets three of them at once:

| Ray quality | Fast rays | Bounces | Rays per pixel | Good for |
|---|---|---|---|---|
| Fast | on | 1 | 1 | weaker cards |
| Balanced | off | 2 | 1 | games. FrameBoost starts with it |
| High | off | 3 | 2 | strong cards, together with DLSS or FSR |
| Ultra | off | 4 | 4 | pictures and films |

If your game is too slow, switch on DLSS or FSR first. Fewer pixels need fewer rays, and nothing else saves as much. After that, try these:

| Setting | For better looks | For more speed |
|---|---|---|
| Rays per pixel | 2 to 8 have less noise, and moving things get calm sooner | 1 |
| Bounces | 3 or 4 make corners and white rooms brighter | 1. Shaded places get darker |
| Fast rays | off | on. Only one bounce ray for 2 x 2 pixels, so there is more noise, and the light needs longer to settle after the camera moves |
| Solid leaves | off | on. Bounce light no longer sees the holes in leaves, fences and grass. It gets a little darker around them |
| Rays up to | 0 (everywhere) | for example 50 m. No rays at all further away, see [Only near the camera](#only-near-the-camera) |
| Bounce up to | 0 (everywhere) | for example 30 m. No bounce light further away, but everything else |
| Reflections from | 0. Rough things get ray traced reflections too | 0.5. Only shiny things get them |
| FrameBoost Mask | | switches effects off in a part of the picture. No rays are traced there |

This is what it costs, in milliseconds per frame. We measured with an RTX 4090 at 1920x1080 without upscaling. The street is full of small lamps, the hall has sun and sky, and the living room only gets light through its windows.

| | Street at night | Hall by day | Living room by day |
|---|---|---|---|
| Shadows | 2.3 | 1.8 | 1.8 |
| Ambient occlusion | 3.2 | 2.7 | 2.7 |
| Reflections | 6.9 | 4.2 | 3.5 |
| Bounce light, 1 bounce | 6.1 | 3.9 | 3.3 |
| Bounce light, 2 bounces | 11.1 | 6.0 | 4.1 |
| Shadows, bounce light and reflections | 22.1 | 11.0 | 9.1 |
| Path tracing, 1 bounce | 9.7 | 6.2 | 5.5 |
| **Path tracing, 2 bounces (Balanced)** | 15.1 | 8.7 | 6.1 |
| Path tracing, 3 bounces | 20.1 | 11.4 | 7.1 |
| Path tracing, 2 rays per pixel | 24.6 | 12.9 | 8.2 |
| Path tracing, 4 rays per pixel | 42.7 | 21.0 | 11.6 |
| Path tracing, Fast rays | 5.9 | 4.0 | 3.4 |
| Path tracing, Solid leaves | 12.6 | 7.8 | 6.6 |
| Path tracing, Bounce up to 30 m | 12.5 | 8.7 | 6.5 |
| Path tracing with FSR Quality | 7.3 | 4.2 | 3.1 |
| Path tracing with FSR Performance | 4.7 | 2.5 | 1.9 |

These scenes are big and full of detail. Your game can be much faster or slower, so measure it.

Some more settings are under **Fine tuning**:

- **Ray length** makes long bounce rays count as sky. It changes the look and saves almost no time.
- **Reuse known light** traces no new shadow rays where the last picture already has the light. It saves almost no time and has more noise.
- **Focused light rays** is for the bright spots behind glass. The number is squared, so 512 means about 262,000 rays per frame for all objects together.

You want a lamp to bounce more or less light? Change **Indirect Multiplier** in its Light component. 1 is realistic, 2 is twice as much, 0 is none.

## Only near the camera

**Rays up to** is a distance in meters. Everything further away is URP's normal picture and needs no rays. 0 means everywhere, and FrameBoost starts with that.

![A street at night, three times](images/limit.jpg)

*Left: without rays. Middle: path tracing everywhere. Right: path tracing up to 30 m. Look at the houses at the end of the street.*

The last 20 % of the distance are a soft change between the two pictures. With 50 m, the rays do everything up to 40 m.

How much time it saves depends on what the camera sees. This is the street with an RTX 4090 at 2560x1440, in milliseconds per frame:

| Rays up to | Part of the picture without rays | Shadows, bounce light and reflections | Path tracing |
|---|---|---|---|
| everywhere | 0 % | 43.1 | 29.7 |
| 50 m | 6 % | 41.3 | 28.5 |
| 30 m | 21 % | 35.0 | 24.1 |
| 15 m | 36 % | 28.4 | 20.1 |

In a hall where nothing is far away it saves nothing.

Good to know:

- The far part looks like your game without rays, so give it good normal light: a shadow map, reflection probes, and baked light for path tracing. At night, far houses get darker because their bounce light is missing.
- With ray traced **Bounce light**, the far part gets the light of the sky instead of your lightmaps. With path tracing you see your lightmaps there.
- URP's own shadows stop at the **Shadow Distance** of your URP asset. If that is shorter than **Rays up to**, there are no shadows behind it.
- URP's own ambient occlusion comes back in the far part, if your renderer has it.
- Glass counts from the camera to the glass. Further away it looks as it does without ray tracing, see-through by the alpha of its **Color**.
- A mirror near the camera still shows far things with ray traced light.
- You can use masks at the same time.
- If you see the border while the camera moves, choose a bigger distance.

## Noise filters

A few rays per pixel give a noisy picture. There are three filters for it:

| Filter | Cards | How to get it |
|---|---|---|
| FrameBoost's own | all | always there |
| DLSS Ray Reconstruction | NVIDIA RTX, only in a built game | on from the start. It runs when DLSS is the upscaler |
| FSR Ray Regeneration | Radeon RX 9000 | switch it on in the menu. Nobody has tested it on a real card yet. The code is in `src~/src/fb_ffx.cpp` |

Our own filter mixes the last 32 frames, and up to 128 where the light is very noisy. When a lamp goes out, a part of its light stays for one or two seconds.

## Lamps and glowing things

- **Shadows** is for the main light. With path tracing, every light has ray traced shadows.
- Everything that glows (**Emission**) lights the room, with bounce light and with path tracing. FrameBoost aims rays at the 128 glowing things that matter most for the camera. The light of all others has more noise. More than about 50 small lamps cost time: our test street has 128 and path tracing takes about a third longer there than without them.
- **Cookies** work for the sun, spot lights and point lights, with up to 16 different ones.
- In a room without windows, use bounce light and reflections together. With bounce light alone, shiny things still mirror the sky there.
- Lightmaps and light probes are not used on solid objects when bounce light or path tracing is on. Lamps set to **Baked** shine as normal lamps instead.

## Materials

You don't have to change them. The rays read this:

| Material | What the rays read |
|---|---|
| Lit, Complex Lit and [FrameBoost/Material](MATERIALS.md) | color, metallic, specular, smoothness, normal, occlusion, emission, detail and height maps, cut-out holes, tiling, **Render Face**, and the switches for highlights, reflections and shadows |
| Clear Coat of Complex Lit and FrameBoost/Material | yes, on everything that the camera sees. Not in reflections and bounced light |
| Simple Lit and Unlit | yes. Simple Lit counts as Lit without metal |
| Shader Graph (Lit) and other lit shaders with a `UniversalGBuffer` pass | a picture of the material with color, metallic, smoothness, normals, occlusion and emission |
| All others | a picture of the material with color and emission |

Path tracing is a bit more exact than URP. That's why a few materials look different with it:

- Very rough metal is 20 to 27 % brighter. In real metal the light jumps between the tiny bumps, and URP leaves out a part of that.
- Metal has a less bright rim.
- When you can look into a two-sided object, its inside gets light from the inside. URP uses the light from the outside.

## Light inside materials

Light goes into some things and comes out somewhere else. URP's Lit shader can't do that. FrameBoost adds it for the rays, and your material stays as it is.

1. Click a material and open **FrameBoost: light inside** at the top of its Inspector.
2. For thin things like leaves and curtains, raise **Translucency**. For solid things like skin and wax, set **Scattering distance**.
3. Switch on **Path tracing** or **Bounce light**.

| Setting | What it does |
|---|---|
| Translucency | 0 to 1. How much of the light comes out on the other side |
| Translucency color | the color of that light. The Base Map adds its color too |
| Scattering distance (mm) | how far light spreads inside. It is the same number as in a Diffusion Profile of HDRP |
| Scattering color | how far red, green and blue get of that distance |

Values to start with:

| Material | Translucency | Scattering distance | Color |
|---|---|---|---|
| Leaves | 0.5 | 0 | light yellow green |
| Curtains, cloth, paper | 0.4 | 0 | white |
| Skin | 0 | 1 | 0.76, 0.33, 0.20 |
| Wax, marble | 0 | 5 to 20 | nearly white |
| Jade | 0 | 60 | 0.90, 1.00, 0.45 |

From a script:

```csharp
var inside = FrameBoostMaterial.None;
inside.translucency = 0.5f;
inside.translucencyColor = new Color(0.9f, 1f, 0.6f);
inside.ApplyTo(leafMaterial);
```

A material without these values costs nothing. When half of the picture has them, path tracing takes 13 to 25 % longer and bounce light 18 to 35 %. In our test that is 0.4 to 1 ms on an RTX 4090. On our small AMD chip both take 34 to 78 % longer.

With bounce light alone, only light from behind goes in, because URP still draws the sun and the lamps on the front. For soft shadows on skin you need path tracing. In mirrors, skin and wax look like normal materials. One scene can have 31 different settings.

## Glass

URP's Lit shader doesn't bend light, so there is a shader for it:

1. Give the object a material with the shader **FrameBoost/Glass**.
2. Switch on **Glass** in the menu, together with bounce light or path tracing.

Without ray tracing, and on other platforms, it is normal see-through glass.

![Glass balls in front of a checkered wall. Five rows show what the index of refraction, color depth, smoothness, thin sheet, normal map and focused light change](images/glass.jpg)

| Setting | Name in the shader | What it does |
|---|---|---|
| Color, Color map | `_BaseColor`, `_BaseMap` | the color of the light after it went through. Alpha is only for when ray tracing is off, and behind **Rays up to** |
| Normal map, Strength | `_BumpMap`, `_BumpScale` | ripples |
| Smoothness | `_Smoothness` | below 1 the glass is frosted |
| Index of refraction | `_Ior` | how much the glass bends light. 1 is nothing, water has 1.33, glass 1.5, diamond 2.4 |
| Thin sheet | `_Thin` | on for a window that is one flat face. Off for a ball, a lens or a bottle with real walls |
| Color depth | `_ATDistance` | after this many meters of glass, light has exactly the color from above. A smaller number makes darker glass |
| Focuses light | `_Caustics` | the sun makes a bright spot behind the object. Switch on **Focused light** in the menu too |

A small glass ball costs 0.4 ms on an RTX 4090 at 1920x1080, one that fills much of the picture 1.5 ms.

Good to know:

- A ray goes through 8 glass surfaces at most, and light for a shadow through 4.
- The sky behind glass can look blurry, because it comes from the reflection texture of the scene. Raise **Resolution** in **Window > Rendering > Lighting > Environment Reflections**.
- Other see-through things behind glass only show up when the rays see them. Decals and Visual Effect Graph effects disappear behind it.
- With the effect **Shadows**, colored glass has a gray shadow. With path tracing the shadow has the color.
- Is your glass nearly black? Then its material has a dark picture in **Color map**, often a picture of dirt. Glass multiplies the light behind it with that picture. Remove it.
- Frosted glass is noisy without an upscaler, and grainy with FSR while the camera moves. Clear glass is noisy without an upscaler when it is dark behind it.
- What is behind glass can smear a little when the camera moves.
- **Focused light** is for the main light and the 4 nearest objects. You don't see the spots in mirrors.

### Glass in your own shader

The rays treat every material as glass when its shader has a number called `_Ior`. The other names from the table work too. Include `Packages/com.atg-simulator.frameboost/Runtime/Shaders/FrameBoostGlass.hlsl` and call `FrameBoostGlass(positionCS, color)`. If it returns true, return `float4(color, 1)` with `Blend One OneMinusSrcAlpha`.

In Shader Graph:

1. Make an Unlit graph with the surface type Transparent.
2. Add a Float property with the reference name `_Ior`.
3. Add a **Screen Position** node and set it to **Pixel**.
4. Add a **Custom Function** node with the file `FrameBoostGlass.hlsl` and the name `FrameBoostGlass`. Its input is `pixel` (Vector 4). Its outputs are `color` (Vector 3) and `found` (Float).
5. Connect Screen Position with `pixel`, `color` with Base Color, and `found` with Alpha. `found` is 0 where the rays have no picture.

## Your own shaders

URP's shaders and Lit graphs from Shader Graph just work. A lit shader that you wrote by hand needs a pass with the tag `"LightMode" = "UniversalGBuffer"`.

If it has none, do this: open **Edit > Project Settings > Graphics**, find **Shader Stripping** and set **Lightmap Modes** to **Custom**. Keep **Realtime Non-Directional** and the modes that your baked lights use, and switch the others off. Otherwise the rays only know the main texture and the main color of these materials in a built game.

FrameBoost draws such a material into a picture of up to 1024 x 1024 pixels, and again when the material changes. So the rays don't see patterns that move or that depend on the place in the world. These pictures need up to 17 MB of graphics memory for each material.

## Particles, trails and lines

The rays see the 32 nearest ones, in reflections and with path tracing. But Unity switches them off for rays at first and doesn't show that setting in the Inspector. Put this into a script on the same object:

```csharp
void Awake() => GetComponent<Renderer>().rayTracingMode = UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometry;
```

## First start on AMD cards

When an effect runs for the first time, AMD's driver has to prepare the ray programs, and the picture stands still. This happens once for each computer, driver and version of your game. On our small AMD chip it took this long:

| What is on | First start |
|---|---|
| Shadows, bounce light and reflections, or path tracing | 2 to 3 seconds |
| The same with **Glass**, clear coat and focused light | 3 to 5 seconds |
| Everything together, also light cookies and light inside materials | up to 17 seconds |

If your players have AMD cards, switch the effects on once behind a loading screen.

On our AMD chip the picture is the same as on the RTX 4090, with everything on. We couldn't check other AMD cards. If something looks wrong on yours, switch off **Glass**, **Focused light** or the light inside your materials, one after the other, to find out which one it is.

## Limits

What the rays don't see:

- Movement that a shader makes, like plants in the wind. Their ray traced shadow stands still. If that looks bad, set **Ray Tracing Mode: Off** on the plant and give the rays [a stand-in](GUIDE.md#things-that-only-the-rays-see).
- Effects from the Visual Effect Graph. Use a stand-in there too.
- What your own render passes draw onto objects, like snow or mud. It stays visible with path tracing when the pass runs at **After Rendering Opaques** or later.
- The smoothness of SpeedTree plants. Shiny bark looks matte with path tracing.
- More than 8 layers of a terrain, and the mask maps of these layers. If the heightmap has more than 1025 points per side, some of them are left out.

What looks different:

- Many small lamps throw softer shadows than they should, because the noise filter blurs them.
- See-through things keep URP's own light. Only **FrameBoost/Glass** gets ray traced light.
- **Decals** with path tracing: set **Technique** in the Decal feature of your renderer to **Screen Space**. With **DBuffer** you don't see them. The other effects work with both.
- URP's **Screen Space Reflections** do nothing with path tracing.
- URP's **Screen Space Ambient Occlusion** with **After Opaque** makes corners dark twice. Turn **After Opaque** off. If the rays do the ambient occlusion, you can turn off URP's effect completely. That also saves a little time.
- **Baked Lit** gets real light with path tracing. URP only shows baked light on it.
- With an **Indirect Multiplier** below 1, white rooms get a little darker than you would expect.
- A mask for one object doesn't fit when the shader of this object moves it.

What needs a setting:

- When a script changes the shape of a mesh, call `mesh.RecalculateBounds()` or set **Ray Tracing Mode: Dynamic Geometry**. Otherwise the rays keep the old shape.
- Solid things with **Ray Tracing Mode: Off** stay visible with path tracing when their shader has a `DepthNormals` pass, like all shaders of URP. Without this pass they can disappear.

Not tested: characters that you import with **Optimize Game Objects**.

While building, Unity 6000.7.1f1 can write the error `'IsSurfaceTypeTransparent': no matching 0 parameter function` for `Shader Graphs/Decal`. It comes from URP. The decals worked in our test anyway.
