# Textures: the import step

Every image an app ships goes through the texture import step of the build, the counterpart of Unity's Texture Import
Settings: it is resized to its Max Size, given mipmaps if asked, premultiplied by alpha for the app's colour space
and compressed to the GPU format of the platform. The app loads the result by the same path as the source image; a
PNG that did not go through the step still loads as before.

## Rules

The settings live in the project, in `Assets/App/textures.json`: a default and rules by path mask, as Unity's presets
by folder. Every rule that matches an image applies in order, a later one over an earlier one; inside a rule, a
platform's own values (`windows`, `android`, `ios`, `linux`, `web`) go over the rule's.

```json
{
  // comments and trailing commas are allowed
  "default": { "maxSize": 2048, "compression": "normal" },
  "rules": [
    { "path": "Assets/Art/Figures/**", "maxSize": 1024, "mipmaps": true },
    { "path": "Assets/Art/Icons/**", "compression": "none" },
    { "path": "Assets/Art/Backgrounds/*.jpg", "android": { "compression": "low" } }
  ]
}
```

A mask is a project path with `**` (any folders, also none), `*` (any part of a name) and `?` (one character). Unknown
settings and values out of range stop the build.

| Setting | Values (default) | Unity |
| --- | --- | --- |
| `maxSize` | 1…16384 (2048): the longer side at most this, the aspect kept, never enlarged | Max Size |
| `resize` | `mitchell`, `bilinear` (`mitchell`) | Resize Algorithm |
| `compression` | `none`, `low`, `normal`, `high` (`normal`) | Compression |
| `format` | `auto`, `rgba32`, `bc1`, `bc3`, `bc7`, `astc4x4`, `astc5x5`, `astc6x6`, `astc8x8` (`auto`) | Format (platform override) |
| `quality` | `fast`, `normal`, `best` (`normal`): the encoder's effort | Compressor Quality |
| `mipmaps` | `true`, `false` (`false`) | Generate Mip Maps |
| `mipFilter` | `box`, `kaiser` (`box`) | Mip Map Filtering |
| `alphaIsTransparency` | `true`, `false` (`true`) | Alpha Is Transparency |
| `srgb` | `true`, `false` (`true`): colour (sRGB) or data | sRGB (Color Texture) |
| `import` | `true`, `false` (`true`): `false` ships the file as it is | — |

## Formats

`format: auto` chooses by the platform, the compression and whether the image has transparency:

| Compression | Windows, Linux | Android, iOS |
| --- | --- | --- |
| `none` | RGBA32 | RGBA32 |
| `low` | BC1, BC3 with alpha | ASTC 8x8 |
| `normal` | BC1, BC7 with alpha | ASTC 6x6 |
| `high` | BC7 | ASTC 4x4 |

On the web the step ships RGBA32 for now. A BC texture's top level is a whole number of 4x4 blocks (D3D11 needs that):
its sides go to the nearest multiple of 4. ASTC takes any size. ASTC blocks of 10x10 and 12x12 are not made.

On a device without ASTC (rare: every GLES3 GPU since about 2014 has it) an ASTC texture is unpacked to RGBA8 on
load, as the GPU would decode it, and takes four times the memory. BC textures are for desktops only.

## How an image is prepared

1. Decoded; for a data texture (`srgb: false`) with `alphaIsTransparency`, the colour under fully transparent texels
   takes that of the nearest visible ones.
2. Resized to Max Size (BC: whole blocks) in linear light, colour weighted by alpha.
3. Mipmaps, each level from the one above with the mip filter.
4. Colour textures are premultiplied by alpha, as the runtime does for PNGs: in linear light in the linear colour
   space (`"colorSpace": "linear"` in `app.json`), in gamma otherwise. A texture prepared for one colour space and
   loaded in the other is logged.
5. Compressed: BC1 and BC3 by rgbcx, BC7 by bc7enc (Rich Geldreich, MIT or public domain), ASTC by the engine's
   encoder (a port of the Intel ISPC Texture Compressor's, MIT: one partition, colour endpoint modes 6, 8, 10 and 12,
   dual plane), resizing by stb_image_resize2.

The result is the texture container (`nx_core.h`): `NXTX`, version, format, flags, mip count, size, the byte size of
each level, then the levels. Results are cached in `obj/nx-textures` by the image's content, its settings, the
platform, the colour space and the encoder's version; `obj/nx-textures/textures-report.txt` lists every image with its
size, format, levels and bytes on disk and in video memory, largest first.

## The build

The step runs in every app build (`NxTextures=false` ships the images as they are). `NxTexturePlatform` comes from the
runtime identifier (`linux-bionic-arm64` — `android`, `win-*` — `windows`, …). Its native half, `nx_texenc`, is a host
library built once per machine:

```
cd native/texenc
cmake --workflow --preset texenc-win-x64     # or texenc-linux-x64
```

(task `native.texenc`). `NxTexEncLib` points the build to another copy. The command itself:
`nexus-ui textures <project> <list.txt> <out-dir> --platform <p> --lib <nx_texenc> [--rules file] [--report file]`.

## At run time

`Nx.TextureGetInfo(id)` gives a texture's size, format as uploaded, levels and video memory; with the game bridge,
`textures [--top N]` lists the images in video memory, largest first, with totals by format.
