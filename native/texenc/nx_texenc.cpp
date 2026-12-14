/* nx_texenc: the texture import step of the build (host only, never shipped in an app). Decodes source images, resizes
   them, makes mipmaps, premultiplies alpha and compresses to the GPU formats of each platform:
   BC1 / BC3 / BC7 (rgbcx and bc7enc, Rich Geldreich, MIT or public domain), ASTC (nx_astc_enc.c, a port of the Intel
   ISPC Texture Compressor, MIT). Resizing: stb_image_resize2 (MIT or public domain). Decoding: stb_image. */
#include "nx_texenc.h"

#include <math.h>
#include <stdlib.h>
#include <string.h>

#include <mutex>

#if defined(_MSC_VER)
#pragma warning(push, 0)
#endif
#define STB_IMAGE_IMPLEMENTATION
#define STBI_NO_STDIO
#include "stb_image.h"
#define STB_IMAGE_RESIZE_IMPLEMENTATION
#include "stb_image_resize2.h"
#define RGBCX_IMPLEMENTATION
#include "rgbcx.h"
#include "bc7decomp.h"
#if defined(_MSC_VER)
#pragma warning(pop)
#endif

extern "C" {
#include "bc7enc.h"
#include "nx_astc.h"
#include "nx_astc_enc.h"
}

/* changes whenever any output for the same input and settings changes (part of the build cache key) */
#define NX_TE_VERSION 1

static std::once_flag init_once;

static void init_encoders() {
    std::call_once(init_once, [] {
        rgbcx::init(rgbcx::bc1_approx_mode::cBC1Ideal);
        bc7enc_compress_block_init();
    });
}

NX_TE_API int32_t nx_te_version(void) { return NX_TE_VERSION; }

NX_TE_API uint8_t* nx_te_load(const void* data, size_t size, int32_t* width, int32_t* height) {
    if (!data || size == 0 || size > 0x7fffffff) return nullptr;
    int w = 0, h = 0, c = 0;
    uint8_t* px = stbi_load_from_memory((const stbi_uc*)data, (int)size, &w, &h, &c, 4);
    if (!px) return nullptr;
    *width = w;
    *height = h;
    return px;
}

NX_TE_API uint8_t* nx_te_alloc(size_t size) { return (uint8_t*)malloc(size ? size : 1); }

NX_TE_API void nx_te_free(void* p) { free(p); }

NX_TE_API int32_t nx_te_has_alpha(const uint8_t* px, int32_t width, int32_t height) {
    for (size_t i = 0, n = (size_t)width * (size_t)height; i < n; i++)
        if (px[i * 4 + 3] != 255) return 1;
    return 0;
}

/* ---- resizing ---- */

static float kaiser_bessel0(float x) {
    /* modified Bessel function of the first kind, order 0 (series) */
    float sum = 1, term = 1, y = x * x / 4;
    for (int k = 1; k < 32; k++) {
        term *= y / (float)(k * k);
        sum += term;
        if (term < sum * 1e-7f) break;
    }
    return sum;
}

/* Kaiser-windowed sinc over 3 filter pixels, alpha 4 (the "Kaiser" mip filter) */
static stbir_real kaiser_kernel(stbir_real x, stbir_real scale, void* user) {
    (void)scale;
    (void)user;
    const double support = 3.0, alpha = 4.0, pi = 3.14159265358979323846;
    double ax = fabs((double)x);
    if (ax >= support) return 0;
    double sinc = ax < 1e-9 ? 1.0 : sin(pi * x) / (pi * x);
    double t = x / support;
    return (stbir_real)(sinc * kaiser_bessel0((float)(alpha * sqrt(1 - t * t))) / kaiser_bessel0((float)alpha));
}

static stbir_real kaiser_support(stbir_real scale, void* user) {
    (void)scale;
    (void)user;
    return 3.0;
}

NX_TE_API uint8_t* nx_te_resize(const uint8_t* src, int32_t width, int32_t height, int32_t out_width, int32_t out_height,
                                int32_t filter, int32_t srgb) {
    if (!src || width <= 0 || height <= 0 || out_width <= 0 || out_height <= 0) return nullptr;
    uint8_t* dst = (uint8_t*)malloc((size_t)out_width * (size_t)out_height * 4);
    if (!dst) return nullptr;
    STBIR_RESIZE r;
    /* straight alpha in: colour is weighted by alpha while filtering, so transparent texels never bleed */
    stbir_resize_init(&r, src, width, height, 0, dst, out_width, out_height, 0, STBIR_RGBA,
                      srgb ? STBIR_TYPE_UINT8_SRGB : STBIR_TYPE_UINT8);
    stbir_set_edgemodes(&r, STBIR_EDGE_CLAMP, STBIR_EDGE_CLAMP);
    switch (filter) {
    case NX_TE_FILTER_BILINEAR: stbir_set_filters(&r, STBIR_FILTER_TRIANGLE, STBIR_FILTER_TRIANGLE); break;
    case NX_TE_FILTER_BOX: stbir_set_filters(&r, STBIR_FILTER_BOX, STBIR_FILTER_BOX); break;
    case NX_TE_FILTER_KAISER:
        stbir_set_filter_callbacks_new(&r, kaiser_kernel, kaiser_support, 0, kaiser_kernel, kaiser_support, 0);
        break;
    default: stbir_set_filters(&r, STBIR_FILTER_MITCHELL, STBIR_FILTER_MITCHELL); break;
    }
    if (!stbir_resize_extended(&r)) {
        free(dst);
        return nullptr;
    }
    return dst;
}

/* ---- alpha ---- */

static float srgb_decode(float c) { return c <= 0.04045f ? c / 12.92f : powf((c + 0.055f) / 1.055f, 2.4f); }

static uint8_t srgb_encode(float c) {
    c = c <= 0.0f ? 0.0f : c >= 1.0f ? 1.0f : c;
    float e = c <= 0.0031308f ? c * 12.92f : 1.055f * powf(c, 1.0f / 2.4f) - 0.055f;
    return (uint8_t)(e * 255.0f + 0.5f);
}

NX_TE_API void nx_te_premultiply(uint8_t* px, int32_t width, int32_t height, int32_t linear) {
    static float decode[256];
    static std::once_flag table;
    std::call_once(table, [] {
        for (int i = 0; i < 256; i++) decode[i] = srgb_decode((float)i / 255.0f);
    });
    for (size_t i = 0, n = (size_t)width * (size_t)height; i < n; i++) {
        uint8_t* p = px + i * 4;
        unsigned a = p[3];
        if (a == 255) continue;
        if (linear) {
            /* as the runtime does for PNGs in the linear colour space: in linear light, stored sRGB-encoded */
            float f = (float)a / 255.0f;
            p[0] = srgb_encode(decode[p[0]] * f);
            p[1] = srgb_encode(decode[p[1]] * f);
            p[2] = srgb_encode(decode[p[2]] * f);
        } else {
            p[0] = (uint8_t)((p[0] * a + 127) / 255);
            p[1] = (uint8_t)((p[1] * a + 127) / 255);
            p[2] = (uint8_t)((p[2] * a + 127) / 255);
        }
    }
}

/* fully transparent texels take the colour of the nearest visible ones (rings outward), so filtering and block
   compression of a straight-alpha texture do not drag dark fringes in from colour nobody sees */
NX_TE_API void nx_te_dilate(uint8_t* px, int32_t width, int32_t height) {
    size_t n = (size_t)width * (size_t)height;
    uint8_t* done = (uint8_t*)malloc(n);
    uint8_t* next = (uint8_t*)malloc(n * 4);
    if (!done || !next) {
        free(done);
        free(next);
        return;
    }
    size_t left = 0;
    for (size_t i = 0; i < n; i++) {
        done[i] = px[i * 4 + 3] != 0;
        if (!done[i]) left++;
    }
    if (left == n) {
        for (size_t i = 0; i < n; i++) px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = 0;
        free(done);
        free(next);
        return;
    }
    for (int pass = 0; left > 0 && pass < 4096; pass++) {
        memcpy(next, px, n * 4);
        size_t filled = 0;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) {
                size_t i = (size_t)y * width + x;
                if (done[i]) continue;
                int r = 0, g = 0, b = 0, c = 0;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++) {
                        int nx = x + dx, ny = y + dy;
                        if ((dx | dy) == 0 || nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                        size_t j = (size_t)ny * width + nx;
                        if (done[j] != 1) continue;
                        r += px[j * 4];
                        g += px[j * 4 + 1];
                        b += px[j * 4 + 2];
                        c++;
                    }
                if (c == 0) continue;
                next[i * 4] = (uint8_t)(r / c);
                next[i * 4 + 1] = (uint8_t)(g / c);
                next[i * 4 + 2] = (uint8_t)(b / c);
                done[i] = 2;
                filled++;
            }
        memcpy(px, next, n * 4);
        for (size_t i = 0; i < n; i++)
            if (done[i] == 2) done[i] = 1;
        left -= filled;
        if (filled == 0) break;
    }
    free(done);
    free(next);
}

/* ---- block formats ---- */

NX_TE_API int32_t nx_te_block(int32_t format, int32_t* block_width, int32_t* block_height) {
    int w = 4, h = 4, bytes;
    switch (format) {
    case NX_TE_RGBA8: w = h = 1; bytes = 4; break;
    case NX_TE_BC1: bytes = 8; break;
    case NX_TE_BC3:
    case NX_TE_BC7:
    case NX_TE_ASTC_4x4: bytes = 16; break;
    case NX_TE_ASTC_5x5: w = h = 5; bytes = 16; break;
    case NX_TE_ASTC_6x6: w = h = 6; bytes = 16; break;
    case NX_TE_ASTC_8x8: w = h = 8; bytes = 16; break;
    default: return 0;
    }
    if (block_width) *block_width = w;
    if (block_height) *block_height = h;
    return bytes;
}

NX_TE_API size_t nx_te_level_size(int32_t format, int32_t width, int32_t height) {
    int bw, bh;
    int bytes = nx_te_block(format, &bw, &bh);
    if (!bytes) return 0;
    return (size_t)((width + bw - 1) / bw) * (size_t)((height + bh - 1) / bh) * (size_t)bytes;
}

/* the texels of one block, edges repeated past the image */
static void gather(const uint8_t* px, int width, int height, int x0, int y0, int bw, int bh, uint8_t* out) {
    for (int y = 0; y < bh; y++) {
        int sy = y0 + y < height ? y0 + y : height - 1;
        for (int x = 0; x < bw; x++) {
            int sx = x0 + x < width ? x0 + x : width - 1;
            memcpy(out + (y * bw + x) * 4, px + ((size_t)sy * width + sx) * 4, 4);
        }
    }
}

NX_TE_API int32_t nx_te_encode_rows(int32_t format, const uint8_t* px, int32_t width, int32_t height, int32_t effort,
                                    int32_t alpha, int32_t perceptual, int32_t row0, int32_t row1, uint8_t* out) {
    int bw, bh;
    int bytes = nx_te_block(format, &bw, &bh);
    if (!bytes || !px || !out || width <= 0 || height <= 0) return 0;
    int bx = (width + bw - 1) / bw, by = (height + bh - 1) / bh;
    if (row0 < 0) row0 = 0;
    if (row1 > by) row1 = by;
    if (effort < 0) effort = 0;
    if (effort > 2) effort = 2;
    if (format == NX_TE_RGBA8) {
        memcpy(out + (size_t)row0 * width * 4, px + (size_t)row0 * width * 4, (size_t)(row1 - row0) * width * 4);
        return 1;
    }
    init_encoders();
    bc7enc_compress_block_params bc7;
    if (format == NX_TE_BC7) {
        bc7enc_compress_block_params_init(&bc7);
        if (!perceptual) bc7enc_compress_block_params_init_linear_weights(&bc7);
        static const uint32_t uber[3] = { 0, 1, 4 };
        bc7.m_uber_level = uber[effort];
        bc7.m_max_partitions_mode = effort == 0 ? 16 : BC7ENC_MAX_PARTITIONS1;
    }
    static const uint32_t bc1_level[3] = { 5, 10, 18 };
    static const int astc_skip[3] = { 4, 16, 64 };
    uint8_t block[8 * 8 * 4];
    for (int j = row0; j < row1; j++)
        for (int i = 0; i < bx; i++) {
            gather(px, width, height, i * bw, j * bh, bw, bh, block);
            uint8_t* dst = out + ((size_t)j * bx + i) * bytes;
            switch (format) {
            case NX_TE_BC1:
                rgbcx::encode_bc1(bc1_level[effort], dst, block, false, false);
                break;
            case NX_TE_BC3:
                rgbcx::encode_bc3(bc1_level[effort], dst, block);
                break;
            case NX_TE_BC7:
                bc7enc_compress_block(dst, block, &bc7);
                break;
            default:
                nx_astc_encode_block(block, bw * 4, bw, bh, alpha ? 4 : 3, astc_skip[effort], 2, dst);
                break;
            }
        }
    return 1;
}

NX_TE_API int32_t nx_te_decode_astc(const uint8_t* blocks, int32_t width, int32_t height, int32_t block_width,
                                    int32_t block_height, int32_t srgb, uint8_t* out) {
    return nx_astc_decode(blocks, width, height, block_width, block_height, srgb, out);
}

NX_TE_API int32_t nx_te_decode(int32_t format, const uint8_t* blocks, int32_t width, int32_t height, int32_t srgb,
                               uint8_t* out) {
    int bw, bh;
    int bytes = nx_te_block(format, &bw, &bh);
    if (!bytes || !blocks || !out) return 0;
    if (format == NX_TE_RGBA8) {
        memcpy(out, blocks, (size_t)width * height * 4);
        return 1;
    }
    if (format >= NX_TE_ASTC_4x4) return nx_astc_decode(blocks, width, height, bw, bh, srgb, out);
    init_encoders();
    int bx = (width + 3) / 4, by = (height + 3) / 4;
    uint8_t px[16 * 4];
    for (int j = 0; j < by; j++)
        for (int i = 0; i < bx; i++) {
            const uint8_t* b = blocks + ((size_t)j * bx + i) * bytes;
            if (format == NX_TE_BC1) rgbcx::unpack_bc1(b, px);
            else if (format == NX_TE_BC3) rgbcx::unpack_bc3(b, px);
            else bc7decomp::unpack_bc7(b, (bc7decomp::color_rgba*)px);
            for (int y = 0; y < 4 && j * 4 + y < height; y++)
                for (int x = 0; x < 4 && i * 4 + x < width; x++)
                    memcpy(out + ((size_t)(j * 4 + y) * width + (size_t)(i * 4 + x)) * 4, px + (y * 4 + x) * 4, 4);
        }
    return 1;
}
