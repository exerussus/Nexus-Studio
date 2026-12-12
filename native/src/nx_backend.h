#ifndef NX_BACKEND_H
#define NX_BACKEND_H
/* One place decides the graphics backend for both the sokol implementation and the core. */
#if defined(_WIN32)
#define SOKOL_D3D11
#elif defined(__ANDROID__) || defined(__EMSCRIPTEN__)
#define SOKOL_GLES3
#else
#define SOKOL_GLCORE
#endif
#endif
