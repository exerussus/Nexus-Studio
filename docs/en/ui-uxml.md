# UI documents (UXML)

The UI core loads UXML — the layout documents of Unity's UI Toolkit. A document is compiled once into a table (`UxmlAsset`); cloning it into the element tree reads that table, so screens open without parsing. Styles are described in [ui-styles.md](ui-styles.md).

## Usage

```csharp
var assets = new UiAssets(new DirectoryAssetSource(projectFolder)); // during development
var registry = UiElementRegistry.CreateDefault();
registry.Register("Game.Ui.Gauge", MyGauge.Create);                // a project element

UxmlAsset menu = assets.LoadUxml("Assets/Ui/Menu.uxml")!;
foreach (UssDiagnostic d in menu.Diagnostics) Console.WriteLine(d);

var warnings = new List<string>();
Uxml.CloneTree(tree, root, menu, assets, registry, warnings);
int play = tree.FindByName(root, "play");
UiStyle.Update(tree, root);
```

`CloneTree` works like UI Toolkit's: the document's top-level elements become children of the target, and its top-level `<Style>` sheets are attached to the target.

## What a document may contain

- **Elements** by type: `VisualElement`, `Label`, `Button`, `TextElement`, `Image`, `TemplateContainer`, and the controls `TextField`, `IntegerField`, `FloatField`, `Toggle`, `Slider`, `SliderInt`, `ScrollView`. Built-in elements get the same classes as in UI Toolkit (`unity-button`, `unity-label`...). Controls are created with their root and classes; their inner parts (input, label, scroller) come with the controls step.
- **Attributes** read by the engine: `name`, `class`, `style` (inline style), `picking-mode`, `text`. Every other attribute is kept for the element's factory.
- **`<Style src="...">`** at the top level or inside an element: the sheet applies to that element and everything under it.
- **`<Template name="..." src="..."/>`** and **`<Instance template="..."/>`**: an instance is a `TemplateContainer` holding a clone of the template; its `class`, `name`, `style` and `picking-mode` apply to the container.
- XML comments, entities (`&amp;`, `&#x41;`...), the XML declaration.

`src` takes the forms UI Toolkit writes: `project://database/Assets/...?...#...`, `/Assets/...`, or a path relative to the document. `unity-theme://default` is the built-in theme.

## Building from code

Screens that a layout does not describe are built by code with `UiBuild`, the way UI Toolkit code does: `Box`,
`Label`, `Button`, `ScrollView(…, out content)`, `TextField`, `Toggle` create an element with its classes under a
parent; `Find` / `FindAll` / `FindType` look one up by class or type (the root included), `Clear` empties an element,
`Add` moves one in (into a scroll view's content). Styles apply as to elements from a layout.

`element.style` of UI Toolkit is the code style: `t.SetStyle(e, "width", "120px")` or `t.SetCodeStyle(e, css)` (a whole
declaration list), read back with `CodeStyleOf`. It goes after the inline style of the layout, as in UI Toolkit, and
the same text is compiled once. `t.SetShown(e, shown)` is `style.display`: it shows or hides an element whatever its
classes say. `UiControls.SetFieldLabel(t, field, text)` adds, changes or removes a field's label.

## Project elements

A project element is registered under its full type name — the `xmlns` namespace plus the element name (`xmlns:my="Game.Ui"` and `<my:Gauge>` give `Game.Ui.Gauge`). The factory creates the element and returns where children go:

```csharp
static void Create(UiTree t, in UxmlElementInfo info, out int element, out int content)
{
    element = content = t.Create();
    t.AddClass(element, "gauge");
    float value = info.GetFloat("value");
    // ...
}
```

An unregistered type is created as a plain element with that type name (so type selectors still match) and reported once in the warnings.

To lay out screens of another code base without its controls, register stand-ins: `registry.RegisterStandIn("Game.Ui.Icon=icon")` creates a plain element with the class `icon`, picking ignored; `"Game.Ui.Portrait=portrait/portrait__letter"` also adds an empty label child with the class `portrait__letter`. `UiElementRegistry.StandIn(classes, labelClass)` returns the same factory.

## Packs

A build ships a pack instead of the text files: compiled sheets and documents in one binary file. Reading a pack copies tables and maps names; nothing is parsed.

```csharp
using (var f = File.Create("ui.uipack")) UiPack.Write(f, assets.Sheets, assets.Documents);
var shipped = new UiAssets();             // no source: everything comes from the pack
using (var f = File.OpenRead("ui.uipack")) UiPack.Read(f, shipped);
```

The `nexus-ui` tool (`tools/UiTool`) does this for a project:

```
nexus-ui check <project> [--verbose]          compile every .uxml, .uss and .tss under Assets, report problems
nexus-ui pack <project> <out> [entry.uxml...]  compile the entries and all they use (everything if none) into a pack
```

Exit code 0 means no errors, 1 errors in the assets, 2 bad arguments.

## Limits

- `<AttributeOverrides>` is reported and ignored.
- Data binding and the `{...}` expressions of newer UI Toolkit versions are not supported.
