# Third-party notices

Nexus Studio includes or adapts code from the projects below.

## Yoga

`src/AppCore.Ui/UiLayout.cs` is a C# port of the layout algorithm of Yoga v3.2.1 (https://github.com/facebook/yoga).

```
MIT License

Copyright (c) Meta Platforms, Inc. and affiliates.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Intel ISPC Texture Compressor

`native/texenc/nx_astc_enc.c` (the ASTC encoder of the texture import step, a build tool) is a scalar C port of the
ASTC encoder of the Intel ISPC Texture Compressor (https://github.com/GameTechDev/ISPCTextureCompressor).

```
Copyright (c) 2016, Intel Corporation
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation
the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject to the following conditions:
The above copyright notice and this permission notice shall be included in all copies or substantial portions of
the Software.
THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO
THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,
TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Fetched at build time (not stored in the repository)

| Project | License | Used for |
| --- | --- | --- |
| SDL 3 (https://libsdl.org) | zlib | window, input, IME, Android activity; sound (audio module) |
| sokol (https://github.com/floooh/sokol) | zlib | graphics (with `native/patches/sokol-formats.patch`) |
| stb_image (https://github.com/nothings/stb) | public domain or MIT | image decoding |
| stb_vorbis (https://github.com/nothings/stb) | public domain or MIT | OGG Vorbis decoding (audio module) |
| stb_image_resize2 (https://github.com/nothings/stb_image_resize) | public domain or MIT | resizing in the texture import step (build tool) |
| rgbcx, bc7enc (https://github.com/richgel999/bc7enc) | MIT or public domain | BC1, BC3 and BC7 encoding in the texture import step (build tool) |
| sokol-tools (sokol-shdc) | MIT | shader compiler (build tool) |
| msdf-atlas-gen (https://github.com/Chlumsky/msdf-atlas-gen) | MIT | font atlas generator (build tool) |

## Assets

| Asset | License |
| --- | --- |
| Noto Sans (`samples/Prototype/assets/fonts`) | SIL Open Font License 1.1 (`OFL.txt` next to the font) |
