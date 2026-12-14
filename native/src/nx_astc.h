#ifndef NX_ASTC_H
#define NX_ASTC_H
#include <stdint.h>

/* One ASTC LDR block (16 bytes) of footprint bw x bh (4..12) to RGBA8 (stride in bytes). srgb: the texture's sRGB
   variant (endpoints expand as the sRGB decode does). Returns 0 for an illegal or HDR block (filled magenta, as the
   specification's error colour). */
int nx_astc_decode_block(const uint8_t block[16], int bw, int bh, int srgb, uint8_t* out, int stride);

/* A whole level: blocks row by row, out is width x height RGBA8. Returns 0 when any block was in error. */
int nx_astc_decode(const uint8_t* data, int width, int height, int bw, int bh, int srgb, uint8_t* out);

#endif
