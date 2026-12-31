# Materials

FrameBoost comes with 54 ready materials: cloth, leather, wood, metal, plastic, stone, tiles, glass, skin and more. They look right with normal URP, with ray tracing and with path tracing.

![All materials of the library on balls](images/library.jpg)

- [Get them into your project](#get-them-into-your-project)
- [Use one](#use-one)
- [The settings](#the-settings)
- [Make your own from downloaded pictures](#make-your-own-from-downloaded-pictures)
- [Where to find more pictures](#where-to-find-more-pictures)
- [Your old materials](#your-old-materials)
- [Good to know](#good-to-know)

## Get them into your project

1. Open **Window > Package Management > Package Manager** and click **FrameBoost**.
2. Open the tab **Samples** and click **Import** next to **Materials**.
3. You find them in `Assets/Samples/FrameBoost/2.4.0/Materials`.

You can delete the materials and pictures that you don't need. Unity only builds the ones into your game that a scene uses.

You may use all of them in games that you sell. `CREDITS.md` in the same folder says who made each file and which license it has.

## Use one

1. Drag the material onto your object.
2. Is the pattern too big or too small? Change **Repeat**. The table below says how wide one picture is in the real world. A wall that is 6 m wide needs a **Repeat** of 3 when the picture is 2 m wide.
3. Want another color? Make a copy of the material with **Ctrl+D** and change **Color** in the copy.

| Folder | Materials, and how wide one picture is |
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

The sizes of cloth, leather, the first metals, plastic, rubber, plaster, marble, porcelain and paper are our estimate, because their makers don't publish one. The sizes of the materials from Poly Haven are the real ones.

## The settings

![The Inspector of a material](images/material-inspector.jpg)

| Setting | What it does |
|---|---|
| Color | the picture of the surface, and a color that is multiplied with it |
| Bumps | a normal map. It makes small bumps visible |
| Mask | one picture for three things. Red is metal, green is dark gaps, alpha is smoothness |
| Metal | only without a mask. 1 is bare metal, 0 is everything else |
| Smoothness | 0 is matt like chalk, 1 is a mirror. With a mask it is multiplied with the mask |
| Dark gaps | how dark the gaps in the mask are |
| Repeat | how often the pictures repeat. Higher numbers make the pattern smaller |
| Clear coat | a layer of lacquer, for car paint and varnished wood. It costs time on the graphics card, so leave it at 0 if you don't need it |
| Glow | the surface gives off light. With path tracing it lights the scene |
| Kind | **Solid** for most things. **Cut out** for leaves and fences. **See-through** for thin plastic. Real glass has its own shader, **FrameBoost/Glass** |

Everything else is under **Rare settings**. Above all settings is **FrameBoost: light inside**, for [skin, wax, leaves and cloth](RAY_TRACING.md#light-inside-materials).

## Make your own from downloaded pictures

1. Download a material as JPG or PNG from one of the websites below. You need the pictures for color, normal (take **GL** if you can choose), roughness, and if there are any, ambient occlusion and metalness. 2K is enough for most things.
2. Drag the pictures into your project and select all of them.
3. Click **Assets > Create > FrameBoost > Material from Pictures**.

FrameBoost knows the pictures by the end of their names, like `_diff`, `_nor_gl`, `_rough` or `_Color`. It puts roughness, occlusion and metal into one mask, corrects the import settings and makes the material. The downloaded roughness, occlusion and metal pictures are not needed anymore after that.

Leave out height and displacement pictures. Pictures in the formats EXR and TIFF can't go into the mask.

## Where to find more pictures

We opened these pages and read their licenses on 2026-12-31. Look again before you use something, because pages change.

| Website | License, as the website says it | Pictures | Notes |
|---|---|---|---|
| [Poly Haven](https://polyhaven.com/textures) | [CC0 1.0](https://polyhaven.com/license) | JPG, PNG, EXR | real sizes on every page. Take Diffuse, Normal (GL) and Rough, or AO/Rough/Metal in one picture |
| [ambientCG](https://ambientcg.com/) | [CC0 1.0](https://docs.ambientcg.com/license/) | JPG, PNG | a ZIP file with all pictures |
| [LivePBR](https://livepbr.com/for/unity/) | [CC0 1.0](https://livepbr.com/license/) | PNG | computed patterns, no photos |
| [cgbookcase](https://www.cgbookcase.com/textures) | [CC0 1.0](https://www.cgbookcase.com/textures) | 1K to 8K | the license is in the menu of that page |
| [CC0 Materials](https://cc0materials.com/) | [CC0 1.0](https://cc0materials.com/license) | up to 4K | take the OpenGL normal map |
| [ShareTextures](https://www.sharetextures.com/) | [its own rules](https://www.sharetextures.com/p/license), called "Custom CC0" | | fine in your game. You may not share the files in collections or plugins, and not download them with a program |
| [NVIDIA SimReady Materials](https://github.com/NVIDIA-Omniverse/PhysicalAI-SimReady-Materials) | [MIT-0](https://github.com/NVIDIA-Omniverse/PhysicalAI-SimReady-Materials/blob/main/LICENSE.md) | JPG, in USD and MaterialX packages | 1,705 materials. Unity can't open the package itself, only use its pictures |
| [AMD MaterialX Library](https://matlib.gpuopen.com/) | not readable now | MaterialX | closed on the day we looked: "The service is paused" |

CC0 means that you can do what you want, also sell it, without naming anybody.

## Your old materials

You don't have to change anything. URP's own materials keep working and look the same as before.

If you want to change one anyway, choose **FrameBoost > Material** at the top of its Inspector. It keeps all of its values and pictures, because the shader has the same settings as URP's Lit. Leave materials in URP's **Specular** mode as they are, because this Inspector only knows metal.

## Good to know

- The shaders are URP's own **Lit** and **Complex Lit** with a simpler Inspector. We compared them on an RTX 4090 and a small AMD chip: every pixel was the same, with and without path tracing.
- Your first build with these materials takes longer, because Unity prepares the new shader once.
- The rays don't know the special shine of velvet and silk, or stretched highlights like on a brushed pan. These materials look simpler than the real thing.
- Every picture is 1024 x 1024. One material needs up to 4 MB on the graphics card.
