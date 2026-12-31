# Working on FrameBoost

You want to change FrameBoost, or let your coding agent do it? Start here.

## What to read

| You want to change | Read |
|---|---|
| anything | [Architecture](Documentation~/ARCHITECTURE.md#files). It says which file does what |
| jitter, motion vectors, depth, matrices | [Conventions](Documentation~/CONVENTIONS.md). One wrong sign gives a picture that looks almost right |
| rays, glass, masks, the noise filter | [Architecture, ray tracing](Documentation~/ARCHITECTURE.md#ray-tracing) |

## Set it up

1. Make a URP project with Unity 6000.7 on Windows. Direct3D 12 has to be the first graphics API.
2. Clone this repository. In the Package Manager, choose **+ > Install package from disk** and pick `package.json`.
3. Add this to `Packages/manifest.json` of your project, so that you can run the tests:

   ```json
   "testables": [ "com.atg-simulator.frameboost" ]
   ```

The C++ plugin is in `src~`. Run `src~/build.bat` in the "x64 Native Tools Command Prompt for VS", close Unity, and copy the new DLL to `Runtime/Plugins/x86_64`.

## Before you send a change

1. Run the tests in **Window > General > Test Runner**, tab **EditMode**.
2. Try it in the Editor. FSR and ray tracing run there.
3. Build a game. DLSS, Reflex, Frame Generation and DLSS 5 only run in a built game.
4. Move the camera and look at the edges. Most mistakes only show up in motion.
5. Add a line to the [changelog](CHANGELOG.md).

Did you change the noise filter? Then also compare the brightness with a picture that is the average of many unfiltered frames. A filter can look calm and still be too dark.

## Rules

- An effect that is off costs nothing. No pass, no texture.
- A new setting needs a field in `FrameBoostSettings`, a tooltip, a row in the menu and in the [guide](Documentation~/GUIDE.md#settings), and a rule in `FrameBoostRules` if it needs another setting. A test compares the guide with the rules.
- The structs in `fb.h` and `FrameBoostNative.cs` are the same. Change both, in the same order.
- In `FrameBoostRayPrograms.hlsl`, use as few `TraceRay` calls as you can, and write each pixel of a texture only once.
- A new keyword in `FrameBoostRayHit.shader` also needs a place in `s_kinds` in `FrameBoostRayScene`. AMD's driver draws wrong pictures without it.
- When you change the rays, compare an AMD card with an NVIDIA card. Use the same size, switch everything on, and also change the scene while the game runs. Read [Faults we found](Documentation~/ARCHITECTURE.md#faults-we-found) first.
- The rays for Windows and for web pages share `FrameBoostRayPrograms.hlsl`. If you change it, look at both.
- In `FrameBoostDenoise.compute`, never make old light darker or brighter. Only forget it sooner.
- Don't change files from URP, NVIDIA or AMD, and never put `nvngx_dlssnr.dll` into a repository.
- Every file needs its `.meta` file, except in folders that end with `~`.
- Write down on which card you tested. If you didn't test something, say so.
