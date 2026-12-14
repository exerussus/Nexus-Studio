# App screens: pages, popups, fragments

`NexusStudio.AppCore.Views` (`src/AppCore.Views`) puts the screens of an app into a UI tree: pages (one on screen at a time), popups (a stack above the page) and fragments (parts shown in a host element of a page or popup).

## Describing the app

Layouts are found by convention, `Assets/App/Pages|Popups|Fragments/<Type>/<id>.uxml`, where `<Type>` is the id in PascalCase (`world_map` → `WorldMap`). `Assets/App/app.json` holds only what cannot be derived:

```json
{
  "pages":     [ "login", { "id": "world_map", "back": "none", "cursor": "lock" }, { "id": "shop", "back": "page:world_map" } ],
  "popups":    [ "settings" ],
  "fragments": [ { "id": "hud", "in": "page:world_map", "host": "hud-slot" } ]
}
```

- **pages** — in order; the first is the start page. `back`: `previous` (the default: back through the history), `none` (the system back key does nothing on this page), `page:<id>`. `cursor`: `keep` (the default), `lock` (the pointer hidden and kept in the window: game controls), `unlock` (visible and free: menus); applied when the page is shown, through `views.Platform` (set it to `surface.Input.Platform`); an error or critical screen frees the pointer while it is up.
- **popups** — ids.
- **fragments** — `in`: `page:<id>` or `popup:<id>`; `host`: the `host-id` of the fragment host in the owner's layout. Without `host` the owner's only host is taken.

Ids are Latin letters, digits, `_` and `-`, unique across all views. `AppManifest.Parse` reports problems with their line numbers (an unknown key, a taken id, a back target or an owner that does not exist) and never throws.

The optional `ui` section says how the layouts are shown, so that screens written for UI Toolkit look as they do there:

```json
"ui": {
  "theme": "Assets/App/UIToolkit/AppTheme.tss",
  "referenceWidth": 1920,
  "colorSpace": "linear",
  "rootType": "UIDocumentRootElement",
  "layers": [ "Game.Views.FullLayer" ], "safeLayers": [ "Game.Views.SafeLayer" ],
  "hostTypes": [ "Game.Views.FragmentHost" ],
  "elements": [ "Game.Ui.Icon=icon", "Game.Ui.Portrait=portrait/portrait__letter" ]
}
```

- **theme** — the project path of the theme (`.tss`); without it the engine's built-in theme.
- **referenceWidth** — layout units across the screen (UI Toolkit's "scale with screen size, match width").
- **colorSpace** — `gamma` (the default) or `linear`: blend in linear light, as a Unity project in the Linear colour
  space draws (semi-transparent fills, dimmers and soft edges then come out as there). Costs one more full-screen pass
  per drawn frame; nothing when no frame is drawn. A device without a fitting render target stays in gamma and says so
  in the log.
- **rootType** — the type name of the root element, for themes that select it.
- **layers**, **safeLayers** — element types that are full-screen layers and layers inside the safe area.
- **hostTypes** — fragment host types of another runtime (as `RegisterHostType`).
- **elements** — stand-ins for custom elements ([ui-uxml.md](ui-uxml.md#project-elements)).

`UiSettings.MakeRegistry()` makes the element registry they ask for; the app runner ([app-runner.md](app-runner.md))
applies the whole section.

A fragment host in a layout:

```xml
<ui:UXML xmlns:ui="UnityEngine.UIElements" xmlns:v="NexusStudio.AppCore.Views">
    <v:FragmentHost host-id="hud-slot" />
</ui:UXML>
```

Layouts written for another runtime can keep their own host type: `views.RegisterHostType("Other.Namespace.FragmentHost")`.

## The view table

```csharp
var manifest = AppManifest.Parse(text);
var views = new AppViews(manifest, tree, root, assets);
Views.Connect(views); // generated, see below
views.Start();        // the start page, nothing in the history
```

Views get dense slots: pages first, then popups, then fragments. `PageId`, `PopupId` and `FragmentId` wrap a slot, so a popup cannot be passed where a page is expected. Slots live as long as the process; to store a view, store its string id (`IdOf`, `TryFindPage`, `TryFindPopup`, `TryFindFragment`).

Everything about a view is an array by slot: `Ids`, `Kind`, `LayoutPath`, `RootOf` (root element, -1 until built), `Shown`, `Hooks`, `BackAction` and `BackTarget` (pages), `Owner`, `HostName` and `Host` (fragments).

Under `root` the table creates three full-size layers, bottom to top: `PagesLayer`, `PopupsLayer`, `ScreensLayer`. Layers and view roots ignore the pointer, so clicks reach whatever is below an empty spot.

`AppViews` reads clicks from the event stream; `Dispose()` stops that when the table is no longer needed.

## Pages and history

| Call | Does |
| --- | --- |
| `Start()` | shows the start page (the first in `app.json`); nothing goes to the history |
| `SwitchToPage(page, withScreen)` | goes to the page: the page left goes to the history, open popups close |
| `SwitchToPrevPage(withScreen)` | back to the last page of the history; the entry is taken off and the page left is not put on (A→B→C, back, back = A) |
| `Back(systemKey)` | «back»: the top popup closes; otherwise the page's `back` setting: `page:<id>` goes there, `previous` goes back through the history, `none` does nothing for the system key (returns false: the app may quit) |

The history keeps the last `HistoryCapacity` (8) pages; the oldest entry drops off. `History` shows it, oldest first.

With `withScreen: true` the loading screen covers the switch. It goes up at once; the first `Update` after the host drew the tree (the host clears `UiTree.Changed` when it draws) builds the page and switches; the screen then stays at least `LoadingMinSeconds` (0.4 s). While `IsChangingPage`, a switch request waits and runs at the end under the same screen (the last one wins); `Back` is ignored.

`Update(now)` runs these steps and the actions of clicks. Call it once per update, after the app's own click handlers, and wake the loop at `NextWake`:

```csharp
public void OnUpdate(in AppTime time)
{
    // the app's own handlers of UiClick first
    views.Update(time.Now);
    if (!double.IsPositiveInfinity(views.NextWake))
        AppFrame.WakeAt(views.NextWake);
}
```

## Popups and fragments

| Call | Does |
| --- | --- |
| `OpenPopup(popup)` | opens it on top of the open ones; the top one again — nothing; one lower in the stack — refused |
| `CloseTopPopup()` | closes the top popup |
| `ShowFragment(fragment)` | shows it in its host, in place of the fragment shown there; builds the owner if needed, without showing it |
| `HideFragment(fragment)` | hides it |
| `Prewarm(slot)` | builds a layout now, hidden |

A layout is built the first time its view is shown (or prewarmed). A view that is not shown stays in the tree collapsed (`UiTree.SetCollapsed`: display: none whatever the styles say — not laid out, drawn or picked), with its elements, styles and state. Showing it again changes one flag: no allocation, no restyle of its subtree. Building allocates; switching views after that does not.

A fragment is visible while it is shown and its owner is visible. `IsVisible(slot)` tells.

## Actions in layouts

Navigation that needs no code is written as classes in the layout:

| Class | Action |
| --- | --- |
| `to-<page id>__navigation` | `SwitchToPage` |
| `open-<popup id>__navigation` | `OpenPopup` |
| `to-back-page__navigation` | `Back()` |
| `signal-button` | an `AppSignal` event: `Id` is the element's name (interned), `View` the view's slot |

`<v:SignalButton name="buy" text="Buy" />` (`xmlns:v="NexusStudio.AppCore.Views"`) is a button with the signal class. The app reads the signals:

```csharp
foreach (ref readonly AppSignal s in Events<AppSignal>.Read(signals))
    if (s.Id == Signals.Buy) ...   // Signals is generated: one id per signal button in the layouts
```

The classes are found once, when the layout is built. A click runs the action of the nearest element with one (a button, a card, any element). A control inside such an element keeps its click: a click goes to the nearest clickable element. Back on an element that is not a button is a **dimmer**: it fires only for a click on the element itself, never on a panel inside it:

```xml
<ns:FullLayer>
    <ui:VisualElement class="dimmer to-back-page__navigation" />
</ns:FullLayer>
<ns:SafeLayer>
    <ui:VisualElement class="panel"> ... </ui:VisualElement>
</ns:SafeLayer>
```

An action runs in `Update`, after the app's own handlers of the same click.

## Screens

Three screens over the views, bottom to top: loading, error, critical. Each is `Assets/App/Screens/Loading|Error|Critical/<kind>.uxml` when the app has it, otherwise a plain built-in one. Elements are found by name; any may be missing:

| Screen | Names | Calls |
| --- | --- | --- |
| loading | `status`, `progress` | `SetLoadingStatus(text)`, `SetLoadingProgress(0..1)` (`progress` takes that part of its parent's width; below 0 — none), `ShowLoadingScreen()`, `HideLoadingScreen()` |
| error | `message`, `close` | `ShowError(text)`, `HideError()`; "close" or «back» takes it down and sends `AppScreenEvent(ErrorClosed)` |
| critical | `title`, `message`, `details`, `reboot`, `quit` | `ShowCritical(message, details, canReboot, title)`, `HideCritical()`; «back» does nothing; "reboot" and "quit" send `AppScreenEvent(Reboot / Quit)` — the app decides |

A screen is built the first time it is shown and kept collapsed after. While up, it takes the pointer. `IsLoadingVisible`, `IsErrorVisible`, `IsCriticalVisible` tell which are up.

## Boot

`AppBoot` runs the app's start-up steps under the loading screen, then shows the start page:

```csharp
static BootStepResult Connect(ref BootContext c)
{
    c.Status = "Connecting…";
    c.Progress = ...;                       // 0..1, this step's part
    return done ? BootStepResult.Done : BootStepResult.Running;
}

var boot = new AppBoot(views);
boot.Add("Reading settings", &Settings);
boot.Add("Connecting", &Connect);
boot.Start();
// each update:
boot.Update(time.Now);
AppFrame.WakeAt(boot.NextWake);
```

A step is a function pointer polled once per update until it returns `Done` (no threads, no async: a long job is split or runs elsewhere and is polled). The first step runs after the loading screen was drawn; the screen shows the whole boot's progress and the step's status (or its name). `Failed` — or an exception — puts up the critical screen with `BootContext.Error` and `Details`.

## Restart

`AppRestart.Request(reason, message)` asks the app to start again from the very beginning in the same process; from any thread, requests merge (the first reason wins). The app takes it at the top of an update and rebuilds itself:

```csharp
if (AppRestart.TryTake(out RestartInfo info))
{
    Teardown();   // in reverse order: its systems, readers, AppLoop.RemoveSurface, AppImages.Dispose, views.Dispose; AppFrame.ResetTimers()
    Setup();      // as at the first start, the boot included
}
```

Only `AppCarryOver<T>` (one value of the app's choosing, set before the teardown, taken after) and `AppRestart.Last` survive. A teardown that forgets something shows in a leak check: `EventReaders.Total`, `Nx.TextureLive()` and `AppLoop.SurfaceCount` must come back to the counts of the first start (the app demo logs it after every restart). `Views.Connect` resets the generated elements `E` of every view.

## Generated code and the shipped UI

`nexus-ui gen <project> <out.cs> [namespace]` reads `Assets/App/app.json` and the layouts and writes the views' code. A project gets it at every build by importing the targets file:

```xml
<Import Project="path/to/src/AppCore.Views/build/AppViews.targets" />
```

It runs the generator before the compiler when `app.json` or a layout changed (`obj/.../NexusApp.g.cs`); `NxAppNamespace` sets the namespace (the project's `RootNamespace` by default). Generated for each view, with `<Type>` its id in PascalCase:

```csharp
public static partial class WorldPage            // LoginPage, SettingsPopup, HudFragment, ...
{
    public static PageId Id => new(1);           // its slot
    public static Elements E;                    // E.Greeting, E.Add, ... — one int per named element, -1 until built
    static partial void OnInit(AppViews views);  // write these where needed
    static partial void OnShow(AppViews views);
    static partial void OnHide(AppViews views);
}
```

and `Views` with every id (`Views.World`, `Views.Settings`, ...) and `Views.Connect(views)`, which checks that the table matches the generated code and sets the hooks. `E` is bound right before `OnInit` (and again when the view is rebuilt). The app writes only the parts it needs:

```csharp
public static partial class WorldPage
{
    static partial void OnInit(AppViews views) => views.ShowFragment(HudFragment.Id);
    static partial void OnShow(AppViews views) => views.Tree.SetText(E.Greeting, "Hello");
}
```

`Signals` holds the id of every signal button found in the layouts of the views and screens.

`nexus-ui pack-app <project> <out.uipack>` compiles the UI the app ships — the layouts of its views and screens, everything they use, and the project's themes (`.tss`) — into one pack; the target `NxPackAppUi` of the same file runs it (into `obj/`). An app that publishes the pack as `app.uipack` loads it with `AppFiles.LoadUi(dir, out bytes)`: nothing is parsed at run time. Without the file, `LoadUi` reads the text (development, hot reload).

The generator stops the build on a name used twice in one view, two names giving the same field, a missing layout or a layout that does not compile.

## Hooks by hand

Without the generator a view's code is a set of static functions:

```csharp
views.SetHooks(id, new ViewHooks { OnInit = &OnInit, OnShow = &OnShow, OnHide = &OnHide });
```

Hooks are function pointers: no delegates, no virtual calls. Any of them may be left out. `OnShow` and `OnHide` fire on every change of visibility, fragments included: hiding a page hides its fragments first; showing it shows the page first. When pages switch, the old page is hidden before the new one is shown.

## Hot reload

During development `AppHotReload` watches `Assets/` of the project folder: a saved style sheet is compiled again in place and every element restyled; a saved layout rebuilds the views built from it (or using it as a template). A rebuilt view runs `OnHide`, `OnInit` and `OnShow` again and keeps whether it is shown, its place among the popups and its fragments.

```csharp
var assets = new UiAssets(new DirectoryAssetSource(projectDir)); // the sources, not the copy next to the executable
var reload = new AppHotReload(projectDir, assets, views, AppFrame.WakeFromAnyThread);
// each update:
reload.Apply(time.Now);
AppFrame.WakeAt(reload.NextWake);
```

The watcher runs on its own thread and only wakes the loop; the work is done in `Apply`, once the folder has been quiet for 0.1 s. Create it only in development builds: an app that never references it does not ship it. Element indices the app kept itself are stale after a rebuild; the generated `E` is bound again.

Problems found while working (a missing layout, a missing host, unknown element types in a layout) go to `Problems`; the call returns false and nothing changes.

## Driven by commands

An app built with the game bridge (`-p:NxBridge=true`) gives the host its views: `views.state`, `views.page`,
`views.popup`, `views.back`, `views.error`, the element commands `ui.*` and `app.restart`. Set
`GameBridge.Target.Views` (and `Boot`, `Surface`) after the views are built and again after a restart. See
[host.md](host.md#the-game-bridge).

## Following the views

`Events<AppViewEvent>` tells what came or went: a page shown, a popup opened or closed, the error or critical
screen shown (`AppViewAction`, with the view's slot, `-1` for the screens). Modules follow the app through it
without the views knowing them; the audio module plays the UI sounds this way ([audio.md](audio.md)).
