#ifndef NX_ASTC_ENC_H
#define NX_ASTC_ENC_H
#include <stdint.h>

/* Encodes one ASTC LDR block of bw x bh RGBA8 pixels (bw, bh: 4, 5, 6 or 8; stride in bytes) into 16 bytes.
   channels: 3 — opaque (alpha ignored, decodes to 255), 4 — with alpha. fast_skip: candidate modes encoded (1..64; more
   is slower and better), refine: least-squares passes (2). Returns 0 for an unsupported block size. */
int nx_astc_encode_block(const uint8_t* rgba, int stride, int bw, int bh, int channels, int fast_skip, int refine,
                         uint8_t out[16]);

#endif
