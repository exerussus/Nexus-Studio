# Changelog

All notable changes to the engine. Versions follow `major.minor.patch`: minor adds features, patch fixes bugs.
Russian version: [CHANGELOG.ru.md](CHANGELOG.ru.md).

## [0.26.0] — 2026-12-15

### Added
- Waking for an update without a frame: `AppFrame.TickAt(time)` runs the updates then, and a frame is drawn only if they changed something on screen. `AppFrame.WakeAt` still draws.
- Fixed ticks, Unity's FixedUpdate: `AppSpec.TickRate` and `AppHooks.Tick(double step)` — game logic at a steady rate that costs no frames while the screen is still. After a stall at most `AppSpec.TickCatchUp` steps (default 4) are caught up and the rest dropped; ticks stop in the background and start over on return. `FixedStep` — the same arithmetic on its own; `AppRunner.Ticks`.
- Why the app draws: `FrameStats.ReasonsPerSecond` (frames by reason: UI, animation, timer, request, continuous, window) and `UpdatesWithoutFrame`; the bridge's `game.status` prints them with the ticks.

### Changed
- The wake-ups the runner collects (`LateUpdate`, modules' `Update`, views, boot) are updates (`TickAt`), not frames: a frame follows only a change on screen. Code that draws outside the UI tree in `AppHooks.Frame` asks for its frames with `AppFrame.Request()` or `AppFrame.WakeAt`. The bridge no longer redraws the screen on every update while a call runs.
- In the background a timer of `TickAt` does not wake an app that sleeps there (`BackgroundMode.Sleep`).

## [0.25.1] — 2026-12-15

### Fixed
- Android: ASTC textures went to the GPU unpacked to RGBA8 (4–9 times the memory). sokol looks for ASTC support on GLES3 only by the WebGL extension name; `native/patches/sokol-formats.patch` adds the native one, `GL_KHR_texture_compression_astc_ldr`. The core now logs once when it has to unpack ASTC.
- A changed sokol patch is applied again: the patch step restores the pinned sources first and its command carries the patch's hash. Before, a build folder kept the patch it was first configured with.

## [0.25.0] — 2026-12-15

### Added
- Texture import step, Unity's Texture Import Settings for the build: every image an app ships is resized to its Max Size, given mipmaps (box or Kaiser filter), premultiplied by alpha for the app's colour space and compressed for the platform — BC1, BC3 or BC7 on Windows and Linux, ASTC 4x4, 5x5, 6x6 or 8x8 on Android and iOS — by rules in `Assets/App/textures.json` (a default, rules by path mask, platform overrides; Unity's choices for Low, Normal and High). Results are cached by content and settings, `obj/nx-textures/textures-report.txt` lists sizes on disk and in video memory. `nexus-ui textures`; MSBuild `NxTextures`, `NxTexturePlatform`, `NxTexEncLib`. The native half is a host library, `native/texenc` (task `native.texenc`): rgbcx and bc7enc for BC (MIT or public domain), stb_image_resize2, and the engine's ASTC encoder, a port of the Intel ISPC Texture Compressor's (MIT). Docs: [textures.md](docs/en/textures.md).
- The core loads the texture container (`NXTX`) with every mip level; on a device without ASTC the blocks are unpacked to RGBA8 on load by the engine's ASTC decoder (`nx_astc.c`, the whole LDR profile). `nx_texture_format_supported`, `nx_texture_get_info` (`Nx.TextureGetInfo`: size, format as uploaded, levels, video memory). sokol gets `native/patches/sokol-formats.patch` (BC1 sRGB, ASTC 5x5, 6x6, 8x8).
- Game bridge: `textures [--top N]` — images in video memory, largest first, with totals by format; `ui.pointer <down|move|up|wheel|tap|drag> x y` — raw pointer input, the wheel, drags and fingers (`--finger slot`) for checking input code without a person.
- `UiTree.SetBackgroundImage(e, path)` — a pinned background image from code; `AppImages.Add(name, bytes)` — an image from bytes under a name of the app's choosing; `AppImages.TryGet(path, out image, quiet)`; `AppImages.Each`.

### Changed
- The UI sampler filters between mip levels (textures without mipmaps draw as before).

### Fixed
- An image both listed by the app (`NxAppFile`) and referenced by a style went into the APK twice, and apksigner refused it.

## [0.24.0] — 2026-12-14

### Added
- Motion: `UiMotion` — tweens of an element's translate, scale, rotate and opacity or of any value through `IUiMotionListener`; eases (Quad, Cubic, Sine, Back, Bounce, Elastic), delay, loops (restart, yoyo), clocks with their own speed and pause, punch and shake, completion; struct handles, no allocations once warm. The app loop runs them and draws while any runs. Docs: [ui-motion.md](docs/en/ui-motion.md).
- Pins: `UiTree.SetTranslate`, `SetScale`, `SetRotate`, `SetOpacity`, `Unpin` — numeric code style for the properties that change every frame (UI Toolkit's style.translate, …): no USS text, no restyle, no layout; it stays over the style sheets.
- Perspective: `UiTree.SetTilt(e, perspective, rotateX, rotateY)` turns an element with its subtree in 3D; quads get a projective row (`Px`, `Py`; the quad is 144 bytes), drawn perspective-correct and hit through the inverse transform (`UiAffine` is projective).
- Custom drawing: `UiTree.SetDrawHook(e, IUiDrawHook, key)` with `UiPaint.Rect` and `UiPaint.Image` (a part of a texture, a tint, hard edges for seamless tiles); `UiTree.Repaint`.
- Multi-touch: every finger comes as `UiPointer` with `PointerId` 1 + its slot (`NX_EV_FINGER_DOWN/MOVE/UP`); the first one still moves the pointer.

## [0.23.0] — 2026-12-14

### Added
- Linear colour space: `"colorSpace": "linear"` in the `ui` section of `app.json` (`Nx.SetColorSpace`, `nx_set_color_space`). Colours are decoded to linear light, colour textures become sRGB textures premultiplied in linear light, the frame blends in linear light in a target of its own (sRGB, or float where sRGB targets do not blend) and is written to the screen encoded to sRGB — semi-transparent fills, dimmers and soft edges come out as in a Unity project in the Linear colour space. One more full-screen pass per drawn frame, only in this mode. Gamma stays the default.
- `NX_WINDOW=WxH`: the window's size for a run (checks and screenshots at a given size or aspect).
- Game bridge: `game.gc` — managed memory before and after a full compacting collection.

### Fixed
- Nine-slice images showed thin seams where their patches meet: each patch anti-aliased its own edges, so the background showed through at the joins. The edges a patch shares with the next one are now hard (`UiQuadKind.HardLeft`… in the image quad's `Aux`).

## [0.22.0] — 2026-12-14

### Added
- The app runner (`src/AppCore.App`): `AppRunner.Run(AppSpec)` runs an app with screens from start to quit — the window and the loop, the fonts, the UI from `app.json`, the boot, restarts in the same process with a leak check, the system back key; the app's code is a set of static hooks (`AppHooks`: setup, teardown, restart, click, signal, value, update, late update, frame, back at start) and the modules are `AppModule`s around it (`HotReloadModule`, `AudioModule.Create()`, `BridgeModule.Create(name)`). Hot reload is a module, so an app without it does not carry the file watcher. Docs: [app-runner.md](docs/en/app-runner.md).
- `app.json` section `ui`: the theme, the reference width, the root type, layer types, fragment host types and element stand-ins of screens written for UI Toolkit; `UiSettings.MakeRegistry()`.
- The app's files by reference (`NxAppFiles=referenced`, the default): `nexus-ui files` walks from `app.json` through the layouts, styles, themes, images and the sound catalog, and the build ships only those and stops on a missing one; `NxAppFiles=all` keeps the whole set.
- Fonts from the styles: `nexus-ui fonts` makes an MTSDF atlas with kerning for each font a style points to and `fonts.json` (`NxFontCharset`, default `sdk/fonts/charset.txt`: Latin, Latin-1, Cyrillic, punctuation, arrows); the runner loads them (`AppFiles.LoadFonts`). Atlases are loaded without premultiplying (`Nx.TextureLoadEx`, `Nx.TextureStraight`).
- UI from code: `UiBuild` (`Box`, `Label`, `Button`, `ScrollView`, `TextField`, `Toggle`, `Find`, `FindAll`, `FindType`, `Clear`, `Add`); the code style as UI Toolkit's `element.style` (`SetStyle`, `SetCodeStyle`, `CodeStyleOf`, applied after the inline style); `SetShown` as `style.display`; `UiControls.SetFieldLabel`.
- `NxUtil.DataDir(org, app)` — a writable folder for the app's data; `Nx.SetWindowMode` — windowed, fullscreen or borderless; `NxUtil.IsAndroid`.
- Game bridge: `ui.click`, `ui.text`, `ui.inspect`, `ui.set`, `ui.type` and `ui.tree --from` take an element's name, its type or classes (`.a.b`), with `:N` for the Nth match on screen, so elements made by code can be driven.
- `UiStyleSheet.Urls()`, `UxmlAsset.InlineUrls()`: the files a sheet or a layout points to; `project://database/...` urls resolve to project paths.

### Changed
- SDK: the properties that depend on the project's own settings (`NxConsole`, `NxAppRoot`, …) are derived in the targets, after the project's body; unsafe code is allowed by default; apps reference `AppCore.App`.
- Android: the app's library is published as `lib<assembly>.so` and packed into the APK as `libmain.so` (the assembly is no longer renamed to `main`); `ApkBuild` takes the assets as a list file (`--assets`) and a library under another name (`--lib FILE=NAME.so`).
- The app demo runs on the app runner. Windows exe 3.40 MB, APK 1.91 MB.

### Fixed
- The APK of an app with many files was not built on Windows: the command line passed the assets one by one and went past the 8191 characters of cmd.exe.
- `ui.click` and `ui.type` pressed the middle of an element's layout box, not of where it is drawn: under a scaled or moved ancestor they hit something else.
- A `url()` with a scheme (`unity-theme://default`) was broken by path normalizing.

## [0.21.0] — 2026-12-14

### Added
- The SDK for app projects outside the engine (`sdk/NexusStudio.props`, `sdk/NexusStudio.targets`): .NET 11 and NativeAOT defaults, the engine's references and modules (`NxAudio`, `NxBridge`, `NxHotReload`), the native core, the screens' code, the app's files (`NxAppFile`, `NxAppExtra`), the UI pack and the APK with a manifest from `sdk/android/AndroidManifest.xml` (`NxAndroidPackage`, `NxAndroidLabel`, `NxApkOut`, `NxInternet`); `NexusStudioMinVersion` stops a build on an older engine. `NxConsole=true` makes a console program (tests, headless runs, tools): no engine references, no screens, and on Android an executable instead of `libmain.so`. Docs: [sdk.md](docs/en/sdk.md).
- Host command `project.start <folder>`: starts a host for such a project (writes its `.nexus/engine.json`); the project's tasks run with the engine's toolchain and `NEXUS_STUDIO_ROOT`.
- Host command `device.run <exe> [args…] [--with <paths>]`: runs a console program built for Android on the device through adb (push, run, output, exit code).

### Changed
- The app demo is built on the SDK (its own Android manifest is gone); the Windows exe and the APK are as before.

## [0.20.0] — 2026-12-14

### Added
- The audio module (`src/AppCore.Audio`, `-p:NxAudio=true`): sound events by key from `Assets/App/sounds.json` (fields as AppCore's SoundSettings: modes custom/default/off, volume per event and clip, pitch range, cooldown, variants that do not repeat), WAV and OGG Vorbis clips decoded once at start; `AppAudio.Play(int)` without allocations, `Get(key)` handles, `Muted`, `MasterVolume`, `StopAll`; UI sounds for clicks, popups and the error screens from the core's events, without code. Its native part (`nx_audio.c`) mixes through SDL audio streams, opens the device on a thread of its own on the first sound and closes it after silence: an open device costs 6 % of a core on a phone, a closed one nothing.
- Native variants of the core per module: presets `win-x64-audio` and `android-arm64-audio` (`NX_AUDIO=ON`) build into `build/native/<rid>-audio`; tasks `native.win.audio`, `native.android.audio`.
- `nexus-ui gen` writes a `Sounds` class (a constant per event) when the app has a sound catalog.
- `Events<AppViewEvent>`: a page shown, a popup opened or closed, the error or critical screen shown.
- Bridge commands `audio.state`, `audio.list`, `audio.play`, `audio.mute`, `audio.keep`; host command `app.cpu` (the % of a core an Android app uses).
- App demo: sounds of its own (`make-sounds.py`), the settings popup's sound toggle and volume, tasks `appdemo.win.audio`, `appdemo.android.audio`, `appdemo.android.audio.bridge`, batches `audio.batch.json` and `audio.android.batch.json`. APK with sound 2.11 MB (without 1.99 MB).
- Docs: [audio.md](docs/en/audio.md).

### Fixed
- The UI gallery's images (`frame.png`, `picture.png`) carried an embedded metadata chunk of 5.6 KB each; they are plain PNG files now.

## [0.19.0] — 2026-12-14

### Added
- `host.upgrade`: replaces the running host with a new build and restarts it (`--build host.win` builds it first); the new host takes over the port and the efc channel only after the old one has answered and exited, and a new host that does not start is rolled back.
- The guard (`nexus guard`, `guard.install`, `guard.status`, `guard.uninstall`): starts the host when a request comes to the efc channel and the host is down, keeping the channel's pulse meanwhile; on Windows it goes into the user's autostart.
- `nexus --version`; `host.status` shows the executable.

### Changed
- The host runs from its own copy in `.nexus/bin/` (`nexus start` installs it), so building the host does not collide with the running one. One host per project is enforced with `.nexus/host.lock`.
- The native core builds SDL with video and events only: audio, joystick, haptic, HIDAPI, power, sensor, dialog and tray are off until a module needs them. App demo: APK 2.20 → 1.99 MB, Windows exe 4.01 → 3.55 MB; `libSDL3.so` 1.88 → 1.35 MB.

## [0.18.0] — 2026-12-13

### Added
- Host command `device.wake`: turns a device's screen on and takes away a lock screen without a PIN, and fails with `reason: "locked"` when a person has to unlock it; the phone gate batch runs it before starting the app.

### Changed
- `device.use` keeps the chosen device in `.nexus/device.txt`, so it outlives a restart of the host; without an id it shows the device.

### Fixed
- Game bridge on Android: the app aborted at start, because `RandomNumberGenerator` loads OpenSSL, which Android does not have; the token now comes from `Guid.NewGuid`. The bridge also tried to write the desktop instance file there (`OperatingSystem.IsAndroid` is false in a linux-bionic build): `GameBridge.IsAndroid` goes by the runtime identifier.

## [0.17.0] — 2026-12-13

### Added
- Commands (`src/AppCore.Commands`): `CommandSpec` with arguments (positional, options, flags, rest), flags `ReadOnly`, `Long`, `Confirm`, `Idempotent`; `CommandCall` with text output, `Data`, artifacts, phases and continuations polled until done; `CommandRegistry` (checking arguments, `help`, a catalog, MCP input schemas); `Batch` in the efc format (`${step.path}` references, `expect`, `always`, `onError`, step timeouts); the efc exit codes and reasons.
- Project host `nexus` (`src/Host`, NativeAOT): one process per project serving the same commands through the command line, a local HTTP API with a token, an efc/1 file channel in `.nexus/efc` (cancel, batches with steps, artifacts) and MCP on stdio (the tool list follows the attached games). Commands for tasks (`task.list`, `task.run`), Android devices (`device.list`, `device.use`, `apk.install`, `app.start`, `app.stop`, `app.meminfo`, `logcat`, `device.screen`) and games (`game.list`, `game.launch`, `game.attach`, `game.detach`; a game that quit or stopped answering is detached). `nexus start` breaks away from the starter's job on Windows. Tasks `host.win`, `host.start`, `host.stop`.
- Game bridge (`src/AppCore.Bridge`, `-p:NxBridge=true`): a loopback TCP server in the game, calls on the main thread between updates; commands `game.status`, `game.ready`, `game.logs`, `game.counts`, `ui.tree`, `ui.find`, `ui.inspect`, `ui.text`, `ui.click`, `ui.type`, `ui.set`, `ui.shot`, `views.state`, `views.page`, `views.popup`, `views.back`, `views.error`, `app.restart`, `app.quit`. The host adds them as its own commands when it attaches; on Android it finds the game in logcat and forwards a port.
- Native core: frame capture `nx_capture_request` / `nx_capture_take` (D3D11 and GLES), `NxUtil.Listener` for the log.
- App demo: the bridge build (`appdemo.win.bridge`, `appdemo.android.bridge`; the APK gets the `INTERNET` permission) and the gate batches `samples/AppDemo/flows/gate.batch.json` and `gate.android.batch.json` (tasks `gate.cli`, `gate.cli.android`).
- Docs: [host.md](docs/en/host.md).

## [0.16.0] — 2026-12-13

### Added
- Shipped UI from a pack: `nexus-ui pack-app` compiles what an app's views and screens use and the project's themes into one pack; the target `NxPackAppUi` (`AppViews.targets`) builds it; `AppFiles.LoadUi` loads `app.uipack` when the app has it, so nothing is parsed at run time. The app demo publishes it instead of the text (`-p:NxAppPack=false` ships the text).
- Error and critical screens: `ShowError`/`HideError`, `ShowCritical`/`HideCritical`, layouts `Assets/App/Screens/Error|Critical/*.uxml` or built-in ones, names `message`, `close`, `title`, `details`, `reboot`, `quit`; `AppScreenEvent` (`ErrorClosed`, `Reboot`, `Quit`). «Back» closes the error screen and does nothing past the critical one. The loading screen gets `progress` (`SetLoadingProgress`), `ShowLoadingScreen`, `HideLoadingScreen`; the screens keep their order (loading < error < critical).
- `AppBoot`: the app's start-up steps (function pointers polled once per update) under the loading screen, with progress and status; a failing or throwing step puts up the critical screen; at the end the start page is shown.
- In-process restart: `AppRestart.Request`/`TryTake` (from any thread, requests merge), `RestartReason`, `AppRestart.Last`, `AppCarryOver<T>` for one value carried over. Helpers for the teardown: `AppLoop.RemoveSurface`, `AppFrame.ResetTimers`, `AppImages.Dispose`; for a leak check: `EventReaders.Total`, `Nx.TextureLive()`, `AppLoop.SurfaceCount`.
- Native core: `nx_texture_destroy` (slots are reused), `nx_texture_live`, `nx_cursor` (visible, hidden, locked; nothing on Android).
- Page cursor: `"cursor": "keep|lock|unlock"` in `app.json`, applied through `AppViews.Platform` (`IUiPlatform.SetCursor`); error and critical screens free the pointer.
- Signals: the class `signal-button` and the element `SignalButton` send `AppSignal` (the element's name, its view); the generator writes `Signals` with an id per signal button of the layouts.
- App demo: a boot, signal buttons, the error screen, a restart with a leak check, flow steps `error` and `restart`, task `appdemo.critical`.

### Changed
- `Views.Connect` (generated) resets the elements `E` of every view, for a table built again.

### Fixed
- `src/AppCore.Views/build/AppViews.targets` was left out of the repository in 0.15.x: `.gitignore` ignored every `build/` folder, not only the native build output at the root.

## [0.15.1] — 2026-12-13

### Fixed
- App demo: a finished flow kept asking to be woken at a moment already passed, so the app drew 60 frames a second after its last step; now it sleeps.
- App demo: an APK built with `-p:NxApp=<folder>` left out the folder's `app.rsp` and `flow.txt`.

## [0.15.0] — 2026-12-13

### Added
- Navigation in `AppViews`: `Start`, `SwitchToPage`, `SwitchToPrevPage` and `Back` with a history of the last 8 pages (back takes the entry off and does not put the page left on it); a page switch closes the open popups; «back» closes the top popup first, then follows the page's `back` setting (`none` does nothing for the system key). `Update(now)` runs the steps and wakes the loop at `NextWake`.
- Actions in layouts: classes `to-<page>__navigation`, `open-<popup>__navigation` and `to-back-page__navigation` on a button or any element; back on an element that is not a button acts as a dimmer (only a click on the element itself); a control inside keeps its click.
- Loading screen: `Assets/App/Screens/Loading/loading.uxml` (or a built-in one) covers a switch with `withScreen: true`: it is drawn before the page is built and stays at least `LoadingMinSeconds`; requests during the switch run after it under the same screen. `SetLoadingStatus` fills the `status` label.
- Generated views' code: `nexus-ui gen` writes, from `app.json` and the layouts, a static partial class per view (`Id`, the named elements `E`, partial `OnInit`, `OnShow`, `OnHide`) and `Views.Connect`; `src/AppCore.Views/build/AppViews.targets` runs it before the compiler when the inputs change. Names used twice and missing layouts stop the build.
- Hot reload during development: `UiAssets.Reload` compiles a changed sheet in place or replaces a document, `UiTree.RestyleAll` restyles, `AppViews.ReloadLayout` rebuilds the views built from a layout (hooks run again, visibility, popup order and fragments are kept), `AppHotReload` watches a project's `Assets/` and applies changes on the main thread.
- `UiClick.Target`: the element under the pointer at release.
- `AppFiles` (`src/AppCore`): reading app files and MSDF fonts, `AppAssetSource`, `AppImages`.
- `samples/AppDemo`: pages, a popup, a fragment and the loading screen with generated code; a scripted flow logs `NXAPP` lines per step and takes screenshots; it can drive another project's screens (`NX_APP`, `-p:NxApp`). Tasks `appdemo.*`.

### Changed
- `AppViews.ShowPage` is replaced by `Start` and `SwitchToPage`; the field `Back` is now `BackAction`.

### Fixed
- Layout: a subtree hidden with display: none and shown again took zero sizes from the layout cache (its children stayed at 0×0, and text was measured as empty). A hidden subtree now drops its cache, as Yoga does.
- App loop: a timer asked for during an update for a moment already passed was consumed by the frame drawn in the same iteration, and an on-demand app could sleep for good. Only a timer due when the iteration began draws now; one asked for during the updates runs the next iteration.

## [0.14.0] — 2026-12-13

### Added
- `NexusStudio.AppCore.Views` (`src/AppCore.Views`): the screens of an app in a UI tree. `Assets/App/app.json` lists pages (the first is the start page; `back`: `previous`, `none`, `page:<id>`), popups and fragments (`in`, `host`); layouts are found by convention, `Assets/App/Pages|Popups|Fragments/<Type>/<id>.uxml`. `AppManifest.Parse` reports problems with line numbers. `AppViews` keeps the views as arrays by dense slot (`PageId`, `PopupId`, `FragmentId`), creates the pages, popups and screens layers, builds a layout on first show and keeps hidden views collapsed in the tree: `ShowPage`, `OpenPopup`, `CloseTopPopup`, `ShowFragment`, `HideFragment`, `Prewarm`. Hooks `OnInit`, `OnShow`, `OnHide` are function pointers; showing and hiding fire them for fragments too. Switching views after the first build allocates nothing.
- Fragment hosts in UXML: `NexusStudio.AppCore.Views.FragmentHost` with `host-id`; `RegisterHostType` takes another type name.
- `UiTree.SetCollapsed`: display: none set by code, whatever the styles say.

## [0.13.0] — 2026-12-13

### Added
- UI gallery preview mode takes `--bench` in `preview.rsp`: after a warm-up, three 10-second phases (60 frames per second, one frame per second, idle) each log a line `NXBENCH ...` with frame rate, UI stage and submit times, process CPU and allocations.
- Android apps start the engine's activity `nexusstudio.app.NxActivity` (`native/android/java`), SDL's activity with the accelerometer kept off. SDL listened to it all the time (about 50 events a second) only to report device rotation; an idle app on a POCO C65 now takes 0.07% CPU instead of 1.5%.

### Changed
- A preview clears to black, as a UI Toolkit panel over a black camera does.

### Fixed
- App loop: a timer asked for in `OnUpdate` was lost when an earlier timer fired in the same iteration, and an on-demand app could sleep until the next event.

## [0.12.0] — 2026-12-13

### Added
- Pixel grid as in UI Toolkit: pixel lengths of margins, paddings, borders and insets resolve to whole device pixels, and drawn rectangles are aligned the way Yoga aligns them (each offset rounded on its own, sizes between rounded absolute edges, halves up). `UiTree.PixelAlignLengths` turns length alignment off.
- Pair kerning: `nexus-ui kern <font.ttf> <atlas.json>` writes a font's kerning (the GPOS `kern` feature and the legacy `kern` table) into an msdf-atlas-gen JSON, since msdf-atlas-gen reads only the legacy table. The runtime looks pairs up in a flat open-addressing table. The prototype font now carries 2880 pairs (task `font.kern`).
- `nexus-uishot` (`tools/UiShot`): renders UXML screens of a project folder offscreen into images of an exact size and writes every element's rectangle and resolved style as JSON, to compare screens with UI Toolkit (tasks `uishot.win`, `uishot.ref`).
- Native core: `NX_INIT_OFFSCREEN` (D3D11) renders into a texture of the requested size behind a hidden window.
- UI gallery preview mode: shows one screen of another project (a folder with `preview.rsp` and its `Assets/`) instead of the gallery, on Windows (`NX_PREVIEW`) and Android (`-p:NxPreview=`); tasks `preview.measure`, `preview.android`.
- `UiSurface.ReferenceWidth`: the scale follows the window width, as a "scale with screen size, match width" panel does.
- `UiElementRegistry.StandIn` and `RegisterStandIn`: stand-ins for custom elements of another code base, so its screens lay out as they are.
- Scroll view scrollers are elements (`unity-scroller--vertical`, `unity-scroller--horizontal`); in `Auto` mode they are shown only when the content overflows.
- `UiRenderer.SyntheticBoldWeight`: extra stroke weight for simulated bold (0 by default).

### Changed
- The built-in theme (`UiTheme.Default`) takes the values of UI Toolkit's light runtime theme, measured from resolved styles: paddings, margins, colours, field, toggle, slider and scroller sizes.
- Text follows UI Toolkit: a word longer than the line overflows instead of breaking, simulated bold widens the spacing (0.07 em between characters) without thickening strokes, an empty label has no height (a text field keeps its line), measured text is rounded up to whole pixels.
- A relative `url()` in a style sheet resolves against the sheet's folder.

### Fixed
- Line breaking counted the spacing after the last character of a line, so text with letter spacing wrapped a little early.

## [0.11.0] — 2026-12-12

### Added
- USS transitions (`UiTransitions`): colours, opacity, transforms, sizes and positions, margins, paddings, borders, radii, font size and spacing move over `transition-duration` with `transition-delay` and any of UI Toolkit's 23 timing functions; retargeting from the current value, the CSS reversing rule, inherited values flowing to children; events `UiTransitionStart`/`End`/`Cancel`. Frames are drawn only while transitions run; nothing is allocated.
- UI gallery: buttons, rows, toggles and fields with transitions, an opening panel (height through layout) with eased dots.
- Documentation: transitions in `docs/en/ui-styles.md`.

## [0.10.0] — 2026-12-12

### Added
- UI virtualization. `ListView` (`<ui:ListView>`, `UiControls.SetListItems`): rows of a fixed height recycled while the list scrolls, bound to the app's data by index through `make`/`bind` function pointers; selection (`UiSelectionChanged`), taps (`UiItemClicked`), alternating rows, `ScrollToIndex`. 10 000 rows cost about a dozen rows of elements; scrolling binds only the rows that come into view and allocates nothing.
- Culling: subtrees outside the clip are not drawn (scroll view rows and `overflow: hidden` elements); `UiRenderer.Culled`, `UiRenderer.CullClipped`.
- `UiTree.SetFixedSize` (a size styles do not override) and `UiTree.SetHidden` (laid out, not drawn or picked).
- UI gallery: a 10 000-row list.

## [0.9.0] — 2026-12-12

### Added
- UI core, step 5: input and controls (`src/AppCore.Ui/Input`, `src/AppCore.Ui/Controls`). `UiInput` picks what is under the pointer as it is drawn (offsets, transforms, `overflow: hidden`, `picking-mode`), keeps `:hover` on the element and its ancestors, `:active`, `:focus`, `:checked` and `:disabled` (`UiTree.SetEnabled`), and allocates nothing on pointer moves, drags, scrolling and typing.
- Typed UI events through `Events<T>`: `UiClick`, `UiValueChanged`, `UiTextChanged`, `UiSubmit`, `UiFocusChanged`, `UiPointer`; synchronous text filters as function pointers (`UiControls.SetTextFieldFilter`).
- Controls with UI Toolkit's structure and class names: `Button`, `Toggle`, `Slider`, `SliderInt`, `TextField` (caret, selection, clipboard, password, max length, placeholder, IME composition), `IntegerField`, `LongField`, `FloatField`, `DoubleField`, `ScrollView` (touch drag with a threshold that cancels the press, inertia, elastic or clamped ends, wheel, nested lists, scroll indicators). Enter submits and closes the keyboard; moving between fields keeps it up.
- `UiTheme.Default`, the built-in look of controls (`unity-theme://default`).
- Safe area: the native core reports the insets of notches and system bars; `SafeLayer` and `FullLayer` elements.
- Code-owned offsets of elements (`UiTree.OffsetX/OffsetY`), drawn and hit-tested without layout; editable text in char buffers (`UiTree.SetTextChars`).
- Native core: touch flag on pointer events, pointer leave, safe area in `nx_info`, `nx_clipboard_get`/`nx_clipboard_set`, long committed text split across events.
- UI gallery: a controls card and a scrolling list, the whole page scrolls; task `gallery.input` (scripted scroll, typing and hover).
- Documentation: `docs/en/ui-input.md`.

## [0.8.0] — 2026-12-12

### Added
- App loop (`src/AppCore`, `NexusStudio.AppCore`): sleeps in `nx_wait` until something happens and draws only when the frame policy says so. Modes `OnDemand` (default: frames only for UI changes, requests, animations and timers), `Continuous`, `Limited` and `Manual`; a frame-rate cap, runtime vsync, a background policy (`Sleep` or `Tick`), timers (`AppFrame.WakeAt`) and wake-ups from other threads. Apps are structs called through a generic constraint; the loop allocates nothing.
- Counters of the loop (`AppFrame.Stats`): frames, wake-ups, events, time asleep, process CPU, allocations, stage timings and the reason of each frame.
- `NexusStudio.AppCore.Overlay`, the first optional module: an on-screen panel with the counters.
- `Events<T>` (`src/AppCore.Base`): typed event streams with a cursor per reader, batch reads, posting from other threads; nothing is stored without readers, no allocations in steady state.
- Native core: `nx_wait` (sleep until an event or a timeout), `nx_wake` (from any thread), `nx_set_vsync`, window exposed and focus events, mouse wheel, `NX_INIT_RUN_WHILE_PAUSED` for Android.
- `UiTree.Changed`: set only by visible changes, so a hover that no rule styles draws nothing.
- UI gallery on the new loop, with buttons for the frame modes and the overlay; tasks `gallery.idle` and `gallery.busy`.
- Documentation: `docs/en/app-loop.md`.

## [0.7.0] — 2026-12-12

### Added
- UI core, step 4: rendering (`src/AppCore.Ui/Render`). `UiRenderer` turns a styled, laid-out tree into a draw list: background colours, borders with width and colour per side, per-corner radii (scaled down together when too large), background images with size, position, repeat, scale mode and tint, 9-slice, text, opacity down the tree, `translate`/`rotate`/`scale` about `transform-origin`, `overflow: hidden` clipping, `visibility`. Building the list allocates nothing.
- Text: MSDF fonts from msdf-atlas-gen JSON (`UiFont`, `UiFontSet`), line breaking at spaces and inside long words, the nine `-unity-text-align` anchors, ellipsis, letter/word/paragraph spacing, outline, shadow with blur, synthetic bold and italic. Text elements measure themselves for layout.
- Native core: a 128-byte instanced UI quad (rounded box with per-side borders and colours, MSDF glyph with outline, rounded textured image) under a 2D affine transform; batches with their own texture and scissor rectangle; premultiplied alpha; `nx_texture_load` decodes PNG/JPEG/TGA/BMP (stb_image).
- `samples/UiGallery`: a UXML/USS screen drawn by the UI core with hover and press, for Windows and Android; tasks `gallery.win`, `gallery.measure`, `gallery.hover`, `gallery.android`.
- Documentation: `docs/en/ui-rendering.md`.

### Changed
- `nx_frame_desc` takes UI quads and batches instead of the prototype quad format; the prototype draws through the new format.

## [0.6.0] — 2026-12-12

### Added
- UI core, step 3: UXML (`src/AppCore.Ui/Uxml`). A compiler from UXML text to a flat node table with a small XML reader of its own (no System.Xml in builds), errors with line and column. Elements, `name`, `class`, inline `style`, `picking-mode`, `text`, `<Style>` at any level, `<Template>` and `<Instance>`; `src` in every form UI Toolkit writes (`project://database/...`, `/Assets/...`, relative).
- `Uxml.CloneTree`: builds elements from a compiled document the way UI Toolkit's CloneTree does. Built-in elements get UI Toolkit's classes; project elements are registered by full type name in `UiElementRegistry`; an unknown type becomes a plain element with a warning.
- `UiAssets`: compiled sheets and documents by project path, `@import` resolved, `unity-theme://default` as the built-in theme, hot-reload invalidation.
- `UiPack`: binary packs of compiled UI assets for builds; loading copies tables and maps names, nothing is parsed. Values are stored once, only tokens needed at runtime are kept.
- `nexus-ui` tool (`tools/UiTool`): `check` reports problems in a project's UXML/USS, `pack` writes a pack.
- Element text and picking mode in the tree; `UiTree.FindByName`.
- Documentation: `docs/en/ui-uxml.md`.

## [0.5.0] — 2026-12-12

### Added
- UI core, step 2: USS styles (`src/AppCore.Ui/Style`). A parser that turns a sheet into a compact compiled form (interned names, values parsed in advance, shorthands expanded, selectors indexed by their rightmost key) and reports errors with line and column instead of failing. Selectors: type, class, `#name`, `*`, descendant, child, `:hover`, `:active`, `:inactive`, `:focus`, `:checked`, `:selected`, `:disabled`, `:enabled`, `:root`.
- Cascade in UI Toolkit order: sheet tier, specificity, the sheet's place in the hierarchy, rule order, inline style. Inheritance of text properties, UI Toolkit initial values, `initial`, custom properties with `var()` and fallbacks (scoped per element, usable in shorthands and in other variables).
- Around 80 properties: layout, background and borders, 9-slice, text, transforms, transitions. Computed values live in the element tables; layout is invalidated only when a layout property changes, drawing changes mark `UiTree.VisualDirty`.
- Element API for styles: type name, `#name`, classes, pseudo-states, attached sheets, inline style. `UiStyle.Update` restyles only dirty elements and allocates nothing.
- Tests for parsing and the cascade; documentation: `docs/en/ui-styles.md`.

## [0.4.0] — 2026-12-12

### Added
- UI core, step 1 (`src/AppCore.Ui`): the element tree as tables (one array per property, handles with generations) and flexbox layout — a C# port of the Yoga algorithm that UI Toolkit uses: direction and reverse, wrap and wrap-reverse, justify, align-items/self/content, grow/shrink/basis, margins, padding, borders, min/max, px and %, absolute children, measured leaves (text), per-element caching, pixel snapping. No allocations on relayout.
- `tests/AppCore.Ui.Tests`: a dependency-free test runner; layout cases with known answers and 600 random trees checked against Yoga itself (`oracle/gen_layout.mjs`, fixtures in `fixtures/`).
- `THIRD-PARTY-NOTICES.md`.

## [0.3.2] — 2026-12-12

### Fixed
- Prototype: scene time stops while the app is in the background, so animation continues where it was after returning.

## [0.3.1] — 2026-12-12

### Fixed
- Prototype layout on narrow (portrait) screens: the title and stats shrink to fit, the counter moves under the button, the text field and the hint fit the width (the hint wraps), the cube is drawn in the free area and moves above the on-screen keyboard.

## [0.3.0] — 2026-12-12

### Added
- Native core `nx_core` (`native/`): SDL3 3.4.22 for window, input and IME, sokol_gfx for drawing (D3D11 on Windows, GLES3 on Android). Built with CMake presets: `cmake --workflow --preset win-x64` / `android-arm64`.
- Shaders written once and compiled by sokol-shdc for HLSL and GLSL ES: instanced UI quads (rounded rectangles, MSDF glyphs) and a lit mesh.
- `src/AppCore.Native`: C# bindings of the core (`LibraryImport`, blittable structs, frame command buffer); linked statically, every call is direct.
- `samples/Prototype`: button, Latin and Cyrillic MSDF text (Noto Sans, OFL), text field with IME, rotating lit cube, on-screen frame time and per-frame allocations. Measurement mode via `NX_FRAMES`, `NX_VSYNC`, `NX_CAPTURE`.
- Android build from Windows: NativeAOT `libmain.so` (linux-bionic-arm64) linked with the NDK, and `tools/ApkBuild` — an APK packer on the SDK tools (javac, d8, aapt2, zipalign, apksigner), no Gradle.
- Setup installs CMake 4.5, Ninja 1.13, sokol-shdc and (optionally) msdf-atlas-gen, pinned by sha256.
- Building guide (`docs/en/building.md`, `docs/ru/building.md`).

### Changed
- The `engine` setup platform is gone: the native-core tools now come with Windows, Android and Web.

## [0.2.0] — 2026-12-11

### Added
- Toolchain setup: `toolchain.json` lists what each platform needs; `setup install` downloads and installs what is missing into a per-user folder, without administrator rights.
- Standalone installer `nexus-setup` (NativeAOT, about 6 MB): a console wizard with platform choice, license screens (the Android SDK license is shown in full and must be accepted), plan and progress. Runs without .NET installed; installs .NET itself.
- Bootstrap scripts `setup.ps1`, `setup.sh`, `setup.cmd` for working in the repository.
- Resumable downloads with checksum verification (sha256/sha512).
- `.nexus/toolchain.props` (imported by `Directory.Build.props`) and `.nexus/toolchain.env.json`, generated by setup.
- CI workflow that builds the installer for Windows, Linux and macOS and attaches it to releases.
- Setup guide (`docs/en/setup.md`, `docs/ru/setup.md`).

## [0.1.0] — 2026-12-11

### Added
- Repository scaffold: folder structure, README in English and Russian, MIT license.
- Shared build settings (`Directory.Build.props`): .NET 11, warnings as errors, AOT and trimming compatibility.
- UXML and USS subset specification for the UI core (`docs/en/ui-subset.md`, `docs/ru/ui-subset.md`).
