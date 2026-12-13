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

## Fetched at build time (not stored in the repository)

| Project | License | Used for |
| --- | --- | --- |
| SDL 3 (https://libsdl.org) | zlib | window, input, IME, Android activity; sound (audio module) |
| sokol (https://github.com/floooh/sokol) | zlib | graphics |
| stb_image (https://github.com/nothings/stb) | public domain or MIT | image decoding |
| stb_vorbis (https://github.com/nothings/stb) | public domain or MIT | OGG Vorbis decoding (audio module) |
| sokol-tools (sokol-shdc) | MIT | shader compiler (build tool) |
| msdf-atlas-gen (https://github.com/Chlumsky/msdf-atlas-gen) | MIT | font atlas generator (build tool) |

## Assets

| Asset | License |
| --- | --- |
| Noto Sans (`samples/Prototype/assets/fonts`) | SIL Open Font License 1.1 (`OFL.txt` next to the font) |
