# App loop and frame policy

`NexusStudio.AppCore` (`src/AppCore`) runs the app: it sleeps until something happens, lets the app react, and draws a frame only when the frame policy says so. Every decision is visible in counters. Nothing in the loop allocates.

An app with screens does not write the loop itself: the app runner ([app-runner.md](app-runner.md)) runs it with the
views, fonts, boot and modules. This page is the layer under it.

## A minimal app

```csharp
struct MyApp : IApp
{
    public void OnEvent(ref NxEvent e) { /* input, lifecycle */ }
    public void OnUpdate(in AppTime t) { /* logic, once per wake-up */ }
    public void OnFrame(ref FrameContext f) { f.Draw(surface); }
    public void OnSuspend() { }
    public void OnResume() { }
}

AppLoop.Init(AppConfig.Default("My app"));
var surface = new UiSurface(tree, root);          // a UI tree drawn into the window
AppLoop.AddSurface(surface);
var app = new MyApp();
AppLoop.Run(ref app, clearColor);                  // returns when the window closes or AppLoop.Quit()
```

The app is a struct and the loop calls it through a generic constraint: no virtual calls.

## Frame policy

`AppFrame.Policy` can be changed at any time.

| Mode | Draws |
| --- | --- |
| `OnDemand` (default) | when the UI changed, on `AppFrame.Request()`, while an animation runs (`AppFrame.Animate(seconds)`), when a timer is due (`AppFrame.WakeAt(time)`). Otherwise the thread sleeps. |
| `Continuous` | every iteration, paced by vsync and `MaxFps` |
| `Limited` | continuously at `LimitedFps` |
| `Manual` | only on `AppFrame.Request()` |

In every mode the frame is redrawn when the window needs it: the first frame, a resize, an exposed or restored window, the return from the background. `MaxFps` caps any mode; `Vsync` switches vertical sync at runtime.

"The UI changed" means a visible change: layout, a computed style or a text. A hover over an element that no `:hover` rule styles does not draw a frame.

Other threads wake the loop with `AppFrame.WakeFromAnyThread()` (or by posting events, see below).

### Waking for an update, not a frame

`AppFrame.WakeAt(time)` wakes the loop and draws a frame then. `AppFrame.TickAt(time)` only wakes it: `OnUpdate` runs,
and a frame follows only if the update changed something on screen (the tree, a motion, `AppFrame.Request()`). Game
logic, polling a network client, a countdown that changes a label once a second — all of these want `TickAt`: an app
whose logic runs 30 times a second but whose screen is still draws no frames at all. `WakeAt` is for what is drawn
outside the tree and changes with time (a caret blink, a counter drawn in `OnFrame`).

## Background

`Policy.Background` decides what happens while the app is in the background: `Sleep` (no updates, no frames) or `Tick` (OnUpdate at `BackgroundHz`, nothing drawn). On Android SDL blocks the app thread while paused unless `AppConfig.RunWhilePaused` is set; `Tick` needs it.

## Counters

`AppFrame.Stats` holds what the loop did: iterations, frames, events, wake-ups without events, updates that drew no frame, why the last frame was drawn (`FrameReason`), the time of each stage of the last frame (styles, layout, draw list, submit), and per second: frames, frames by reason (`ReasonsPerSecond`: UI, animation, timer, request, continuous, window), updates without a frame, wake-ups, time asleep, process CPU and bytes allocated. An app that draws when nothing seems to move shows the reason there; the game bridge prints it in `game.status`.

The optional module `NexusStudio.AppCore.Overlay` (`src/AppCore.Overlay`) draws them in a corner: `StatsOverlay.Enabled = true` and `StatsOverlay.Draw(ref frame, font, scale)` in `OnFrame`. With `StatsOverlay.Live` it wakes the loop once a second so the numbers stay fresh; otherwise it changes nothing about when frames are drawn. An app that does not reference the module does not contain it.

## Events

`Events<T>` (`src/AppCore.Base`) is the event stream of one struct type: producers write, readers take everything new in batches, each reader with its own cursor.

```csharp
EventReader reader = Events<Click>.Subscribe();
Events<Click>.Write(new Click { Target = e });         // dropped when nobody reads
foreach (ref readonly Click c in Events<Click>.Read(reader)) { ... }
Events<Click>.Post(new Click { ... });                 // from another thread; delivered at the next wake-up
```

The type is the key, resolved at compile time; there are no names and no lookups. Reading and writing allocate nothing once the ring has grown to its working size.

## Measured

UI gallery, static screen, 10 s (`gallery.idle` and `gallery.busy`), Windows, NativeAOT, 144 Hz display:

| Mode | Frames | Iterations | Process CPU |
| --- | --- | --- | --- |
| on demand, overlay refreshing once a second | 11 | 11 | 0.16 % |
| continuous with vsync | 1443 | 1443 | 23.7 % |

POCO C65 (Mali-G52, GLES3, 60 Hz), the same screen, numbers from the overlay:

| Mode | Frames per second | Process CPU |
| --- | --- | --- |
| on demand, overlay refreshing once a second | 1 | 1.7–3 % |
| continuous with vsync | 59 | 46–54 % |

In the continuous mode almost all of it is the swap: the UI work of a frame is about 0.33 ms (styles, layout, draw list) while submitting takes 16–19 ms of driver time.
