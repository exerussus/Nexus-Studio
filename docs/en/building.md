# Building

Run [setup](setup.md) first: it installs everything below into your user folder.

## Layout

| Part | Path | Built with |
| --- | --- | --- |
| Native core `nx_core` (SDL3 + sokol_gfx) | `native/` | CMake presets |
| C# bindings | `src/AppCore.Native/` | .NET 11 |
| Prototype | `samples/Prototype/` | .NET 11, NativeAOT |
| UI gallery | `samples/UiGallery/` | .NET 11, NativeAOT |
| App demo (pages, popups, generated code) | `samples/AppDemo/` | .NET 11, NativeAOT |
| APK packer | `tools/ApkBuild/` | .NET 11 |
| UI asset tool `nexus-ui` (check, pack, pack-app, kern, gen) | `tools/UiTool/` | .NET 11, NativeAOT |
| UI screenshots `nexus-uishot` (Windows) | `tools/UiShot/` | .NET 11, NativeAOT |
| Commands (registry, batches) | `src/AppCore.Commands/` | .NET 11 |
| Game bridge | `src/AppCore.Bridge/` | .NET 11 |
| Project host `nexus` | `src/Host/` | .NET 11, NativeAOT |
| Audio module | `src/AppCore.Audio/`, `native/src/nx_audio.c` | .NET 11; a variant of the core |
| SDK for app projects | `sdk/` | MSBuild props/targets |

SDL and sokol are fetched by CMake at pinned versions into `build/native/<preset>/_deps`. The core builds SDL with video and events only. A module with a native part of its own is a variant of the core, with a preset of its own: `win-x64-audio` and `android-arm64-audio` (`NX_AUDIO=ON`: SDL's audio, `nx_audio.c`, stb_vorbis) build into `build/native/<rid>-audio`; an app built with `-p:NxAudio=true` links that one (tasks `native.win.audio`, `native.android.audio`). Shaders in `native/shaders/*.glsl` are compiled by sokol-shdc during the build. The CMake build writes `build/native/<preset>/nx_link.props`, which tells the .NET build what to link. sokol gets `native/patches/sokol-formats.patch` (BC1 sRGB, ASTC 5x5, 6x6 and 8x8: the formats of the texture import step; ASTC found by its native GLES extension name). The patch is applied to the pinned sources when they are fetched and again whenever the patch changes.

The texture import step of app builds has a native half of its own, a host library: `cmake --workflow --preset texenc-win-x64` (or `texenc-linux-x64`) in `native/texenc`, into `build/texenc/<host>` (task `native.texenc`); see [textures.md](textures.md).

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

Publishing produces `libmain.so` (NativeAOT; NativeAOT does not normally compile for another OS, the NDK provides the linker and system libraries for it) and then packs `artifacts/prototype/nexus-prototype.apk` with `tools/ApkBuild`: SDL's Java activity, `libSDL3.so`, `libmain.so` and the assets, signed with a local debug key (`%LOCALAPPDATA%\NexusStudio\debug.keystore`, created on first use). No Gradle is involved. The APK starts `nexusstudio.app.NxActivity` (`native/android/java`): SDL's activity with the accelerometer off, which SDL otherwise keeps on only to report device rotation.

## Measuring

The prototype prints its numbers and exits when started with `NX_FRAMES=<n>`; `NX_VSYNC=0` turns vsync off, `NX_CAPTURE=<file.bmp>` saves the last frame (Windows). Reported: init time, time to the first frame, average and p99 frame time, bytes allocated after warm-up (expected 0).

The UI gallery (`samples/UiGallery`) builds the same way (`gallery.win`, `gallery.android`) and takes the same `NX_*` variables plus `NX_HOVER=x,y` (a pointer position in pixels, for screenshots of hover styles); it also reports the time spent on styles, layout and the draw list. See [ui-rendering.md](ui-rendering.md).

The gallery also takes `NX_SCROLL=y` (page scroll in layout units) and `NX_TYPE=text` (typed into a field) for scripted screenshots (`gallery.input`). Input and controls: [ui-input.md](ui-input.md).

Preview mode shows one screen of another project instead of the gallery, to see and measure it on a device. Prepare a folder with the project's `Assets/` tree (UXML, USS, TSS, images) and a `preview.rsp` with the arguments of `nexus-uishot`, one per line (`--theme`, `--ref-width`, `--element`, `--layer`, `--safe-layer`, `name=Assets/screen.uxml`; the first screen is shown, `NX_PREVIEW_SCREEN=name` picks another). With `--bench` the gallery runs a scripted measurement and logs one `NXBENCH` line per phase (60 frames per second, one frame per second, idle). On Windows start the gallery with `NX_PREVIEW=<folder>` (task `preview.measure` uses `artifacts/preview`); for Android publish with `-p:NxPreview=<folder>` (relative to `samples/UiGallery`), which packs `artifacts/uigallery/nexus-uigallery-preview.apk` (task `preview.android`).

## App demo

`samples/AppDemo` is an app made of pages, a popup, a fragment and the loading screen ([app-views.md](app-views.md)); its views' code is generated from `Assets/App/app.json` and the layouts at every build (`src/AppCore.Views/build/AppViews.targets`). Tasks: `appdemo.win`, `appdemo.android`.

Publishing ships the compiled UI (`app.uipack`, made by `nexus-ui pack-app`) instead of the `.uxml`/`.uss`/`.tss` text; `-p:NxAppPack=false` ships the text. The demo boots under the loading screen (`NX_BOOT_FAIL=1` makes the boot fail: the critical screen, task `appdemo.critical`), has signal buttons and the error screen, and restarts in the same process from the settings popup; after a restart it logs whether anything was left over.

A flow walks the screens and measures them: one step per line — `wait <s>`, `page <id> [screen]`, `popup <id>`, `back`, `error <text>`, `restart`, `repeat <n>`, `shot <file.bmp>` (Windows), `dump`, `quit` (see `samples/AppDemo/Flow.cs`). Each step logs one `NXAPP` line: the longest update (where views are built and switched), frames, the UI stage times and the bytes allocated. On Windows `NX_FLOW=<file>` names the flow (`appdemo.tour` runs `samples/AppDemo/flows/tour.txt` and saves screenshots); on Android it is packed into the APK with `-p:NxFlow=<file>` (`appdemo.android.measure`). `NX_SECONDS=<s>` quits after that time.

Another project's screens can be driven the same way: a folder with its `Assets/` tree (with `Assets/App/app.json`), an `app.rsp` (`--theme`, `--ref-width`, `--element`, `--layer`, `--safe-layer`, `--host-type`, one per line) and a `flow.txt`. On Windows `NX_APP=<folder>` (task `appdemo.external.win` uses `artifacts/appgate`); for Android `-p:NxApp=<folder>` packs `artifacts/appdemo/nexus-appdemo-external.apk` (`appdemo.external`).

With `-p:NxBridge=true` the demo carries the game bridge: tasks `appdemo.win.bridge` (`artifacts/appdemo/win-x64-bridge`) and `appdemo.android.bridge` (`nexus-appdemo-bridge.apk`). The host then drives it by commands ([host.md](host.md)); `gate.cli` and `gate.cli.android` run the gate batches.

With `-p:NxAudio=true` the demo has sound ([audio.md](audio.md)): `appdemo.win.audio` (with the bridge, `artifacts/appdemo/win-x64-audio`), `appdemo.android.audio` (`nexus-appdemo-audio.apk`), `appdemo.android.audio.bridge`; the batches `samples/AppDemo/flows/audio.batch.json` and `audio.android.batch.json` check it through the host. `make-sounds.py` synthesizes its sounds.

Hot reload: `appdemo.win.dev` builds with `-p:NxHotReload=true`; started with `NX_HOTRELOAD=samples/AppDemo` it reads the screens from the sources and shows saved changes while it runs (`appdemo.reload`).

## Host

`host.win` publishes `artifacts/host/nexus.exe`; `host.start` starts it for the project, `host.stop` stops it. What it serves and how to call it: [host.md](host.md).

## Your own project

The samples are app projects on `sdk/NexusStudio.props` and `sdk/NexusStudio.targets`; a game in a folder of its own uses the same two files, and `project.start` gives it a host with the engine's toolchain. See [sdk.md](sdk.md).

## Fonts

The prototype font atlas is generated by msdf-atlas-gen (task `font.atlas`), then `nexus-ui kern` adds the font's GPOS kerning to its JSON (task `font.kern`). See [ui-rendering.md](ui-rendering.md#fonts).

## Comparing with UI Toolkit

`nexus-uishot` (task `uishot.win` builds it) renders screens of a project folder offscreen and writes each element's rectangle and style as JSON; `uishot.ref` runs it with a local argument file `artifacts/uishot/ref.rsp`. See [ui-rendering.md](ui-rendering.md#matching-ui-toolkit).
