// Linear colour space: the frame drawn in linear light (an sRGB or float texture) is written to the screen, encoded to
// sRGB. One triangle over the whole target.
@vs blit_vs
out vec2 uv;

void main() {
    vec2 p = vec2(float((gl_VertexIndex << 1) & 2), float(gl_VertexIndex & 2));
    gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
#if SOKOL_GLSL
    // GL keeps a render target's rows from the bottom
    uv = p;
#else
    uv = vec2(p.x, 1.0 - p.y);
#endif
}
@end

@fs blit_fs
layout(binding=0) uniform texture2D src;
layout(binding=0) uniform sampler blit_smp;

in vec2 uv;
out vec4 frag_color;

vec3 encode(vec3 c) {
    c = clamp(c, 0.0, 1.0);
    vec3 lo = c * 12.92;
    vec3 hi = 1.055 * pow(c, vec3(1.0 / 2.4)) - 0.055;
    return mix(hi, lo, vec3(lessThanEqual(c, vec3(0.0031308))));
}

void main() {
    frag_color = vec4(encode(texture(sampler2D(src, blit_smp), uv).rgb), 1.0);
}
@end

@program blit blit_vs blit_fs
