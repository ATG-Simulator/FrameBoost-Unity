#!/usr/bin/env bash
# Builds FrameBoostNrAmd.dll (DLSS 5 on AMD RX 9000) with MinGW-w64, the compiler DLSSNR-AMD itself is built with.
# On Windows, from this folder, with Docker:
#   docker build -t frameboost-amd .
#   docker run --rm -v "%cd%\..:/src~" frameboost-amd
# On Linux or WSL: install g++-mingw-w64-x86-64, set VULKAN_HEADERS to a Vulkan-Headers v1.4.363 checkout, run ./build.sh
# Result: FrameBoostNrAmd.dll and dlssnr_extract_model.exe in src~/bin. To use them, copy both into DLSS5-AMD~.
# ./build.sh test builds bin/amd_test/FrameBoostNrAmd.dll instead, which accepts other graphics cards. Never ship that one.
set -euo pipefail
here=$(cd -- "$(dirname -- "$0")" && pwd)
engine=${NR_ENGINE:-$here/../third_party/dlssnr-amd}
vulkan=${VULKAN_HEADERS:-/Vulkan-Headers}
out=$here/../bin; host=$out/obj/host.o; extra=()
if [[ "${1:-}" == test ]]; then out=$out/amd_test; host=$out/host.o; extra=(-DFB_NR_AMD_TEST); fi
obj=$here/../bin/obj # the engine's objects are kept; delete the folder after changing the engine
mkdir -p "$out/obj_vk" "$obj"
cxx=x86_64-w64-mingw32-g++
# The engine's own flags (windows/build/build_asi.sh). The defines in rdna4.sh must match the shaders in DLSS5-AMD~/dlssnr-amd.
source "$engine/build/arch/rdna4.sh"
flags=(-std=c++17 -O2 -DNDEBUG -DNR_INT4=1 "-DNR_BUILD_STAMP=\"0.1.2-alpha-hotfix\"" -isystem "$vulkan/include"
       -isystem "$engine/src" -isystem "$engine/src/core" -isystem "$engine/src/pe")
pids=()
engine_part() { [[ -f "$obj/$1.o" ]] || { $cxx "${flags[@]}" -w "${@:3}" -c "$engine/src/$2" -o "$obj/$1.tmp" && mv "$obj/$1.tmp" "$obj/$1.o"; } & pids+=($!); }
engine_part runtime core/nr_runtime.cpp "${NR_PRODUCT_DEFINES[@]}"
engine_part plan core/nr_native_plan.cpp
engine_part bridge pe/nr_pe_bridge.cpp
engine_part ledger pe/nr_vram_ledger.cpp
$cxx "${flags[@]}" -Wall -Wextra -Wno-missing-field-initializers "${extra[@]}" -c "$here/fb_nr_amd.cpp" -o "$host" & pids+=($!)
for p in "${pids[@]}"; do wait "$p"; done
objs=("$obj"/{runtime,plan,bridge,ledger}.o "$host")
libs=(-ld3d12 -ldxgi -lole32 -static -static-libgcc -static-libstdc++)
# Vulkan is looked up at run time, not imported: the DLL loads on every PC.
bash "$engine/build/vulkan_lazy.sh" "$out/obj_vk" $cxx -shared "${objs[@]}" "${libs[@]}"
$cxx -shared -s -o "$out/FrameBoostNrAmd.dll" "${objs[@]}" "$out/obj_vk/vulkan_lazy_s.o" "$out/obj_vk/vulkan_lazy_c.o" "${libs[@]}"
echo "built $out/FrameBoostNrAmd.dll"
[[ "${1:-}" == test ]] && exit
# The converter that reads the network from nvngx_dlssnr.dll (flags: windows/package/model-tools/build_extract_model.sh).
$cxx -std=c++17 -O2 -municode -static -static-libgcc -static-libstdc++ -s -o "$out/dlssnr_extract_model.exe" "$engine/package/model-tools/dlssnr_extract_model.cpp"
echo "built $out/dlssnr_extract_model.exe"
