/*
    Nexus Studio native core: window, input and IME through SDL3, drawing through sokol_gfx.
    Windows renders with D3D11 (device and swapchain created here), Android and desktop
    Linux with GL (context from SDL).
*/
#include "nx_backend.h"
#include "nx_core.h"

#include <SDL3/SDL.h>
#define SDL_MAIN_HANDLED
#include <SDL3/SDL_main.h>
#include <string.h>

#if defined(SOKOL_D3D11)
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#define COBJMACROS
#include <windows.h>
#include <d3d11.h>
#include <dxgi.h>
#elif defined(__ANDROID__)
#include <GLES3/gl3.h>
#endif

#include "sokol_gfx.h"
#include "ui.glsl.h"
#include "mesh.glsl.h"
#include "blit.glsl.h"
#include <math.h>

#define NX_MAX_QUADS 16384
#define NX_MAX_TEXTURES 512
#define NX_MAX_MESHES 64
#define NX_MAX_FINGERS 10

typedef struct {
    sg_image image;
    sg_view view;
    int32_t width, height, format, mips;
    int64_t bytes;
} nx_texture;

typedef struct {
    sg_buffer vertices;
    sg_buffer indices;
    int index_count;
} nx_mesh;

static struct {
    bool ready;
    SDL_Window* window;
    int width, height;
    bool vsync;
    bool offscreen;  /* NX_INIT_OFFSCREEN: drawn into a texture of a fixed size, never presented */
    uint32_t wake_event;
    uint64_t t0;
#if defined(SOKOL_D3D11)
    ID3D11Device* device;
    ID3D11DeviceContext* context;
    IDXGISwapChain* swapchain;
    ID3D11Texture2D* color_tex;
    ID3D11RenderTargetView* rtv;
    ID3D11Texture2D* depth_tex;
    ID3D11DepthStencilView* dsv;
#else
    SDL_GLContext gl;
#endif
    sg_buffer quads;
    sg_pipeline ui_pipeline;
    sg_pipeline mesh_pipeline;
    sg_sampler sampler;
    /* linear colour space (nx_set_color_space): the frame is drawn in linear light into lin_color, colour
       textures are sRGB, and a last pass writes the frame to the screen encoded to sRGB */
    bool linear;
    sg_pixel_format lin_format;
    sg_image lin_color, lin_depth;
    sg_view lin_color_att, lin_depth_att, lin_color_tex;
    int lin_w, lin_h;
    sg_pipeline ui_pipeline_lin, mesh_pipeline_lin, blit_pipeline;
    sg_sampler blit_sampler;
    nx_texture textures[NX_MAX_TEXTURES];
    int texture_count;
    int texture_live;
    nx_mesh meshes[NX_MAX_MESHES];
    int mesh_count;
    SDL_FingerID fingers[NX_MAX_FINGERS];
    bool finger_down[NX_MAX_FINGERS];
    char capture_path[512];
    bool capture_wanted;
    unsigned char* capture_pixels;
    int capture_w, capture_h;  /* taken after the next frame is drawn, before it is presented */
} nx;

/* ------------------------------------------------------------------ logging */

static void nx_sokol_log(const char* tag, uint32_t level, uint32_t item, const char* message, uint32_t line,
                         const char* file, void* user) {
    (void)tag; (void)file; (void)user;
    SDL_LogPriority prio = level == 0 ? SDL_LOG_PRIORITY_CRITICAL : level == 1 ? SDL_LOG_PRIORITY_ERROR
                         : level == 2 ? SDL_LOG_PRIORITY_WARN : SDL_LOG_PRIORITY_INFO;
    SDL_LogMessage(SDL_LOG_CATEGORY_RENDER, prio, "sokol_gfx: %s (item %u, line %u)", message ? message : "", item, line);
}

void nx_log(const char* message) {
    SDL_Log("%s", message ? message : "");
}

/* ------------------------------------------------------------------ device glue */

#if defined(SOKOL_D3D11)
/* {6f15aaf2-d208-4e89-9ab4-489535d34f9c} */
static const IID nx_IID_ID3D11Texture2D = { 0x6f15aaf2, 0xd208, 0x4e89, { 0x9a, 0xb4, 0x48, 0x95, 0x35, 0xd3, 0x4f, 0x9c } };

static void nx_d3d11_release_views(void) {
    if (nx.rtv) { ID3D11RenderTargetView_Release(nx.rtv); nx.rtv = NULL; }
    if (nx.color_tex) { ID3D11Texture2D_Release(nx.color_tex); nx.color_tex = NULL; }
    if (nx.dsv) { ID3D11DepthStencilView_Release(nx.dsv); nx.dsv = NULL; }
    if (nx.depth_tex) { ID3D11Texture2D_Release(nx.depth_tex); nx.depth_tex = NULL; }
}

static bool nx_d3d11_create_views(void) {
    if (FAILED(IDXGISwapChain_GetBuffer(nx.swapchain, 0, &nx_IID_ID3D11Texture2D, (void**)&nx.color_tex))) return false;
    if (FAILED(ID3D11Device_CreateRenderTargetView(nx.device, (ID3D11Resource*)nx.color_tex, NULL, &nx.rtv))) return false;
    D3D11_TEXTURE2D_DESC ds = {
        .Width = (UINT)nx.width, .Height = (UINT)nx.height, .MipLevels = 1, .ArraySize = 1,
        .Format = DXGI_FORMAT_D24_UNORM_S8_UINT, .SampleDesc = { 1, 0 },
        .Usage = D3D11_USAGE_DEFAULT, .BindFlags = D3D11_BIND_DEPTH_STENCIL,
    };
    if (FAILED(ID3D11Device_CreateTexture2D(nx.device, &ds, NULL, &nx.depth_tex))) return false;
    if (FAILED(ID3D11Device_CreateDepthStencilView(nx.device, (ID3D11Resource*)nx.depth_tex, NULL, &nx.dsv))) return false;
    return true;
}

static bool nx_d3d11_create_offscreen(void) {
    UINT flags = D3D11_CREATE_DEVICE_SINGLETHREADED | D3D11_CREATE_DEVICE_BGRA_SUPPORT;
    D3D_FEATURE_LEVEL levels[] = { D3D_FEATURE_LEVEL_11_0 };
    D3D_FEATURE_LEVEL got;
    HRESULT hr = D3D11CreateDevice(NULL, D3D_DRIVER_TYPE_HARDWARE, NULL, flags, levels, 1, D3D11_SDK_VERSION, &nx.device, &got, &nx.context);
    if (FAILED(hr)) { SDL_Log("nx: D3D11CreateDevice failed 0x%08lx", (unsigned long)hr); return false; }
    D3D11_TEXTURE2D_DESC cd = {
        .Width = (UINT)nx.width, .Height = (UINT)nx.height, .MipLevels = 1, .ArraySize = 1,
        .Format = DXGI_FORMAT_B8G8R8A8_UNORM, .SampleDesc = { 1, 0 },
        .Usage = D3D11_USAGE_DEFAULT, .BindFlags = D3D11_BIND_RENDER_TARGET,
    };
    if (FAILED(ID3D11Device_CreateTexture2D(nx.device, &cd, NULL, &nx.color_tex))) return false;
    if (FAILED(ID3D11Device_CreateRenderTargetView(nx.device, (ID3D11Resource*)nx.color_tex, NULL, &nx.rtv))) return false;
    D3D11_TEXTURE2D_DESC ds = cd;
    ds.Format = DXGI_FORMAT_D24_UNORM_S8_UINT;
    ds.BindFlags = D3D11_BIND_DEPTH_STENCIL;
    if (FAILED(ID3D11Device_CreateTexture2D(nx.device, &ds, NULL, &nx.depth_tex))) return false;
    if (FAILED(ID3D11Device_CreateDepthStencilView(nx.device, (ID3D11Resource*)nx.depth_tex, NULL, &nx.dsv))) return false;
    return true;
}

static bool nx_device_init(void) {
    if (nx.offscreen) return nx_d3d11_create_offscreen();
    HWND hwnd = (HWND)SDL_GetPointerProperty(SDL_GetWindowProperties(nx.window), SDL_PROP_WINDOW_WIN32_HWND_POINTER, NULL);
    if (!hwnd) { SDL_Log("nx: no HWND"); return false; }
    DXGI_SWAP_CHAIN_DESC sd = {
        .BufferDesc = { .Width = (UINT)nx.width, .Height = (UINT)nx.height, .Format = DXGI_FORMAT_B8G8R8A8_UNORM },
        .SampleDesc = { 1, 0 },
        .BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT,
        .BufferCount = 2,
        .OutputWindow = hwnd,
        .Windowed = TRUE,
        .SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD,
    };
    UINT flags = D3D11_CREATE_DEVICE_SINGLETHREADED | D3D11_CREATE_DEVICE_BGRA_SUPPORT;
    D3D_FEATURE_LEVEL levels[] = { D3D_FEATURE_LEVEL_11_0 };
    D3D_FEATURE_LEVEL got;
    HRESULT hr = D3D11CreateDeviceAndSwapChain(NULL, D3D_DRIVER_TYPE_HARDWARE, NULL, flags, levels, 1, D3D11_SDK_VERSION,
                                               &sd, &nx.swapchain, &nx.device, &got, &nx.context);
    if (FAILED(hr)) { SDL_Log("nx: D3D11CreateDeviceAndSwapChain failed 0x%08lx", (unsigned long)hr); return false; }
    return nx_d3d11_create_views();
}

static void nx_device_resize(void) {
    if (nx.offscreen) return;
    nx_d3d11_release_views();
    IDXGISwapChain_ResizeBuffers(nx.swapchain, 2, (UINT)nx.width, (UINT)nx.height, DXGI_FORMAT_B8G8R8A8_UNORM, 0);
    nx_d3d11_create_views();
}

static sg_environment nx_environment(void) {
    return (sg_environment){
        .defaults = { .color_format = SG_PIXELFORMAT_BGRA8, .depth_format = SG_PIXELFORMAT_DEPTH_STENCIL, .sample_count = 1 },
        .d3d11 = { .device = nx.device, .device_context = nx.context },
    };
}

static sg_swapchain nx_swapchain(void) {
    return (sg_swapchain){
        .width = nx.width, .height = nx.height, .sample_count = 1,
        .color_format = SG_PIXELFORMAT_BGRA8, .depth_format = SG_PIXELFORMAT_DEPTH_STENCIL,
        .d3d11 = { .render_view = nx.rtv, .depth_stencil_view = nx.dsv },
    };
}

static void nx_present(void) {
    if (nx.offscreen) return;
    IDXGISwapChain_Present(nx.swapchain, nx.vsync ? 1 : 0, 0);
}

static void nx_device_shutdown(void) {
    nx_d3d11_release_views();
    if (nx.swapchain) IDXGISwapChain_Release(nx.swapchain);
    if (nx.context) ID3D11DeviceContext_Release(nx.context);
    if (nx.device) ID3D11Device_Release(nx.device);
    nx.swapchain = NULL; nx.context = NULL; nx.device = NULL;
}

/* the frame just drawn as RGBA rows, top row first (malloc'd; NULL on failure) */
static unsigned char* nx_read_pixels(int* out_w, int* out_h) {
    D3D11_TEXTURE2D_DESC desc;
    ID3D11Texture2D_GetDesc(nx.color_tex, &desc);
    desc.Usage = D3D11_USAGE_STAGING;
    desc.BindFlags = 0;
    desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    desc.MiscFlags = 0;
    ID3D11Texture2D* staging = NULL;
    if (FAILED(ID3D11Device_CreateTexture2D(nx.device, &desc, NULL, &staging))) return NULL;
    ID3D11DeviceContext_CopyResource(nx.context, (ID3D11Resource*)staging, (ID3D11Resource*)nx.color_tex);
    D3D11_MAPPED_SUBRESOURCE m;
    unsigned char* out = NULL;
    if (SUCCEEDED(ID3D11DeviceContext_Map(nx.context, (ID3D11Resource*)staging, 0, D3D11_MAP_READ, 0, &m))) {
        int w = (int)desc.Width, h = (int)desc.Height;
        out = (unsigned char*)SDL_malloc((size_t)w * (size_t)h * 4);
        if (out) {
            bool bgra = desc.Format == DXGI_FORMAT_B8G8R8A8_UNORM || desc.Format == DXGI_FORMAT_B8G8R8A8_UNORM_SRGB;
            for (int y = 0; y < h; y++) {
                const unsigned char* src = (const unsigned char*)m.pData + (size_t)y * m.RowPitch;
                unsigned char* dst = out + (size_t)y * (size_t)w * 4;
                for (int x = 0; x < w; x++) {
                    dst[x * 4 + 0] = src[x * 4 + (bgra ? 2 : 0)];
                    dst[x * 4 + 1] = src[x * 4 + 1];
                    dst[x * 4 + 2] = src[x * 4 + (bgra ? 0 : 2)];
                    dst[x * 4 + 3] = 255;
                }
            }
            *out_w = w;
            *out_h = h;
        }
        ID3D11DeviceContext_Unmap(nx.context, (ID3D11Resource*)staging, 0);
    }
    ID3D11Texture2D_Release(staging);
    return out;
}

static int nx_capture_impl(const char* path) {
    D3D11_TEXTURE2D_DESC desc;
    ID3D11Texture2D_GetDesc(nx.color_tex, &desc);
    desc.Usage = D3D11_USAGE_STAGING;
    desc.BindFlags = 0;
    desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    desc.MiscFlags = 0;
    ID3D11Texture2D* staging = NULL;
    if (FAILED(ID3D11Device_CreateTexture2D(nx.device, &desc, NULL, &staging))) return 1;
    ID3D11DeviceContext_CopyResource(nx.context, (ID3D11Resource*)staging, (ID3D11Resource*)nx.color_tex);
    D3D11_MAPPED_SUBRESOURCE m;
    int result = 1;
    if (SUCCEEDED(ID3D11DeviceContext_Map(nx.context, (ID3D11Resource*)staging, 0, D3D11_MAP_READ, 0, &m))) {
        SDL_Surface* s = SDL_CreateSurfaceFrom((int)desc.Width, (int)desc.Height, SDL_PIXELFORMAT_ARGB8888, m.pData, (int)m.RowPitch);
        if (s) {
            result = SDL_SaveBMP(s, path) ? 0 : 1;
            SDL_DestroySurface(s);
        }
        ID3D11DeviceContext_Unmap(nx.context, (ID3D11Resource*)staging, 0);
    }
    ID3D11Texture2D_Release(staging);
    return result;
}

#else /* GL */

static bool nx_device_init(void) {
    nx.gl = SDL_GL_CreateContext(nx.window);
    if (!nx.gl) { SDL_Log("nx: SDL_GL_CreateContext failed: %s", SDL_GetError()); return false; }
    SDL_GL_MakeCurrent(nx.window, nx.gl);
    SDL_GL_SetSwapInterval(nx.vsync ? 1 : 0);
    return true;
}

static void nx_device_resize(void) {}

static sg_environment nx_environment(void) {
    return (sg_environment){
        .defaults = { .color_format = SG_PIXELFORMAT_RGBA8, .depth_format = SG_PIXELFORMAT_DEPTH_STENCIL, .sample_count = 1 },
    };
}

static sg_swapchain nx_swapchain(void) {
    return (sg_swapchain){
        .width = nx.width, .height = nx.height, .sample_count = 1,
        .color_format = SG_PIXELFORMAT_RGBA8, .depth_format = SG_PIXELFORMAT_DEPTH_STENCIL,
        .gl = { .framebuffer = 0 },
    };
}

static void nx_present(void) {
    SDL_GL_SwapWindow(nx.window);
}

static void nx_device_shutdown(void) {
    if (nx.gl) SDL_GL_DestroyContext(nx.gl);
    nx.gl = NULL;
}

static unsigned char* nx_read_pixels(int* out_w, int* out_h) {
    int w = nx.width, h = nx.height;
    if (w <= 0 || h <= 0) return NULL;
    size_t row = (size_t)w * 4;
    unsigned char* out = (unsigned char*)SDL_malloc(row * (size_t)h);
    unsigned char* tmp = (unsigned char*)SDL_malloc(row);
    if (!out || !tmp) { SDL_free(out); SDL_free(tmp); return NULL; }
    glBindFramebuffer(GL_FRAMEBUFFER, 0);
    glPixelStorei(GL_PACK_ALIGNMENT, 1);
    glReadPixels(0, 0, w, h, GL_RGBA, GL_UNSIGNED_BYTE, out);
    for (int y = 0; y < h / 2; y++) { /* GL rows start at the bottom */
        unsigned char* a = out + (size_t)y * row;
        unsigned char* b = out + (size_t)(h - 1 - y) * row;
        memcpy(tmp, a, row); memcpy(a, b, row); memcpy(b, tmp, row);
    }
    SDL_free(tmp);
    *out_w = w;
    *out_h = h;
    return out;
}

static int nx_capture_impl(const char* path) {
    (void)path;
    return 1; /* BMP files: desktop only; nx_capture_request works everywhere */
}
#endif

/* ------------------------------------------------------------------ resources */

/* slots are reused after nx_texture_destroy; texture_count is the high-water mark (0 is the white pixel) */
static uint32_t nx_add_texture_fmt(int w, int h, const void* rgba, sg_pixel_format format) {
    uint32_t slot = 0;
    for (int i = 1; i < nx.texture_count; i++) {
        if (nx.textures[i].image.id == SG_INVALID_ID) { slot = (uint32_t)i; break; }
    }
    if (slot == 0 && nx.texture_count > 0) {
        if (nx.texture_count >= NX_MAX_TEXTURES) return 0;
        slot = (uint32_t)nx.texture_count;
    }
    sg_image img = sg_make_image(&(sg_image_desc){
        .width = w, .height = h, .pixel_format = format,
        .data = { .ptr = rgba, .size = (size_t)w * (size_t)h * 4 },
        .label = "nx-texture",
    });
    if (sg_query_image_state(img) != SG_RESOURCESTATE_VALID) return 0;
    sg_view view = sg_make_view(&(sg_view_desc){ .texture = { .image = img } });
    nx.textures[slot] = (nx_texture){ img, view, w, h, NX_TEXFMT_RGBA8, 1, (int64_t)w * h * 4 };
    if ((int)slot >= nx.texture_count) nx.texture_count = (int)slot + 1;
    nx.texture_live++;
    return slot;
}

static uint32_t nx_add_texture(int w, int h, const void* rgba) {
    return nx_add_texture_fmt(w, h, rgba, SG_PIXELFORMAT_RGBA8);
}

/* sRGB transfer: 8-bit code → linear light, and back */
static float nx_srgb_decode(float c) {
    return c <= 0.04045f ? c / 12.92f : powf((c + 0.055f) / 1.055f, 2.4f);
}

static unsigned char nx_srgb_encode(float c) {
    c = c <= 0.0f ? 0.0f : c >= 1.0f ? 1.0f : c;
    float e = c <= 0.0031308f ? c * 12.92f : 1.055f * powf(c, 1.0f / 2.4f) - 0.055f;
    return (unsigned char)(e * 255.0f + 0.5f);
}

void nx_texture_destroy(uint32_t id) {
    if (!nx.ready || id == 0 || id >= (uint32_t)nx.texture_count || nx.textures[id].image.id == SG_INVALID_ID) return;
    sg_destroy_view(nx.textures[id].view);
    sg_destroy_image(nx.textures[id].image);
    nx.textures[id] = (nx_texture){ 0 };
    nx.texture_live--;
}

int32_t nx_texture_live(void) {
    return nx.texture_live;
}

void nx_cursor(int32_t mode) {
    if (!nx.ready || !nx.window) return;
#ifndef __ANDROID__
    SDL_SetWindowRelativeMouseMode(nx.window, mode == NX_CURSOR_LOCKED);
    if (mode == NX_CURSOR_VISIBLE) SDL_ShowCursor(); else SDL_HideCursor();
#else
    (void)mode;
#endif
}

uint32_t nx_texture_create(int32_t width, int32_t height, const void* rgba) {
    if (!nx.ready || width <= 0 || height <= 0 || !rgba) return 0;
    return nx_add_texture(width, height, rgba);
}

unsigned char* nx_image_decode(const void* data, size_t size, int* w, int* h);
void nx_image_free(unsigned char* pixels);

uint32_t nx_texture_load(const void* data, size_t size, int32_t* width, int32_t* height) {
    return nx_texture_load_ex(data, size, width, height, 0);
}

/* ---- textures prepared by the build ---- */

#include "nx_astc.h"

static sg_pixel_format nx_texfmt_sg(int32_t format, bool srgb) {
    switch (format) {
    case NX_TEXFMT_RGBA8: return srgb ? SG_PIXELFORMAT_SRGB8A8 : SG_PIXELFORMAT_RGBA8;
    case NX_TEXFMT_BC1: return srgb ? SG_PIXELFORMAT_BC1_SRGBA : SG_PIXELFORMAT_BC1_RGBA;
    case NX_TEXFMT_BC3: return srgb ? SG_PIXELFORMAT_BC3_SRGBA : SG_PIXELFORMAT_BC3_RGBA;
    case NX_TEXFMT_BC7: return srgb ? SG_PIXELFORMAT_BC7_SRGBA : SG_PIXELFORMAT_BC7_RGBA;
    case NX_TEXFMT_ASTC_4x4: return srgb ? SG_PIXELFORMAT_ASTC_4x4_SRGBA : SG_PIXELFORMAT_ASTC_4x4_RGBA;
    case NX_TEXFMT_ASTC_5x5: return srgb ? SG_PIXELFORMAT_ASTC_5x5_SRGBA : SG_PIXELFORMAT_ASTC_5x5_RGBA;
    case NX_TEXFMT_ASTC_6x6: return srgb ? SG_PIXELFORMAT_ASTC_6x6_SRGBA : SG_PIXELFORMAT_ASTC_6x6_RGBA;
    case NX_TEXFMT_ASTC_8x8: return srgb ? SG_PIXELFORMAT_ASTC_8x8_SRGBA : SG_PIXELFORMAT_ASTC_8x8_RGBA;
    default: return SG_PIXELFORMAT_NONE;
    }
}

/* texels per block side (1 for RGBA8) and bytes per block; 0 for an unknown format */
static int nx_texfmt_block(int32_t format, int* dim) {
    switch (format) {
    case NX_TEXFMT_RGBA8: *dim = 1; return 4;
    case NX_TEXFMT_BC1: *dim = 4; return 8;
    case NX_TEXFMT_BC3:
    case NX_TEXFMT_BC7:
    case NX_TEXFMT_ASTC_4x4: *dim = 4; return 16;
    case NX_TEXFMT_ASTC_5x5: *dim = 5; return 16;
    case NX_TEXFMT_ASTC_6x6: *dim = 6; return 16;
    case NX_TEXFMT_ASTC_8x8: *dim = 8; return 16;
    default: return 0;
    }
}

static size_t nx_texfmt_level_size(int32_t format, int w, int h) {
    int dim = 1;
    int bytes = nx_texfmt_block(format, &dim);
    return (size_t)((w + dim - 1) / dim) * (size_t)((h + dim - 1) / dim) * (size_t)bytes;
}

int32_t nx_texture_format_supported(int32_t format) {
    if (!nx.ready) return 0;
    sg_pixel_format f = nx_texfmt_sg(format, nx.linear);
    if (f == SG_PIXELFORMAT_NONE) return 0;
    sg_pixelformat_info info = sg_query_pixelformat(f);
    return info.sample && info.filter;
}

static uint32_t nx_read_u32(const uint8_t* p) {
    return (uint32_t)p[0] | (uint32_t)p[1] << 8 | (uint32_t)p[2] << 16 | (uint32_t)p[3] << 24;
}

static uint32_t nx_texture_load_container(const uint8_t* d, size_t size, int32_t* width, int32_t* height) {
    if (size < 16 || d[4] != 1) {
        SDL_Log("nx: texture container: unknown version");
        return 0;
    }
    int32_t format = d[5];
    int flags = d[6];
    int mips = d[7];
    int w = (int)nx_read_u32(d + 8), h = (int)nx_read_u32(d + 12);
    int dim = 1;
    if (mips < 1 || mips > 16 || w <= 0 || h <= 0 || w > 16384 || h > 16384 || !nx_texfmt_block(format, &dim) ||
        size < 16 + (size_t)mips * 4) {
        SDL_Log("nx: texture container: bad header");
        return 0;
    }
    if ((flags & NX_TEXFLAG_PREMULTIPLIED_LINEAR) && !nx.linear) {
        SDL_Log("nx: a texture prepared for the linear colour space is used in the gamma one (rebuild the app)");
    } else if ((flags & NX_TEXFLAG_PREMULTIPLIED) && nx.linear) {
        SDL_Log("nx: a texture prepared for the gamma colour space is used in the linear one (rebuild the app)");
    }
    bool srgb = (flags & NX_TEXFLAG_COLOR) && nx.linear;
    /* the levels follow one another, largest first: sokol takes them as one block */
    const size_t first = 16 + (size_t)mips * 4;
    size_t at = first;
    int lw = w, lh = h;
    for (int i = 0; i < mips; i++) {
        size_t n = nx_read_u32(d + 16 + i * 4);
        if (n != nx_texfmt_level_size(format, lw, lh) || at + n > size) {
            SDL_Log("nx: texture container: bad level %d", i);
            return 0;
        }
        at += n;
        lw = lw > 1 ? lw / 2 : 1;
        lh = lh > 1 ? lh / 2 : 1;
    }
    sg_range data = { d + first, at - first };
    sg_pixel_format pf = nx_texfmt_sg(format, srgb);
    sg_pixelformat_info pfi = sg_query_pixelformat(pf);
    uint8_t* unpacked = NULL;
    int32_t uploaded = format;
    if (!(pfi.sample && pfi.filter)) {
        if (format < NX_TEXFMT_ASTC_4x4) {
            SDL_Log("nx: the device cannot sample texture format %d (the app was built for another platform)", format);
            return 0;
        }
        /* no ASTC on this device: unpack every level to RGBA8 (as the GPU would decode it) */
        static bool told = false;
        if (!told) {
            told = true;
            SDL_Log("nx: the GPU cannot sample ASTC textures: they are unpacked to RGBA8 (about 4-9x the memory)");
        }
        size_t total = 0;
        lw = w;
        lh = h;
        for (int i = 0; i < mips; i++) {
            total += (size_t)lw * lh * 4;
            lw = lw > 1 ? lw / 2 : 1;
            lh = lh > 1 ? lh / 2 : 1;
        }
        unpacked = (uint8_t*)SDL_malloc(total);
        if (!unpacked) return 0;
        size_t o = 0;
        const uint8_t* src = d + first;
        lw = w;
        lh = h;
        for (int i = 0; i < mips; i++) {
            nx_astc_decode(src, lw, lh, dim, dim, srgb, unpacked + o);
            src += nx_texfmt_level_size(format, lw, lh);
            o += (size_t)lw * lh * 4;
            lw = lw > 1 ? lw / 2 : 1;
            lh = lh > 1 ? lh / 2 : 1;
        }
        data = (sg_range){ unpacked, total };
        uploaded = NX_TEXFMT_RGBA8;
        pf = srgb ? SG_PIXELFORMAT_SRGB8A8 : SG_PIXELFORMAT_RGBA8;
    }
    uint32_t slot = 0;
    for (int i = 1; i < nx.texture_count; i++) {
        if (nx.textures[i].image.id == SG_INVALID_ID) { slot = (uint32_t)i; break; }
    }
    if (slot == 0) {
        if (nx.texture_count >= NX_MAX_TEXTURES) { SDL_free(unpacked); return 0; }
        slot = (uint32_t)nx.texture_count;
    }
    sg_image img = sg_make_image(&(sg_image_desc){
        .width = w, .height = h, .num_mipmaps = mips, .pixel_format = pf, .data = data, .label = "nx-texture",
    });
    SDL_free(unpacked);
    if (sg_query_image_state(img) != SG_RESOURCESTATE_VALID) return 0;
    sg_view view = sg_make_view(&(sg_view_desc){ .texture = { .image = img } });
    int64_t bytes = 0;
    lw = w;
    lh = h;
    for (int i = 0; i < mips; i++) {
        bytes += (int64_t)nx_texfmt_level_size(uploaded, lw, lh);
        lw = lw > 1 ? lw / 2 : 1;
        lh = lh > 1 ? lh / 2 : 1;
    }
    nx.textures[slot] = (nx_texture){ img, view, w, h, uploaded, mips, bytes };
    if ((int)slot >= nx.texture_count) nx.texture_count = (int)slot + 1;
    nx.texture_live++;
    if (width) *width = w;
    if (height) *height = h;
    return slot;
}

int32_t nx_texture_get_info(uint32_t id, nx_texture_info* info) {
    if (!nx.ready || !info || id >= (uint32_t)nx.texture_count || nx.textures[id].image.id == SG_INVALID_ID) return 0;
    const nx_texture* t = &nx.textures[id];
    *info = (nx_texture_info){ t->width, t->height, t->format, t->mips, t->bytes };
    return 1;
}

int32_t nx_texture_slots(void) {
    return nx.texture_count;
}

uint32_t nx_texture_load_ex(const void* data, size_t size, int32_t* width, int32_t* height, uint32_t flags) {
    if (!nx.ready) return 0;
    if (data && size >= 4 && memcmp(data, "NXTX", 4) == 0) {
        return nx_texture_load_container((const uint8_t*)data, size, width, height);
    }
    int w = 0, h = 0;
    unsigned char* px = nx_image_decode(data, size, &w, &h);
    if (!px) {
        SDL_Log("nx: image decode failed");
        return 0;
    }
    bool colour = !(flags & NX_TEXTURE_STRAIGHT);
    if (colour && nx.linear) {
        /* linear colour space: an sRGB texture, the sampler decodes it; premultiplied in linear light (then encoded
           back), so filtering and the blend both work in linear light */
        static float decode[256];
        if (decode[255] == 0.0f) {
            for (int i = 0; i < 256; i++) decode[i] = nx_srgb_decode((float)i / 255.0f);
        }
        for (size_t i = 0, n = (size_t)w * (size_t)h; i < n; i++) {
            unsigned char* p = px + i * 4;
            unsigned a = p[3];
            if (a == 255) continue;
            float f = (float)a / 255.0f;
            p[0] = nx_srgb_encode(decode[p[0]] * f);
            p[1] = nx_srgb_encode(decode[p[1]] * f);
            p[2] = nx_srgb_encode(decode[p[2]] * f);
        }
    } else if (colour) {
        /* premultiplied alpha: filtering at transparent edges stays clean and matches the UI blend */
        for (size_t i = 0, n = (size_t)w * (size_t)h; i < n; i++) {
            unsigned char* p = px + i * 4;
            unsigned a = p[3];
            p[0] = (unsigned char)((p[0] * a + 127) / 255);
            p[1] = (unsigned char)((p[1] * a + 127) / 255);
            p[2] = (unsigned char)((p[2] * a + 127) / 255);
        }
    }
    uint32_t t = nx_add_texture_fmt(w, h, px, colour && nx.linear ? SG_PIXELFORMAT_SRGB8A8 : SG_PIXELFORMAT_RGBA8);
    nx_image_free(px);
    if (width) *width = w;
    if (height) *height = h;
    return t;
}

uint32_t nx_mesh_create(const float* vertices, int32_t vertex_count, const uint16_t* indices, int32_t index_count) {
    if (!nx.ready || !vertices || !indices || vertex_count <= 0 || index_count <= 0) return 0;
    if (nx.mesh_count >= NX_MAX_MESHES) return 0;
    int slot = nx.mesh_count == 0 ? 1 : nx.mesh_count; /* handle 0 means failure */
    nx.meshes[slot] = (nx_mesh){
        .vertices = sg_make_buffer(&(sg_buffer_desc){
            .data = { .ptr = vertices, .size = (size_t)vertex_count * 6 * sizeof(float) }, .label = "nx-mesh-vb" }),
        .indices = sg_make_buffer(&(sg_buffer_desc){
            .usage = { .index_buffer = true },
            .data = { .ptr = indices, .size = (size_t)index_count * sizeof(uint16_t) }, .label = "nx-mesh-ib" }),
        .index_count = index_count,
    };
    nx.mesh_count = slot + 1;
    return (uint32_t)slot;
}

void* nx_load_file(const char* path, size_t* size) {
    if (!path) return NULL;
#if defined(__ANDROID__)
    /* relative paths are APK assets */
    return SDL_LoadFile(path, size);
#else
    char full[1024];
    const char* base = SDL_GetBasePath();
    SDL_snprintf(full, sizeof(full), "%s%s", base ? base : "", path);
    return SDL_LoadFile(full, size);
#endif
}

void nx_free(void* ptr) {
    SDL_free(ptr);
}

int32_t nx_data_dir(const char* org, const char* app, char* out, int32_t capacity) {
    if (!app || !out || capacity <= 0) return 0;
    char* path = SDL_GetPrefPath(org, app);
    if (!path) return 0;
    int32_t n = (int32_t)SDL_strlen(path);
    if (n >= capacity) n = 0;
    else SDL_memcpy(out, path, (size_t)n + 1);
    SDL_free(path);
    return n;
}

/* ------------------------------------------------------------------ lifecycle */

static void nx_update_size(void) {
    if (nx.offscreen) return;
    SDL_GetWindowSizeInPixels(nx.window, &nx.width, &nx.height);
    if (nx.width < 1) nx.width = 1;
    if (nx.height < 1) nx.height = 1;
}

/* ------------------------------------------------------------------ pipelines */

static sg_pipeline nx_make_ui_pipeline(sg_pixel_format color, sg_pixel_format depth, const char* label) {
    return sg_make_pipeline(&(sg_pipeline_desc){
        .shader = sg_make_shader(ui_shader_desc(sg_query_backend())),
        .layout = {
            .buffers[0] = { .stride = sizeof(nx_ui_quad), .step_func = SG_VERTEXSTEP_PER_INSTANCE },
            .attrs = {
                [ATTR_ui_rect] = { .format = SG_VERTEXFORMAT_FLOAT4, .offset = offsetof(nx_ui_quad, x) },
                [ATTR_ui_uv] = { .format = SG_VERTEXFORMAT_FLOAT4, .offset = offsetof(nx_ui_quad, u0) },
                [ATTR_ui_radii] = { .format = SG_VERTEXFORMAT_FLOAT4, .offset = offsetof(nx_ui_quad, radius) },
                [ATTR_ui_borders] = { .format = SG_VERTEXFORMAT_FLOAT4, .offset = offsetof(nx_ui_quad, border) },
                [ATTR_ui_xform] = { .format = SG_VERTEXFORMAT_FLOAT4, .offset = offsetof(nx_ui_quad, m00) },
                [ATTR_ui_params] = { .format = SG_VERTEXFORMAT_FLOAT4, .offset = offsetof(nx_ui_quad, tx) },
                [ATTR_ui_fill] = { .format = SG_VERTEXFORMAT_UBYTE4N, .offset = offsetof(nx_ui_quad, fill) },
                [ATTR_ui_col_l] = { .format = SG_VERTEXFORMAT_UBYTE4N, .offset = offsetof(nx_ui_quad, border_color) },
                [ATTR_ui_col_t] = { .format = SG_VERTEXFORMAT_UBYTE4N, .offset = offsetof(nx_ui_quad, border_color) + 4 },
                [ATTR_ui_col_r] = { .format = SG_VERTEXFORMAT_UBYTE4N, .offset = offsetof(nx_ui_quad, border_color) + 8 },
                [ATTR_ui_col_b] = { .format = SG_VERTEXFORMAT_UBYTE4N, .offset = offsetof(nx_ui_quad, border_color) + 12 },
                [ATTR_ui_extra] = { .format = SG_VERTEXFORMAT_FLOAT3, .offset = offsetof(nx_ui_quad, range_x) },
                [ATTR_ui_persp] = { .format = SG_VERTEXFORMAT_FLOAT2, .offset = offsetof(nx_ui_quad, persp_x) },
            },
        },
        .primitive_type = SG_PRIMITIVETYPE_TRIANGLE_STRIP,
        /* the shader outputs premultiplied alpha */
        .colors[0].blend = {
            .enabled = true,
            .src_factor_rgb = SG_BLENDFACTOR_ONE, .dst_factor_rgb = SG_BLENDFACTOR_ONE_MINUS_SRC_ALPHA,
            .src_factor_alpha = SG_BLENDFACTOR_ONE, .dst_factor_alpha = SG_BLENDFACTOR_ONE_MINUS_SRC_ALPHA,
        },
        .colors[0].pixel_format = color,
        .depth = { .pixel_format = depth, .compare = SG_COMPAREFUNC_ALWAYS, .write_enabled = false },
        .label = label,
    });
}

static sg_pipeline nx_make_mesh_pipeline(sg_pixel_format color, sg_pixel_format depth, const char* label) {
    return sg_make_pipeline(&(sg_pipeline_desc){
        .shader = sg_make_shader(mesh_shader_desc(sg_query_backend())),
        .layout = {
            .attrs = {
                [ATTR_mesh_pos] = { .format = SG_VERTEXFORMAT_FLOAT3 },
                [ATTR_mesh_normal] = { .format = SG_VERTEXFORMAT_FLOAT3 },
            },
        },
        .index_type = SG_INDEXTYPE_UINT16,
        .cull_mode = SG_CULLMODE_BACK,
        .face_winding = SG_FACEWINDING_CCW,
        .colors[0].pixel_format = color,
        .depth = { .pixel_format = depth, .compare = SG_COMPAREFUNC_LESS_EQUAL, .write_enabled = true },
        .label = label,
    });
}

int32_t nx_init(const nx_desc* desc) {
    if (nx.ready) return 0;
    nx.t0 = SDL_GetTicksNS();
    SDL_SetMainReady();
    if (desc && (desc->flags & NX_INIT_RUN_WHILE_PAUSED)) SDL_SetHint(SDL_HINT_ANDROID_BLOCK_ON_PAUSE, "0");
    if (!SDL_Init(SDL_INIT_VIDEO | SDL_INIT_EVENTS)) {
        SDL_Log("nx: SDL_Init failed: %s", SDL_GetError());
        return 1;
    }
    nx.vsync = desc ? desc->vsync != 0 : true;
    nx.wake_event = SDL_RegisterEvents(1);
    SDL_WindowFlags flags = SDL_WINDOW_RESIZABLE | SDL_WINDOW_HIGH_PIXEL_DENSITY;
#if !defined(SOKOL_D3D11)
    flags |= SDL_WINDOW_OPENGL;
#if defined(SOKOL_GLES3)
    SDL_GL_SetAttribute(SDL_GL_CONTEXT_PROFILE_MASK, SDL_GL_CONTEXT_PROFILE_ES);
    SDL_GL_SetAttribute(SDL_GL_CONTEXT_MAJOR_VERSION, 3);
    SDL_GL_SetAttribute(SDL_GL_CONTEXT_MINOR_VERSION, 0);
#else
    SDL_GL_SetAttribute(SDL_GL_CONTEXT_PROFILE_MASK, SDL_GL_CONTEXT_PROFILE_CORE);
    SDL_GL_SetAttribute(SDL_GL_CONTEXT_MAJOR_VERSION, 4);
    SDL_GL_SetAttribute(SDL_GL_CONTEXT_MINOR_VERSION, 1);
#endif
    SDL_GL_SetAttribute(SDL_GL_DEPTH_SIZE, 24);
    SDL_GL_SetAttribute(SDL_GL_STENCIL_SIZE, 8);
    SDL_GL_SetAttribute(SDL_GL_DOUBLEBUFFER, 1);
#endif
#if defined(__ANDROID__)
    flags |= SDL_WINDOW_FULLSCREEN;
#endif
    int w = desc && desc->width > 0 ? desc->width : 1280;
    int h = desc && desc->height > 0 ? desc->height : 720;
#if defined(SOKOL_D3D11)
    if (desc && (desc->flags & NX_INIT_OFFSCREEN)) {
        /* a hidden window for the event loop; drawing goes into a texture of exactly w x h pixels */
        nx.offscreen = true;
        nx.width = w;
        nx.height = h;
        flags = SDL_WINDOW_HIDDEN;
        w = h = 64;
    }
#endif
    nx.window = SDL_CreateWindow(desc && desc->title ? desc->title : "Nexus Studio", w, h, flags);
    if (!nx.window) {
        SDL_Log("nx: SDL_CreateWindow failed: %s", SDL_GetError());
        return 2;
    }
    nx_update_size();
    if (!nx_device_init()) return 3;

    sg_setup(&(sg_desc){
        .environment = nx_environment(),
        .logger = { .func = nx_sokol_log },
    });
    if (!sg_isvalid()) return 4;

    nx.quads = sg_make_buffer(&(sg_buffer_desc){
        .size = NX_MAX_QUADS * sizeof(nx_ui_quad),
        .usage = { .vertex_buffer = true, .write_transient = true },
        .label = "nx-quads",
    });
    nx.sampler = sg_make_sampler(&(sg_sampler_desc){
        .min_filter = SG_FILTER_LINEAR, .mag_filter = SG_FILTER_LINEAR, .mipmap_filter = SG_FILTER_LINEAR,
        .wrap_u = SG_WRAP_CLAMP_TO_EDGE, .wrap_v = SG_WRAP_CLAMP_TO_EDGE,
    });
    nx.ui_pipeline = nx_make_ui_pipeline(_SG_PIXELFORMAT_DEFAULT, _SG_PIXELFORMAT_DEFAULT, "nx-ui");
    nx.mesh_pipeline = nx_make_mesh_pipeline(_SG_PIXELFORMAT_DEFAULT, _SG_PIXELFORMAT_DEFAULT, "nx-mesh");

    /* texture 0: one white pixel, so untextured quads still have something bound */
    static const uint8_t white[4] = { 255, 255, 255, 255 };
    nx_add_texture(1, 1, white);
    nx.ready = true;
    return 0;
}

void nx_shutdown(void) {
    if (!nx.ready) return;
    sg_shutdown();
    nx_device_shutdown();
    SDL_DestroyWindow(nx.window);
    SDL_Quit();
    memset(&nx, 0, sizeof(nx));
}

double nx_time(void) {
    return (double)(SDL_GetTicksNS() - nx.t0) * 1e-9;
}

void nx_get_info(nx_info* info) {
    if (!info) return;
    memset(info, 0, sizeof(*info));
    if (!nx.ready) return;
    info->width = nx.width;
    info->height = nx.height;
    info->pixel_density = SDL_GetWindowPixelDensity(nx.window);
    info->ui_scale = SDL_GetWindowDisplayScale(nx.window);
    switch (sg_query_backend()) {
        case SG_BACKEND_D3D11: info->backend = NX_BACKEND_D3D11; break;
        case SG_BACKEND_GLES3: info->backend = NX_BACKEND_GLES3; break;
        case SG_BACKEND_GLCORE: info->backend = NX_BACKEND_GLCORE; break;
        default: info->backend = NX_BACKEND_UNKNOWN; break;
    }
    SDL_Rect safe;
    if (SDL_GetWindowSafeArea(nx.window, &safe)) {
        float d = info->pixel_density > 0 ? info->pixel_density : 1;
        info->safe_left = safe.x * d;
        info->safe_top = safe.y * d;
        info->safe_right = (float)nx.width - (safe.x + safe.w) * d;
        info->safe_bottom = (float)nx.height - (safe.y + safe.h) * d;
        if (info->safe_right < 0) info->safe_right = 0;
        if (info->safe_bottom < 0) info->safe_bottom = 0;
    }
}

/* ------------------------------------------------------------------ events */

static void nx_copy_text(char* dst, const char* src) {
    size_t n = src ? SDL_strlen(src) : 0;
    if (n > 31) {
        n = 31;
        while (n > 0 && ((unsigned char)src[n] & 0xC0) == 0x80) n--; /* do not cut a UTF-8 sequence */
    }
    if (n) memcpy(dst, src, n);
    dst[n] = 0;
}

/* Translates one SDL event; false for events the engine does not report. */
static bool nx_translate(const SDL_Event* ev, nx_event* o, float density) {
    const SDL_Event e = *ev;
    memset(o, 0, sizeof(*o));
    switch (e.type) {
        case SDL_EVENT_QUIT:
            o->type = NX_EV_QUIT;
            return true;
        case SDL_EVENT_WINDOW_SAFE_AREA_CHANGED:
        case SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED:
            nx_update_size();
            nx_device_resize();
            o->type = NX_EV_RESIZE;
            o->x = (float)nx.width;
            o->y = (float)nx.height;
            return true;
        case SDL_EVENT_WINDOW_EXPOSED:
        case SDL_EVENT_WINDOW_RESTORED:
        case SDL_EVENT_WINDOW_SHOWN:
            o->type = NX_EV_EXPOSED;
            return true;
        case SDL_EVENT_WINDOW_FOCUS_GAINED:
            o->type = NX_EV_FOCUS_GAINED;
            return true;
        case SDL_EVENT_WINDOW_FOCUS_LOST:
            o->type = NX_EV_FOCUS_LOST;
            return true;
        case SDL_EVENT_WINDOW_MOUSE_LEAVE:
            o->type = NX_EV_MOUSE_LEAVE;
            return true;
        case SDL_EVENT_MOUSE_MOTION:
            o->type = NX_EV_MOUSE_MOVE;
            o->mods = e.motion.which == SDL_TOUCH_MOUSEID ? NX_POINTER_TOUCH : 0;
            o->x = e.motion.x * density;
            o->y = e.motion.y * density;
            return true;
        case SDL_EVENT_MOUSE_BUTTON_DOWN:
        case SDL_EVENT_MOUSE_BUTTON_UP:
            o->type = e.type == SDL_EVENT_MOUSE_BUTTON_DOWN ? NX_EV_MOUSE_DOWN : NX_EV_MOUSE_UP;
            o->button = e.button.button;
            o->mods = e.button.which == SDL_TOUCH_MOUSEID ? NX_POINTER_TOUCH : 0;
            o->x = e.button.x * density;
            o->y = e.button.y * density;
            return true;
        case SDL_EVENT_FINGER_DOWN:
        case SDL_EVENT_FINGER_MOTION:
        case SDL_EVENT_FINGER_UP:
        case SDL_EVENT_FINGER_CANCELED: {
            /* fingers get small slots while they are down (SDL's ids are 64-bit and keep growing) */
            int slot = -1, empty = -1;
            for (int i = 0; i < NX_MAX_FINGERS; i++) {
                if (nx.fingers[i] == e.tfinger.fingerID && nx.finger_down[i]) { slot = i; break; }
                if (!nx.finger_down[i] && empty < 0) empty = i;
            }
            if (e.type == SDL_EVENT_FINGER_DOWN) {
                if (slot < 0) slot = empty;
                if (slot < 0) return false; /* more fingers than slots */
                nx.fingers[slot] = e.tfinger.fingerID;
                nx.finger_down[slot] = true;
                o->type = NX_EV_FINGER_DOWN;
            } else {
                if (slot < 0) return false;
                if (e.type == SDL_EVENT_FINGER_MOTION) {
                    o->type = NX_EV_FINGER_MOVE;
                } else {
                    nx.finger_down[slot] = false;
                    o->type = NX_EV_FINGER_UP;
                }
            }
            o->button = slot;
            o->mods = NX_POINTER_TOUCH;
            o->x = e.tfinger.x * (float)nx.width;
            o->y = e.tfinger.y * (float)nx.height;
            return true;
        }
        case SDL_EVENT_MOUSE_WHEEL:
            o->type = NX_EV_MOUSE_WHEEL;
            o->x = e.wheel.mouse_x * density;
            o->y = e.wheel.mouse_y * density;
            o->wheel_x = e.wheel.x;
            o->wheel_y = e.wheel.direction == SDL_MOUSEWHEEL_FLIPPED ? -e.wheel.y : e.wheel.y;
            return true;
        case SDL_EVENT_KEY_DOWN:
        case SDL_EVENT_KEY_UP:
            o->type = e.type == SDL_EVENT_KEY_DOWN ? NX_EV_KEY_DOWN : NX_EV_KEY_UP;
            o->key = (int32_t)e.key.key;
            o->mods = e.key.mod;
            o->button = e.key.repeat ? 1 : 0;
            return true;
        case SDL_EVENT_TEXT_INPUT:
            o->type = NX_EV_TEXT_INPUT;
            nx_copy_text(o->text, e.text.text);
            return true;
        case SDL_EVENT_TEXT_EDITING:
            o->type = NX_EV_TEXT_EDITING;
            nx_copy_text(o->text, e.edit.text);
            o->edit_start = e.edit.start;
            o->edit_length = e.edit.length;
            return true;
        case SDL_EVENT_DID_ENTER_BACKGROUND:
            o->type = NX_EV_SUSPEND;
            return true;
        case SDL_EVENT_WILL_ENTER_FOREGROUND:
            o->type = NX_EV_RESUME;
            return true;
        default:
            if (nx.wake_event != 0 && e.type == nx.wake_event) {
                o->type = NX_EV_WAKE;
                return true;
            }
            return false;
    }
}

/* Adds the events for one SDL event; committed text longer than an event holds is split at UTF-8 boundaries. */
static int32_t nx_emit(const SDL_Event* e, nx_event* events, int32_t count, int32_t max, float density) {
    if (e->type == SDL_EVENT_TEXT_INPUT && e->text.text && SDL_strlen(e->text.text) > 31) {
        const char* p = e->text.text;
        size_t left = SDL_strlen(p);
        while (left > 0 && count < max) {
            size_t n = left > 31 ? 31 : left;
            while (n < left && n > 0 && ((unsigned char)p[n] & 0xC0) == 0x80) n--;
            nx_event* o = &events[count++];
            memset(o, 0, sizeof(*o));
            o->type = NX_EV_TEXT_INPUT;
            memcpy(o->text, p, n);
            o->text[n] = 0;
            p += n;
            left -= n;
        }
        return count;
    }
    if (count < max && nx_translate(e, &events[count], density)) count++;
    return count;
}

static int32_t nx_drain(nx_event* events, int32_t count, int32_t max, float density) {
    SDL_Event e;
    /* leave room for a split text event */
    int32_t limit = max > 16 ? max - 8 : max;
    while (count < limit && SDL_PollEvent(&e)) {
        count = nx_emit(&e, events, count, max, density);
    }
    return count;
}

int32_t nx_poll(nx_event* events, int32_t max) {
    if (!nx.ready || !events || max <= 0) return 0;
    return nx_drain(events, 0, max, SDL_GetWindowPixelDensity(nx.window));
}

int32_t nx_wait(nx_event* events, int32_t max, int32_t timeout_ms) {
    if (!nx.ready || !events || max <= 0) return 0;
    float density = SDL_GetWindowPixelDensity(nx.window);
    int32_t count = 0;
    if (timeout_ms != 0) {
        SDL_Event e;
        if (SDL_WaitEventTimeout(&e, timeout_ms < 0 ? -1 : timeout_ms)) count = nx_emit(&e, events, 0, max, density);
    }
    return nx_drain(events, count, max, density);
}

void nx_wake(void) {
    if (nx.wake_event == 0) return;
    SDL_Event e;
    SDL_zero(e);
    e.type = nx.wake_event;
    SDL_PushEvent(&e);
}

void nx_set_vsync(int32_t vsync) {
    if (!nx.ready) return;
    nx.vsync = vsync != 0;
#if !defined(SOKOL_D3D11)
    SDL_GL_SetSwapInterval(nx.vsync ? 1 : 0);
#endif
}

void nx_set_window_mode(int32_t mode, int32_t width, int32_t height) {
#if defined(__ANDROID__)
    (void)mode; (void)width; (void)height;
#else
    if (!nx.ready || !nx.window) return;
    if (mode == NX_WINDOW_FULLSCREEN) {
        SDL_DisplayID display = SDL_GetDisplayForWindow(nx.window);
        const SDL_DisplayMode* desktop = SDL_GetDesktopDisplayMode(display);
        SDL_DisplayMode closest;
        if (desktop && SDL_GetClosestFullscreenDisplayMode(display, desktop->w, desktop->h, desktop->refresh_rate, true, &closest))
            SDL_SetWindowFullscreenMode(nx.window, &closest);
        SDL_SetWindowFullscreen(nx.window, true);
    } else if (mode == NX_WINDOW_BORDERLESS) {
        SDL_SetWindowFullscreenMode(nx.window, NULL); /* NULL = borderless over the desktop */
        SDL_SetWindowFullscreen(nx.window, true);
    } else {
        SDL_SetWindowFullscreen(nx.window, false);
        if (width > 0 && height > 0) SDL_SetWindowSize(nx.window, width, height);
    }
#endif
}

int32_t nx_clipboard_get(char* buffer, int32_t cap) {
    if (!nx.ready) return 0;
    char* text = SDL_GetClipboardText();
    if (!text) return 0;
    int32_t n = (int32_t)SDL_strlen(text);
    if (buffer && cap > 0) {
        int32_t copy = n < cap - 1 ? n : cap - 1;
        while (copy > 0 && copy < n && ((unsigned char)text[copy] & 0xC0) == 0x80) copy--;
        memcpy(buffer, text, (size_t)copy);
        buffer[copy] = 0;
    }
    SDL_free(text);
    return n;
}

void nx_clipboard_set(const char* utf8) {
    if (!nx.ready) return;
    SDL_SetClipboardText(utf8 ? utf8 : "");
}

void nx_text_input(int32_t enable, float x, float y, float w, float h) {
    if (!nx.ready) return;
    if (enable) {
        float density = SDL_GetWindowPixelDensity(nx.window);
        if (density <= 0) density = 1;
        SDL_Rect r = { (int)(x / density), (int)(y / density), (int)(w / density), (int)(h / density) };
        SDL_SetTextInputArea(nx.window, &r, 0);
        if (!SDL_TextInputActive(nx.window)) SDL_StartTextInput(nx.window);
    } else if (SDL_TextInputActive(nx.window)) {
        SDL_StopTextInput(nx.window);
    }
}

/* ------------------------------------------------------------------ colour space */

static void nx_linear_release_target(void) {
    if (nx.lin_color_att.id) sg_destroy_view(nx.lin_color_att);
    if (nx.lin_color_tex.id) sg_destroy_view(nx.lin_color_tex);
    if (nx.lin_depth_att.id) sg_destroy_view(nx.lin_depth_att);
    if (nx.lin_color.id) sg_destroy_image(nx.lin_color);
    if (nx.lin_depth.id) sg_destroy_image(nx.lin_depth);
    nx.lin_color = nx.lin_depth = (sg_image){ 0 };
    nx.lin_color_att = nx.lin_color_tex = nx.lin_depth_att = (sg_view){ 0 };
    nx.lin_w = nx.lin_h = 0;
}

/* the linear target at the size of the screen; made again when the size changes */
static bool nx_linear_target(void) {
    if (nx.lin_color.id && nx.lin_w == nx.width && nx.lin_h == nx.height) return true;
    nx_linear_release_target();
    if (nx.width <= 0 || nx.height <= 0) return false;
    nx.lin_color = sg_make_image(&(sg_image_desc){
        .usage = { .color_attachment = true }, .width = nx.width, .height = nx.height,
        .pixel_format = nx.lin_format, .label = "nx-linear-color",
    });
    nx.lin_depth = sg_make_image(&(sg_image_desc){
        .usage = { .depth_stencil_attachment = true }, .width = nx.width, .height = nx.height,
        .pixel_format = SG_PIXELFORMAT_DEPTH_STENCIL, .label = "nx-linear-depth",
    });
    nx.lin_color_att = sg_make_view(&(sg_view_desc){ .color_attachment = { .image = nx.lin_color } });
    nx.lin_color_tex = sg_make_view(&(sg_view_desc){ .texture = { .image = nx.lin_color } });
    nx.lin_depth_att = sg_make_view(&(sg_view_desc){ .depth_stencil_attachment = { .image = nx.lin_depth } });
    nx.lin_w = nx.width;
    nx.lin_h = nx.height;
    return sg_query_image_state(nx.lin_color) == SG_RESOURCESTATE_VALID && sg_query_image_state(nx.lin_depth) == SG_RESOURCESTATE_VALID;
}

static bool nx_can_draw_into(sg_pixel_format f) {
    sg_pixelformat_info i = sg_query_pixelformat(f);
    return i.render && i.blend && i.sample;
}

int32_t nx_set_color_space(int32_t space) {
    if (!nx.ready) return 1;
    if (space != NX_COLOR_SPACE_LINEAR) {
        nx.linear = false;
        nx_linear_release_target();
        return 0;
    }
    if (nx.linear) return 0;
    if (!nx.lin_format) {
        /* 8-bit sRGB keeps the bandwidth of an ordinary target; a float one where sRGB targets do not blend */
        nx.lin_format = nx_can_draw_into(SG_PIXELFORMAT_SRGB8A8) ? SG_PIXELFORMAT_SRGB8A8
                      : nx_can_draw_into(SG_PIXELFORMAT_RGBA16F) ? SG_PIXELFORMAT_RGBA16F : SG_PIXELFORMAT_NONE;
        if (nx.lin_format == SG_PIXELFORMAT_NONE || !sg_query_pixelformat(SG_PIXELFORMAT_SRGB8A8).filter) {
            SDL_Log("nx: no render target for the linear colour space on this device; drawing in gamma");
            nx.lin_format = SG_PIXELFORMAT_NONE;
            return 2;
        }
        nx.ui_pipeline_lin = nx_make_ui_pipeline(nx.lin_format, SG_PIXELFORMAT_DEPTH_STENCIL, "nx-ui-linear");
        nx.mesh_pipeline_lin = nx_make_mesh_pipeline(nx.lin_format, SG_PIXELFORMAT_DEPTH_STENCIL, "nx-mesh-linear");
        nx.blit_pipeline = sg_make_pipeline(&(sg_pipeline_desc){
            .shader = sg_make_shader(blit_shader_desc(sg_query_backend())),
            .depth = { .compare = SG_COMPAREFUNC_ALWAYS, .write_enabled = false },
            .label = "nx-blit",
        });
        nx.blit_sampler = sg_make_sampler(&(sg_sampler_desc){
            .min_filter = SG_FILTER_NEAREST, .mag_filter = SG_FILTER_NEAREST,
            .wrap_u = SG_WRAP_CLAMP_TO_EDGE, .wrap_v = SG_WRAP_CLAMP_TO_EDGE,
        });
    } else if (nx.lin_format == SG_PIXELFORMAT_NONE) {
        return 2;
    }
    nx.linear = true;
    return 0;
}

/* ------------------------------------------------------------------ frame */

void nx_frame(const nx_frame_desc* f) {
    if (!nx.ready || !f) return;
    int quad_count = f->quad_count < 0 ? 0 : f->quad_count > NX_MAX_QUADS ? NX_MAX_QUADS : f->quad_count;
    if (quad_count > 0 && f->quads && f->batches && f->batch_count > 0) {
        sg_write_buffer_transient(&(sg_write_buffer_desc){
            .src = { .data = { .ptr = f->quads, .size = (size_t)quad_count * sizeof(nx_ui_quad) } },
            .dst = { .buffer = nx.quads },
        });
    } else {
        quad_count = 0;
    }

    bool linear = nx.linear && nx_linear_target();
    sg_color clear = { f->clear[0], f->clear[1], f->clear[2], f->clear[3] };
    if (linear) {
        clear.r = nx_srgb_decode(clear.r);
        clear.g = nx_srgb_decode(clear.g);
        clear.b = nx_srgb_decode(clear.b);
    }
    sg_pass_action action = {
        .colors[0] = { .load_action = SG_LOADACTION_CLEAR, .clear_value = clear },
        .depth = { .load_action = SG_LOADACTION_CLEAR, .clear_value = 1.0f },
    };
    if (linear) {
        sg_begin_pass(&(sg_pass){
            .action = action,
            .attachments = { .colors[0] = nx.lin_color_att, .depth_stencil = nx.lin_depth_att },
        });
    } else {
        sg_begin_pass(&(sg_pass){ .action = action, .swapchain = nx_swapchain() });
    }

    if (f->mesh_count > 0 && f->meshes) {
        sg_apply_pipeline(linear ? nx.mesh_pipeline_lin : nx.mesh_pipeline);
        for (int i = 0; i < f->mesh_count; i++) {
            const nx_mesh_draw* d = &f->meshes[i];
            if (d->mesh == 0 || (int)d->mesh >= nx.mesh_count) continue;
            const nx_mesh* m = &nx.meshes[d->mesh];
            sg_apply_bindings(&(sg_bindings){ .vertex_buffers[0] = m->vertices, .index_buffer = m->indices });
            mesh_params_t p;
            memcpy(p.mvp, d->mvp, sizeof(p.mvp));
            memcpy(p.model, d->model, sizeof(p.model));
            memcpy(p.color, d->color, sizeof(p.color));
            if (linear) {
                for (int c = 0; c < 3; c++) p.color[c] = nx_srgb_decode(p.color[c]);
            }
            memcpy(p.light, d->light, sizeof(p.light));
            sg_apply_uniforms(UB_mesh_params, &SG_RANGE(p));
            sg_draw(0, m->index_count, 1);
        }
    }

    if (quad_count > 0) {
        sg_apply_pipeline(linear ? nx.ui_pipeline_lin : nx.ui_pipeline);
        ui_params_t u = { .screen = { (float)nx.width, (float)nx.height, linear ? 1.0f : 0.0f, 0.0f } };
        sg_apply_uniforms(UB_ui_params, &SG_RANGE(u));
        bool clipped = false;
        for (int b = 0; b < f->batch_count; b++) {
            const nx_ui_batch* batch = &f->batches[b];
            int first = batch->first < 0 ? 0 : batch->first;
            int count = batch->count;
            if (first >= quad_count || count <= 0) continue;
            if (first + count > quad_count) count = quad_count - first;
            uint32_t t = batch->texture < (uint32_t)nx.texture_count && nx.textures[batch->texture].image.id != SG_INVALID_ID ? batch->texture : 0;
            /* the batch starts at its first quad through the buffer offset: base instances are not portable to GLES3 */
            sg_apply_bindings(&(sg_bindings){
                .vertex_buffers[0] = nx.quads,
                .vertex_buffer_offsets[0] = first * (int)sizeof(nx_ui_quad),
                .views[VIEW_atlas] = nx.textures[t].view,
                .samplers[SMP_smp] = nx.sampler,
            });
            if (batch->clip_w >= 0) {
                sg_apply_scissor_rect(batch->clip_x, batch->clip_y, batch->clip_w, batch->clip_h, true);
                clipped = true;
            } else if (clipped) {
                sg_apply_scissor_rect(0, 0, nx.width, nx.height, true);
                clipped = false;
            }
            sg_draw(0, 4, count);
        }
    }

    sg_end_pass();
    if (linear) {
        /* the frame in linear light → the screen, encoded to sRGB */
        sg_begin_pass(&(sg_pass){
            .action = { .colors[0] = { .load_action = SG_LOADACTION_DONTCARE },
                        .depth = { .load_action = SG_LOADACTION_DONTCARE } },
            .swapchain = nx_swapchain(),
        });
        sg_apply_pipeline(nx.blit_pipeline);
        sg_apply_bindings(&(sg_bindings){ .views[VIEW_src] = nx.lin_color_tex, .samplers[SMP_blit_smp] = nx.blit_sampler });
        sg_draw(0, 3, 1);
        sg_end_pass();
    }
    sg_commit();
    if (nx.capture_wanted) {
        nx.capture_wanted = false;
        SDL_free(nx.capture_pixels);
        nx.capture_pixels = nx_read_pixels(&nx.capture_w, &nx.capture_h);
    }
    if (nx.capture_path[0]) {
        if (nx_capture_impl(nx.capture_path) != 0) SDL_Log("nx: capture to %s failed", nx.capture_path);
        nx.capture_path[0] = 0;
    }
    nx_present();
}

void nx_capture_request(void) {
    if (nx.ready) nx.capture_wanted = true;
}

void* nx_capture_take(int32_t* width, int32_t* height) {
    void* p = nx.capture_pixels;
    if (p) {
        if (width) *width = nx.capture_w;
        if (height) *height = nx.capture_h;
    }
    nx.capture_pixels = NULL;
    return p;
}

int32_t nx_capture(const char* path) {
    if (!nx.ready || !path || SDL_strlen(path) >= sizeof(nx.capture_path)) return 1;
    SDL_strlcpy(nx.capture_path, path, sizeof(nx.capture_path));
    return 0;
}
