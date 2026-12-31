# Artifact Bench

A test scene for DLSS, FSR and Frame Generation. It has an overview and nine stations, and each station shows one thing that upscalers often get wrong.

1. Open `ArtifactBench.unity` and add it to the scene list of your build.
2. Build for Windows and start the game. In the Editor you only see FSR.
3. Go through the stations with the keys `[` and `]`, and change the upscaler with **Shift+F10**.

Everything moves the same way in every run. So you can press `F` to freeze the scene, take a screenshot, change a setting and compare.

## Stations

| | Station | What is there | What to look for |
|---|---|---|---|
| 0 | Overview | a floor with squares, up to the horizon | flicker and wrong patterns far away |
| 1 | Thin geometry | poles from 200 mm down to 0.7 mm, power lines, a lattice tower, a chain-link fence | broken or missing lines, stairs on the edges |
| 2 | Texture detail | fine stripes, a star, a checkerboard, small text | wrong patterns, blur, text you can't read |
| 3 | Shiny things | smooth balls, a bumpy plate, a lamp that moves around | sparkling highlights |
| 4 | Fast movement | a fan, a wheel with 24 spokes, a pendulum, two sliders | trails. The lower slider has no motion vectors, so it leaves some. The upper one should not |
| 5 | Transparency and particles | glass in front of text, sparks, smoke, a scrolling screen, blinking lights | smeared particles, ghosts behind glass |
| 6 | Things that come into view | pillars and a walker in front of a wall. The camera moves sideways | blur or noise where the wall appears again |
| 7 | Plants | grass and swaying bushes | blades that flicker or get too thin |
| 8 | Very bright things | tiny lights, thin neon strips, a dark gradient | broken neon lines, flickering lights, visible steps in the gradient |
| 9 | Near and far | antennas and trees against the sky, blocks up to 2000 m away, one very near | shaking edges, things far away that jitter |

If the upper slider of station 4 leaves trails too, something is wrong with the motion vectors.

## Keys

| Key | What it does |
|---|---|
| `[` and `]`, `0` to `9` | change the station |
| `M`, `Shift+M` | change the camera movement: Still, Drift, PanSlow, PanFast, Strafe, Dolly, Orbit, Shake |
| `F` | freeze the scene |
| `R` | start the movement again |
| `H` | hide the text, for screenshots |
| `T` | tour through all stations, with time measurement |
| `Shift+F10` | FrameBoost menu |

The tour writes a CSV file into the folder `ArtifactBench` in `Application.persistentDataPath`. It has one row per station: upscaler, quality, Frame Generation, number of frames, and the average, p50, p99 and longest frame time in ms.

## Start arguments

| Argument | What it does |
|---|---|
| `-abStation 4` | start at station 4 |
| `-abMotion PanSlow` | start with this camera movement |
| `-abFreeze` | start frozen |
| `-abHideOverlay` | start without the text |
| `-abTour 10` | start with the tour, 10 seconds per station |
| `-abQuit` | quit after the tour |

## Good to know

- The shapes and fonts are Unity's own. The materials use FrameBoost's shaders and five pictures from the sample **Materials**, which lie in `Surfaces` (credits: `CREDITS.md` there). `Editor/ArtifactBenchBuilder.cs` made the rest.
- To build the scene again, save your work and click **Tools > FrameBoost > Samples > Build Artifact Bench Scene**. This overwrites the scene and the folder `Generated`.
- The scene has no volume, so it uses the post-processing of your project.
