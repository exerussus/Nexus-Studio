# UI styles (USS)

The UI core reads USS — the style language of Unity's UI Toolkit — so screens written for UI Toolkit keep their style sheets. This page describes what the style system supports and how it resolves styles. The supported subset was taken from real projects: see [ui-subset.md](ui-subset.md).

## Usage

```csharp
UiStyleSheet sheet = UssParser.Parse(File.ReadAllText("Menu.uss"), "Menu.uss");
foreach (UssDiagnostic d in sheet.Diagnostics)
    Console.WriteLine(d);            // 12:5: warning: unknown property 'colour'

var tree = new UiTree();
int root = tree.Create();
tree.AddStyleSheet(root, sheet);     // applies to root and everything under it
int button = tree.Create();
tree.AppendChild(root, button);
tree.SetTypeName(button, "Button");
tree.AddClass(button, "menu-button");

UiStyle.Update(tree, root);          // restyles only what changed
UiLayout.Run(tree, root, width, height, pixelScale);
```

With a pixel scale, layout snaps to the device pixel grid as UI Toolkit does (see [ui-rendering.md](ui-rendering.md#matching-ui-toolkit)); `UiTree.PixelAlignLengths = false` keeps lengths unrounded.

A sheet is parsed once into a compact form: names become integers, values without `var()` are parsed in advance and shorthands are expanded. At runtime the style system compares integers and copies values.

## Selectors

| Form | Example |
| --- | --- |
| type | `Label`, `Button` (the exact type name) |
| class | `.title`, `.a.b` |
| name | `#login` |
| universal | `*` |
| descendant | `.panel .title` |
| child | `.panel > .title` |
| pseudo-classes | `:hover`, `:active`, `:inactive`, `:focus`, `:checked`, `:selected` (same as `:checked`), `:disabled`, `:enabled`, `:root` |

`:root` matches the element a sheet is attached to, as in UI Toolkit. Attribute selectors, `+` and `~` are not part of USS; a rule that uses them is skipped with a diagnostic.

## Cascade order

From weakest to strongest, as in UI Toolkit:

1. Sheet tier: built-in, then theme, then regular sheets (`UiStyleSheet.Tier`).
2. Specificity: `#name`, then classes and pseudo-classes, then types.
3. The sheet's place in the hierarchy: a sheet attached closer to the element wins; among sheets on one element, the one added later wins; an imported sheet loses to the sheet that imports it.
4. Rule order in the file.
5. Inline style (`UssParser.ParseInline`, `UiTree.SetInlineStyle`).

`!important` does not exist in USS: it is reported and ignored.

## Inheritance and initial values

Inherited properties: `color`, `font-size`, `-unity-font`, `-unity-font-definition`, `-unity-font-style`, `-unity-text-align`, `white-space`, `visibility`, `letter-spacing`, `word-spacing`, `-unity-paragraph-spacing`, `-unity-text-outline-color`, `-unity-text-outline-width`, `text-shadow`. Everything else starts from the initial value of UI Toolkit (for example `color: black`, `font-size: 14px`, `flex-shrink: 1`, `align-items: stretch`, background stretched to fill). `initial` resets a property to that value.

## Variables

```css
:root { --c-text: rgb(249, 235, 205); --r-card: 9px; }
.sheet { --c-text: rgb(46, 37, 26); }          /* a lighter palette inside .sheet */
.label { color: var(--c-text); border-radius: var(--r-card); width: var(--w, 120px); }
```

Custom properties are inherited and can be overridden in any rule. `var()` works in any value, in shorthands and in other custom properties, and takes a fallback. A `var()` that cannot be resolved drops its declaration. Custom elements read custom properties with `UiStyle.TryGetFloat`, `UiStyle.TryGetColor` or `UiStyle.GetCustomProperty`.

## Properties

**Layout:** `display`, `position`, `left`, `top`, `right`, `bottom`, `width`, `height`, `min-width`, `min-height`, `max-width`, `max-height`, `flex` (shorthand), `flex-direction`, `flex-wrap`, `flex-grow`, `flex-shrink`, `flex-basis`, `align-items`, `align-self`, `align-content`, `justify-content`, `margin`, `padding`, `border-width` (and per side), `overflow`.

**Box:** `background-color`, `background-image`, `background-position` (and `-x`, `-y`), `background-repeat`, `background-size`, `-unity-background-scale-mode`, `-unity-background-image-tint-color`, `border-color` (and per side), `border-radius` (and per corner), `opacity`, `-unity-slice-left`, `-unity-slice-top`, `-unity-slice-right`, `-unity-slice-bottom`, `-unity-slice-scale`, `-unity-slice-type`, `-unity-overflow-clip-box`.

**Text:** `color`, `font-size`, `-unity-font`, `-unity-font-definition`, `-unity-font-style`, `-unity-text-align`, `white-space`, `text-overflow`, `-unity-text-overflow-position`, `letter-spacing`, `word-spacing`, `-unity-paragraph-spacing`, `-unity-text-outline` (and `-color`, `-width`), `text-shadow`, `visibility`.

**Transforms and transitions:** `translate`, `scale`, `rotate`, `transform-origin`, `transition` (and `-property`, `-duration`, `-delay`, `-timing-function`).

**Values:** px (a bare number counts as px), `%`, `auto`, `none`; `s`, `ms`; `deg`, `rad`, `grad`, `turn`; colours as `#rgb`, `#rgba`, `#rrggbb`, `#rrggbbaa`, `rgb()`, `rgba()` and CSS colour names; `url()` and `resource()`.

Recognised but not supported yet (reported as warnings): `aspect-ratio`, `cursor`, `filter`, `box-shadow`, `z-index`, gaps and grid, animations, `-unity-material`, `-unity-text-auto-size` and a few editor-only properties.

## Limits

- At most four entries in transition lists per element.
- `@import` targets are resolved by `UiAssets` (see [ui-uxml.md](ui-uxml.md)); a sheet parsed on its own only lists them in `UiStyleSheet.Imports`.
- Styles set from code that override USS (`style.width = …` in UI Toolkit) and the default look of built-in controls come with the controls.

## Updating

`UiStyle.Update` restyles only dirty elements. Changing classes, pseudo-states, the type, the name, the sheets or the parent marks the element and its subtree. An element whose inherited values or variables changed passes the change to its children. A change in a layout property invalidates layout up to the root; a change in drawing marks `UiTree.VisualDirty`. Restyling does not allocate.

## Transitions

USS `transition-property`, `transition-duration`, `transition-delay`, `transition-timing-function` and the `transition` shorthand work as in UI Toolkit: when a restyle (a pseudo-state, a class, a sheet) changes a listed property of an element that is shown, the value moves from what is on screen to the new one instead of jumping.

- Animated: colours (background, text, borders, tint, outline), `opacity`, `translate`, `scale`, `rotate`, `transform-origin`, sizes and positions (`width`, `height`, min/max, `left`/`top`/`right`/`bottom`, `flex-grow`/`flex-shrink`/`flex-basis`), `margin`, `padding`, border widths and radii, `font-size`, letter/word/paragraph spacing. Shorthands in `transition-property` (`margin`, `border-color`, `border-radius`...) cover their longhands; `all` covers everything.
- Other properties switch at once, and so does a change between units (`px` and `%`, `auto`), as in UI Toolkit. No transition on the first style of an element or while it is `display: none`.
- A new target mid-way starts from the current value; going back to where a transition came from is shortened by how far it got (the CSS reversing rule).
- Layout properties lay the tree out again each step; the others only redraw. An inherited property (colour, font size) flows on to the children that inherit it.
- All 23 timing functions of UI Toolkit: `ease`, `ease-in`, `ease-out`, `ease-in-out`, `linear` and the `sine`, `cubic`, `circ`, `elastic`, `back`, `bounce` families.
- Frames are drawn only while transitions run; then the loop sleeps again. Events `UiTransitionStart`, `UiTransitionEnd`, `UiTransitionCancel` (written only when read). The host sets `UiTree.Time` and calls `UiTransitions.Update` after styles (`UiSurface` does it).
