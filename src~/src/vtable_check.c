/* Fails the build if the v-table slots in fb_dxgi.cpp are wrong. Compiled by build.bat but not linked. */
#define CINTERFACE
#define COBJMACROS
#include <stddef.h>
#include <dxgi1_2.h>
_Static_assert(offsetof(IDXGIFactory2Vtbl, CreateSwapChain) / sizeof(void*) == 10, "IDXGIFactory::CreateSwapChain slot");
_Static_assert(offsetof(IDXGIFactory2Vtbl, CreateSwapChainForHwnd) / sizeof(void*) == 15, "IDXGIFactory2::CreateSwapChainForHwnd slot");
