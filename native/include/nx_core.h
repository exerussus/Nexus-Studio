/*
    Nexus Studio native core.

    The managed side crosses this boundary a few times per frame: nx_poll() fills an array of
    events, nx_frame() takes everything to draw. Every struct here is plain data with a fixed
    layout; the C# mirrors live in src/AppCore.Native.
*/
#ifndef NX_CORE_H
#define NX_CORE_H

#include <stddef.h>
#include <stdint.h>

#if defined(_WIN32)
#define NX_API
#else
#define NX_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

enum {
    NX_EV_NONE = 0,
    NX_EV_QUIT = 1,
    NX_EV_RESIZE = 2,
    NX_EV_MOUSE_MOVE = 3,
    NX_EV_MOUSE_DOWN = 4,
    NX_EV_MOUSE_UP = 5,
    NX_EV_KEY_DOWN = 6,
    NX_EV_KEY_UP = 7,
    NX_EV_TEXT_INPUT = 8,
    NX_EV_TEXT_EDITING = 9,
    NX_EV_SUSPEND = 10,
    NX_EV_RESUME = 11,
};

enum {
    NX_BACKEND_UNKNOWN = 0,
    NX_BACKEND_D3D11 = 1,
    NX_BACKEND_GLES3 = 2,
    NX_BACKEND_GLCORE = 3,
};

/* 64 bytes. Coordinates are framebuffer pixels. */
typedef struct nx_event {
    uint32_t type;
    int32_t key;          /* SDL keycode */
    uint32_t mods;
    int32_t button;       /* 1 left, 2 middle, 3 right */
    float x, y;
    int32_t edit_start;   /* composition cursor (TEXT_EDITING) */
    int32_t edit_length;
    char text[32];        /* UTF-8, zero-terminated (TEXT_INPUT, TEXT_EDITING) */
} nx_event;

typedef struct nx_desc {
    const char* title;
    int32_t width, height;  /* window size in points; ignored on mobile */
    int32_t vsync;
} nx_desc;

typedef struct nx_info {
    int32_t width, height;  /* framebuffer pixels */
    float pixel_density;    /* pixels per window point */
    float ui_scale;         /* display content scale */
    int32_t backend;        /* NX_BACKEND_* */
    int32_t pad;
} nx_info;

/* 52 bytes: one UI element. color is RGBA8 with red in the lowest byte. */
typedef struct nx_quad {
    float x, y, w, h;
    float u0, v0, u1, v1;
    uint32_t color;
    float radius;
    float kind;       /* 0 rounded rectangle, 1 MSDF glyph */
    float px_range;   /* atlas distance range in pixels (glyphs) */
    float pad;
} nx_quad;

typedef struct nx_mesh_draw {
    uint32_t mesh;
    uint32_t pad[3];
    float mvp[16];
    float model[16];
    float color[4];
    float light[4];   /* direction towards the light, w = ambient */
} nx_mesh_draw;

typedef struct nx_frame_desc {
    float clear[4];
    const nx_mesh_draw* meshes;
    const nx_quad* quads;
    int32_t mesh_count;
    int32_t quad_count;
    uint32_t texture;   /* atlas for the quads; 0 = white */
    float atlas_w, atlas_h;
    int32_t pad;
} nx_frame_desc;

/* 0 on success; on failure the reason is in the log. */
NX_API int32_t nx_init(const nx_desc* desc);
NX_API void nx_shutdown(void);
/* Fills up to max events, returns how many. */
NX_API int32_t nx_poll(nx_event* events, int32_t max);
NX_API void nx_get_info(nx_info* info);
NX_API void nx_frame(const nx_frame_desc* frame);
/* Seconds since nx_init, monotonic. */
NX_API double nx_time(void);

/* RGBA8 texture, returns a handle (0 = failure). */
NX_API uint32_t nx_texture_create(int32_t width, int32_t height, const void* rgba);
/* Vertices are 6 floats (position, normal), indices are 16-bit. Returns a handle (0 = failure). */
NX_API uint32_t nx_mesh_create(const float* vertices, int32_t vertex_count, const uint16_t* indices, int32_t index_count);

/* Reads a file shipped with the app (next to the executable, or an APK asset). Free with nx_free. */
NX_API void* nx_load_file(const char* path, size_t* size);
NX_API void nx_free(void* ptr);

/* Soft keyboard / IME: enable with the text field rectangle in framebuffer pixels. */
NX_API void nx_text_input(int32_t enable, float x, float y, float w, float h);
NX_API void nx_log(const char* message);
/* Saves the next drawn frame as BMP (for automated checks). 0 if the request was taken. */
NX_API int32_t nx_capture(const char* path);

#ifdef __cplusplus
}
#endif
#endif
