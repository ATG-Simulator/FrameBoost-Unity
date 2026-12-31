/* build.bat compiles this to check the numbers in fb_dxgi.cpp. If one is wrong, the build stops. */
#define CINTERFACE
#define COBJMACROS
#include <stddef.h>
#include <dxgi1_2.h>
_Static_assert(offsetof(IDXGIFactory2Vtbl, CreateSwapChain) / sizeof(void*) == 10, "IDXGIFactory::CreateSwapChain slot");
_Static_assert(offsetof(IDXGIFactory2Vtbl, CreateSwapChainForHwnd) / sizeof(void*) == 15, "IDXGIFactory2::CreateSwapChainForHwnd slot");
