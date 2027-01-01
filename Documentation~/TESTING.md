# Testing

- [Tested configurations](#tested-configurations)
- [Untested](#untested)
- [Known deviations](#known-deviations)
- [Running the tests](#running-the-tests)

## Tested configurations

| | |
|---|---|
| OS | Windows 11 |
| Unity | 6000.7.1f1 with URP 17.7.0 |
| GPUs | NVIDIA GeForce RTX 4090 (driver 616.56), integrated AMD Radeon RDNA 2 (driver 32.0.21042.62) |
| Graphics API | Direct3D 12 |
| Rendering paths | Forward, Forward+, Deferred, Deferred+ |
| Scripting backends | Mono, IL2CPP, CoreCLR |
| URP options | HDR on and off, GPU Resident Drawer with and without GPU occlusion culling |
| Extra cameras | minimap, render to texture |
| Play mode | with and without domain reload |
| Browser | Chrome on Windows 11 (RTX 4090) |

Unity's own NVIDIA and AMD modules can be installed next to FrameBoost.

## Untested

- Any other GPU, including Intel
- FSR 4, FSR Ray Regeneration and DLSS 5 on AMD
- HDR displays
- Frame Generation above 2x
- Other Unity versions
- Browsers other than Chrome, and mobile browsers

## Known deviations

Path tracing is usually within 1 % of the brightness of an unfiltered reference. Larger differences show up here:

- A night street with many small lights comes out 2.5 % too dark, or 5.4 % with FSR Quality.
- Very fine hair comes out 5.5 % too dark.
- In very dark corners, a few pixels get no light at all.

The denoiser also needs a moment to follow sudden changes. When all lights in a scene turn off at once, about 20 % of the light is still visible after 60 frames and 11 % after 120.

## Running the tests

### Editor tests

Add this to `Packages/manifest.json` in your project, then run the EditMode tests in **Window > General > Test Runner**:

```json
"testables": [ "com.atg-simulator.frameboost" ]
```

### Test scene

Import the **Artifact Bench** sample from the Package Manager, add its scene to your build and build for Windows. Its README explains what to look for at each station.

To run a build on a different GPU in the same PC, start it with `-force-device-index 1`.

### Native plugin

Run `src~/build.bat` in an "x64 Native Tools Command Prompt for VS", close Unity, and copy the new DLL to `Runtime/Plugins/x86_64`.

`src~/tests` contains two small programs that load the plugin without Unity. Build them in the same command prompt, from the `src~` folder:

```bat
cl /nologo /std:c++17 /EHsc /MD /DUNICODE /I src /I third_party\unity /Fobin\ /Febin\smoke_host.exe tests\smoke_host.cpp /link dxgi.lib dxguid.lib d3d12.lib user32.lib
cl /nologo /std:c++17 /EHsc /MD /DUNICODE /I src /I third_party\unity /Fobin\ /Febin\render_host.exe tests\render_host.cpp /link dxgi.lib dxguid.lib d3d12.lib user32.lib
```

- `smoke_host.exe` checks startup. Run it in a folder with `GfxPluginFrameBoost.dll` and none of the AMD or NVIDIA DLLs.
- `render_host.exe` checks FSR upscaling and Frame Generation. It needs AMD's three DLLs next to the plugin.

### DLSS 5 for AMD

`src~/amd/build.sh` builds `FrameBoostNrAmd.dll` and the converter. `amd_host.exe` runs the DLL without Unity:

```bat
cl /nologo /std:c++17 /EHsc /MD /W3 /DUNICODE /DNOMINMAX /Fobin\ /Febin\amd_host.exe tests\amd_host.cpp /link dxgi.lib dxguid.lib d3d12.lib user32.lib
bin\amd_host.exe ..\DLSS5-AMD~\FrameBoostNrAmd.dll <Game>_Data\Plugins\x86_64 0 run
```

Point it at the plugin folder of a game built with DLSS 5 for AMD. `0` is the GPU index. On cards other than the RX 9000 series, use `refuse` instead of `run`.
