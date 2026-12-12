// Layout oracle: random element trees are laid out by Yoga (the engine behind UI Toolkit) and the
// resulting boxes are saved as fixtures for the C# layout tests.
//
//   npm install && node gen_layout.mjs [count] [seed] [maxDepth] [file]
//
// Yoga runs with the classic errata (behaviour of older Yoga versions, as in UI Toolkit) and the
// USS defaults: column, flex-shrink 1, align-content flex-start.
import Yoga, { Align, Direction, Display, Edge, Errata, FlexDirection, Justify, PositionType, Wrap } from 'yoga-layout';
import { writeFileSync } from 'node:fs';

const COUNT = +(process.argv[2] ?? 300), SEED = +(process.argv[3] ?? 1), MAX_DEPTH = +(process.argv[4] ?? 3);
const FILE = process.argv[5] ?? 'layout-cases.json';

let state = SEED >>> 0;
const rnd = () => ((state = (state * 1664525 + 1013904223) >>> 0) / 4294967296);
const int = (a, b) => a + Math.floor(rnd() * (b - a + 1));
const pick = (xs) => xs[Math.floor(rnd() * xs.length)];

function length(lo, hi) {
  const k = rnd();
  if (k < 0.45) return null;
  if (k < 0.6) return pick([10, 25, 33, 50, 75, 100]) + '%';
  return int(lo, hi) + 'px';
}

function node(depth, isRoot) {
  const s = {};
  if (!isRoot) {
    if (rnd() < 0.6) s['width'] = length(0, 220);
    if (rnd() < 0.6) s['height'] = length(0, 160);
    if (rnd() < 0.15) s['min-width'] = int(0, 120) + 'px';
    if (rnd() < 0.15) s['min-height'] = int(0, 80) + 'px';
    if (rnd() < 0.15) s['max-width'] = pick([int(20, 200) + 'px', '50%', '90%']);
    if (rnd() < 0.15) s['max-height'] = int(20, 150) + 'px';
    if (rnd() < 0.35) for (const side of ['left', 'top', 'right', 'bottom']) if (rnd() < 0.6) s['margin-' + side] = int(0, 16) + 'px';
    if (rnd() < 0.4) s['flex-grow'] = String(pick([0, 1, 1, 2, 3]));
    if (rnd() < 0.25) s['flex-shrink'] = String(pick([0, 1, 2]));
    if (rnd() < 0.2) s['flex-basis'] = pick([int(0, 150) + 'px', '50%', 'auto']);
    if (rnd() < 0.25) s['align-self'] = pick(['flex-start', 'center', 'flex-end', 'stretch']);
    if (depth > 1 && rnd() < 0.12) {
      s['position'] = 'absolute';
      for (const side of ['left', 'top', 'right', 'bottom']) if (rnd() < 0.4) s[side] = pick([int(0, 40) + 'px', '10%']);
    }
  }
  if (rnd() < 0.35) for (const side of ['left', 'top', 'right', 'bottom']) if (rnd() < 0.6) s['padding-' + side] = int(0, 16) + 'px';
  if (rnd() < 0.25) for (const side of ['left', 'top', 'right', 'bottom']) if (rnd() < 0.6) s['border-' + side + '-width'] = int(0, 5) + 'px';
  if (rnd() < 0.5) s['flex-direction'] = pick(['row', 'column', 'row-reverse', 'column-reverse']);
  if (rnd() < 0.25) s['flex-wrap'] = pick(['wrap', 'nowrap', 'wrap-reverse']);
  if (rnd() < 0.4) s['justify-content'] = pick(['flex-start', 'center', 'flex-end', 'space-between', 'space-around', 'space-evenly']);
  if (rnd() < 0.4) s['align-items'] = pick(['flex-start', 'center', 'flex-end', 'stretch']);
  if (rnd() < 0.2) s['align-content'] = pick(['flex-start', 'center', 'flex-end', 'stretch', 'space-between', 'space-around']);
  for (const k of Object.keys(s)) if (s[k] == null) delete s[k];
  const children = [];
  if (depth < MAX_DEPTH) for (let i = int(0, depth < 2 ? 4 : 3); i > 0; i--) children.push(node(depth + 1, false));
  return { style: s, children };
}

const sides = { left: Edge.Left, top: Edge.Top, right: Edge.Right, bottom: Edge.Bottom };
const aligns = { 'flex-start': Align.FlexStart, center: Align.Center, 'flex-end': Align.FlexEnd, stretch: Align.Stretch,
  'space-between': Align.SpaceBetween, 'space-around': Align.SpaceAround };
const val = (v) => (v === 'auto' ? 'auto' : v.endsWith('%') ? v : parseFloat(v));

function build(config, n) {
  const y = Yoga.Node.create(config);
  y.setFlexShrink(1);
  y.setAlignContent(Align.FlexStart);
  for (const [k, v] of Object.entries(n.style)) {
    const side = k.split('-').pop();
    if (k === 'width') y.setWidth(val(v));
    else if (k === 'height') y.setHeight(val(v));
    else if (k === 'min-width') y.setMinWidth(val(v));
    else if (k === 'min-height') y.setMinHeight(val(v));
    else if (k === 'max-width') y.setMaxWidth(val(v));
    else if (k === 'max-height') y.setMaxHeight(val(v));
    else if (k.startsWith('margin-')) y.setMargin(sides[side], val(v));
    else if (k.startsWith('padding-')) y.setPadding(sides[side], val(v));
    else if (k.startsWith('border-')) y.setBorder(sides[k.split('-')[1]], parseFloat(v));
    else if (k in sides) y.setPosition(sides[k], val(v));
    else if (k === 'flex-grow') y.setFlexGrow(+v);
    else if (k === 'flex-shrink') y.setFlexShrink(+v);
    else if (k === 'flex-basis') y.setFlexBasis(val(v));
    else if (k === 'position') y.setPositionType(v === 'absolute' ? PositionType.Absolute : PositionType.Relative);
    else if (k === 'flex-direction') y.setFlexDirection({ row: FlexDirection.Row, column: FlexDirection.Column, 'row-reverse': FlexDirection.RowReverse, 'column-reverse': FlexDirection.ColumnReverse }[v]);
    else if (k === 'flex-wrap') y.setFlexWrap({ wrap: Wrap.Wrap, nowrap: Wrap.NoWrap, 'wrap-reverse': Wrap.WrapReverse }[v]);
    else if (k === 'justify-content') y.setJustifyContent({ 'flex-start': Justify.FlexStart, center: Justify.Center, 'flex-end': Justify.FlexEnd,
      'space-between': Justify.SpaceBetween, 'space-around': Justify.SpaceAround, 'space-evenly': Justify.SpaceEvenly }[v]);
    else if (k === 'align-items') y.setAlignItems(aligns[v]);
    else if (k === 'align-self') y.setAlignSelf(aligns[v]);
    else if (k === 'align-content') y.setAlignContent(aligns[v]);
    else throw new Error('unknown ' + k);
  }
  n.children.forEach((c, i) => y.insertChild(build(config, c), i));
  return y;
}

function collect(y, path, ox, oy, out) {
  const l = y.getComputedLayout();
  const x = ox + l.left, yy = oy + l.top;
  out[path] = [x, yy, l.width, l.height];
  for (let i = 0; i < y.getChildCount(); i++) collect(y.getChild(i), path + '.' + i, x, yy, out);
}

const config = Yoga.Config.create();
config.setErrata(Errata.Classic);
config.setPointScaleFactor(0); // no pixel snapping: the engine compares unrounded values
const cases = [];
for (let n = 0; n < COUNT; n++) {
  const vw = int(200, 500), vh = int(150, 400);
  const tree = node(0, true);
  const root = build(config, tree);
  root.calculateLayout(vw, vh, Direction.LTR);
  const expected = {};
  collect(root, '0', 0, 0, expected);
  root.freeRecursive();
  cases.push({ id: n, viewport: [vw, vh], tree, expected });
}
const out = new URL('../fixtures/' + FILE, import.meta.url);
writeFileSync(out, JSON.stringify({ generator: 'gen_layout.mjs (yoga-layout 3.2.1, errata classic)', seed: SEED, cases }));
console.log(`${cases.length} cases -> ${out.pathname}`);
