# Using the engine from your own project

A game lives in its own folder, outside the engine's repository. It reaches the engine through `sdk/`: two MSBuild
files that set up an app project the way the engine's samples are set up, and the host, which builds and runs it with
the engine's toolchain.

## Pointing at the engine

The project imports the SDK from its `Directory.Build.props` and `Directory.Build.targets`:

```xml
<!-- Directory.Build.props -->
<Project>
  <Import Project="engine.local.props" Condition="Exists('engine.local.props')" />
  <PropertyGroup>
    <NexusStudioRoot Condition="'$(NexusStudioRoot)' == ''">$(NEXUS_STUDIO_ROOT)</NexusStudioRoot>
    <NexusStudioMinVersion>0.21.0</NexusStudioMinVersion>
  </PropertyGroup>
  <Import Project="$(NexusStudioRoot)sdk/NexusStudio.props" Condition="Exists('$(NexusStudioRoot)sdk/NexusStudio.props')" />
</Project>

<!-- Directory.Build.targets -->
<Project>
  <Target Name="NxNoEngine" BeforeTargets="Restore;Build" Condition="!Exists('$(NexusStudioRoot)sdk/NexusStudio.targets')">
    <Error Text="Nexus Studio not found: set NEXUS_STUDIO_ROOT or engine.local.props" />
  </Target>
  <Import Project="$(NexusStudioRoot)sdk/NexusStudio.targets" Condition="Exists('$(NexusStudioRoot)sdk/NexusStudio.targets')" />
</Project>
```

`engine.local.props` is the machine's own, git-ignored: `<NexusStudioRoot>C:\path\to\Nexus Studio\</NexusStudioRoot>`
in a `PropertyGroup`. Without it the engine comes from `-p:NexusStudioRoot=` or the `NEXUS_STUDIO_ROOT` environment
variable, which the host sets for the projects it serves. `NexusStudioMinVersion` makes the build fail with a clear
message on an older engine.

## What the SDK gives a project

- .NET 11, NativeAOT (`PublishAot`), `OptimizationPreference=Speed`, invariant globalization, system resource keys,
  unsafe code allowed (the screens' code and the app runner's hooks use function pointers).
- An app (the default): an executable on desktop; on Android `libmain.so` that the engine's activity loads, packed
  into an APK after `publish -r linux-bionic-arm64` (no Gradle). It references the engine's projects (`AppCore.Native`,
  `AppCore.Ui`, `AppCore`, `AppCore.Views`, `AppCore.App` ([app-runner.md](app-runner.md)), and
  `AppCore.Bridge`/`AppCore.Audio` with `NxBridge`/`NxAudio`), links the
  native core from `build/native/<rid>[-audio]`, generates the screens' code from `Assets/App/app.json`
  ([app-views.md](app-views.md)) and ships the app's files.
- A console program (`NxConsole=true`): tests, headless runs, tools. No engine references, no screens, no APK; on
  Android an executable for `device.run`.

Properties a project sets (all optional):

| Property | What |
| --- | --- |
| `NxConsole` | `true` — a console program (above) |
| `NxAppRoot` | the folder that holds `Assets/App`; default the project folder |
| `NxAudio`, `NxBridge`, `NxHotReload` | modules: sound ([audio.md](audio.md)), the game bridge ([host.md](host.md)), hot reload |
| `NxAndroidPackage`, `NxAndroidLabel` | the APK's package (default `nexusstudio.<project>`) and label |
| `NxApkOut` | where the APK goes; default `bin/apk/<package>.apk` |
| `NxInternet` | the INTERNET permission; on by default with the bridge |
| `NxAppFiles` | `referenced` (the default) or `all`: which files ship (below) |
| `NxFontCharset` | the characters of the font atlases; default `sdk/fonts/charset.txt` |
| `NxTextures`, `NxTexturePlatform`, `NxTexEncLib` | the texture import step: on (`true`, the default), its platform (from the runtime identifier), its native library ([textures.md](textures.md)) |
| `NexusStudioMinVersion` | the engine version the project needs at least |

## The app's files

With `NxAppFiles=referenced` (the default) the app ships what it uses: `nexus-ui files <project> <list>` walks from
`app.json` — the layouts of its views and screens, the styles and themes they reach (the `ui.theme` of `app.json`, or
every `.tss`), the images their `url()` point to, `sounds.json` and its clips with `NxAudio` — and stops the build on a
file that is missing. `NxAppFiles=all` ships every layout, style, theme, JSON and image under `$(NxAppRoot)Assets`
instead (and the sounds with `NxAudio`).

`NxAppFile` items add files the code loads itself (any path under `$(NxAppRoot)`; with `all` a project that lists its
own replaces the default set). `NxAppExtra` items (with `Name` = the path inside the APK) add files in a target that runs
before `NxApk`. Everything shipped keeps its path under `$(NxAppRoot)`: next to the executable on a desktop, an asset
in the APK on Android. Images under `Assets` go through the texture import step on the way: resized, given mipmaps,
premultiplied and compressed for the platform by the rules in `Assets/App/textures.json` ([textures.md](textures.md)). The APK's manifest comes from `sdk/android/AndroidManifest.xml`; the app's library is published
as `lib<assembly>.so` and goes into the APK as `libmain.so`.

## Fonts

The fonts the styles point to (a `url()` of a `.ttf` or `.otf`) become MSDF atlases at build time:
`nexus-ui fonts <project> <list> <out>` makes an MTSDF PNG and the metrics with kerning per font (msdf-atlas-gen from
the engine's toolchain) for the characters of `NxFontCharset` (ranges like `[0x20, 0x7E], 0x2116`), and `fonts.json`
listing them; the default font is the first one the theme names. The app runner loads them at start
([app-runner.md](app-runner.md#fonts)); an app without fonts gets the built-in fallback font.

`NxConsole` is read by the targets, so the project sets it in its own `.csproj`; everything that depends on it
(engine references, Android executable or library) is decided there.

## The host for a project

The engine's host starts a host for the project: `nexus project.start <folder>`. It writes `.nexus/engine.json` in the
project (where the engine is), and the project's host runs the project's `nexus.tasks.json` with the engine's
toolchain (.NET, Android SDK and NDK) and `NEXUS_STUDIO_ROOT` set. The commands are the same as the engine's
([host.md](host.md)): `task.run`, `apk.install`, `device.run`, `logcat`, `game.attach`.

`device.run <exe> [args…] [--with <paths>]` pushes a console program built for Android (and the files or folders of
`--with`) to `/data/local/tmp/nexus/<name>` on the device, runs it there and returns its output and exit code.
