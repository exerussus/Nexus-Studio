# App screens: pages, popups, fragments

`NexusStudio.AppCore.Views` (`src/AppCore.Views`) puts the screens of an app into a UI tree: pages (one on screen at a time), popups (a stack above the page) and fragments (parts shown in a host element of a page or popup).

## Describing the app

Layouts are found by convention, `Assets/App/Pages|Popups|Fragments/<Type>/<id>.uxml`, where `<Type>` is the id in PascalCase (`world_map` → `WorldMap`). `Assets/App/app.json` holds only what cannot be derived:

```json
{
  "pages":     [ "login", { "id": "world_map", "back": "none" }, { "id": "shop", "back": "page:world_map" } ],
  "popups":    [ "settings" ],
  "fragments": [ { "id": "hud", "in": "page:world_map", "host": "hud-slot" } ]
}
```

- **pages** — in order; the first is the start page. `back`: `previous` (the default: back through the history), `none` (the system back key does nothing on this page), `page:<id>`.
- **popups** — ids.
- **fragments** — `in`: `page:<id>` or `popup:<id>`; `host`: the `host-id` of the fragment host in the owner's layout. Without `host` the owner's only host is taken.

Ids are Latin letters, digits, `_` and `-`, unique across all views. `AppManifest.Parse` reports problems with their line numbers (an unknown key, a taken id, a back target or an owner that does not exist) and never throws.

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
views.ShowPage(views.StartPage);
```

Views get dense slots: pages first, then popups, then fragments. `PageId`, `PopupId` and `FragmentId` wrap a slot, so a popup cannot be passed where a page is expected. Slots live as long as the process; to store a view, store its string id (`IdOf`, `TryFindPage`, `TryFindPopup`, `TryFindFragment`).

Everything about a view is an array by slot: `Ids`, `Kind`, `LayoutPath`, `RootOf` (root element, -1 until built), `Shown`, `Hooks`, `Back` and `BackTarget` (pages), `Owner`, `HostName` and `Host` (fragments).

Under `root` the table creates three full-size layers, bottom to top: `PagesLayer`, `PopupsLayer`, `ScreensLayer`. Layers and view roots ignore the pointer, so clicks reach whatever is below an empty spot.

## Showing views

| Call | Does |
| --- | --- |
| `ShowPage(page)` | puts the page on screen in place of the current one; popups stay |
| `OpenPopup(popup)` | opens it on top of the open ones; the top one again — nothing; one lower in the stack — refused |
| `CloseTopPopup()` | closes the top popup |
| `ShowFragment(fragment)` | shows it in its host, in place of the fragment shown there; builds the owner if needed, without showing it |
| `HideFragment(fragment)` | hides it |
| `Prewarm(slot)` | builds a layout now, hidden |

A layout is built the first time its view is shown (or prewarmed). A view that is not shown stays in the tree collapsed (`UiTree.SetCollapsed`: display: none whatever the styles say — not laid out, drawn or picked), with its elements, styles and state. Showing it again changes one flag: no allocation, no restyle of its subtree. Building allocates; switching views after that does not.

A fragment is visible while it is shown and its owner is visible. `IsVisible(slot)` tells.

## Hooks

A view's code is a set of static functions, not an object:

```csharp
static unsafe class WorldMapPage
{
    public static void Connect(AppViews views, PageId id) =>
        views.SetHooks(id, new ViewHooks { OnInit = &OnInit, OnShow = &OnShow, OnHide = &OnHide });

    static void OnInit(AppViews v) { /* once, right after the layout is built: find elements */ }
    static void OnShow(AppViews v) { /* became visible */ }
    static void OnHide(AppViews v) { /* stops being visible */ }
}
```

Hooks are function pointers: no delegates, no virtual calls. Any of them may be left out. `OnShow` and `OnHide` fire on every change of visibility, fragments included: hiding a page hides its fragments first; showing it shows the page first. When pages switch, the old page is hidden before the new one is shown.

Problems found while working (a missing layout, a missing host, unknown element types in a layout) go to `Problems`; the call returns false and nothing changes.
