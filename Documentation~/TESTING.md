# Testing

- [Tested configurations](#tested-configurations)
- [Untested](#untested)
- [Known deviations](#known-deviations)
- [Running the tests](#running-the-tests)

## Tested configurations

| | |
|---|---|
| OS | Windows 11 |
| Unity | 6000.7.1f1 and 6000.0.81f1 |
| GPUs | NVIDIA GeForce RTX 4090 (driver 616.56), integrated AMD Radeon RDNA 2 (driver 32.0.21042.62) |
| Graphics API | Direct3D 12 |
| Scripting backends | Mono, IL2CPP and CoreCLR on 6000.7.1f1, Mono on 6000.0.81f1 |
| Camera | HDR on and off, with and without Post Processing v2 |
| Color space | Linear, Gamma |
| UI with DLSS Frame Generation | Canvas, UI Toolkit, IMGUI, a second camera for the UI |
| Play mode | with and without domain reload |
| Other platforms | a WebGL build runs. For Android, iOS, Linux and macOS only script compilation was checked |

The integrated GPU covers FSR upscaling and FSR Frame Generation, everything else was tested on the RTX 4090.

## Untested

- Any other GPU, including Intel
- DLSS 5 on AMD, see below
- How much Reflex lowers the latency. It turns on, but the latency wasn't measured
- Other Unity versions

DLSS 5 on AMD has never run on a Radeon RX 9000. A test build of `FrameBoostNrAmd.dll` was checked on the RTX 4090, and the texture exchange between Direct3D 12 and Vulkan on the integrated AMD GPU. Whether AMD's driver accepts the precompiled shaders, whether the image is correct with them, and how fast it runs can only be found out on an RX 9000.

## Known deviations

- DLSS 5 makes thin bright lamps and their glow up to 4 % darker. Dark areas and the average color stay within 3 %.
- DLSS 5 adds a strong red cast if Post Processing v2 has no tone mapping, unless **Settings > Upscaler input** is set to **HDR**.
- With DLSS Frame Generation, single pixels at the edges of UI panels can still flicker. In a test with a static panel over a moving background this affected about 4 % of the frames with a Canvas and up to 1 % with IMGUI.
- On HDR displays Frame Generation runs without the copy of the image before the UI, so UI can look worse on generated frames.

## Running the tests

### Editor tests

Add this to `Packages/manifest.json` in your project, then run the EditMode tests in **Window > General > Test Runner**:

```json
"testables": [ "com.atg-simulator.frameboost" ]
```

They cover the structs shared with the native plugin, loading the plugin and its DLLs, and extracting the DLSS 5 network for AMD cards.

### Test scene

Import the **Artifact Bench** sample from the Package Manager, add its scene to your build and build for Windows. Its README explains what to look for at each station.

To run a build on a different GPU in the same PC, start it with `-force-device-index 1`.

### Native plugin

Run `src~/build.bat` in an "x64 Native Tools Command Prompt for VS", close Unity, and copy the new DLLs to `Runtime/Plugins/x86_64`.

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
