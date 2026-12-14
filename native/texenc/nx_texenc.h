#ifndef NX_TEXENC_H
#define NX_TEXENC_H
/* The texture import step of the build: a host library called by the build tool (see nx_texenc.cpp). Pixels are RGBA8,
   rows top to bottom, no padding. Buffers returned by nx_te_load / nx_te_resize / nx_te_alloc are freed with
   nx_te_free. */
#include <stddef.h>
#include <stdint.h>

#if defined(_WIN32)
#define NX_TE_EXPORT __declspec(dllexport)
#else
#define NX_TE_EXPORT __attribute__((visibility("default")))
#endif
#ifdef __cplusplus
#define NX_TE_API extern "C" NX_TE_EXPORT
#else
#define NX_TE_API NX_TE_EXPORT
#endif

/* formats: the same numbers as the texture container the runtime reads (nx_core.h, NX_TEXFMT_*) */
#define NX_TE_RGBA8 1
#define NX_TE_BC1 2
#define NX_TE_BC3 3
#define NX_TE_BC7 4
#define NX_TE_ASTC_4x4 16
#define NX_TE_ASTC_5x5 17
#define NX_TE_ASTC_6x6 18
#define NX_TE_ASTC_8x8 19

/* resize filters */
#define NX_TE_FILTER_MITCHELL 0
#define NX_TE_FILTER_BILINEAR 1
#define NX_TE_FILTER_BOX 2
#define NX_TE_FILTER_KAISER 3

/* changes when any output changes for the same input (a build cache key) */
NX_TE_API int32_t nx_te_version(void);
/* PNG/JPEG/TGA/BMP/PSD/GIF bytes to straight-alpha RGBA8, NULL on failure */
NX_TE_API uint8_t* nx_te_load(const void* data, size_t size, int32_t* width, int32_t* height);
NX_TE_API uint8_t* nx_te_alloc(size_t size);
NX_TE_API void nx_te_free(void* p);
/* 1 when any texel is not fully opaque */
NX_TE_API int32_t nx_te_has_alpha(const uint8_t* px, int32_t width, int32_t height);
/* straight alpha in and out, colour weighted by alpha; srgb: filter in linear light */
NX_TE_API uint8_t* nx_te_resize(const uint8_t* src, int32_t width, int32_t height, int32_t out_width, int32_t out_height,
                                int32_t filter, int32_t srgb);
/* in place; linear: in linear light, the result stored sRGB-encoded (the linear colour space) */
NX_TE_API void nx_te_premultiply(uint8_t* px, int32_t width, int32_t height, int32_t linear);
/* in place: colour of fully transparent texels from the nearest visible ones */
NX_TE_API void nx_te_dilate(uint8_t* px, int32_t width, int32_t height);
/* bytes per block and its size in texels; 0 for an unknown format */
NX_TE_API int32_t nx_te_block(int32_t format, int32_t* block_width, int32_t* block_height);
NX_TE_API size_t nx_te_level_size(int32_t format, int32_t width, int32_t height);
/* encodes block rows [row0, row1) of a level into out (the whole level's buffer, nx_te_level_size bytes); rows are
   independent, so callers split a level across threads. effort 0..2 (fast, normal, best); alpha: the level has
   transparency (ASTC encodes alpha only then); perceptual: weigh colour error as seen (colour textures). */
NX_TE_API int32_t nx_te_encode_rows(int32_t format, const uint8_t* px, int32_t width, int32_t height, int32_t effort,
                                    int32_t alpha, int32_t perceptual, int32_t row0, int32_t row1, uint8_t* out);
/* a level of any format back to RGBA8 (checks and tests); srgb: the ASTC sRGB endpoint expansion */
NX_TE_API int32_t nx_te_decode(int32_t format, const uint8_t* blocks, int32_t width, int32_t height, int32_t srgb,
                               uint8_t* out);
/* ASTC blocks back to RGBA8 (checks and reports) */
NX_TE_API int32_t nx_te_decode_astc(const uint8_t* blocks, int32_t width, int32_t height, int32_t block_width,
                                    int32_t block_height, int32_t srgb, uint8_t* out);
#endif
