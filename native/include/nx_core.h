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
    NX_EV_EXPOSED = 12,      /* the window must be redrawn (shown, uncovered, restored) */
    NX_EV_WAKE = 13,         /* nx_wake() was called */
    NX_EV_FOCUS_GAINED = 14,
    NX_EV_FOCUS_LOST = 15,
    NX_EV_MOUSE_WHEEL = 16,  /* x, y: pointer; edit_start/edit_length unused; wheel in wheel_x/wheel_y */
    NX_EV_MOUSE_LEAVE = 17,  /* the pointer left the window */
    /* every finger of a touch screen on its own (the first one also moves the pointer, as a mouse with
       NX_POINTER_TOUCH): button = the finger's slot 0..9 while it is down, x, y in framebuffer pixels */
    NX_EV_FINGER_DOWN = 18,
    NX_EV_FINGER_MOVE = 19,
    NX_EV_FINGER_UP = 20,
};

/* nx_event.mods of MOUSE_MOVE / MOUSE_DOWN / MOUSE_UP */
enum {
    NX_POINTER_TOUCH = 1,    /* the event comes from a finger (touch screens), not a mouse */
};

/* nx_desc.flags */
enum {
    /* Android: keep the app thread running while paused (SDL blocks it by default) */
    NX_INIT_RUN_WHILE_PAUSED = 1,
    /* Windows (D3D11): no visible window; frames are drawn into a texture of width x height pixels (for snapshots) */
    NX_INIT_OFFSCREEN = 2,
};

enum {
    NX_BACKEND_UNKNOWN = 0,
    NX_BACKEND_D3D11 = 1,
    NX_BACKEND_GLES3 = 2,
    NX_BACKEND_GLCORE = 3,
};

/* 72 bytes. Coordinates are framebuffer pixels. */
typedef struct nx_event {
    uint32_t type;
    int32_t key;          /* SDL keycode */
    uint32_t mods;
    int32_t button;       /* 1 left, 2 middle, 3 right */
    float x, y;
    int32_t edit_start;   /* composition cursor (TEXT_EDITING) */
    int32_t edit_length;
    char text[32];        /* UTF-8, zero-terminated (TEXT_INPUT, TEXT_EDITING) */
    float wheel_x, wheel_y;  /* MOUSE_WHEEL: scroll amount, positive = right / away from the user */
} nx_event;

typedef struct nx_desc {
    const char* title;
    int32_t width, height;  /* window size in points; ignored on mobile */
    int32_t vsync;
    uint32_t flags;         /* NX_INIT_* */
} nx_desc;

typedef struct nx_info {
    int32_t width, height;  /* framebuffer pixels */
    float pixel_density;    /* pixels per window point */
    float ui_scale;         /* display content scale */
    int32_t backend;        /* NX_BACKEND_* */
    int32_t pad;
    /* insets of the framebuffer covered by a notch, rounded corners or system bars, in pixels */
    float safe_left, safe_top, safe_right, safe_bottom;
} nx_info;

/*
    144 bytes: one UI quad, drawn instanced. The quad is a rectangle in its own space, placed on screen by
    a 2D projective transform: screen = (m00*x + m01*y + tx, m10*x + m11*y + ty) / (persp_x*x + persp_y*y + 1)
    (persp 0, 0: affine).
    Colours are RGBA8 with red in the lowest byte, straight alpha.
    kind 0, box: rounded rectangle (per-corner radii) with per-side borders and border colours.
    kind 1, glyph: MSDF glyph; border_l is the outline colour, aux the outline width in pixels,
            radius[0] extra weight (faux bold) in pixels, soft the edge softness (shadows) in pixels.
    kind 2, image: texture sampled over uv, multiplied by fill, clipped to the rounded rectangle; aux = the edges
            drawn without anti-aliasing (1 left, 2 top, 4 right, 8 bottom: shared with the next nine-slice patch).
*/
typedef struct nx_ui_quad {
    float x, y, w, h;
    float u0, v0, u1, v1;
    float radius[4];          /* top-left, top-right, bottom-right, bottom-left */
    float border[4];          /* left, top, right, bottom */
    float m00, m01, m10, m11;
    float tx, ty, kind, aux;
    uint32_t fill;
    uint32_t border_color[4]; /* left, top, right, bottom */
    float range_x, range_y;   /* MSDF distance range / atlas size (glyphs) */
    float soft;
    float persp_x, persp_y;   /* projective row: screen = (m·p + t) / (persp_x*x + persp_y*y + 1); 0, 0 = affine */
    float pad[2];
} nx_ui_quad;

/* A run of quads drawn with one texture and one scissor rectangle (framebuffer pixels, top-left origin). */
typedef struct nx_ui_batch {
    int32_t first, count;
    uint32_t texture;         /* 0 = white */
    int32_t clip_x, clip_y, clip_w, clip_h;  /* clip_w < 0: no clipping */
    int32_t pad;
} nx_ui_batch;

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
    const nx_ui_quad* quads;
    const nx_ui_batch* batches;
    int32_t mesh_count;
    int32_t quad_count;
    int32_t batch_count;
    int32_t pad;
} nx_frame_desc;

/* 0 on success; on failure the reason is in the log. */
NX_API int32_t nx_init(const nx_desc* desc);
NX_API void nx_shutdown(void);
/* Fills up to max events, returns how many. */
NX_API int32_t nx_poll(nx_event* events, int32_t max);
/* Sleeps until an event arrives or timeout_ms passes (-1 = no timeout, 0 = do not sleep), then fills up to
   max events like nx_poll. The thread uses no CPU while it sleeps. */
NX_API int32_t nx_wait(nx_event* events, int32_t max, int32_t timeout_ms);
/* Wakes nx_wait with an NX_EV_WAKE event. Safe to call from any thread. */
NX_API void nx_wake(void);
/* Changes vertical sync at runtime. */
NX_API void nx_set_vsync(int32_t vsync);
/* Window modes (desktop; no-op on Android): a window of width x height, exclusive fullscreen at the desktop's
   resolution, or a borderless window over the whole display. */
#define NX_WINDOW_WINDOWED 0
#define NX_WINDOW_FULLSCREEN 1
#define NX_WINDOW_BORDERLESS 2
NX_API void nx_set_window_mode(int32_t mode, int32_t width, int32_t height);
/* Colour space of the drawing. Gamma (the default): colours and textures blend as stored, in sRGB values. Linear:
   colours are decoded to linear light, colour textures loaded from then on are sRGB textures, the frame blends in
   linear light in its own target and is written to the screen encoded to sRGB (one more pass per drawn frame) — as
   a Unity project in the Linear colour space draws. Load colour textures after choosing it. 0 on success; 2 when the
   device has no fitting target (drawing stays in gamma). */
#define NX_COLOR_SPACE_GAMMA 0
#define NX_COLOR_SPACE_LINEAR 1
NX_API int32_t nx_set_color_space(int32_t space);
NX_API void nx_get_info(nx_info* info);
NX_API void nx_frame(const nx_frame_desc* frame);
/* Seconds since nx_init, monotonic. */
NX_API double nx_time(void);

/* RGBA8 texture with straight alpha, returns a handle (0 = failure). */
NX_API uint32_t nx_texture_create(int32_t width, int32_t height, const void* rgba);
/* Decodes PNG/JPEG/TGA/BMP bytes into a texture; width and height may be NULL. Returns a handle (0 = failure). */
NX_API uint32_t nx_texture_load(const void* data, size_t size, int32_t* width, int32_t* height);
/* nx_texture_load_ex flags */
#define NX_TEXTURE_STRAIGHT 1 /* keep the channels as stored (no premultiplied alpha): data textures such as MSDF font atlases */
/* As nx_texture_load, with NX_TEXTURE_* flags. */
NX_API uint32_t nx_texture_load_ex(const void* data, size_t size, int32_t* width, int32_t* height, uint32_t flags);
/*
    Textures prepared by the build (the texture import step, tools/UiTool "textures"): nx_texture_load_ex takes them
    by content (the "NXTX" container) next to PNG/JPEG. Little-endian: "NXTX", version (1), format (NX_TEXFMT_*), flags
    (NX_TEXFLAG_*), mip count, width (u32), height (u32), a u32 byte size per mip level, then the levels, largest first.
    Block formats are uploaded as they are; where the device has no ASTC the blocks are unpacked to RGBA8 on load.
*/
#define NX_TEXFMT_RGBA8 1
#define NX_TEXFMT_BC1 2
#define NX_TEXFMT_BC3 3
#define NX_TEXFMT_BC7 4
#define NX_TEXFMT_ASTC_4x4 16
#define NX_TEXFMT_ASTC_5x5 17
#define NX_TEXFMT_ASTC_6x6 18
#define NX_TEXFMT_ASTC_8x8 19
#define NX_TEXFLAG_PREMULTIPLIED 1        /* colour premultiplied by alpha in gamma (the gamma colour space) */
#define NX_TEXFLAG_PREMULTIPLIED_LINEAR 2 /* premultiplied in linear light, stored sRGB-encoded (linear colour space) */
#define NX_TEXFLAG_COLOR 4                /* sRGB-encoded colour: sampled with sRGB decode in the linear colour space */
#define NX_TEXFLAG_ALPHA 8                /* has transparency */
/* 1 when the device samples this NX_TEXFMT_* as is (0: an ASTC texture is unpacked on load, BC is refused) */
NX_API int32_t nx_texture_format_supported(int32_t format);
typedef struct nx_texture_info {
    int32_t width, height;
    int32_t format;   /* NX_TEXFMT_* as uploaded (an unpacked ASTC texture reads RGBA8) */
    int32_t mips;
    int64_t bytes;    /* video memory of every level */
} nx_texture_info;
/* 0 for a free or unknown id */
NX_API int32_t nx_texture_get_info(uint32_t id, nx_texture_info* info);
/* highest texture id handed out so far + 1 (ids below it may be free) */
NX_API int32_t nx_texture_slots(void);
/* frees a texture; its id may be given to a later texture (0, the white pixel, stays) */
NX_API void nx_texture_destroy(uint32_t id);
/* textures alive, the white pixel included (for leak checks) */
NX_API int32_t nx_texture_live(void);

/* pointer: visible, hidden, or locked (hidden and kept in the window, relative motion); no-op on Android */
#define NX_CURSOR_VISIBLE 0
#define NX_CURSOR_HIDDEN 1
#define NX_CURSOR_LOCKED 2
NX_API void nx_cursor(int32_t mode);
/* Vertices are 6 floats (position, normal), indices are 16-bit. Returns a handle (0 = failure). */
NX_API uint32_t nx_mesh_create(const float* vertices, int32_t vertex_count, const uint16_t* indices, int32_t index_count);

/* Reads a file shipped with the app (next to the executable, or an APK asset). Free with nx_free. */
NX_API void* nx_load_file(const char* path, size_t* size);
/* The folder an app may write its own data to (settings, saves), with a trailing separator, as UTF-8 into out:
   %APPDATA%\org\app\ on Windows, the app's internal files folder on Android. Returns its length, 0 = none. */
NX_API int32_t nx_data_dir(const char* org, const char* app, char* out, int32_t capacity);
NX_API void nx_free(void* ptr);

/* Soft keyboard / IME: enable with the text field rectangle in framebuffer pixels. */
NX_API void nx_text_input(int32_t enable, float x, float y, float w, float h);
/* Clipboard text as UTF-8: copies up to cap-1 bytes and a zero, returns the full length (0 = empty). */
NX_API int32_t nx_clipboard_get(char* buffer, int32_t cap);
NX_API void nx_clipboard_set(const char* utf8);
NX_API void nx_log(const char* message);
/* Saves the next drawn frame as BMP (for automated checks). 0 if the request was taken. */
NX_API int32_t nx_capture(const char* path);
/* reads the next frame drawn into memory (all backends); nx_capture_take gives it once ready:
   RGBA, top row first, free with nx_free; NULL until then */
NX_API void nx_capture_request(void);
NX_API void* nx_capture_take(int32_t* width, int32_t* height);

#ifdef __cplusplus
}
#endif
#endif
