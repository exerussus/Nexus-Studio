# UI rendering

The UI core turns a styled, laid-out element tree into a draw list, and the native core draws it. The managed part (`UiRenderer`, `UiDrawList`, `UiFont`, `UiText` in `src/AppCore.Ui/Render`) has no native dependency: it can be tested and profiled without a window. Styles are described in [ui-styles.md](ui-styles.md), documents in [ui-uxml.md](ui-uxml.md).

## A frame

```csharp
UiStyle.Update(tree, root);                         // only dirty elements
UiLayout.Run(tree, root, width / scale, height / scale, scale);
renderer.Scale = scale;                             // framebuffer pixels per layout unit
renderer.Build(tree, root, drawList);              // quads in painter's order, split into batches
// hand drawList.Quads / drawList.Batches to nx_frame (UiQuad and UiBatch have the native layout)
```

`samples/UiGallery` is a complete example: it loads a UXML screen with its styles, a font and images, handles hover and press, and reports timings (`NX_FRAMES`, `NX_CAPTURE`, `NX_HOVER`).

## What is drawn

| Feature | Notes |
| --- | --- |
| Background colour | over the whole border box |
| Borders | width and colour per side; corners join along the diagonal |
| Corner radii | per corner, px or %; too large radii are scaled down together, as in CSS |
| Background image | `background-size` (cover, contain, lengths, %), `background-position` (edge keyword + offset), `background-repeat`, `-unity-background-scale-mode`, tint; clipped to the inner rounded corners |
| 9-slice | `-unity-slice-*` in texels, `-unity-slice-scale`; the middle stretches |
| Text | MSDF glyphs with pair kerning; wrapping at spaces (a word longer than the line overflows, as in UI Toolkit), `\n`, the nine `-unity-text-align` anchors, `text-overflow: ellipsis`, `letter-spacing`, `word-spacing`, `-unity-paragraph-spacing`, outline, shadow with blur; bold and italic are synthesised from the regular face (bold widens the spacing by 0.07 em between characters, as in UI Toolkit; `UiRenderer.SyntheticBoldWeight` also thickens strokes) |
| Opacity | multiplied down the tree; a subtree at opacity 0 is skipped |
| Transforms | `translate`, `rotate`, `scale` about `transform-origin`, nested |
| Clipping | `overflow: hidden` clips children to the padding box (or the content box with `-unity-overflow-clip-box`), as a scissor rectangle |
| Visibility | `visibility: hidden` hides the element, children follow the inherited value; `display: none` removes the subtree |

## Primitives

Every primitive is one 128-byte instanced quad: a rectangle in its own space and a 2D affine transform to the screen. The fragment shader draws three kinds:

- **box**: a rounded rectangle as a signed distance, with per-side borders on top of the background;
- **glyph**: a multi-channel signed distance field glyph, with outline, extra weight and softness;
- **image**: a premultiplied texture clipped to a rounded rectangle and tinted.

Boxes sample no texture, so they join whatever batch is open; a batch changes only when a glyph or image needs another texture, or when the clip changes. A typical screen is a handful of draw calls.

## Perspective and custom drawing

- `t.SetTilt(e, perspective, rotateX, rotateY)` turns an element with its subtree about its transform-origin and shows
  it in perspective (CSS `perspective(d) rotateX() rotateY()`; UI Toolkit has no 3D). A quad's transform is then
  projective (`Px`, `Py`: screen = (M·p + T) / (Px·x + Py·y + 1)); the GPU interpolates perspective-correctly, edges
  stay anti-aliased by screen-space derivatives, hit testing inverts the same transform. Layout is not affected.
- `t.SetDrawHook(e, hook, key)` draws the element's own content as well (UI Toolkit's `generateVisualContent`): the
  `IUiDrawHook` gets a `UiPaint` with `Rect` and `Image` (a part of a texture, a tint, hard edges for seamless tiles)
  in the element's coordinates, placed with its transform and opacity; `t.Repaint(e)` asks for it again.
- Nine-slice patches meet without seams: the edges a patch shares with the next are drawn without anti-aliasing
  (`UiQuadKind.HardLeft`… in an image quad's `Aux`).

## Fonts

`UiFont.FromMsdfJson` reads the JSON written by msdf-atlas-gen (MSDF or MTSDF atlas); the host uploads the atlas and sets `UiFont.Texture`. `UiFontSet` maps `-unity-font-definition` / `-unity-font` paths to fonts and has a default. Text elements measure through the tree's fonts (`UiTree.Fonts`).

Kerning comes from the `kerning` array of the JSON. msdf-atlas-gen fills it only from a font's legacy `kern` table, and most current fonts keep their kerning in GPOS, so after generating an atlas run `nexus-ui kern <font.ttf> <atlas.json>`: it adds the pairs of the GPOS `kern` feature for the characters in the atlas (task `font.kern` does it for the prototype font). Pairs are looked up in a flat table while text is measured and drawn.

## Matching UI Toolkit

Screens written for UI Toolkit should look the same here, to the pixel. The engine follows the rules UI Toolkit uses:

- Pixel lengths of margins, paddings, borders and insets resolve to whole device pixels (halves up); radii do not.
- Drawn rectangles are aligned as Yoga aligns them: an element's position is its parent's aligned position plus its own offset rounded on its own, and its size is the distance between its rounded absolute edges.
- Measured text is rounded up to whole pixels; an empty label has no height, the text of a text field keeps one line.
- Lines break at spaces only; simulated bold widens the spacing.
- The built-in theme carries the values of UI Toolkit's light runtime theme.

`nexus-uishot` (`tools/UiShot`) renders screens of a project folder offscreen at an exact size and writes each element's rectangle and resolved style as JSON, so a screen can be compared with the same screen captured in Unity. Arguments: `--project DIR`, `--theme PATH`, `--size 720x1600`, `--ref-width 390` (layout units across, as a "scale with screen size, match width" panel), `--out DIR`, `--element Full.Type.Name=class1,class2[/labelClass]` (a stand-in for a custom element), `--layer` / `--safe-layer Full.Type.Name`, then `name=Assets/screen.uxml` per screen; `@file.rsp` reads arguments from a file, one per line.

## Images

The host implements `IUiImages`: an interned path from `background-image` in, a texture handle and its size out. The native core decodes PNG, JPEG, TGA and BMP (`nx_texture_load`) and stores textures with premultiplied alpha.

## Limits

- Clipping is rectangular (no rounded clip masks yet) and, under a rotation, uses the bounding box.
- Opacity is applied per element, not to the subtree as a group: overlapping children of a half-transparent parent show through each other.
- Bold and italic are synthetic; real bold and italic faces through font assets come later.
- Images are not mipmapped: strong downscaling can shimmer.
- `-unity-slice-type: tiled` is drawn stretched.
