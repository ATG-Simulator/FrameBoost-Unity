# Third-party notices

FrameBoost's own licence (see `LICENSE-EXCEPTIONS.md`) does not cover the files below. Each keeps its own licence.

## 1. AMD FSR SDK 2.3.0 (FidelityFX)

- `Runtime/Plugins/x86_64/amd_fidelityfx_loader_dx12.dll`
- `Runtime/Plugins/x86_64/amd_fidelityfx_upscaler_dx12.dll`
- `Runtime/Plugins/x86_64/amd_fidelityfx_framegeneration_dx12.dll`
- `Runtime/Plugins/x86_64/amd_fidelityfx_denoiser_dx12.dll`
- header files in `src~/third_party/ffx`

Copyright (C) Advanced Micro Devices, Inc. The DLL files are AMD's originals and were not changed. Source:
<https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/tree/v2.3.0/Kits/FidelityFX/signedbin>. AMD's licence lists them by
name in its MIT section. Full text: `ThirdParty/AMD/FidelityFX-SDK-LICENSE.md`. AMD's own list of third-party parts:
`ThirdParty/AMD/FidelityFX-SDK-3rdpartynotice.md`.

**If your game contains these DLLs, include AMD's licence text with it.**

## 2. NVIDIA Streamline 2.14.1

- `sl.interposer.dll`, `sl.common.dll`, `sl.dlss.dll`, `sl.dlss_g.dll`, `sl.dlss_d.dll`, `sl.reflex.dll`, `sl.pcl.dll` in `Runtime/Plugins/x86_64`
- header files in `src~/third_party/streamline`; parts of them are compiled into `GfxPluginFrameBoost.dll`

The DLL files are NVIDIA's originals and were not changed. Source: `streamline-sdk-v2.14.1.zip`, folder `bin/x64`, from
<https://github.com/NVIDIA-RTX/Streamline/releases/tag/v2.14.1>. Streamline is open source
(MIT licence). Full texts: `ThirdParty/NVIDIA/Streamline-LICENSE.txt` and, for the parts from others,
`ThirdParty/NVIDIA/Streamline-3rd-party-licenses.md`.

> Copyright (c) 2023 NVIDIA CORPORATION. All rights reserved
>
> Permission is hereby granted, free of charge, to any person obtaining a copy
> of this software and associated documentation files (the "Software"), to deal
> in the Software without restriction, including without limitation the rights
> to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
> copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all
> copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
> IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
> FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
> AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
> LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
> OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
> SOFTWARE.

## 3. NVIDIA DLSS, DLSS Frame Generation, DLSS Ray Reconstruction and Reflex

- `nvngx_dlss.dll`, `nvngx_dlssg.dll` and `nvngx_dlssd.dll` in `Runtime/Plugins/x86_64`

Copyright (C) NVIDIA Corporation. The files are NVIDIA's originals from the same zip and were not changed. **They are not
open source.** They are licensed under the NVIDIA RTX SDKs License (`ThirdParty/NVIDIA/nvngx_dlss.license.txt`). NVIDIA's Reflex licence
is in `ThirdParty/NVIDIA/reflex.license.txt`.

FrameBoost's licence gives you no rights to these files. If you use or share them, NVIDIA's terms apply to you.

## 4. Unity native plugin API header files

- `src~/third_party/unity/IUnityInterface.h`, `IUnityGraphics.h`, `IUnityGraphicsD3D12.h`

Unity Native Plugin API copyright © 2015 Unity Technologies ApS. Licensed under the
[Unity Companion License](http://www.unity3d.com/legal/licenses/Unity_Companion_License) for Unity-dependent projects.

## 5. DLSSNR-AMD 0.1.2-alpha-hotfix (DLSS 5 on AMD RX 9000 cards)

- `DLSS5-AMD~/dlssnr-amd`: shaders and data, taken from the author's release and not changed. `LICENSES.txt` was added. One file of the
  release, `aco/rdna4/d3d12_outer.nra`, was left out because FrameBoost does not use it.
- `src~/third_party/dlssnr-amd`: the parts of the source code that FrameBoost uses. One file was changed: `package/model-tools/dlssnr_extract_model.cpp`
  no longer refuses an `nvngx_dlssnr.dll` with changed code. It still checks every piece of the network. The other files were not changed.
- `DLSS5-AMD~/FrameBoostNrAmd.dll`: built from that source code and from FrameBoost's own `src~/amd/fb_nr_amd.cpp`
- `DLSS5-AMD~/dlssnr_extract_model.exe`: built from that source code

Copyright (c) 2026 mochizuki0323. MIT licence. Source: <https://gitlab.com/mochizuki0323/DLSSNR-AMD>, version
[v0.1.2-alpha-hotfix](https://gitlab.com/mochizuki0323/DLSSNR-AMD/-/releases/v0.1.2-alpha-hotfix) (commit `abefa733b86a`).
DLSSNR-AMD is an independent project. Its author has not approved or checked FrameBoost.

The two programs also contain parts of the Vulkan header files (Copyright (c) The Khronos Group Inc., used under the MIT licence), of the
MinGW-w64 runtime (Copyright (c) the mingw-w64 project and others, permissive licences) and of the GCC runtime (GPL version 3 with the
GCC Runtime Library Exception).

All licence texts are in `DLSS5-AMD~/dlssnr-amd/LICENSES.txt`. **A game with DLSS 5 for AMD cards must include them.** FrameBoost copies
the file into the build together with the rest.

## Not included: `nvngx_dlssnr.dll` and its neural network

NVIDIA's DLSS 5 file is not part of FrameBoost and is not in this repository. The same is true for the neural network inside it. When you
build a game with your own copy of the file and DLSS 5 for AMD cards is switched on, `dlssnr_extract_model.exe` reads the network from your
file and writes it into your build (`CC_SMALL_FP8.bin` or `CC_SILVER_AARDWOLD.bin`). It stays NVIDIA's property. FrameBoost's licence and
DLSSNR-AMD's licence give you no rights to it.

`nvngx.dll` in `Runtime/Plugins/x86_64` is FrameBoost's own file (source: `src~/src/nvngx_bridge.cpp`). It has this name because the
DLSS 5 file looks for it.

## Trademarks

NVIDIA, GeForce RTX, DLSS, Reflex and Streamline are trademarks of NVIDIA Corporation. AMD, Radeon, FidelityFX and FSR are trademarks
of Advanced Micro Devices, Inc. Unity is a trademark of Unity Technologies. FrameBoost is an independent project and is not made,
approved or supported by any of them.
