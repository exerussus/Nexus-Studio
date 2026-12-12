/* Image decoding for textures (stb_image, public domain / MIT). Only formats UI assets use. */
#define STB_IMAGE_IMPLEMENTATION
#define STBI_NO_STDIO
#define STBI_ONLY_PNG
#define STBI_ONLY_JPEG
#define STBI_ONLY_TGA
#define STBI_ONLY_BMP
#if defined(_MSC_VER)
#pragma warning(push, 0)
#endif
#include "stb_image.h"
#if defined(_MSC_VER)
#pragma warning(pop)
#endif

#include <stddef.h>

/* RGBA8 pixels (free with nx_image_free) or NULL. */
unsigned char* nx_image_decode(const void* data, size_t size, int* w, int* h) {
    if (!data || size == 0 || size > 0x7fffffff) return NULL;
    int channels = 0;
    return stbi_load_from_memory((const unsigned char*)data, (int)size, w, h, &channels, 4);
}

void nx_image_free(unsigned char* pixels) {
    stbi_image_free(pixels);
}
