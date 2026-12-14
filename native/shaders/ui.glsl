// UI: one instanced quad per primitive. A quad is a rectangle in its own space placed on screen by a
// 2D affine transform. Boxes are rounded rectangles (per-corner radii) with per-side borders, drawn as
// signed distances; images are textures clipped to the same rounded shape; glyphs are multi-channel
// signed distance fields with an optional outline. Output is premultiplied alpha; in the linear colour space the
// colours are decoded to linear light here and the target blends in linear light.
@vs ui_vs
layout(binding=0) uniform ui_params {
    vec4 screen;      // framebuffer size in pixels (unused); z: 1 = linear colour space (colours decoded from sRGB)
};

in vec4 rect;     // x, y, w, h in the quad's own space
in vec4 uv;       // u0, v0, u1, v1
in vec4 radii;    // tl, tr, br, bl (glyphs: x = extra weight in pixels)
in vec4 borders;  // left, top, right, bottom
in vec4 xform;    // m00, m01, m10, m11
in vec4 params;   // tx, ty, kind, aux
in vec4 fill;
in vec4 col_l;
in vec4 col_t;
in vec4 col_r;
in vec4 col_b;
in vec3 extra;    // MSDF range / atlas size (x, y), softness
in vec2 persp;    // projective row of the transform: w = persp.x * x + persp.y * y + 1 (0, 0: affine)

out vec4 lp;              // local position from the centre (xy), half size (zw)
out vec2 tex;
flat out vec4 v_radii;
flat out vec4 v_borders;
flat out vec4 v_fill;
flat out vec4 v_l;
flat out vec4 v_t;
flat out vec4 v_r;
flat out vec4 v_b;
flat out vec4 v_misc;     // kind, aux, softness, one screen pixel in local units
flat out vec4 v_uvb;      // uv bounds (min xy, max xy)
flat out vec2 v_range;
flat out float v_projective;  // 1: the pixel size comes from derivatives (it changes across the quad)

// sRGB → linear light, for the linear colour space (texels are decoded by the sampler there)
vec4 colour(vec4 c) {
    if (screen.z < 0.5) return c;
    vec3 lo = c.rgb / 12.92;
    vec3 hi = pow((c.rgb + 0.055) / 1.055, vec3(2.4));
    return vec4(mix(hi, lo, vec3(lessThanEqual(c.rgb, vec3(0.04045)))), c.a);
}

void main() {
    vec2 c = vec2(float(gl_VertexIndex & 1), float((gl_VertexIndex >> 1) & 1));
    float det = abs(xform.x * xform.w - xform.y * xform.z);
    float px = det > 1e-8 ? inversesqrt(det) : 1.0;
    // boxes and images grow by one pixel so their anti-aliased edge is not cut off; an image's hard edges (aux bits
    // 1 left, 2 top, 4 right, 8 bottom: an edge shared with the next patch of a nine-slice) do not grow
    float grow = params.z > 0.5 && params.z < 1.5 ? 0.0 : px;
    int hard = params.z > 1.5 ? int(params.w + 0.5) : 0;
    vec4 g = vec4((hard & 1) != 0 ? 0.0 : grow, (hard & 2) != 0 ? 0.0 : grow, (hard & 4) != 0 ? 0.0 : grow, (hard & 8) != 0 ? 0.0 : grow);
    vec2 p = rect.xy - g.xy + c * (rect.zw + g.xy + g.zw);
    vec2 s = vec2(xform.x * p.x + xform.y * p.y + params.x, xform.z * p.x + xform.w * p.y + params.y);
    // projective: clip w carries the perspective divide, so the GPU interpolates perspective-correctly
    float w = persp.x * p.x + persp.y * p.y + 1.0;
    gl_Position = vec4(s.x / screen.x * 2.0 - w, w - s.y / screen.y * 2.0, 0.0, w);
    v_projective = (persp.x != 0.0 || persp.y != 0.0) ? 1.0 : 0.0;
    vec2 half_size = rect.zw * 0.5;
    lp = vec4(p - rect.xy - half_size, half_size);
    vec2 t = (p - rect.xy) / max(rect.zw, vec2(1e-6));
    tex = mix(uv.xy, uv.zw, t);
    v_radii = radii;
    v_borders = borders;
    v_fill = colour(fill);
    v_l = colour(col_l);
    v_t = colour(col_t);
    v_r = colour(col_r);
    v_b = colour(col_b);
    v_misc = vec4(params.z, params.w, extra.z, px);
    v_uvb = vec4(min(uv.xy, uv.zw), max(uv.xy, uv.zw));
    v_range = extra.xy;
}
@end

@fs ui_fs
layout(binding=0) uniform texture2D atlas;
layout(binding=0) uniform sampler smp;

in vec4 lp;
in vec2 tex;
flat in vec4 v_radii;
flat in vec4 v_borders;
flat in vec4 v_fill;
flat in vec4 v_l;
flat in vec4 v_t;
flat in vec4 v_r;
flat in vec4 v_b;
flat in vec4 v_misc;
flat in vec4 v_uvb;
flat in vec2 v_range;
flat in float v_projective;

out vec4 frag_color;

float median(float r, float g, float b) {
    return max(min(r, g), min(max(r, g), b));
}

// signed distance to a rectangle with half size b and per-corner radii r (tl, tr, br, bl), y down
float sd_box(vec2 p, vec2 b, vec4 r) {
    float rr = p.x < 0.0 ? (p.y < 0.0 ? r.x : r.w) : (p.y < 0.0 ? r.y : r.z);
    vec2 q = abs(p) - b + rr;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - rr;
}

vec4 premul(vec4 c) {
    return vec4(c.rgb * c.a, c.a);
}

void main() {
    // sampled for every kind: derivatives must stay defined for every pixel
    vec4 s = texture(sampler2D(atlas, smp), clamp(tex, v_uvb.xy, v_uvb.zw));
    float kind = v_misc.x;
    // under perspective one screen pixel covers a different amount of the quad across it
    vec2 dx = dFdx(lp.xy), dy = dFdy(lp.xy);
    float px = v_projective > 0.5 ? max(0.5 * (length(dx) + length(dy)), 1e-4) : v_misc.w;
    vec2 p = lp.xy;
    vec2 h = lp.zw;

    if (kind > 0.5 && kind < 1.5) {
        // glyph
        vec2 screen_tex = vec2(1.0) / fwidth(tex);
        float range = max(0.5 * dot(v_range, screen_tex), 1.0);
        float dist = range * (median(s.r, s.g, s.b) - 0.5) + v_radii.x;
        float soft = max(v_misc.z, 1.0);
        float w = v_misc.y;
        float a_fill = clamp((dist - w * 0.5) / soft + 0.5, 0.0, 1.0);
        float a_line = clamp((dist + w * 0.5) / soft + 0.5, 0.0, 1.0);
        frag_color = premul(v_fill) * a_fill + premul(v_l) * max(a_line - a_fill, 0.0);
        return;
    }

    vec4 r = min(v_radii, vec4(min(h.x, h.y)));
    float a_out = clamp(0.5 - sd_box(p, h, r) / px, 0.0, 1.0);

    if (kind > 1.5) {
        // image: texels are premultiplied, fill is the tint. A hard edge is not anti-aliased: the patches of a
        // nine-slice meet there, and two half-covered edges would let the background through as a seam
        int hard = int(v_misc.y + 0.5);
        float a = a_out;
        if (hard != 0) {
            float cl = (hard & 1) != 0 ? 1.0 : clamp(0.5 + (p.x + h.x) / px, 0.0, 1.0);
            float ct = (hard & 2) != 0 ? 1.0 : clamp(0.5 + (p.y + h.y) / px, 0.0, 1.0);
            float cr = (hard & 4) != 0 ? 1.0 : clamp(0.5 + (h.x - p.x) / px, 0.0, 1.0);
            float cb = (hard & 8) != 0 ? 1.0 : clamp(0.5 + (h.y - p.y) / px, 0.0, 1.0);
            a = cl * ct * cr * cb;
        }
        frag_color = s * vec4(v_fill.rgb, 1.0) * v_fill.a * a;
        return;
    }

    // box: background over the whole border box, borders on top
    vec4 b = v_borders;
    vec2 tl = -h + b.xy;
    vec2 br = h - b.zw;
    vec2 ih = max((br - tl) * 0.5, vec2(0.0));
    vec4 ir = max(r - vec4(max(b.x, b.y), max(b.z, b.y), max(b.z, b.w), max(b.x, b.w)), vec4(0.0));
    float a_in = ih.x > 0.0 && ih.y > 0.0 ? clamp(0.5 - sd_box(p - (tl + br) * 0.5, ih, ir) / px, 0.0, 1.0) : 0.0;
    float a_border = a_out * (1.0 - a_in);

    // which side a border pixel belongs to: the one it is relatively closest to
    float big = 1e9;
    float dl = b.x > 0.0 ? (p.x + h.x) / b.x : big;
    float dt = b.y > 0.0 ? (p.y + h.y) / b.y : big;
    float dr = b.z > 0.0 ? (h.x - p.x) / b.z : big;
    float db = b.w > 0.0 ? (h.y - p.y) / b.w : big;
    vec4 side = v_l;
    float best = dl;
    if (dt < best) { best = dt; side = v_t; }
    if (dr < best) { best = dr; side = v_r; }
    if (db < best) { side = v_b; }

    vec4 border = premul(side) * a_border;
    frag_color = border + premul(v_fill) * a_out * (1.0 - border.a);
}
@end

@program ui ui_vs ui_fs
