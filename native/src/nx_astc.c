/* ASTC LDR block decoder (Khronos Data Format Specification, "ASTC"): every block mode of the LDR profile — one to four
   partitions, dual plane, all colour endpoint modes (HDR ones decode to the error colour, as the LDR profile does),
   void-extent blocks. It is the fallback for devices without ASTC: a texture is unpacked to RGBA8 on load. */
#include "nx_astc.h"

#include <string.h>

/* ---- bits ---- */

static int bits_at(const uint8_t* b, int pos, int n) {
    int v = 0;
    for (int i = 0; i < n; i++) {
        int p = pos + i;
        v |= ((b[p >> 3] >> (p & 7)) & 1) << i;
    }
    return v;
}

static int bit(int v, int i) { return (v >> i) & 1; }

/* ---- integer sequence encoding ---- */

/* quantisation ranges: bits per value, trit (1) or quint (2) */
static const uint8_t ise_bits[21] = { 1, 0, 2, 0, 1, 3, 1, 2, 4, 2, 3, 5, 3, 4, 6, 4, 5, 7, 5, 6, 8 };
static const uint8_t ise_kind[21] = { 0, 1, 0, 2, 1, 0, 2, 1, 0, 2, 1, 0, 2, 1, 0, 2, 1, 0, 2, 1, 0 };

static int ise_levels(int range) {
    int n = ise_bits[range];
    return ise_kind[range] == 1 ? 3 << n : ise_kind[range] == 2 ? 5 << n : 1 << n;
}

static int ise_size(int count, int range) {
    int n = ise_bits[range];
    if (ise_kind[range] == 1) return count * n + (count * 8 + 4) / 5;
    if (ise_kind[range] == 2) return count * n + (count * 7 + 2) / 3;
    return count * n;
}

static void decode_trits(int T, int t[5]) {
    int C;
    if (((T >> 2) & 7) == 7) {
        C = (((T >> 5) & 7) << 2) | (T & 3);
        t[4] = 2;
        t[3] = 2;
    } else {
        C = T & 0x1F;
        if (((T >> 5) & 3) == 3) {
            t[4] = 2;
            t[3] = bit(T, 7);
        } else {
            t[4] = bit(T, 7);
            t[3] = (T >> 5) & 3;
        }
    }
    if ((C & 3) == 3) {
        t[2] = 2;
        t[1] = bit(C, 4);
        t[0] = (bit(C, 3) << 1) | (bit(C, 2) & !bit(C, 3));
    } else if (((C >> 2) & 3) == 3) {
        t[2] = 2;
        t[1] = 2;
        t[0] = C & 3;
    } else {
        t[2] = bit(C, 4);
        t[1] = (C >> 2) & 3;
        t[0] = (bit(C, 1) << 1) | (bit(C, 0) & !bit(C, 1));
    }
}

static void decode_quints(int Q, int q[3]) {
    if (((Q >> 1) & 3) == 3 && ((Q >> 5) & 3) == 0) {
        q[2] = (bit(Q, 0) << 2) | ((bit(Q, 4) & !bit(Q, 0)) << 1) | (bit(Q, 3) & !bit(Q, 0));
        q[1] = 4;
        q[0] = 4;
        return;
    }
    int C;
    if (((Q >> 1) & 3) == 3) {
        q[2] = 4;
        C = (((Q >> 3) & 3) << 3) | ((~(Q >> 5) & 3) << 1) | (Q & 1);
    } else {
        q[2] = (Q >> 5) & 3;
        C = Q & 0x1F;
    }
    if ((C & 7) == 5) {
        q[1] = 4;
        q[0] = (C >> 3) & 3;
    } else {
        q[1] = (C >> 3) & 3;
        q[0] = C & 7;
    }
}

/* bits of the sequence; past its end they read as 0 (a last, partial trit or quint group is cut short) */
static int seq_bits(const uint8_t* b, int pos, int n, int end) {
    int v = 0;
    for (int i = 0; i < n && pos + i < end; i++) {
        int p = pos + i;
        v |= ((b[p >> 3] >> (p & 7)) & 1) << i;
    }
    return v;
}

/* count values of a range from bit pos: m — the low bits, d — the trit or quint */
static void ise_decode(const uint8_t* b, int pos, int count, int range, int* m, int* d) {
    int end = pos + ise_size(count, range);
    int n = ise_bits[range];
    int kind = ise_kind[range];
    if (kind == 0) {
        for (int i = 0; i < count; i++) {
            m[i] = bits_at(b, pos, n);
            d[i] = 0;
            pos += n;
        }
        return;
    }
    if (kind == 1) {
        for (int j = 0; j < count; j += 5) {
            int mm[5], T = 0;
            static const int tb[5] = { 2, 2, 1, 2, 1 };
            int shift = 0;
            for (int i = 0; i < 5; i++) {
                mm[i] = seq_bits(b, pos, n, end);
                pos += n;
                T |= seq_bits(b, pos, tb[i], end) << shift;
                pos += tb[i];
                shift += tb[i];
            }
            int t[5];
            decode_trits(T, t);
            for (int i = 0; i < 5 && j + i < count; i++) {
                m[j + i] = mm[i];
                d[j + i] = t[i];
            }
        }
        return;
    }
    for (int j = 0; j < count; j += 3) {
        int mm[3], Q = 0;
        static const int qb[3] = { 3, 2, 2 };
        int shift = 0;
        for (int i = 0; i < 3; i++) {
            mm[i] = seq_bits(b, pos, n, end);
            pos += n;
            Q |= seq_bits(b, pos, qb[i], end) << shift;
            pos += qb[i];
            shift += qb[i];
        }
        int q[3];
        decode_quints(Q, q);
        for (int i = 0; i < 3 && j + i < count; i++) {
            m[j + i] = mm[i];
            d[j + i] = q[i];
        }
    }
}

/* colour endpoint values to 0..255 */
static int unquant_color(int range, int m, int d) {
    int n = ise_bits[range];
    int kind = ise_kind[range];
    if (kind == 0) {
        /* replicate the bits up to 8 */
        int v = m << (8 - n);
        for (int s = n; s < 8; s += n) v |= (m << (8 - n)) >> s;
        return v & 0xFF;
    }
    int A = (m & 1) ? 0x1FF : 0;
    int B = 0, C = 0;
    int b1 = bit(m, 1), c1 = bit(m, 2), d1 = bit(m, 3), e1 = bit(m, 4), f1 = bit(m, 5);
    if (kind == 1) {
        switch (n) {
        case 1: C = 204; break;
        case 2: C = 93; B = (b1 << 8) | (b1 << 4) | (b1 << 2) | (b1 << 1); break;
        case 3: C = 44; B = (c1 << 8) | (b1 << 7) | (c1 << 3) | (b1 << 2) | (c1 << 1) | b1; break;
        case 4: C = 22; B = (d1 << 8) | (c1 << 7) | (b1 << 6) | (d1 << 2) | (c1 << 1) | b1; break;
        case 5: C = 11; B = (e1 << 8) | (d1 << 7) | (c1 << 6) | (b1 << 5) | (e1 << 1) | d1; break;
        case 6: C = 5; B = (f1 << 8) | (e1 << 7) | (d1 << 6) | (c1 << 5) | (b1 << 4) | f1; break;
        }
    } else {
        switch (n) {
        case 1: C = 113; break;
        case 2: C = 54; B = (b1 << 8) | (b1 << 3) | (b1 << 2); break;
        case 3: C = 26; B = (c1 << 8) | (b1 << 7) | (c1 << 2) | (b1 << 1) | c1; break;
        case 4: C = 13; B = (d1 << 8) | (c1 << 7) | (b1 << 6) | (d1 << 1) | c1; break;
        case 5: C = 6; B = (e1 << 8) | (d1 << 7) | (c1 << 6) | (b1 << 5) | e1; break;
        }
    }
    int T = d * C + B;
    T ^= A;
    return (A & 0x80) | (T >> 2);
}

/* weight values to 0..64 */
static int unquant_weight(int range, int m, int d) {
    int n = ise_bits[range];
    int kind = ise_kind[range];
    int v;
    if (kind == 0) {
        v = 0;
        /* replicate up to 6 bits */
        int s = 6 - n;
        v = m << s;
        while (s > 0) {
            s -= n;
            v |= s >= 0 ? m << s : m >> -s;
        }
        v &= 0x3F;
    } else if (n == 0) {
        return kind == 1 ? d * 32 : d * 16; /* 0..2 and 0..4: the values themselves */
    } else {
        int A = (m & 1) ? 0x7F : 0;
        int B = 0, C = 0;
        int b1 = bit(m, 1), c1 = bit(m, 2);
        if (kind == 1) {
            switch (n) {
            case 1: C = 50; break;
            case 2: C = 23; B = (b1 << 6) | (b1 << 2) | b1; break;
            case 3: C = 11; B = (c1 << 6) | (b1 << 5) | (c1 << 1) | b1; break;
            }
        } else {
            switch (n) {
            case 1: C = 28; break;
            case 2: C = 13; B = (b1 << 6) | (b1 << 1); break;
            }
        }
        int T = d * C + B;
        T ^= A;
        v = (A & 0x20) | (T >> 2);
    }
    if (v > 32) v++;
    return v;
}

/* ---- partitions ---- */

static uint32_t hash52(uint32_t p) {
    p ^= p >> 15;
    p -= p << 17;
    p += p << 7;
    p += p << 4;
    p ^= p >> 5;
    p += p << 16;
    p ^= p >> 7;
    p ^= p >> 3;
    p ^= p << 6;
    p ^= p >> 17;
    return p;
}

static int select_partition(int seed, int x, int y, int z, int count, int small_block) {
    if (small_block) {
        x <<= 1;
        y <<= 1;
        z <<= 1;
    }
    seed += (count - 1) * 1024;
    uint32_t r = hash52((uint32_t)seed);
    int s1 = (int)(r & 0xF), s2 = (int)((r >> 4) & 0xF), s3 = (int)((r >> 8) & 0xF), s4 = (int)((r >> 12) & 0xF);
    int s5 = (int)((r >> 16) & 0xF), s6 = (int)((r >> 20) & 0xF), s7 = (int)((r >> 24) & 0xF), s8 = (int)((r >> 28) & 0xF);
    int s9 = (int)((r >> 18) & 0xF), s10 = (int)((r >> 22) & 0xF), s11 = (int)((r >> 26) & 0xF);
    int s12 = (int)(((r >> 30) | (r << 2)) & 0xF);
    s1 *= s1; s2 *= s2; s3 *= s3; s4 *= s4; s5 *= s5; s6 *= s6;
    s7 *= s7; s8 *= s8; s9 *= s9; s10 *= s10; s11 *= s11; s12 *= s12;
    int sh1, sh2;
    if (seed & 1) {
        sh1 = (seed & 2) ? 4 : 5;
        sh2 = count == 3 ? 6 : 5;
    } else {
        sh1 = count == 3 ? 6 : 5;
        sh2 = (seed & 2) ? 4 : 5;
    }
    int sh3 = (seed & 0x10) ? sh1 : sh2;
    s1 >>= sh1; s2 >>= sh2; s3 >>= sh1; s4 >>= sh2; s5 >>= sh1; s6 >>= sh2; s7 >>= sh1; s8 >>= sh2;
    s9 >>= sh3; s10 >>= sh3; s11 >>= sh3; s12 >>= sh3;
    int a = (int)((s1 * x + s2 * y + s11 * z + (int)(r >> 14)) & 0x3F);
    int b = (int)((s3 * x + s4 * y + s12 * z + (int)(r >> 10)) & 0x3F);
    int c = (int)((s5 * x + s6 * y + s9 * z + (int)(r >> 6)) & 0x3F);
    int d = (int)((s7 * x + s8 * y + s10 * z + (int)(r >> 2)) & 0x3F);
    if (count < 4) d = 0;
    if (count < 3) c = 0;
    if (a >= b && a >= c && a >= d) return 0;
    if (b >= c && b >= d) return 1;
    if (c >= d) return 2;
    return 3;
}

/* ---- endpoints ---- */

static int clamp255(int v) { return v < 0 ? 0 : v > 255 ? 255 : v; }

static void bit_transfer_signed(int* a, int* b) {
    *b >>= 1;
    *b |= *a & 0x80;
    *a >>= 1;
    *a &= 0x3F;
    if (*a & 0x20) *a -= 0x40;
}

static void set4(int* e, int r, int g, int b, int a) {
    e[0] = r;
    e[1] = g;
    e[2] = b;
    e[3] = a;
}

static void blue_contract(int* e, int r, int g, int b, int a) { set4(e, (r + b) >> 1, (g + b) >> 1, b, a); }

/* LDR endpoint pair of a colour endpoint mode; 0 for HDR modes */
static int decode_endpoints(int cem, const int* v, int e0[4], int e1[4]) {
    int v0 = v[0], v1 = v[1], v2 = v[2], v3 = v[3], v4 = v[4], v5 = v[5], v6 = v[6], v7 = v[7];
    switch (cem) {
    case 0:
        set4(e0, v0, v0, v0, 255);
        set4(e1, v1, v1, v1, 255);
        return 1;
    case 1: {
        int l0 = (v0 >> 2) | (v1 & 0xC0);
        int l1 = l0 + (v1 & 0x3F);
        if (l1 > 255) l1 = 255;
        set4(e0, l0, l0, l0, 255);
        set4(e1, l1, l1, l1, 255);
        return 1;
    }
    case 4:
        set4(e0, v0, v0, v0, v2);
        set4(e1, v1, v1, v1, v3);
        return 1;
    case 5:
        bit_transfer_signed(&v1, &v0);
        bit_transfer_signed(&v3, &v2);
        set4(e0, v0, v0, v0, v2);
        set4(e1, clamp255(v0 + v1), clamp255(v0 + v1), clamp255(v0 + v1), clamp255(v2 + v3));
        return 1;
    case 6:
        set4(e0, (v0 * v3) >> 8, (v1 * v3) >> 8, (v2 * v3) >> 8, 255);
        set4(e1, v0, v1, v2, 255);
        return 1;
    case 8:
        if (v1 + v3 + v5 >= v0 + v2 + v4) {
            set4(e0, v0, v2, v4, 255);
            set4(e1, v1, v3, v5, 255);
        } else {
            blue_contract(e0, v1, v3, v5, 255);
            blue_contract(e1, v0, v2, v4, 255);
        }
        return 1;
    case 9:
        bit_transfer_signed(&v1, &v0);
        bit_transfer_signed(&v3, &v2);
        bit_transfer_signed(&v5, &v4);
        if (v1 + v3 + v5 >= 0) {
            set4(e0, v0, v2, v4, 255);
            set4(e1, clamp255(v0 + v1), clamp255(v2 + v3), clamp255(v4 + v5), 255);
        } else {
            blue_contract(e0, clamp255(v0 + v1), clamp255(v2 + v3), clamp255(v4 + v5), 255);
            blue_contract(e1, v0, v2, v4, 255);
        }
        return 1;
    case 10:
        set4(e0, (v0 * v3) >> 8, (v1 * v3) >> 8, (v2 * v3) >> 8, v4);
        set4(e1, v0, v1, v2, v5);
        return 1;
    case 12:
        if (v1 + v3 + v5 >= v0 + v2 + v4) {
            set4(e0, v0, v2, v4, v6);
            set4(e1, v1, v3, v5, v7);
        } else {
            blue_contract(e0, v1, v3, v5, v7);
            blue_contract(e1, v0, v2, v4, v6);
        }
        return 1;
    case 13:
        bit_transfer_signed(&v1, &v0);
        bit_transfer_signed(&v3, &v2);
        bit_transfer_signed(&v5, &v4);
        bit_transfer_signed(&v7, &v6);
        if (v1 + v3 + v5 >= 0) {
            set4(e0, v0, v2, v4, v6);
            set4(e1, clamp255(v0 + v1), clamp255(v2 + v3), clamp255(v4 + v5), clamp255(v6 + v7));
        } else {
            blue_contract(e0, clamp255(v0 + v1), clamp255(v2 + v3), clamp255(v4 + v5), clamp255(v6 + v7));
            blue_contract(e1, v0, v2, v4, v6);
        }
        return 1;
    default:
        return 0; /* 2, 3, 7, 11, 14, 15: HDR */
    }
}

/* ---- a block ---- */

static void fill_error(uint8_t* out, int stride, int bw, int bh) {
    for (int y = 0; y < bh; y++)
        for (int x = 0; x < bw; x++) {
            uint8_t* p = out + y * stride + x * 4;
            p[0] = 255;
            p[1] = 0;
            p[2] = 255;
            p[3] = 255;
        }
}

int nx_astc_decode_block(const uint8_t block[16], int bw, int bh, int srgb, uint8_t* out, int stride) {
    (void)srgb;
    int mode = bits_at(block, 0, 11);

    /* void extent: one colour */
    if ((mode & 0x1FF) == 0x1FC) {
        if (bit(mode, 9)) {
            fill_error(out, stride, bw, bh);
            return 0;
        }
        uint8_t c[4];
        for (int i = 0; i < 4; i++) c[i] = (uint8_t)(bits_at(block, 64 + i * 16, 16) >> 8);
        for (int y = 0; y < bh; y++)
            for (int x = 0; x < bw; x++) memcpy(out + y * stride + x * 4, c, 4);
        return 1;
    }

    /* block mode: weight grid, range, dual plane */
    int gw, gh, R, H, D;
    if ((mode & 3) != 0) {
        R = (bit(mode, 4)) | ((mode & 3) << 1);
        H = bit(mode, 9);
        D = bit(mode, 10);
        int A = (mode >> 5) & 3, B = (mode >> 7) & 3;
        switch ((mode >> 2) & 3) {
        case 0: gw = B + 4; gh = A + 2; break;
        case 1: gw = B + 8; gh = A + 2; break;
        case 2: gw = A + 2; gh = B + 8; break;
        default:
            if (bit(mode, 8)) {
                gw = bit(mode, 7) + 2;
                gh = A + 2;
            } else {
                gw = A + 2;
                gh = bit(mode, 7) + 6;
            }
            break;
        }
    } else {
        R = bit(mode, 4) | (((mode >> 2) & 3) << 1);
        H = bit(mode, 9);
        D = bit(mode, 10);
        int A = (mode >> 5) & 3;
        switch ((mode >> 7) & 3) {
        case 0: gw = 12; gh = A + 2; break;
        case 1: gw = A + 2; gh = 12; break;
        case 2:
            gw = A + 6;
            gh = ((mode >> 9) & 3) + 6;
            D = 0;
            H = 0;
            break;
        default:
            if (A == 0) { gw = 6; gh = 10; }
            else if (A == 1) { gw = 10; gh = 6; }
            else { fill_error(out, stride, bw, bh); return 0; }
            break;
        }
    }
    if (R < 2) {
        fill_error(out, stride, bw, bh);
        return 0;
    }
    int wrange = (R - 2) + (H ? 6 : 0);
    int nweights = gw * gh * (D ? 2 : 1);
    int partitions = bits_at(block, 11, 2) + 1;
    int wbits = ise_size(nweights, wrange);
    if (gw > bw || gh > bh || nweights > 64 || wbits < 24 || wbits > 96 || (D && partitions == 4)) {
        fill_error(out, stride, bw, bh);
        return 0;
    }

    /* colour endpoint modes */
    int cem[4];
    int below = 128 - wbits;
    int config_end;
    int seed = 0;
    if (partitions == 1) {
        cem[0] = bits_at(block, 13, 4);
        config_end = 17;
    } else {
        seed = bits_at(block, 13, 10);
        int field = bits_at(block, 23, 6);
        config_end = 29;
        if ((field & 3) == 0) {
            for (int i = 0; i < partitions; i++) cem[i] = field >> 2;
        } else {
            int extra = 3 * partitions - 4;
            below -= extra;
            int enc = (field >> 2) | (bits_at(block, below, extra) << 4);
            int base = (field & 3) - 1;
            for (int i = 0; i < partitions; i++) {
                int c = bit(enc, i);
                int m = (enc >> (partitions + 2 * i)) & 3;
                cem[i] = ((base + c) << 2) | m;
            }
        }
    }
    int ccs = 0;
    if (D) {
        below -= 2;
        ccs = bits_at(block, below, 2);
    }

    /* endpoint values: the largest range that fits */
    int nvalues = 0;
    for (int i = 0; i < partitions; i++) nvalues += 2 * ((cem[i] >> 2) + 1);
    int avail = below - config_end;
    if (nvalues > 18 || avail < (13 * nvalues + 4) / 5) {
        fill_error(out, stride, bw, bh);
        return 0;
    }
    int crange = -1;
    for (int r = 20; r >= 0; r--)
        if (ise_size(nvalues, r) <= avail) {
            crange = r;
            break;
        }
    if (crange < 4) {
        fill_error(out, stride, bw, bh);
        return 0;
    }
    int m[64], dd[64];
    ise_decode(block, config_end, nvalues, crange, m, dd);
    int values[18];
    for (int i = 0; i < nvalues; i++) values[i] = unquant_color(crange, m[i], dd[i]);

    int ep[4][2][4];
    int at = 0;
    for (int i = 0; i < partitions; i++) {
        int v[8] = { 0 };
        int count = 2 * ((cem[i] >> 2) + 1);
        for (int k = 0; k < count; k++) v[k] = values[at + k];
        at += count;
        if (!decode_endpoints(cem[i], v, ep[i][0], ep[i][1])) {
            fill_error(out, stride, bw, bh);
            return 0;
        }
    }

    /* weights: stored bit-reversed from the top of the block */
    uint8_t rev[16];
    for (int i = 0; i < 16; i++) {
        uint8_t v = block[15 - i], r = 0;
        for (int k = 0; k < 8; k++) r |= (uint8_t)(((v >> k) & 1) << (7 - k));
        rev[i] = r;
    }
    ise_decode(rev, 0, nweights, wrange, m, dd);
    int w[64];
    for (int i = 0; i < nweights; i++) w[i] = unquant_weight(wrange, m[i], dd[i]);

    /* texels */
    int Ds = (1024 + bw / 2) / (bw - 1);
    int Dt = (1024 + bh / 2) / (bh - 1);
    int small_block = bw * bh < 31;
    int planes = D ? 2 : 1;
    for (int y = 0; y < bh; y++)
        for (int x = 0; x < bw; x++) {
            int cs = Ds * x, ct = Dt * y;
            int gs = (cs * (gw - 1) + 32) >> 6;
            int gt = (ct * (gh - 1) + 32) >> 6;
            int js = gs >> 4, fs = gs & 0xF;
            int jt = gt >> 4, ft = gt & 0xF;
            int w11 = (fs * ft + 8) >> 4;
            int w10 = ft - w11, w01 = fs - w11, w00 = 16 - fs - ft + w11;
            int v0 = js + jt * gw;
            int pw[2];
            for (int p = 0; p < planes; p++) {
                int p00 = w[v0 * planes + p];
                int p01 = fs ? w[(v0 + 1) * planes + p] : 0;
                int p10 = ft ? w[(v0 + gw) * planes + p] : 0;
                int p11 = fs && ft ? w[(v0 + gw + 1) * planes + p] : 0;
                pw[p] = (p00 * w00 + p01 * w01 + p10 * w10 + p11 * w11 + 8) >> 4;
            }
            int part = partitions > 1 ? select_partition(seed, x, y, 0, partitions, small_block) : 0;
            uint8_t* o = out + y * stride + x * 4;
            for (int c = 0; c < 4; c++) {
                int wt = D && c == ccs ? pw[1] : pw[0];
                int e0 = ep[part][0][c], e1 = ep[part][1][c];
                /* sRGB and UNORM8 output: the top byte of the 16-bit interpolation */
                int C0 = (e0 << 8) | 0x80, C1 = (e1 << 8) | 0x80;
                if (!srgb) {
                    C0 = (e0 << 8) | e0;
                    C1 = (e1 << 8) | e1;
                }
                int C = (C0 * (64 - wt) + C1 * wt + 32) >> 6;
                o[c] = (uint8_t)(C >> 8);
            }
        }
    return 1;
}

int nx_astc_decode(const uint8_t* data, int width, int height, int bw, int bh, int srgb, uint8_t* out) {
    int bx = (width + bw - 1) / bw, by = (height + bh - 1) / bh;
    uint8_t tmp[12 * 12 * 4];
    int ok = 1;
    for (int j = 0; j < by; j++)
        for (int i = 0; i < bx; i++) {
            if (!nx_astc_decode_block(data + ((size_t)j * bx + i) * 16, bw, bh, srgb, tmp, bw * 4)) ok = 0;
            for (int y = 0; y < bh && j * bh + y < height; y++) {
                int n = bw;
                if (i * bw + n > width) n = width - i * bw;
                memcpy(out + ((size_t)(j * bh + y) * width + (size_t)i * bw) * 4, tmp + y * bw * 4, (size_t)n * 4);
            }
        }
    return ok;
}
