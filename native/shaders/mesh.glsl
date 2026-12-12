// Lit mesh: per-vertex lambert with ambient term, depth tested.
@vs mesh_vs
layout(binding=0) uniform mesh_params {
    mat4 mvp;
    mat4 model;
    vec4 color;
    vec4 light;  // xyz: direction towards the light (world space), w: ambient
};

in vec3 pos;
in vec3 normal;

out vec4 col;

void main() {
    gl_Position = mvp * vec4(pos, 1.0);
    vec3 n = normalize((model * vec4(normal, 0.0)).xyz);
    float diffuse = max(dot(n, normalize(light.xyz)), 0.0);
    col = vec4(color.rgb * (light.w + (1.0 - light.w) * diffuse), color.a);
}
@end

@fs mesh_fs
in vec4 col;
out vec4 frag_color;

void main() {
    frag_color = col;
}
@end

@program mesh mesh_vs mesh_fs
