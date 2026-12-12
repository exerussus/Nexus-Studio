# UXML and USS subset for the AppCore UI core

Measured on 2026-12-11 on a pilot UI Toolkit project: 27 uxml, 21 uss, 6003 lines, 1086 rules, 106 distinct properties.
This is the minimum the UI core must support first: screens written for UI Toolkit move over without rewriting.

## Selectors

- Class `.a`, type `Label`, descendant `.a .b` (298), child `.a > .b` (14). `#id` is practically unused.
- Pseudo-classes: `:hover` (55), `:active` (10), `:disabled` (8), `:focus` (4), `:checked` (1), `:root` (1).
- No @-rules.

## Values

- Units: mostly `px` (1507), plus `s` for transitions and `deg` for rotation. Percentages are rare but present (`max-width: 90%`), so they are supported.
- Functions: `rgb` (378), `rgba` (92), `var` (244), `url` (16).
- Custom properties: ~35 (palette, radii, component tokens).

## Properties by group

**Layout (flex):** width, height, min/max-width, min/max-height, flex-direction (row 107, column 19), flex-grow, flex-shrink, flex-basis, flex-wrap (wrap), align-items (center, stretch, flex-start, flex-end), align-self, justify-content (center, space-between, flex-start, flex-end), margin and padding (shorthand and per side), position (absolute 53, relative 1), left/top/right/bottom, display (none, flex), overflow (hidden).

**Background and border:** background-color, border-color and border-width (shorthand and per side), border-radius (shorthand and top-left/top-right), opacity, background-image (url), background-size, background-position-x/y, background-repeat, -unity-background-scale-mode (scale-and-crop, scale-to-fit), -unity-background-image-tint-color, 9-slice: -unity-slice-left/right/top/bottom.

**Text:** color, font-size, -unity-font-style (bold, italic, normal), -unity-text-align (middle-left, middle-center, middle-right), white-space (normal, nowrap), text-overflow (ellipsis), -unity-text-outline-width/color, text-shadow (once).

**Transforms:** scale, translate, rotate, transform-origin.

**Transitions:** transition-property, transition-duration, transition-timing-function.

## UXML elements

| Element | Count |
| --- | --- |
| VisualElement | 260 |
| Label | 120 |
| Button | 105 |
| ScrollView | 23 |
| TextField | 12 (incl. password, max-length) |
| Toggle | 9 |
| IntegerField / FloatField | 5 / 2 |
| SliderInt | 1 |
| Template / Instance | 2 / 2 |
| Style (uss reference) | 109 |
| ac:FullLayer / ac:SafeLayer / ac:FragmentHost | 24 / 24 / 2 |
| project custom elements (icon, portrait, progress bar) | 53 |

Attributes: class, name, text, picking-mode, src, style (inline, 3 times), label, value, max-length, password, low-value/high-value, mode, horizontal/vertical-scroller-visibility, touch-scroll-type, mouse-wheel-scroll-size, template, host-id, icon.

## Takeaways for the UI core

- Layout is flexbox plus absolute positioning, in pixels and occasionally percent; no grid. The engine follows Yoga, the layout engine of UI Toolkit.
- Cascade: classes, types, descendants, five pseudo-classes, custom properties. Specificity and inheritance of color and font are required.
- Drawing: rounded rectangles with per-side borders, images with scale modes and 9-slice, text with outline and ellipsis.
- Animation: property transitions and transforms.
- Controls: button, text field (with password), toggle, numeric fields, slider, scrolling with touch and mouse wheel.
- Project-specific elements plug in through the same mechanism as built-in ones: the core must expose an API for custom elements.

How the style system implements this subset: [ui-styles.md](ui-styles.md).
