/* The sokol_gfx implementation, compiled once. */
#include "nx_backend.h"
#define SOKOL_IMPL
#define SOKOL_NO_ENTRY
#if defined(SOKOL_GLES3) && defined(__ANDROID__)
#include <GLES3/gl3.h>
#endif
#include "sokol_gfx.h"
