// FrameBoostNrAmd.dll: DLSS 5 on AMD Radeon RX 9000. NOT TESTED on such a card yet, we don't have one. If you do, please send us
// dlss5_amd.txt.
//
// The network is DLSSNR-AMD by mochizuki0323 (MIT, https://gitlab.com/mochizuki0323/DLSSNR-AMD). We use two parts of it,
// unmodified: nr::Runtime (the network, in Vulkan) and nr::pe::bridge::Device (a Vulkan device on the same card, with textures
// and a fence shared with D3D12).
//
// Each frame: D3D12 copies the picture and the motion vectors into the shared textures, Vulkan runs the network, D3D12 copies the
// result back. The GPU waits for the right order, the CPU doesn't. If the network didn't run there is no copy back, and the frame
// keeps the upscaler's picture.
//
// Setting up the network is slow, so a worker thread does it and frames pass unchanged until it is ready.
#include "nr_runtime.hpp"
#include "nr_gpu_arch.hpp"
#include "nr_gpu_completion.hpp"
#include "nr_log.hpp"
#include "nr_path_win.hpp"
#include "nr_pe_bridge.hpp"
#include "nr_pe_log.hpp"
#include "nr_pipeline_binary.hpp"
#include "nr_vram_ledger.hpp"

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdarg>
#include <cstdio>
#include <map>
#include <memory>
#include <mutex>
#include <string>
#include <thread>

#include "../src/fb_nr_amd_abi.h"

namespace bridge = nr::pe::bridge;

namespace
{
constexpr DXGI_FORMAT kColorFormat = DXGI_FORMAT_R16G16B16A16_FLOAT, kMotionFormat = DXGI_FORMAT_R16G16_FLOAT;
constexpr int kMaxPasses = 10;
constexpr int kAttempts = 3;
constexpr ULONGLONG kRetryMs = 11000;    // the bridge asks AMD's driver again after 10 s
constexpr ULONGLONG kSettleMs = 500;     // wait until the window size stays the same
constexpr ULONGLONG kCloseMs = 3000;     // don't make the player wait longer than this when quitting
constexpr uint32_t kHistoryGap = 8;      // frames without the network, then the history is too old

// The network for one output size, with its shared textures.
struct Net
{
    bridge::Device* device = nullptr;
    uint32_t width = 0, height = 0;
    bridge::Image color, motion; // motion is as large as the output, only the top left render size is used
    std::unique_ptr<nr::Runtime> runtime;
    UINT64 used = 0; // fence value of the last D3D12 list that uses the textures

    ~Net()
    {
        runtime.reset();
        if (device)
        {
            device->destroy(color);
            device->destroy(motion);
        }
    }
};

struct Slot
{
    ID3D12CommandAllocator* allocator = nullptr;
    ID3D12GraphicsCommandList* in = nullptr;
    ID3D12GraphicsCommandList* out = nullptr;
    UINT64 fence = 0;
};

struct Host
{
    std::string root; // UTF-8
    ID3D12Device* d3d = nullptr;
    ID3D12CommandQueue* queue = nullptr;
    LUID luid{};
    ID3D12Fence* fence = nullptr;
    UINT64 fenceValue = 0;
    Slot slots[8];
    unsigned nextSlot = 0;

    int state = kFbNrAmdFailed;
    std::unique_ptr<Net> net;
    uint32_t wantWidth = 0, wantHeight = 0;
    ULONGLONG wantSince = 0, retryAt = 0;
    int attempts = 0, frameErrors = 0;
    bool ran = false;
    uint32_t lastFrame = 0;
    int lastPasses = 0;
    unsigned runs = 0;

        // The worker writes these and sets done, the render thread reads them after join().
    std::thread worker;
    std::atomic<bool> done{false};
    bridge::Device* device = nullptr;
    std::unique_ptr<Net> made;
    std::string error;

    std::mutex textLock;
    std::string text = "not started";
};

// Never destroyed, because at exit the drivers may already be gone. Render thread only.
Host*& Current()
{
    static Host* h = new Host;
    return h;
}
Host& H() { return *Current(); }

std::mutex g_logLock;
std::wstring g_logFile;

void LogLine(const char* text)
{
    std::lock_guard<std::mutex> guard(g_logLock);
    if (g_logFile.empty())
        return;
    if (FILE* f = _wfopen(g_logFile.c_str(), L"ab"))
    {
        SYSTEMTIME t;
        GetLocalTime(&t);
        std::fprintf(f, "%02u:%02u:%02u.%03u %s\r\n", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, text);
        std::fclose(f);
    }
}

void SetText(std::string text)
{
        // Cut out the engine's hints about dlssnr-amd.ini, we don't have that file.
    for (size_t at; (at = text.find("; dlssnr-amd.ini")) != std::string::npos;)
        text.erase(at, text.find(')', text.find(')', at) + 1) - at); // up to the closing bracket
    Host& h = H();
    std::lock_guard<std::mutex> guard(h.textLock);
    h.text = text;
}

void Fail(const std::string& why)
{
    H().state = kFbNrAmdFailed;
    SetText(why);
    nr::pe::log("[fb] DLSS 5 on AMD is off: %s", why.c_str());
}

bool FileExists(const std::string& path) { return nr::u8::attributes(path) != INVALID_FILE_ATTRIBUTES; }

// Ready-made RDNA 4 shader code, set up like configure_network in DLSSNR-AMD's nr_pe_config.cpp. Has to happen before the Vulkan
// device is made. Without it, or if the driver refuses it, AMD's compiler builds the shaders.
void UseMachineCode(const std::string& root)
{
    const std::string data = root + "\\dlssnr-amd", bundle = data + "\\aco\\rdna4";
    if (!FileExists(bundle + "\\records") || !FileExists(bundle + "\\shaders"))
    {
        nr::binary::disable("dlssnr-amd\\aco\\rdna4 is not there");
        return;
    }
    std::map<std::string, std::string> aliases;
    if (FILE* f = nr::u8::fopen(bundle + "\\shell-aliases.txt", "r"))
    {
        char a[128], b[128];
        while (std::fscanf(f, "%127s %127s", a, b) == 2)
            aliases[a] = b;
        std::fclose(f);
    }
    const std::string cache = nr::u8::writable_data(root) + "\\aco-cache";
    nr::u8::make_dir(cache, nullptr);
    nr::binary::configure(bundle, {bundle + "\\shell", data + "\\shaders", data + "\\shaders\\temporal"}, cache, std::move(aliases));
}

// Worker thread.
std::unique_ptr<Net> MakeNet(Host& h, uint32_t width, uint32_t height)
{
    auto net = std::make_unique<Net>();
    net->device = h.device;
    net->width = width;
    net->height = height;
    std::string why;
    if (!h.device->create_d3d12(h.d3d, width, height, kColorFormat, &net->color, &why) ||
        !h.device->create_d3d12(h.d3d, width, height, kMotionFormat, &net->motion, &why))
        throw std::runtime_error(why);

    const nr::pe::DeviceHandles handles = h.device->handles();
    nr::HostDevice host{};
    host.instance = handles.instance;
    host.physical = handles.physical;
    host.device = handles.device;
    host.queue = h.device->queue();
    host.queue_family = h.device->family();
    host.queue_lock = [d = h.device] { d->lock(); };
    host.queue_unlock = [d = h.device] { d->unlock(); };
    host.buffer_device_address = true; // the bridge switches it on
    host.pipeline_robustness = h.device->pipeline_robustness_enabled();
    host.arch = h.device->arch();

    nr::RuntimeConfig config;
    config.root = h.root;
    config.width = width;
    config.height = height;
    config.colour_format = net->color.format;
    config.motion_point = true; // the game's own motion vectors, sampled like NVIDIA's DLL does
    config.network = FileExists(h.root + "\\dlssnr-amd\\CC_SMALL_FP8.bin") ? 1 : 0; // the faster model if we have it
    nr::TemporalConfig temporal;
    temporal.enable = true;
    temporal.owners = std::make_shared<nr::FeatureOwners>();

    const auto build = [&] { net->runtime = std::make_unique<nr::Runtime>(host, config, nr::ControlMaskConfig{}, temporal); };
    try
    {
        build();
    }
    catch (const std::bad_alloc&)
    {
        throw;
    }
    catch (const std::exception& e)
    {
                // Try once more with AMD's compiler, unless we ran out of memory or lost the device.
        const auto* vk = dynamic_cast<const nr::binary::VkFailure*>(&e);
        const VkResult r = vk ? vk->result : VK_SUCCESS;
        if (nr::binary::directory().empty() || r == VK_ERROR_OUT_OF_DEVICE_MEMORY || r == VK_ERROR_OUT_OF_HOST_MEMORY || r == VK_ERROR_DEVICE_LOST)
            throw;
        nr::binary::disable(std::string("the machine code did not build (") + e.what() + ")");
        nr::pe::log("[fb] %s; using AMD's shader compiler", nr::binary::disabled_why().c_str());
        build();
    }
    return net;
}

// Worker thread. The GPU may still use the old network for a few frames.
void FreeNet(Host& h, std::unique_ptr<Net> net)
{
    h.device->cancel(net->runtime.get());
    for (int i = 0; i < 2000 && (h.fence->GetCompletedValue() < net->used || h.device->busy(net->runtime.get())); ++i)
        Sleep(5);
    if (h.fence->GetCompletedValue() < net->used || h.device->busy(net->runtime.get()))
    {
        nr::pe::log("[fb] the previous network is still in use after 10 s and is left in memory");
        (void)net.release();
    }
}

void Work(Host& h, uint32_t width, uint32_t height, std::unique_ptr<Net> old)
{
    std::string error;
    std::unique_ptr<Net> net;
    const ULONGLONG start = GetTickCount64();
    try
    {
        if (old)
            FreeNet(h, std::move(old));
        if (!h.device)
        {
            std::string why;
            h.device = bridge::Device::get(h.luid, &why);
            if (!h.device)
                throw std::runtime_error(why);
        }
        net = MakeNet(h, width, height);
    }
    catch (const std::exception& e)
    {
        error = e.what();
    }
    catch (...)
    {
        error = "unknown error";
    }
    if (net)
    {
        uint64_t bytes[nr::vram::kOwners][nr::vram::kKinds]{}, sum = 0;
        nr::vram::totals(bytes);
        for (const auto& owner : bytes)
            for (uint64_t b : owner)
                sum += b;
        const std::string slow = nr::binary::disabled_why();
        nr::pe::log("[fb] network ready for %ux%u after %.1f s, %llu MB of video memory, %s%s", width, height,
                    (GetTickCount64() - start) / 1000.0, static_cast<unsigned long long>(sum >> 20),
                    slow.empty() ? "ready-made machine code" : "AMD's shader compiler: ", slow.c_str());
    }
    h.made = std::move(net);
    h.error = error;
    h.done = true;
}

void StartWork(Host& h, uint32_t width, uint32_t height)
{
    h.done = false;
    h.ran = false;
    h.state = kFbNrAmdPreparing;
    SetText("preparing the network (the first time can take a while)");
    nr::pe::log("[fb] preparing the network for %ux%u (attempt %d of %d)", width, height, h.attempts + 1, kAttempts);
    h.worker = std::thread(Work, std::ref(h), width, height, std::move(h.net));
}

// Takes what the worker made. False when there is nothing to run yet.
bool Ready(Host& h, uint32_t width, uint32_t height)
{
    const ULONGLONG now = GetTickCount64();
    if (h.worker.joinable())
    {
        if (!h.done)
            return false;
        h.worker.join();
        h.net = std::move(h.made);
        if (h.net)
        {
            h.attempts = 0;
            SetText("ready");
        }
        else if (++h.attempts >= kAttempts)
        {
            Fail(h.error);
            return false;
        }
        else
        {
            nr::pe::log("[fb] attempt %d of %d failed: %s", h.attempts, kAttempts, h.error.c_str());
            SetText("trying again: " + h.error);
            h.retryAt = now + kRetryMs;
        }
    }
    if (h.net && h.net->width == width && h.net->height == height)
    {
        h.wantWidth = width;
        h.wantHeight = height;
        return true;
    }
    if (h.wantWidth != width || h.wantHeight != height)
    {
        const bool first = !h.wantWidth;
        h.wantWidth = width;
        h.wantHeight = height;
        h.wantSince = first ? 0 : now;
        SetText("the output size changed");
        h.state = kFbNrAmdPreparing;
    }
    if (now >= h.retryAt && now - h.wantSince >= kSettleMs)
        StartWork(h, width, height);
    return false;
}

bool OpenSlot(Host& h, Slot& s)
{
    if (!s.allocator)
    {
        if (FAILED(h.d3d->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&s.allocator))) ||
            FAILED(h.d3d->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, s.allocator, nullptr, IID_PPV_ARGS(&s.in))) || FAILED(s.in->Close()) ||
            FAILED(h.d3d->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, s.allocator, nullptr, IID_PPV_ARGS(&s.out))) || FAILED(s.out->Close()))
        {
            for (IUnknown* p : {static_cast<IUnknown*>(s.out), static_cast<IUnknown*>(s.in), static_cast<IUnknown*>(s.allocator)})
                if (p)
                    p->Release();
            s = {};
            return false;
        }
    }
    return SUCCEEDED(s.allocator->Reset());
}

// Copies the top left width x height. Both textures are in COMMON before and after.
bool RecordCopy(ID3D12GraphicsCommandList* list, ID3D12CommandAllocator* allocator, ID3D12Resource* const (*pairs)[2], const uint32_t (*sizes)[2], int count)
{
    if (FAILED(list->Reset(allocator, nullptr)))
        return false;
    D3D12_RESOURCE_BARRIER b[4]{};
    for (int i = 0; i < count * 2; ++i)
    {
        b[i].Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        b[i].Transition.pResource = pairs[i / 2][i % 2]; // {from, to}
        b[i].Transition.Subresource = D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;
        b[i].Transition.StateBefore = D3D12_RESOURCE_STATE_COMMON;
        b[i].Transition.StateAfter = i % 2 ? D3D12_RESOURCE_STATE_COPY_DEST : D3D12_RESOURCE_STATE_COPY_SOURCE;
    }
    list->ResourceBarrier(static_cast<UINT>(count * 2), b);
    for (int i = 0; i < count; ++i)
    {
        D3D12_TEXTURE_COPY_LOCATION from{}, to{};
        from.pResource = pairs[i][0];
        to.pResource = pairs[i][1];
        from.Type = to.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
        const D3D12_BOX box{0, 0, 0, sizes[i][0], sizes[i][1], 1};
        list->CopyTextureRegion(&to, 0, 0, 0, &from, &box);
    }
    for (int i = 0; i < count * 2; ++i)
        std::swap(b[i].Transition.StateBefore, b[i].Transition.StateAfter);
    list->ResourceBarrier(static_cast<UINT>(count * 2), b);
    return SUCCEEDED(list->Close());
}

float Or(float value, float fallback, float high) { return std::isfinite(value) && value >= 0.f ? std::min(value, high) : fallback; }

// Clamped to the ranges of nr::Controls. Negative means "not set" and becomes NVIDIA's default.
nr::Controls ControlsFrom(const FbNrAmdFrame& f)
{
    nr::Controls c;
    c.intensity = Or(f.intensity, 1.f, 2.f);
    c.style = f.style < 0 ? 0 : std::min(f.style, 2);
    c.local_structure = Or(f.localStructure, 1.f, 2.f);
    c.local_tone = Or(f.localTone, 1.f, 2.f);
    c.skin_structure = Or(f.skinStructure, -1.f, 2.f); // -1 = follow local structure
    c.automatic_mask = f.autoMask != 0;
    return c;
}

nr::ColourFrame FrameOf(const bridge::Image& image, uint32_t width, uint32_t height)
{
    nr::ColourFrame f;
    f.image = image.image;
    f.format = image.format;
    f.width = width;
    f.height = height;
    f.usage = image.usage;
    return f;
}

// Null when it didn't work.
bridge::Job* RecordNetwork(Host& h, const FbNrAmdFrame& f, int passes, uint64_t* generation)
{
    Net& net = *h.net;
    std::string why;
    bridge::Job* job = h.device->begin(&why, net.runtime.get());
    if (!job)
    {
        nr::pe::log("[fb] frame %u: %s", f.frameIndex, why.c_str());
        return nullptr;
    }
    *generation = h.device->generation(job);
        // The engine reuses descriptors and images once this says the GPU is done.
    auto ticket = std::make_shared<nr::gpu::Recording>();
    ticket->submitted([device = h.device, job, g = *generation] { return nr::gpu::Recording::Completion(!device->busy(job, g)); });
    try
    {
        nr::gpu::Scope scope(ticket);
        h.device->on_drop(job, [runtime = net.runtime.get()] { runtime->drop_history(); });
        h.device->acquire(job, {&net.color, &net.motion});
        VkCommandBuffer cmd = h.device->command_buffer(job);
        const nr::Controls controls = ControlsFrom(f);
        const bool stale = f.reset || !h.ran || f.frameIndex - h.lastFrame > kHistoryGap;
        for (int p = 0; p < passes; ++p)
        {
            if (p)
            {
                VkMemoryBarrier all{VK_STRUCTURE_TYPE_MEMORY_BARRIER};
                all.srcAccessMask = all.dstAccessMask = VK_ACCESS_MEMORY_READ_BIT | VK_ACCESS_MEMORY_WRITE_BIT;
                vkCmdPipelineBarrier(cmd, VK_PIPELINE_STAGE_ALL_COMMANDS_BIT, VK_PIPELINE_STAGE_ALL_COMMANDS_BIT, 0, 1, &all, 0, nullptr, 0, nullptr);
            }
            nr::EngineFrame frame;
            frame.colour = FrameOf(net.color, net.width, net.height);
            frame.motion = FrameOf(net.motion, f.renderWidth, f.renderHeight);
            frame.motion_texture_width = net.width;
            frame.motion_texture_height = net.height;
            frame.motion_scale_x = f.mvScaleX;
            frame.motion_scale_y = f.mvScaleY;
            frame.reset = stale || p >= h.lastPasses;
            frame.feature = static_cast<uint64_t>(p) + 1; // own history for every pass, like NVIDIA's DLL
            net.runtime->record_engine(cmd, frame, controls);
        }
        ticket->seal();
        if (h.device->end(job, &why))
            return job;
    }
    catch (const std::exception& e)
    {
        why = e.what();
        ticket->seal();
        h.device->abort(job);
    }
    nr::pe::log("[fb] frame %u could not be recorded: %s", f.frameIndex, why.c_str());
    return nullptr;
}

int RunFrame(Host& h, const FbNrAmdFrame& f)
{
    if (h.state == kFbNrAmdFailed)
        return kFbNrAmdFailed;
    if (!f.color || !f.motion || !f.outputWidth || !f.outputHeight || !f.renderWidth || !f.renderHeight)
        return kFbNrAmdSkipped;
    if (!Ready(h, f.outputWidth, f.outputHeight))
        return h.state;
    Net& net = *h.net;
    h.state = kFbNrAmdSkipped;
    Slot& slot = h.slots[h.nextSlot];
    if (f.renderWidth > net.width || f.renderHeight > net.height || h.fence->GetCompletedValue() < slot.fence)
        return kFbNrAmdSkipped;

        // Record everything first, then submit. If recording fails, nothing has happened yet.
    auto* color = static_cast<ID3D12Resource*>(net.color.d3d);
    auto* motion = static_cast<ID3D12Resource*>(net.motion.d3d);
    ID3D12Resource* const in[2][2] = {{f.color, color}, {f.motion, motion}};
    ID3D12Resource* const out[1][2] = {{color, f.color}};
    const uint32_t sizes[2][2] = {{net.width, net.height}, {f.renderWidth, f.renderHeight}};
    const int passes = std::clamp<int>(f.passes, 1, kMaxPasses);
    uint64_t generation = 0;
    bridge::Job* job = nullptr;
    if (OpenSlot(h, slot) && RecordCopy(slot.in, slot.allocator, in, sizes, 2) && RecordCopy(slot.out, slot.allocator, out, sizes, 1))
        job = RecordNetwork(h, f, passes, &generation);
    bool ran = false;
    if (job)
    {
        h.nextSlot = (h.nextSlot + 1) % (sizeof(h.slots) / sizeof(h.slots[0]));
        ID3D12CommandList* list = slot.in;
        h.queue->ExecuteCommandLists(1, &list);
        ran = h.device->run_between(h.queue, job, generation);
        if (ran)
        {
            list = slot.out;
            h.queue->ExecuteCommandLists(1, &list);
        }
        h.queue->Signal(h.fence, ++h.fenceValue);
        slot.fence = net.used = h.fenceValue;
    }
    h.ran = ran;
    if (!ran)
    {
        if (++h.frameErrors >= 5)
            Fail("the network could not run (see dlss5_amd.txt)");
        return h.state;
    }
    h.frameErrors = 0;
    h.lastFrame = f.frameIndex;
    h.lastPasses = passes;
    if (h.runs++ % 60 == 30)
    {
        char text[96];
                // The engine measures each pass separately.
        std::snprintf(text, sizeof text, "running, %.1f ms on the GPU%s", net.runtime->average_gpu_ms(), passes > 1 ? " per pass" : "");
        SetText(text);
        if (h.runs < 400 || h.runs % 3600 < 60)
            nr::pe::log("[fb] frame %u: %s, %d pass(es), motion %ux%u", f.frameIndex, text, passes, f.renderWidth, f.renderHeight);
    }
    return h.state = kFbNrAmdRan;
}

void CloseHost(Host& h)
{
    if (h.worker.joinable())
    {
        for (const ULONGLONG end = GetTickCount64() + kCloseMs; !h.done && GetTickCount64() < end;)
            Sleep(5);
        if (!h.done)
        {
                        // We can't stop a build halfway. It keeps this Host, we go on with a new one.
            nr::pe::log("[fb] closed while the network was being built");
            h.worker.detach();
            Current() = new Host;
            return;
        }
        h.worker.join();
    }
    h.made.reset();
    if (h.net)
        FreeNet(h, std::move(h.net));
    for (Slot& s : h.slots)
    {
        for (IUnknown* p : {static_cast<IUnknown*>(s.out), static_cast<IUnknown*>(s.in), static_cast<IUnknown*>(s.allocator)})
            if (p)
                p->Release();
        s = {};
    }
    for (IUnknown* p : {static_cast<IUnknown*>(h.fence), static_cast<IUnknown*>(h.queue), static_cast<IUnknown*>(h.d3d)})
        if (p)
            p->Release();
    h.fence = nullptr;
    h.queue = nullptr;
    h.d3d = nullptr;
    h.state = kFbNrAmdFailed;
    h.wantWidth = h.wantHeight = 0;
    h.attempts = h.frameErrors = 0;
    h.ran = false;
    h.retryAt = 0;
}
} // namespace

// The engine's bridge calls these (nr_pe_log.hpp, nr_pe_interop.hpp).
namespace nr::pe
{
void log(const char* format, ...)
{
    char line[1024];
    va_list args;
    va_start(args, format);
    std::vsnprintf(line, sizeof line, format, args);
    va_end(args);
    LogLine(line);
}
int trace_bridge() { return 0; }
VkFormat vulkan_colour_format_of(DXGI_FORMAT format)
{
    return format == kColorFormat ? VK_FORMAT_R16G16B16A16_SFLOAT : format == kMotionFormat ? VK_FORMAT_R16G16_SFLOAT : VK_FORMAT_UNDEFINED;
}
} // namespace nr::pe

#define FB_NR_AMD_EXPORT extern "C" __declspec(dllexport)

FB_NR_AMD_EXPORT int __cdecl FbNrAmd_Open(const FbNrAmdOpen* o)
{
    try
    {
        if (!o || o->structSize != sizeof(FbNrAmdOpen) || o->abi != FB_NR_AMD_ABI || !o->folder || !o->device || !o->queue)
            return kFbNrAmdFailed;
        CloseHost(H());
        Host& h = H();
        {
            std::lock_guard<std::mutex> guard(g_logLock);
            g_logFile = o->logFile ? o->logFile : L"";
            if (!g_logFile.empty())
                if (FILE* f = _wfopen(g_logFile.c_str(), L"wb"))
                    std::fclose(f);
        }
        nr::set_log_sink(LogLine);
        nr::pe::log("[fb] FrameBoost, DLSS 5 on AMD. Engine: DLSSNR-AMD " NR_BUILD_STAMP " by mochizuki0323 (MIT)");
        h.root = nr::u8::narrow(o->folder);
        h.luid = o->luid;
        if (!FileExists(h.root + "\\dlssnr-amd\\CC_SMALL_FP8.bin") && !FileExists(h.root + "\\dlssnr-amd\\CC_SILVER_AARDWOLD.bin"))
        {
            Fail("the model file is not in this build");
            return h.state;
        }
        if (FAILED(o->device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&h.fence))))
        {
            Fail("could not create a D3D12 fence");
            return h.state;
        }
        h.fenceValue = 0;
        (h.d3d = o->device)->AddRef();
        (h.queue = o->queue)->AddRef();
#ifdef FB_NR_AMD_TEST // lets a developer without an RX 9000 run it on another card, never ship it (build.sh test)
        nr::arch::manual_reader() = [](std::string* said) {
            if (said)
                *said = "FB_NR_AMD_TEST";
            return nr::arch::GpuArch::rdna4;
        };
#endif
        static std::once_flag once;
        std::call_once(once, [&] { UseMachineCode(h.root); });
        h.state = kFbNrAmdPreparing;
        SetText("waiting for the first frame");
        return h.state;
    }
    catch (const std::exception& e)
    {
        Fail(e.what());
    }
    return kFbNrAmdFailed;
}

FB_NR_AMD_EXPORT int __cdecl FbNrAmd_Run(const FbNrAmdFrame* f)
{
    try
    {
        return f && f->structSize == sizeof(FbNrAmdFrame) ? RunFrame(H(), *f) : kFbNrAmdFailed;
    }
    catch (const std::exception& e)
    {
        Fail(e.what());
    }
    return kFbNrAmdFailed;
}

FB_NR_AMD_EXPORT int __cdecl FbNrAmd_Status(char* text, int size)
{
    Host& h = H();
    if (text && size > 0)
    {
        std::lock_guard<std::mutex> guard(h.textLock);
        std::snprintf(text, static_cast<size_t>(size), "%s", h.text.c_str());
    }
    return h.state;
}

FB_NR_AMD_EXPORT void __cdecl FbNrAmd_Close(void)
{
    try
    {
        CloseHost(H());
    }
    catch (const std::exception& e)
    {
        nr::pe::log("[fb] close: %s", e.what());
    }
}

extern "C" BOOL WINAPI DllMain(HINSTANCE, DWORD reason, LPVOID reserved)
{
    if (reason == DLL_PROCESS_DETACH && reserved)
    {
                // The process ends. Other threads are gone and the drivers may be too, so don't free anything.
        nr::gpu::process_ending = true;
        bridge::Device::abandon_at_exit();
    }
    return TRUE;
}
