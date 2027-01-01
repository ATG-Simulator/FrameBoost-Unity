# Ray tracing

The [README](../README.md#ray-tracing) shows each effect and how to enable it. This page covers performance, materials, glass and the limitations.

- [Quality and performance](#quality-and-performance)
- [Limiting rays by distance](#limiting-rays-by-distance)
- [Denoisers](#denoisers)
- [Lights and emissive objects](#lights-and-emissive-objects)
- [Materials](#materials)
- [Light inside materials](#light-inside-materials)
- [Glass](#glass)
- [Custom shaders](#custom-shaders)
- [Particles, trails and lines](#particles-trails-and-lines)
- [First start on AMD cards](#first-start-on-amd-cards)
- [Limitations](#limitations)

## Quality and performance

These settings are in the menu under **Ray tracing** and in the camera's Inspector. **Ray quality** sets three of them at once:

| Ray quality | Fast rays | Bounces | Rays per pixel | Meant for |
|---|---|---|---|---|
| Fast | on | 1 | 1 | slower cards |
| Balanced (default) | off | 2 | 1 | games |
| High | off | 3 | 2 | fast cards with DLSS or FSR |
| Ultra | off | 4 | 4 | screenshots and video |

If performance is a problem, turn on DLSS or FSR first. Ray cost scales with the number of rendered pixels, so nothing else saves as much. Then look at these:

| Setting | For quality | For speed |
|---|---|---|
| Rays per pixel | 2 to 8: less noise, and moving objects settle faster | 1 |
| Bounces | 3 or 4: brighter corners and white rooms | 1: darker indirect lighting |
| Fast rays | off | on: one bounce ray per 2x2 pixels. Noisier, and lighting takes longer to settle after camera movement |
| Solid leaves | off | on: bounce rays ignore cutouts in leaves, fences and grass. Slightly darker around them |
| Rays up to | 0 (unlimited) | for example 50 m: no rays at all beyond it, see [below](#limiting-rays-by-distance) |
| Bounce up to | 0 (unlimited) | for example 30 m: no bounce light beyond it, everything else stays |
| Reflections from | 0: rough surfaces get ray traced reflections too | 0.5: only smooth surfaces do |
| FrameBoost Mask | | turns effects off in part of the image, where no rays are traced |

Cost in milliseconds per frame on an RTX 4090 at 1920x1080 without upscaling. The street has many small lights, the hall has sun and sky, and the living room is lit only through its windows.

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

These are large, detailed scenes. Profile your own game before drawing conclusions.

More settings under **Fine tuning**:

- **Ray length** treats long bounce rays as sky. It's a look setting and saves almost no time.
- **Reuse known light** skips shadow rays where the previous frame already has the lighting. Adds noise and rarely saves much.
- **Focused light rays** is the resolution for caustics. The number is squared, so 512 is about 262,000 rays per frame, shared by all objects.

To scale the bounced light of a single light, use **Indirect Multiplier** on its Light component. 1 is physically correct, 0 turns it off.

## Limiting rays by distance

**Rays up to** sets a distance in meters. Beyond it, pixels use URP's normal rendering and trace no rays. 0, the default, means no limit.

![A street at night, three times](images/limit.jpg)

*Left: no rays. Middle: path tracing everywhere. Right: path tracing up to 30 m. The difference is in the houses at the end of the street.*

The last 20 % of the distance is a fade, so with 50 m the fade starts at 40 m.

The savings depend on how much of the view is beyond the limit. Milliseconds per frame for the street on an RTX 4090 at 2560x1440:

| Rays up to | Pixels without rays | Shadows, bounce light and reflections | Path tracing |
|---|---|---|---|
| unlimited | 0 % | 43.1 | 29.7 |
| 50 m | 6 % | 41.3 | 28.5 |
| 30 m | 21 % | 35.0 | 24.1 |
| 15 m | 36 % | 28.4 | 20.1 |

Notes:

- The far part looks like your game without ray tracing, so it needs decent regular lighting: shadow maps, reflection probes, and baked light if you use path tracing. At night, distant buildings get darker because they lose their bounce light.
- With **Bounce light**, the far part gets ambient light from the sky instead of your lightmaps. With path tracing it uses the lightmaps.
- URP's shadows end at the URP asset's **Shadow Distance**. If that's shorter than **Rays up to**, there are no shadows past the limit.
- URP's own ambient occlusion comes back in the far part if your renderer has it.
- For glass, the distance is measured to the glass surface. Past the limit it's plain alpha blending, using the alpha of its **Color**.
- Nearby mirrors still show distant objects with ray traced lighting.
- Masks work together with the limit.
- If the transition is visible while the camera moves, increase the distance.

## Denoisers

| Denoiser | Cards | Availability |
|---|---|---|
| FrameBoost | all | always |
| DLSS Ray Reconstruction | NVIDIA RTX, builds only | on by default, runs when DLSS is the upscaler |
| FSR Ray Regeneration | Radeon RX 9000 | experimental, enable it in the menu. The code is in `src~/src/fb_ffx.cpp` |

FrameBoost's denoiser accumulates 32 frames, or up to 128 where the lighting is very noisy. The downside is some lag: when a light turns off, part of it lingers for one or two seconds.

## Lights and emissive objects

- **Shadows** only covers the main light. Path tracing gives every light ray traced shadows.
- Emissive materials light the scene with both bounce light and path tracing. FrameBoost samples the 128 most important emitters directly, and the rest are noisier. More than about 50 small emitters get expensive. In the street scene, 128 of them add about a third to the path tracing time.
- **Cookies** work on directional, spot and point lights, up to 16 different ones.
- In rooms without windows, use bounce light and reflections together. With bounce light alone, smooth surfaces still reflect the sky.
- With bounce light or path tracing on, opaque objects ignore lightmaps and light probes. **Baked** lights are treated as real-time lights instead.

## Materials

Existing materials don't need changes. This is what rays read:

| Material | Support |
|---|---|
| Lit, Complex Lit, [FrameBoost/Material](MATERIALS.md) | color, metallic, specular, smoothness, normal, occlusion, emission, detail and height maps, alpha clipping, tiling, **Render Face**, and the toggles for highlights, reflections and shadows |
| Clear Coat on Complex Lit and FrameBoost/Material | on directly visible surfaces. Not in reflections or bounced light |
| Simple Lit, Unlit | yes. Simple Lit is treated as non-metallic Lit |
| Lit Shader Graphs and other lit shaders with a `UniversalGBuffer` pass | baked to textures: color, metallic, smoothness, normals, occlusion, emission |
| Everything else | baked to textures: color and emission |

Path tracing is slightly more accurate than URP's shading, which is visible on a few materials:

- Very rough metal is 20 to 27 % brighter, because path tracing accounts for multiple scattering between microfacets and URP doesn't.
- Metal has a weaker Fresnel rim.
- On two-sided objects, interiors are lit from the inside. URP lights them from the outside.

## Light inside materials

URP's Lit shader has no translucency or subsurface scattering. FrameBoost adds both for ray tracing without changing your shader.

1. Select a material and open **FrameBoost: light inside** at the top of its Inspector.
2. For thin objects like leaves and curtains, raise **Translucency**. For solid ones like skin and wax, set **Scattering distance**.
3. Turn on **Path tracing** or **Bounce light**.

| Setting | Description |
|---|---|
| Translucency | 0 to 1, how much light passes through to the other side |
| Translucency color | tint of the transmitted light, multiplied with the Base Map |
| Scattering distance (mm) | how far light travels inside. Same value as in an HDRP Diffusion Profile |
| Scattering color | fraction of that distance for red, green and blue |

Starting points:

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

Materials without these values cost nothing extra. With half the screen covered, expect 0.4 to 1 ms on an RTX 4090. On an integrated RDNA 2 GPU, path tracing and bounce light take 34 to 78 % longer.

With bounce light only, just the light from behind is scattered, because URP still shades the front. Soft shadows on skin need path tracing. In reflections these materials look like regular ones. A scene can use up to 31 different combinations of values.

## Glass

URP's Lit shader can't refract light, so glass has its own shader:

1. Assign a material with the **FrameBoost/Glass** shader.
2. Turn on **Glass** in the menu, together with bounce light or path tracing.

Without ray tracing, and on other platforms, it renders as regular alpha-blended glass.

![Glass balls in front of a checkered wall. Five rows show what index of refraction, color depth, smoothness, thin sheet, normal map and focused light change](images/glass.jpg)

| Setting | Property | Description |
|---|---|---|
| Color, Color map | `_BaseColor`, `_BaseMap` | tint of the light passing through. Alpha is only used when ray tracing is off and beyond **Rays up to** |
| Normal map, Strength | `_BumpMap`, `_BumpScale` | surface ripples |
| Smoothness | `_Smoothness` | below 1 the glass is frosted |
| Index of refraction | `_Ior` | 1 is no refraction, water is 1.33, glass 1.5, diamond 2.4 |
| Thin sheet | `_Thin` | on for window panes modeled as a single face, off for closed meshes such as balls, lenses and bottles with real walls |
| Color depth | `_ATDistance` | thickness in meters at which the tint reaches **Color**. Lower is darker |
| Focuses light | `_Caustics` | casts caustics from the main light. Also needs **Focused light** in the menu |

On an RTX 4090 at 1920x1080 a small glass ball costs 0.4 ms, and one that fills much of the screen 1.5 ms.

Notes:

- Camera rays pass through at most 8 glass surfaces, shadow rays through 4.
- If the sky looks blurry through glass, raise **Resolution** in **Window > Rendering > Lighting > Environment Reflections**. That's the texture it comes from.
- Transparent objects behind glass only show up if rays can hit them. Decals and Visual Effect Graph effects behind it disappear.
- Tinted glass casts a gray shadow with the **Shadows** effect and a colored one with path tracing.
- If glass looks almost black, check its **Color map**. Some glass assets come with a dark dirt texture there, and the shader multiplies the background with it. Remove the texture.
- Frosted glass is noisy without an upscaler, and grainy with FSR while the camera moves. Clear glass in front of a dark background is also noisy without an upscaler.
- The background seen through glass can smear slightly during camera movement.
- **Focused light** works for the main light and the 4 nearest objects. Caustics don't appear in reflections.

### Glass in your own shader

Rays treat any material as glass if its shader has an `_Ior` property. The other property names in the table work too. Include `Packages/com.atg-simulator.frameboost/Runtime/Shaders/FrameBoostGlass.hlsl` and call `FrameBoostGlass(positionCS, color)`. If it returns true, return `float4(color, 1)` with `Blend One OneMinusSrcAlpha`.

In Shader Graph:

1. Create an Unlit graph with the surface type Transparent.
2. Add a Float property with the reference name `_Ior`.
3. Add a **Screen Position** node and set it to **Pixel**.
4. Add a **Custom Function** node using the file `FrameBoostGlass.hlsl` and the name `FrameBoostGlass`. Input: `pixel` (Vector 4). Outputs: `color` (Vector 3) and `found` (Float).
5. Connect Screen Position to `pixel`, `color` to Base Color and `found` to Alpha. `found` is 0 where there is no ray traced result.

## Custom shaders

URP's shaders and Lit Shader Graphs work without extra steps. Hand-written lit shaders need a pass tagged `"LightMode" = "UniversalGBuffer"`.

If yours doesn't have one, open **Edit > Project Settings > Graphics > Shader Stripping** and set **Lightmap Modes** to **Custom**. Keep **Realtime Non-Directional** and the modes your baked lights use, and turn the rest off. Without this, builds only keep the main texture and color of these materials for rays.

FrameBoost bakes such materials into textures of up to 1024x1024 and updates them when the material changes. Animated or world-space patterns therefore don't show up in rays. Each material can take up to 17 MB of VRAM.

## Particles, trails and lines

Rays can hit the 32 nearest ones, in reflections and with path tracing. Unity excludes these renderers from ray tracing by default and doesn't show the option in the Inspector, so enable it from a script on the same object:

```csharp
void Awake() => GetComponent<Renderer>().rayTracingMode = UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometry;
```

## First start on AMD cards

The first time an effect runs, AMD's driver compiles the ray tracing shaders and the game freezes until it's done. This happens once per PC, driver version and game version. Times on an integrated RDNA 2 GPU:

| Enabled | First start |
|---|---|
| Shadows, bounce light and reflections, or path tracing | 2 to 3 seconds |
| The same with **Glass**, clear coat and focused light | 3 to 5 seconds |
| Everything, including light cookies and light inside materials | up to 17 seconds |

To hide it from players, enable the effects once behind a loading screen.

If something renders incorrectly on an AMD card, turn off **Glass**, **Focused light** and light inside materials one at a time to narrow it down.

## Limitations

Not visible to rays:

- Vertex animation in shaders, such as wind. The ray traced shadow stays still. If that's distracting, set **Ray Tracing Mode: Off** on the plant and use a [stand-in](GUIDE.md#objects-only-rays-can-see).
- Visual Effect Graph effects. A stand-in works here too.
- Anything your own render passes draw onto objects, like snow or mud. With path tracing it stays visible if the pass runs at **After Rendering Opaques** or later.
- SpeedTree smoothness. Shiny bark looks matte with path tracing.
- Terrain layers past the 8th, and terrain mask maps. Heightmaps above 1025 points per side are downsampled.

Visual differences:

- Shadows from many small lights are softer than they should be, because the denoiser blurs them.
- Transparent objects keep URP's lighting, except for **FrameBoost/Glass**.
- **Decals** with path tracing need **Technique** set to **Screen Space** in the renderer's Decal feature. With **DBuffer** they're missing. Other effects work with both.
- URP's **Screen Space Reflections** have no effect with path tracing.
- URP's **Screen Space Ambient Occlusion** darkens corners twice when **After Opaque** is on, so turn that off. If you use ray traced ambient occlusion, you can remove URP's effect entirely and save a little time.
- **Baked Lit** materials receive real-time light with path tracing.
- An **Indirect Multiplier** below 1 makes white rooms slightly darker than expected.
- Object masks don't follow vertex animation done in a shader.

Needs a setting:

- After changing a mesh from a script, call `mesh.RecalculateBounds()` or set **Ray Tracing Mode: Dynamic Geometry**. Otherwise rays keep hitting the old shape.
- Opaque objects with **Ray Tracing Mode: Off** stay visible with path tracing if their shader has a `DepthNormals` pass, as all URP shaders do. Without one they may disappear.

Characters imported with **Optimize Game Objects** are untested.

Unity 6000.7.1f1 may log `'IsSurfaceTypeTransparent': no matching 0 parameter function` for `Shader Graphs/Decal` during a build. That's a URP issue, and decals still work.
