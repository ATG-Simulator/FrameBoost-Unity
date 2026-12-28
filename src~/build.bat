@echo off
rem Builds GfxPluginFrameBoost.dll and the DLSS 5 bridge nvngx.dll (Windows x64) into src~\bin.
rem Run it in an "x64 Native Tools Command Prompt for VS" (Visual Studio with the C++ workload).
rem To use the result, close Unity and copy both files into Runtime\Plugins\x86_64.
rem DLSS 5 for AMD cards is built separately: amd\build.sh.
setlocal
cd /d "%~dp0"
if not exist bin mkdir bin
rem Compile-time check of the DXGI v-table slots that fb_dxgi.cpp patches.
cl /nologo /std:c11 /c /Fobin\vtable_check.obj src\vtable_check.c || exit /b 1
cl /nologo /std:c++17 /O2 /EHsc /MD /W3 /DUNICODE /D_UNICODE /D_WIN32_WINNT=0x0A00 ^
  /I src /I third_party\unity /I third_party\streamline\include /I third_party\ffx ^
  /Fobin\ /Febin\GfxPluginFrameBoost.dll /LD ^
  src\fb_util.cpp src\fb_dxgi.cpp src\fb_sl.cpp src\fb_ffx.cpp src\fb_plugin.cpp src\fb_nr.cpp ^
  /link dxgi.lib dxguid.lib wintrust.lib crypt32.lib ole32.lib uuid.lib || exit /b 1
cl /nologo /std:c++17 /O2 /EHsc /MD /W3 /DUNICODE /D_UNICODE /D_WIN32_WINNT=0x0A00 ^
  /Fobin\bridge.obj /Febin\nvngx.dll /LD src\nvngx_bridge.cpp /link d3d12.lib dxgi.lib
