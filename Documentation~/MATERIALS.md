# Materials

The package includes 54 PBR materials: cloth, leather, wood, metal, plastic, stone, tiles, glass, skin and more. They work with regular URP rendering, ray tracing and path tracing.

![All materials of the library on balls](images/library.jpg)

- [Import the library](#import-the-library)
- [Using a material](#using-a-material)
- [Settings](#settings)
- [Create a material from textures](#create-a-material-from-textures)
- [Texture sources](#texture-sources)
- [Existing materials](#existing-materials)
- [Notes](#notes)

## Import the library

1. Open **Window > Package Management > Package Manager** and select **FrameBoost**.
2. On the **Samples** tab, click **Import** next to **Materials**.

They end up in `Assets/Samples/FrameBoost/2.4.1/Materials`. Delete whatever you don't need. Unity only includes materials in a build if a scene uses them.

All of them can be used in commercial games. `CREDITS.md` in the same folder lists the author and license of each file.

## Using a material

Drag it onto an object. If the pattern is too large or too small, change **Repeat**. The table lists the real-world width covered by one texture, so a 6 m wide wall with a 2 m texture needs a **Repeat** of 3.

For a different color, duplicate the material with **Ctrl+D** and change **Color** on the copy.

| Folder | Materials and texture width |
|---|---|
| Fabric | Felt (10 cm), Coarse Weave (10 cm), Herringbone (10 cm), Plain Weave (10 cm), Fine Contrast Weave (10 cm), Twill (5 cm), Contrast Twill (5 cm), Flecked Tweed (10 cm), Carpet (40 cm) |
| Leather | Suede (10 cm), Leather Fine Grain (10 cm), Leather Coarse Grain (10 cm), Leather Perforated (10 cm) |
| Wood | Oak Veneer (1.83 m), Oak Floor (1.7 m), Rosewood Lacquered (2.43 m), Mahogany (50 cm), Maple (50 cm), Sapele (50 cm) |
| Metal | Aluminum (50 cm), Aluminum Brushed (20 cm), Aluminum Scratched (30 cm), Chrome (30 cm), Chrome Scratched (10 cm), Steel (50 cm), Steel Worn (20 cm), Cast Iron (30 cm), Gold (50 cm), Copper (50 cm), Brass (20 cm), Rust (80 cm) |
| Plastic and Paint | Plastic (10 cm), Rubber (30 cm), Car Paint (2 cm), Carbon Fiber (2 cm) |
| Building | Wall Paint (2 m), Rough Plaster (1 m), Concrete (2 m), Red Brick (1 m), Interior Tiles (1.9 m), White Wall Tiles (1.27 m), Slate Tiles (2.3 m), Cobblestone (2 m), White Marble (1 m), Black Marble (1 m) |
| Home | Porcelain (30 cm), Paper (30 cm) |
| Living | Skin, Wax |
| Glass | Glass Pane, Glass Solid, Glass Frosted, Glass Green Bottle, Water |

Widths for the Poly Haven materials are the published ones. The others are estimates.

## Settings

![The Inspector of a material](images/material-inspector.jpg)

| Setting | Description |
|---|---|
| Color | base color texture and tint |
| Bumps | normal map |
| Mask | packed texture: red is metallic, green is occlusion, alpha is smoothness |
| Metal | metallic value when there is no mask. 1 is bare metal, 0 is everything else |
| Smoothness | 0 is matte, 1 is a mirror. Multiplied with the mask if there is one |
| Dark gaps | occlusion strength |
| Repeat | texture tiling |
| Clear coat | lacquer layer for car paint and varnished wood. It costs GPU time, so leave it at 0 if you don't need it |
| Glow | emission. Lights the scene with path tracing |
| Kind | **Solid**, **Cut out** (leaves, fences) or **See-through** (thin plastic). For real glass use the **FrameBoost/Glass** shader |

Everything else is under **Rare settings**. At the very top, **FrameBoost: light inside** has the options for [skin, wax, leaves and cloth](RAY_TRACING.md#light-inside-materials).

## Create a material from textures

1. Download a texture set as JPG or PNG: color, normal (the **GL** version if there's a choice) and roughness, plus ambient occlusion and metalness if available. 2K is enough for most uses.
2. Import the textures and select all of them.
3. Click **Assets > Create > FrameBoost > Material from Pictures**.

Textures are recognized by common name endings such as `_diff`, `_nor_gl`, `_rough` or `_Color`. FrameBoost packs roughness, occlusion and metalness into one mask, fixes the import settings and creates the material. You can delete the original roughness, occlusion and metalness textures afterwards.

Leave out height and displacement maps. EXR and TIFF files can't be packed into the mask.

## Texture sources

Licenses as of 2026-12-31. Check the site before you use something.

| Website | License | Formats | Notes |
|---|---|---|---|
| [Poly Haven](https://polyhaven.com/textures) | [CC0 1.0](https://polyhaven.com/license) | JPG, PNG, EXR | lists real-world sizes. Get Diffuse, Normal (GL) and Rough, or the packed AO/Rough/Metal texture |
| [ambientCG](https://ambientcg.com/) | [CC0 1.0](https://docs.ambientcg.com/license/) | JPG, PNG | one ZIP per material |
| [LivePBR](https://livepbr.com/for/unity/) | [CC0 1.0](https://livepbr.com/license/) | PNG | procedural, not photo based |
| [cgbookcase](https://www.cgbookcase.com/textures) | [CC0 1.0](https://www.cgbookcase.com/textures) | 1K to 8K | the license is in the page menu |
| [CC0 Materials](https://cc0materials.com/) | [CC0 1.0](https://cc0materials.com/license) | up to 4K | get the OpenGL normal map |
| [ShareTextures](https://www.sharetextures.com/) | ["Custom CC0"](https://www.sharetextures.com/p/license) | | fine in games. Redistribution in collections or plugins and automated downloads aren't allowed |
| [NVIDIA SimReady Materials](https://github.com/NVIDIA-Omniverse/PhysicalAI-SimReady-Materials) | [MIT-0](https://github.com/NVIDIA-Omniverse/PhysicalAI-SimReady-Materials/blob/main/LICENSE.md) | JPG, in USD and MaterialX packages | 1,705 materials. Unity can't open the packages, only the textures inside |
| [AMD MaterialX Library](https://matlib.gpuopen.com/) | | MaterialX | was offline at the time of writing |

CC0 lets you use the files for anything, including commercial work, without attribution.

## Existing materials

URP's own materials keep working and look the same as before.

To convert one, choose **FrameBoost > Material** in its shader dropdown. Values and textures carry over because the shader has the same properties as URP's Lit. Don't convert materials in the **Specular** workflow, since this Inspector only supports metallic.

## Notes

- The shaders are URP's **Lit** and **Complex Lit** with a simpler Inspector, and they render identically.
- The first build with these materials takes longer because the new shader has to compile.
- Sheen (velvet, silk) and anisotropic highlights (brushed metal) aren't supported in ray tracing, so those materials look simpler than the real thing.
- All textures are 1024x1024. A material takes up to 4 MB of VRAM.
