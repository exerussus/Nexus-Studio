# Motion

`UiMotion` (`src/AppCore.Ui/Motion`) moves values over time — an element's translate, scale, rotate or opacity, or
any value of the app's code — the role LitMotion plays in a Unity project. One table of structs for the process:
creating, running and ending motions allocate nothing once it has grown. The app loop advances the motions after the
app's update and before styles and drawing, keeps drawing while any runs and does nothing when none run.

```csharp
UiMotionHandle move = UiMotion.Create(new Vector2(0, -70), Vector2.Zero, 0.4f)
    .WithEase(UiEase.OutBounce).WithClock(tableClock).BindToTranslate(tree, piece);
UiMotion.Create(0f, 1f, 0.15f).WithDelay(0.3f).BindToOpacity(tree, mark);
UiMotion.Shake(Vector2.Zero, new Vector2(6, 2), 0.3f).BindToTranslate(tree, piece);
UiMotion.Punch(Vector2.One, new Vector2(0.6f, 0.6f), 0.3f).BindToScale(tree, chip);
UiMotion.Create(1f, 1.12f, 0.6f).WithEase(UiEase.InOutSine).WithLoops(-1, UiLoop.Yoyo).BindToScale(tree, token);
UiMotion.Create(scale, target, 0.25f).WithEase(UiEase.OutCubic).Bind(viewport, ZoomKey);  // IUiMotionListener
UiMotion.Create(0f, 1f, 2f).WithOnComplete(hider).Run();                                   // a timer
if (move.IsActive) move.Cancel();   // or Complete(): jump to the end
```

- **Builders**: `Create(from, to, seconds)` for a float or a `Vector2`; `Punch` (a damped oscillation around the
  start) and `Shake` (damped random offsets). `WithEase`, `WithDelay`, `WithLoops(count, Restart | Yoyo)`
  (-1: until cancelled), `WithClock`, `WithOnComplete(listener, key)`.
- **Targets**: `BindToTranslate` / `BindToScale` (x, y), `BindToRotate` / `BindToOpacity` (x) write through the
  element's pins (below); `Bind(listener, key)` hands every value to an `IUiMotionListener` — one object can drive
  many motions, told apart by key; `Run()` runs without a target.
- **Eases**: Linear, In/Out/InOut of Quad, Cubic, Sine, Back, Bounce; In/Out Elastic.
- **Clocks**: `UiMotion.NewClock()`, `SetClockSpeed`, `SetClockPaused` — the motions of one clock speed up, slow
  down or pause together (the table's animation speed); clock 0 is real time.
- A motion whose element is destroyed ends; `UiMotion.CancelAll()` runs at an app restart. A suspended app's motions
  wait.

## Pins

The element's numeric code style for the properties that change every frame, UI Toolkit's `style.translate`,
`style.scale`, `style.rotate` and `style.opacity`: `t.SetTranslate(e, x, y)`, `SetScale`, `SetRotate`, `SetOpacity`.
A pinned value goes straight into the computed style — no USS text, no restyle, no layout — and stays over what the
style sheets say until `t.Unpin(e, UiPin.Translate | …)`.

`t.SetBackgroundImage(e, path)` pins the background image the same way (`style.backgroundImage` set from code): a
project path or a name given to `AppImages.Add` (content that is not a file of the app, such as a pack's art); `null`
pins no image; setting the same path again does nothing.
