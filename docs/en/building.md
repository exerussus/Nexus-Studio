# Building

Run [setup](setup.md) first: it installs everything below into your user folder.

## Layout

| Part | Path | Built with |
| --- | --- | --- |
| Native core `nx_core` (SDL3 + sokol_gfx) | `native/` | CMake presets |
| C# bindings | `src/AppCore.Native/` | .NET 11 |
| Prototype | `samples/Prototype/` | .NET 11, NativeAOT |
| UI gallery | `samples/UiGallery/` | .NET 11, NativeAOT |
| APK packer | `tools/ApkBuild/` | .NET 11 |

SDL and sokol are fetched by CMake at pinned versions into `build/native/<preset>/_deps`. Shaders in `native/shaders/*.glsl` are compiled by sokol-shdc during the build. The CMake build writes `build/native/<preset>/nx_link.props`, which tells the .NET build what to link.

## Windows

```
cd native
cmake --workflow --preset win-x64
cd ..
dotnet publish samples/Prototype/Prototype.csproj -c Release -r win-x64 -o artifacts/prototype/win-x64
```

The result is one executable (D3D11, the core and SDL linked in) plus the font atlas in `assets/`.

## Android

```
cd native
cmake --workflow --preset android-arm64
cd ..
dotnet publish samples/Prototype/Prototype.csproj -c Release -r linux-bionic-arm64
```

Publishing produces `libmain.so` (NativeAOT; NativeAOT does not normally compile for another OS, the NDK provides the linker and system libraries for it) and then packs `artifacts/prototype/nexus-prototype.apk` with `tools/ApkBuild`: SDL's Java activity, `libSDL3.so`, `libmain.so` and the assets, signed with a local debug key (`%LOCALAPPDATA%\NexusStudio\debug.keystore`, created on first use). No Gradle is involved.

## Measuring

The prototype prints its numbers and exits when started with `NX_FRAMES=<n>`; `NX_VSYNC=0` turns vsync off, `NX_CAPTURE=<file.bmp>` saves the last frame (Windows). Reported: init time, time to the first frame, average and p99 frame time, bytes allocated after warm-up (expected 0).

The UI gallery (`samples/UiGallery`) builds the same way (`gallery.win`, `gallery.android`) and takes the same `NX_*` variables plus `NX_HOVER=x,y` (a pointer position in pixels, for screenshots of hover styles); it also reports the time spent on styles, layout and the draw list. See [ui-rendering.md](ui-rendering.md).

The gallery also takes `NX_SCROLL=y` (page scroll in layout units) and `NX_TYPE=text` (typed into a field) for scripted screenshots (`gallery.input`). Input and controls: [ui-input.md](ui-input.md).
