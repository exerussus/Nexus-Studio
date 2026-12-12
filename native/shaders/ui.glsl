// UI: one instanced quad per element. Rounded rectangles are a signed distance in the
// fragment shader; glyphs are multi-channel signed distance fields from the font atlas.
@vs ui_vs
layout(binding=0) uniform ui_params {
    vec2 screen;      // framebuffer size in pixels
    vec2 atlas_size;  // atlas size in pixels
};

in vec4 rect;    // x, y, w, h in pixels, origin top-left
in vec4 uv;      // u0, v0, u1, v1
in vec4 color;   // straight alpha
in vec4 params;  // radius, kind (0 rect, 1 glyph), pixel range, unused

out vec2 local;
out vec2 half_size;
out vec2 tex;
out vec4 col;
out vec4 prm;
out vec2 unit_range;

void main() {
    vec2 c = vec2(float(gl_VertexIndex & 1), float((gl_VertexIndex >> 1) & 1));
    vec2 p = rect.xy + c * rect.zw;
    gl_Position = vec4(p.x / screen.x * 2.0 - 1.0, 1.0 - p.y / screen.y * 2.0, 0.0, 1.0);
    local = (c - 0.5) * rect.zw;
    half_size = rect.zw * 0.5;
    tex = mix(uv.xy, uv.zw, c);
    col = color;
    prm = params;
    unit_range = vec2(params.z) / atlas_size;
}
@end

@fs ui_fs
layout(binding=0) uniform texture2D atlas;
layout(binding=0) uniform sampler smp;

in vec2 local;
in vec2 half_size;
in vec2 tex;
in vec4 col;
in vec4 prm;
in vec2 unit_range;

out vec4 frag_color;

float median(float r, float g, float b) {
    return max(min(r, g), min(max(r, g), b));
}

void main() {
    // the sample is taken unconditionally: derivatives must stay defined for every pixel
    vec4 s = texture(sampler2D(atlas, smp), tex);
    float alpha;
    if (prm.y < 0.5) {
        float r = min(prm.x, min(half_size.x, half_size.y));
        vec2 q = abs(local) - half_size + r;
        float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
        alpha = clamp(0.5 - d, 0.0, 1.0);
    } else {
        vec2 screen_tex = vec2(1.0) / fwidth(tex);
        float px = max(0.5 * dot(unit_range, screen_tex), 1.0);
        float sd = median(s.r, s.g, s.b) - 0.5;
        alpha = clamp(px * sd + 0.5, 0.0, 1.0);
    }
    frag_color = vec4(col.rgb, col.a * alpha);
}
@end

@program ui ui_vs ui_fs
