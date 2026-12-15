# The app runner

`NexusStudio.AppCore.App` (`src/AppCore.App`) runs an app with screens from start to quit: the window and the loop
([app-loop.md](app-loop.md)), the fonts, the UI from `Assets/App/app.json` ([app-views.md](app-views.md)), the boot,
restarts in the same process and the modules. The app gives it an `AppSpec` and its code as static functions.

## A minimal app

```csharp
internal static unsafe class MyApp
{
    public static int Main()
    {
        AppSpec spec = AppSpec.Default("mygame");
        spec.Title = "My game";
        (spec.Width, spec.Height) = (1600, 900);
        spec.Hooks = new AppHooks { Setup = &Setup, Click = &Click };
        spec.Modules = new[] { AudioModule.Create() };   // optional: -p:NxAudio=true
        return AppRunner.Run(spec);
    }

    private static void Setup() { /* the views are built: bind, fill, subscribe */ }
    private static void Click(int element) { /* a clicked element of AppRunner.Tree */ }
}
```

`AppSpec` (all but `Name` optional; `AppSpec.Default(name)` fills the defaults):

| Field | What |
| --- | --- |
| `Name`, `Title` | the app's name (logs, data folder) and the window title |
| `Width`, `Height`, `Mode`, `Vsync` | the window and the frame policy (`OnDemand` by default; `NX_VSYNC=0` turns vsync off; `NX_WINDOW=WxH` sets the window's size for a run, e.g. a portrait check on a desktop) |
| `Dir` | the folder of the app's files; default the executable's |
| `HotReloadDir` | the project folder to read the screens from and watch (with `HotReloadModule`) |
| `ReferenceWidth`, `Theme`, `RootType`, `HostTypes`, `Registry` | override the `ui` section of `app.json` |
| `TreeCapacity` | the UI tree's initial capacity (it grows when needed) |
| `Hooks`, `Modules` | the app's code and the modules |
| `TickRate`, `TickCatchUp` | steps per second of the `Tick` hook (0 = none) and how many it catches up after a stall (0 = 4) |

## Hooks

All are function pointers, any may be left out. A run is `Setup` → (`Tick`… → `Update` → views → `LateUpdate` →
`Frame`)… → `Teardown`; a restart is `Restart` → `Teardown` → `Setup` in the same process. An update draws a frame only
when something changed on screen: the wake-ups that `LateUpdate`, the modules, the views and the ticks ask for are
updates (`AppFrame.TickAt`). Code that draws outside the tree (in `Frame`) asks for its frames with `AppFrame.Request()`
or `AppFrame.WakeAt`.

| Hook | When |
| --- | --- |
| `Setup` / `Teardown` | the views are built / about to be destroyed |
| `Restart(in RestartInfo)` | a restart was asked for, before teardown |
| `Click(int)`, `Signal(in AppSignal)`, `Value(in UiValueChanged)` | an element clicked, a signal button, a control's value changed |
| `Tick(double)` | a fixed step of `TickRate`, given its length in seconds: zero or more times per update, before `Update` (Unity's `FixedUpdate`) |
| `Update(in AppTime)` | each update, before the views |
| `LateUpdate(in AppTime) → double` | after the views; returns when to update next (`double.PositiveInfinity`: on input only) |
| `Frame(ref FrameContext)` | after the UI is drawn, before present |
| `BackAtStart → bool` | the system back key on the start page with no popup: true keeps the app; without the hook (or false) it quits |

The runner reads the app's events into the hooks itself; the app reads others (`UiSubmit`, `UiFocusChanged`, …) with
its own readers from `Setup`.

State the app can use: `AppRunner.Tree`, `Root`, `Views`, `Surface`, `Boot`, `Images`, `Fonts`, `Assets`,
`Manifest`, `Dir`, `Spec`, `Ticks`; `AppRunner.Quit()`.

### Fixed ticks

Game logic that must run at a steady rate (a simulation, a network client, a bot) goes into `Tick` with `TickRate` set,
not into a wake-up every frame. Each update gets the ticks due by then (`FixedStep`); after a stall (a long frame, a
debugger) it catches up at most `TickCatchUp` of them and drops the rest instead of playing them in a burst
(`AppRunner.Ticks.Dropped`). Ticks stop in the background, and on return they start over: time away is not played out.
Ticks cost no frames: a table whose bot thinks 30 times a second but whose pieces stand still draws nothing, and while
a piece moves the motion draws at the display's rate. `FixedStep` can also be used on its own.

## Modules

`AppModule` is a set of static functions the runner calls around the app's own: `Start` (once, before the first
setup), `Setup` / `Teardown` (each run, after / before the app's), `Update → double` (the next update), `AfterFrame`,
`Stop` (once, at quit). The engine's modules:

- `HotReloadModule.Create()` — reloads styles and layouts from `HotReloadDir` (desktop, `NxHotReload`). Being a module,
  an app without it does not carry the file watcher.
- `AudioModule.Create()` — sounds from `sounds.json` ([audio.md](audio.md)).
- `BridgeModule.Create(name)` — the game bridge ([host.md](host.md#the-game-bridge)).

## Fonts

With a `fonts.json` next to the app (made by the SDK from the fonts the screens use, see [sdk.md](sdk.md#fonts)) the
runner loads the font set before the UI: `AppFiles.LoadFonts(dir, problems)`. Without it the built-in fallback font is
used.

## Restart

`AppScreenEvent` `Reboot` restarts the app; `Quit` quits. After a restart the runner compares the event readers,
textures, surfaces and managed memory with the first run and logs what was left over.

## Colour space

The runner sets the colour space from `ui.colorSpace` of `app.json` ([app-views.md](app-views.md)) before any image is
loaded: `Nx.SetColorSpace(Nx.ColorSpaceLinear)` makes colour textures loaded from then on sRGB textures, decodes the
colours of the UI to linear light and draws the frame into a target of its own, written to the screen encoded to sRGB.
Font atlases are data and stay as they are.

## Data folder and window mode

- `NxUtil.DataDir(org, app)` — a writable folder for the app's data (settings, saves): the user's app data on desktop,
  the app's files on Android.
- `Nx.SetWindowMode(mode, w, h)` — windowed (`Nx.WindowWindowed`, with a size), fullscreen (`WindowFullscreen`) or
  borderless (`WindowBorderless`); does nothing on Android.
- `NxUtil.IsAndroid` — true on Android (`OperatingSystem.IsAndroid()` is false in a linux-bionic build).
