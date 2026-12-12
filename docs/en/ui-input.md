# UI input and controls

`UiInput` (`src/AppCore.Ui/Input`) is the input of one tree: it finds what is under the pointer, keeps the pseudo-states, runs the built-in controls and sends typed events. A `UiSurface` owns one and the app loop feeds it native events, so an app on `AppLoop` gets all of this without code. Coordinates are layout units of the root. Pointer moves, drags, scrolling and typing allocate nothing.

## Picking

`UiHit.Pick(tree, root, x, y)` returns the topmost element under a point the way it is drawn: positions after layout, code offsets (`UiTree.OffsetX/OffsetY`), `translate`/`rotate`/`scale`, clipping by `overflow: hidden`, `display: none`, `visibility: hidden` and `picking-mode="Ignore"` (the element passes the pointer through, its children still pick). `UiHit.ToLocal` and `UiHit.ToRoot` convert points between an element and the root.

## Pseudo-states

| State | Set on |
| --- | --- |
| `:hover` | the element under the pointer and all its ancestors (as in UI Toolkit); after a touch it goes away with the finger |
| `:active` | the pressed clickable element (a button, a toggle, a slider while dragged) |
| `:focus` | the focused text input (`unity-base-text-field__input`) |
| `:checked` | a toggle that is on, and its input |
| `:disabled` | an element disabled with `UiTree.SetEnabled(e, false)` and everything under it |

A pseudo-state that no loaded sheet tests restyles nothing and draws no frame.

## Events

UI events are typed streams (`Events<T>`): no names, no strings, read in batches with a cursor per reader. Each carries the tree id and the element handle (`ElementId`, stale handles are caught by `UiTree.IsAlive`).

| Event | When |
| --- | --- |
| `UiClick` | press and release on a clickable element (Buttons, or anything with `UiInteract.Clickable`) |
| `UiValueChanged` | a toggle (0/1) or a slider changed by the user |
| `UiTextChanged` | the text of a field changed |
| `UiSubmit` | Enter in a field |
| `UiFocusChanged` | a field got or lost focus |
| `UiPointer` | raw down, up, move and wheel with the element under the pointer (written only when someone reads) |

```csharp
EventReader clicks = Events<UiClick>.Subscribe();
// once per update:
foreach (ref readonly UiClick c in Events<UiClick>.Read(clicks))
    if (c.Is(tree, playButton)) StartGame();
```

What must be decided at once (whether a typed character is accepted) is a synchronous hook, a function pointer set per field:

```csharp
static bool Digits(int codePoint) => codePoint is >= '0' and <= '9';
UiControls.SetTextFieldFilter(tree, field, &Digits);
```

## Controls

Controls are built with UI Toolkit's structure and class names, so USS written for UI Toolkit (`.unity-toggle__checkmark`, `.unity-base-slider__dragger`, `.unity-base-text-field__input`...) styles them unchanged. Each control is an element subtree plus a row in a state table of the tree (`UiTree.Toggles`, `Sliders`, `TextFields`, `ScrollViews`); values are read and set with `UiControls`.

| UXML | Attributes | Behaviour |
| --- | --- | --- |
| `Button` | `text` | click |
| `Toggle` | `label`, `text`, `value` | click anywhere on the field flips it |
| `Slider`, `SliderInt` | `label`, `low-value`, `high-value`, `value`, `direction`, `inverted` | jumps to the pointer, drags; `SliderInt` rounds |
| `TextField`, `IntegerField`, `LongField`, `FloatField`, `DoubleField` | `label`, `value`, `placeholder-text`, `hide-placeholder-on-focus`, `password`, `mask-character`, `max-length`, `readonly` | caret, selection (shift + arrows, mouse drag), Home/End, Backspace/Delete, Ctrl+A/C/X/V, IME composition, Tab to the next field; number fields accept only what fits the number |
| `ScrollView` | `mode`, `vertical-scroller-visibility`, `horizontal-scroller-visibility`, `touch-scroll-type`, `elasticity`, `scroll-deceleration-rate`, `mouse-wheel-scroll-size` | see below |

Enter in a field sends `UiSubmit` and drops the focus, which closes the on-screen keyboard (`UiInput.BlurOnSubmit = false` keeps it). Moving from one field to another keeps the keyboard up. The text field shows the caret blinking twice a second, which costs two frames per second only while a field has focus (`UiInput.CaretBlink = false` stops it).

Scroll views scroll by touch drag after 10 units of movement; from then on the press under the finger is cancelled, so a list of buttons scrolls without clicking. Releasing a moving finger flings the content with inertia (`scroll-deceleration-rate` per second), `Elastic` stretches past the ends and springs back, `Clamped` stops at them. The mouse wheel scrolls the innermost list that can still move. The content is moved by an offset, not by layout: scrolling costs a redraw only. Scrollers are drawn as thin indicators while the content overflows (`Auto`) or always (`AlwaysVisible`).

## Default theme

`UiTheme.Default` (what `unity-theme://default` resolves to) holds the structure controls need (the scroll view viewport, the slider track, layers) and a plain dark look, at the built-in tier: any project sheet wins. Attach it to the root: `tree.AddStyleSheet(root, UiTheme.Default)`.

## Safe area

The native core reports the insets covered by a notch, rounded corners and system bars (`NxInfo.SafeLeft...`); the surface passes them to the tree (`UiTree.SafeArea`). `SafeLayer` (UXML namespace `NexusStudio.AppCore.Ui`) is a full-size layer whose padding grows by those insets; `FullLayer` reaches the edges. Both let the pointer through to what is below.

## Platform

`IUiPlatform` is what the input needs from the system: start or stop text input with the caret box (the on-screen keyboard and the IME candidate window follow it) and the clipboard. `UiSurface` connects it to the native core.
