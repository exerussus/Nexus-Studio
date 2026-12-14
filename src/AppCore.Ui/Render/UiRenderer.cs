using System;

namespace NexusStudio.AppCore.Ui;

/// <summary>A texture the host uploaded for an image path.</summary>
public readonly struct UiImage
{
    public readonly uint Texture;
    public readonly int Width, Height;

    public UiImage(uint texture, int width, int height)
    {
        Texture = texture;
        Width = width;
        Height = height;
    }
}

/// <summary>Resolves background-image paths (interned) to textures.</summary>
public interface IUiImages
{
    bool TryGet(int path, out UiImage image);
}

/// <summary>2D affine transform: screen = (A*x + B*y + Tx, C*x + D*y + Ty).</summary>
public readonly struct UiAffine
{
    /// <summary>
    /// The 3×3 matrix [A B Tx; C D Ty; G H 1]: screen = (A x + B y + Tx, C x + D y + Ty) / (G x + H y + 1). G = H = 0
    /// for every transform UI Toolkit has; perspective (<see cref="UiTree.SetTilt"/>) makes them non-zero.
    /// </summary>
    public readonly float A, B, C, D, Tx, Ty, G, H;

    public UiAffine(float a, float b, float c, float d, float tx, float ty)
    {
        A = a;
        B = b;
        C = c;
        D = d;
        Tx = tx;
        Ty = ty;
        G = H = 0;
    }

    public UiAffine(float a, float b, float c, float d, float tx, float ty, float g, float h)
    {
        A = a;
        B = b;
        C = c;
        D = d;
        Tx = tx;
        Ty = ty;
        G = g;
        H = h;
    }

    public static UiAffine Scale(float s) => new(s, 0, 0, s, 0, 0);

    /// <summary>Has a perspective part.</summary>
    public bool IsProjective => G != 0 || H != 0;

    /// <summary>This transform after <paramref name="m"/> (m is applied first).</summary>
    public UiAffine Then(in UiAffine m)
    {
        if (!IsProjective && !m.IsProjective)
        {
            return new(A * m.A + B * m.C, A * m.B + B * m.D, C * m.A + D * m.C, C * m.B + D * m.D, A * m.Tx + B * m.Ty + Tx, C * m.Tx + D * m.Ty + Ty);
        }

        // 3×3 product, scaled back to a 1 in the corner
        float a = A * m.A + B * m.C + Tx * m.G, b = A * m.B + B * m.D + Tx * m.H, tx = A * m.Tx + B * m.Ty + Tx;
        float c = C * m.A + D * m.C + Ty * m.G, d = C * m.B + D * m.D + Ty * m.H, ty = C * m.Tx + D * m.Ty + Ty;
        float g = G * m.A + H * m.C + m.G, h = G * m.B + H * m.D + m.H, k = G * m.Tx + H * m.Ty + 1;
        float inv = MathF.Abs(k) > 1e-12f ? 1 / k : 1;
        return new(a * inv, b * inv, c * inv, d * inv, tx * inv, ty * inv, g * inv, h * inv);
    }

    public UiAffine Translated(float x, float y) => IsProjective
        ? Then(new UiAffine(1, 0, 0, 1, x, y))
        : new(A, B, C, D, A * x + B * y + Tx, C * x + D * y + Ty);

    public float X(float x, float y) => IsProjective ? (A * x + B * y + Tx) / W(x, y) : A * x + B * y + Tx;

    public float Y(float x, float y) => IsProjective ? (C * x + D * y + Ty) / W(x, y) : C * x + D * y + Ty;

    private float W(float x, float y)
    {
        float w = G * x + H * y + 1;
        return MathF.Abs(w) > 1e-6f ? w : 1e-6f;
    }

    public bool IsAxisAligned => B == 0 && C == 0 && G == 0 && H == 0;

    /// <summary>The inverse transform (identity when this one is singular).</summary>
    public UiAffine Inverse()
    {
        if (!IsProjective)
        {
            float det = A * D - B * C;
            if (MathF.Abs(det) < 1e-12f)
            {
                return new UiAffine(1, 0, 0, 1, 0, 0);
            }

            float ia = D / det, ib = -B / det, ic = -C / det, id = A / det;
            return new UiAffine(ia, ib, ic, id, -(ia * Tx + ib * Ty), -(ic * Tx + id * Ty));
        }

        // adjugate of [A B Tx; C D Ty; G H 1]
        float m00 = D - Ty * H, m01 = Tx * H - B, m02 = B * Ty - Tx * D;
        float m10 = Ty * G - C, m11 = A - Tx * G, m12 = Tx * C - A * Ty;
        float m20 = C * H - D * G, m21 = B * G - A * H, m22 = A * D - B * C;
        float full = A * m00 + B * m10 + Tx * m20;
        if (MathF.Abs(full) < 1e-12f || MathF.Abs(m22) < 1e-12f)
        {
            return new UiAffine(1, 0, 0, 1, 0, 0);
        }

        float s = 1 / m22;
        return new UiAffine(m00 * s, m01 * s, m10 * s, m11 * s, m02 * s, m12 * s, m20 * s, m21 * s);
    }
}

/// <summary>
/// Turns a styled, laid-out tree into a draw list: backgrounds and borders, background images (with
/// size, position and 9-slice), text, opacity, transforms and overflow clipping, in painter's order.
/// Allocates nothing in steady state.
/// </summary>
public sealed class UiRenderer
{
    private const float ItalicShear = 0.2f;

    private readonly UiTextLayout text = new();

    /// <summary>
    /// Extra stroke weight of simulated bold, share of the font size. 0 by default: UI Toolkit's simulated bold
    /// (a font without a bold face) only widens the spacing, it does not thicken strokes.
    /// </summary>
    public float SyntheticBoldWeight { get; set; }

    /// <summary>Framebuffer pixels per layout unit (the panel scale).</summary>
    public float Scale { get; set; } = 1;
    public IUiImages? Images { get; set; }
    /// <summary>Elements drawn by the last <see cref="Build"/>.</summary>
    public int Drawn { get; private set; }
    /// <summary>Subtrees skipped by the last <see cref="Build"/> because they were outside the clip.</summary>
    public int Culled { get; private set; }
    /// <summary>Skip subtrees outside the clip: scroll view rows and overflow: hidden elements (on by default).</summary>
    public bool CullClipped { get; set; } = true;

    /// <summary>A direct child of a scroll view's content container.</summary>
    private static bool IsScrollRow(UiTree t, int e)
    {
        int content = t.Parent[e];
        if (content < 0)
        {
            return false;
        }

        int viewport = t.Parent[content];
        if (viewport < 0)
        {
            return false;
        }

        int owner = t.ControlOwner[viewport];
        return owner >= 0 && t.Control[owner] == UiControl.ScrollView && t.ScrollViews[t.ControlSlot[owner]].Content == content;
    }

    public static uint Pack(Color4 c, float opacity)
    {
        static uint B(float v) => (uint)Math.Clamp((int)(v * 255f + 0.5f), 0, 255);
        return B(c.R) | (B(c.G) << 8) | (B(c.B) << 16) | (B(c.A * opacity) << 24);
    }

    /// <summary>Draws the subtree into the list; with <paramref name="clear"/> false it is appended to what the list holds.</summary>
    public void Build(UiTree t, int root, UiDrawList list, bool clear = true)
    {
        if (clear)
        {
            list.Clear();
        }
        else
        {
            list.SetClip(0, 0, -1, 0);
        }

        Drawn = 0;
        Culled = 0;
        var clip = new Clip { W = -1 };
        int parent = t.Parent[root];
        UiAffine m = UiAffine.Scale(Scale);
        if (parent >= 0)
        {
            m = m.Translated(t.RectX[parent], t.RectY[parent]);
        }

        Visit(t, root, m, 1, clip, list);
    }

    private struct Clip
    {
        public int X, Y, W, H;
    }

    private void Visit(UiTree t, int e, UiAffine parentM, float parentOpacity, Clip clip, UiDrawList list)
    {
        if (t.Display[e] == Display.None || t.Hidden[e])
        {
            return;
        }

        float opacity = parentOpacity * t.Opacity[e];
        if (opacity <= 0.001f)
        {
            return;
        }

        int p = t.Parent[e];
        float ox = p >= 0 ? t.RectX[e] - t.RectX[p] : t.RectX[e];
        float oy = p >= 0 ? t.RectY[e] - t.RectY[p] : t.RectY[e];
        float w = t.RectW[e], h = t.RectH[e];
        UiAffine m = parentM.Translated(ox + t.OffsetX[e], oy + t.OffsetY[e]);
        if (HasTransform(t, e))
        {
            m = m.Then(Local(t, e, w, h));
        }

        // culling: a subtree entirely outside the clip is skipped when nothing in it can reach out of its box
        // (overflow: hidden), and for the rows of a scroll view, which are taken to hold their content
        if (clip.W >= 0 && CullClipped && (t.Overflow[e] == Overflow.Hidden || IsScrollRow(t, e)))
        {
            Clip b = Bounds(m, 0, 0, w, h);
            if (b.X >= clip.X + clip.W || b.Y >= clip.Y + clip.H || b.X + b.W <= clip.X || b.Y + b.H <= clip.Y)
            {
                Culled++;
                return;
            }
        }

        if (t.Visibility[e] == Visibility.Visible)
        {
            Drawn++;
            DrawBox(t, e, m, w, h, opacity, list);
            DrawImage(t, e, m, w, h, opacity, list);
            if (t.Fonts != null && (t.HasText(e) || t.Caret.Element == e))
            {
                DrawText(t, e, m, w, h, opacity, list);
            }

            if (t.DrawHooks[e] is { } hook)
            {
                var paint = new UiPaint(list, m, opacity, e, w, h);
                hook.Draw(t.DrawHookKey[e], ref paint);
            }
        }

        if (t.FirstChild[e] < 0)
        {
            return;
        }


        if (t.Overflow[e] == Overflow.Hidden)
        {
            float l = UiLayout.Snap(t.Border[e * 4 + Edge.Left]), tp = UiLayout.Snap(t.Border[e * 4 + Edge.Top]);
            float r = UiLayout.Snap(t.Border[e * 4 + Edge.Right]), b = UiLayout.Snap(t.Border[e * 4 + Edge.Bottom]);
            if (t.OverflowClipBox[e] == OverflowClipBox.ContentBox)
            {
                float pw = p >= 0 ? t.RectW[p] : w;
                l += Resolve(t.Padding[e * 4 + Edge.Left], pw);
                tp += Resolve(t.Padding[e * 4 + Edge.Top], pw);
                r += Resolve(t.Padding[e * 4 + Edge.Right], pw);
                b += Resolve(t.Padding[e * 4 + Edge.Bottom], pw);
            }

            clip = Intersect(clip, Bounds(m, l, tp, w - l - r, h - tp - b));
            list.SetClip(clip.X, clip.Y, clip.W, clip.H);
        }

        for (int c = t.FirstChild[e]; c >= 0; c = t.NextSibling[c])
        {
            Visit(t, c, m, opacity, clip, list);
        }

        if (t.Control[e] == UiControl.ScrollView && t.Visibility[e] == Visibility.Visible)
        {
            DrawScrollBars(t, e, opacity, list, clip);
        }

        if (t.Overflow[e] == Overflow.Hidden)
        {
            // back to the clip of the parent for the siblings that follow
            Clip outer = ClipOf(t, e, list);
            list.SetClip(outer.X, outer.Y, outer.W, outer.H);
        }
    }

    private Clip ClipOf(UiTree t, int e, UiDrawList list)
    {
        // recompute the clip of the ancestors (rare: only when leaving an overflow: hidden element)
        var clip = new Clip { W = -1 };
        Span<int> chain = stackalloc int[64];
        int n = 0;
        for (int a = t.Parent[e]; a >= 0 && n < chain.Length; a = t.Parent[a])
        {
            chain[n++] = a;
        }

        UiAffine m = UiAffine.Scale(Scale);
        for (int k = n - 1; k >= 0; k--)
        {
            int a = chain[k];
            int p = t.Parent[a];
            m = m.Translated((p >= 0 ? t.RectX[a] - t.RectX[p] : t.RectX[a]) + t.OffsetX[a], (p >= 0 ? t.RectY[a] - t.RectY[p] : t.RectY[a]) + t.OffsetY[a]);
            if (HasTransform(t, a))
            {
                m = m.Then(Local(t, a, t.RectW[a], t.RectH[a]));
            }

            if (t.Overflow[a] == Overflow.Hidden)
            {
                float l = UiLayout.Snap(t.Border[a * 4 + Edge.Left]), tp = UiLayout.Snap(t.Border[a * 4 + Edge.Top]);
                float r = UiLayout.Snap(t.Border[a * 4 + Edge.Right]), b = UiLayout.Snap(t.Border[a * 4 + Edge.Bottom]);
                clip = Intersect(clip, Bounds(m, l, tp, t.RectW[a] - l - r, t.RectH[a] - tp - b));
            }
        }

        return clip;
    }

    internal static bool HasTransform(UiTree t, int e) =>
        t.Rotate[e] != 0 || t.ScaleX[e] != 1 || t.ScaleY[e] != 1 || t.TranslateX[e].Value != 0 || t.TranslateY[e].Value != 0 || t.Tilted[e];

    /// <summary>translate, rotate and scale about transform-origin (UI Toolkit order: scale, then rotate, then translate).</summary>
    internal static UiAffine Local(UiTree t, int e, float w, float h)
    {
        float ox = Resolve(t.OriginX[e], w), oy = Resolve(t.OriginY[e], h);
        float tx = Resolve(t.TranslateX[e], w), ty = Resolve(t.TranslateY[e], h);
        float rad = t.Rotate[e] * (MathF.PI / 180f);
        float cos = MathF.Cos(rad), sin = MathF.Sin(rad);
        float sx = t.ScaleX[e], sy = t.ScaleY[e];
        float a = cos * sx, b = -sin * sy, c = sin * sx, d = cos * sy;
        if (!t.Tilted[e])
        {
            // p' = T(o + translate) * R * S * T(-o) * p
            return new UiAffine(a, b, c, d, ox + tx - (a * ox + b * oy), oy + ty - (c * ox + d * oy));
        }

        // p' = T(o + translate) * P * R * S * T(-o) * p: P is the plane turned about the origin (rotateY, then rotateX,
        // as CSS composes them) and seen from the perspective distance in front of it
        UiAffine rs = new(a, b, c, d, -(a * ox + b * oy), -(c * ox + d * oy));
        return new UiAffine(1, 0, 0, 1, ox + tx, oy + ty).Then(Tilt(t, e)).Then(rs);
    }

    /// <summary>The perspective of a tilted element about its own origin (see <see cref="UiTree.SetTilt"/>).</summary>
    private static UiAffine Tilt(UiTree t, int e)
    {
        int k = e * 3;
        float distance = t.TiltValue[k], ax = t.TiltValue[k + 1] * (MathF.PI / 180f), ay = t.TiltValue[k + 2] * (MathF.PI / 180f);
        float sa = MathF.Sin(ax), ca = MathF.Cos(ax), sb = MathF.Sin(ay), cb = MathF.Cos(ay);
        // (x, y, 0) → rotateY → rotateX: X = x cos β; Y = y cos α + x sin β sin α; Z = y sin α − x sin β cos α (z to the viewer)
        // perspective d: screen = (X, Y) · d / (d − Z)  →  w = 1 − Z / d
        float inv = distance > 0 ? 1 / distance : 0;
        return new UiAffine(cb, 0, sb * sa, ca, 0, 0, sb * ca * inv, -sa * inv);
    }

    private static float Resolve(Length l, float reference)
    {
        float v = UiLayout.Resolve(l, reference);
        return float.IsNaN(v) ? 0 : v;
    }

    private Clip Bounds(in UiAffine m, float x, float y, float w, float h)
    {
        float x0 = m.X(x, y), y0 = m.Y(x, y);
        float x1 = m.X(x + w, y), y1 = m.Y(x + w, y);
        float x2 = m.X(x, y + h), y2 = m.Y(x, y + h);
        float x3 = m.X(x + w, y + h), y3 = m.Y(x + w, y + h);
        float minX = MathF.Min(MathF.Min(x0, x1), MathF.Min(x2, x3)), maxX = MathF.Max(MathF.Max(x0, x1), MathF.Max(x2, x3));
        float minY = MathF.Min(MathF.Min(y0, y1), MathF.Min(y2, y3)), maxY = MathF.Max(MathF.Max(y0, y1), MathF.Max(y2, y3));
        int ix = (int)MathF.Floor(minX + 0.001f), iy = (int)MathF.Floor(minY + 0.001f);
        return new Clip { X = ix, Y = iy, W = Math.Max(0, (int)MathF.Ceiling(maxX - 0.001f) - ix), H = Math.Max(0, (int)MathF.Ceiling(maxY - 0.001f) - iy) };
    }

    private static Clip Intersect(Clip a, Clip b)
    {
        if (a.W < 0)
        {
            return b;
        }

        int x0 = Math.Max(a.X, b.X), y0 = Math.Max(a.Y, b.Y);
        int x1 = Math.Min(a.X + a.W, b.X + b.W), y1 = Math.Min(a.Y + a.H, b.Y + b.H);
        return new Clip { X = x0, Y = y0, W = Math.Max(0, x1 - x0), H = Math.Max(0, y1 - y0) };
    }

    internal static void Place(ref UiQuad q, in UiAffine m) => SetTransform(ref q, m);

    private static unsafe void SetTransform(ref UiQuad q, in UiAffine m)
    {
        q.M00 = m.A;
        q.M01 = m.B;
        q.M10 = m.C;
        q.M11 = m.D;
        q.Tx = m.Tx;
        q.Ty = m.Ty;
        q.Px = m.G;
        q.Py = m.H;
    }

    /// <summary>Corner radii (tl, tr, br, bl) resolved and scaled down so adjacent corners do not overlap (CSS rule).</summary>
    private static void Radii(UiTree t, int e, float w, float h, Span<float> r)
    {
        for (int k = 0; k < 4; k++)
        {
            float v = t.BorderRadius[e * 4 + k].Resolve(w); // radii are not pixel-aligned (UI Toolkit)
            r[k] = float.IsNaN(v) ? 0 : Math.Max(0, v);
        }

        float f = 1;
        if (r[0] + r[1] > w) f = Math.Min(f, w / (r[0] + r[1]));
        if (r[3] + r[2] > w) f = Math.Min(f, w / (r[3] + r[2]));
        if (r[0] + r[3] > h) f = Math.Min(f, h / (r[0] + r[3]));
        if (r[1] + r[2] > h) f = Math.Min(f, h / (r[1] + r[2]));
        if (f < 1)
        {
            for (int k = 0; k < 4; k++)
            {
                r[k] *= f;
            }
        }
    }

    // ------------------------------------------------------------------ box

    private unsafe void DrawBox(UiTree t, int e, in UiAffine m, float w, float h, float opacity, UiDrawList list)
    {
        Color4 bg = t.BackgroundColor[e];
        int b = e * 4;
        bool border = (UiLayout.Snap(t.Border[b]) > 0 && t.BorderColor[b].A > 0) || (UiLayout.Snap(t.Border[b + 1]) > 0 && t.BorderColor[b + 1].A > 0) ||
                      (UiLayout.Snap(t.Border[b + 2]) > 0 && t.BorderColor[b + 2].A > 0) || (UiLayout.Snap(t.Border[b + 3]) > 0 && t.BorderColor[b + 3].A > 0);
        if (bg.A <= 0 && !border)
        {
            return;
        }

        ref UiQuad q = ref list.Add(0, true);
        q.W = w;
        q.H = h;
        q.Kind = UiQuadKind.Box;
        SetTransform(ref q, m);
        Span<float> r = stackalloc float[4];
        Radii(t, e, w, h, r);
        for (int k = 0; k < 4; k++)
        {
            q.Radius[k] = r[k];
            q.Border[k] = UiLayout.Snap(t.Border[b + k]);
            q.BorderColor[k] = Pack(t.BorderColor[b + k], opacity);
        }

        q.Fill = Pack(bg, opacity);
    }

    // ------------------------------------------------------------------ background image

    private unsafe void DrawImage(UiTree t, int e, in UiAffine m, float w, float h, float opacity, UiDrawList list)
    {
        int path = t.BackgroundImage[e];
        if (path == 0 || Images == null || !Images.TryGet(path, out UiImage img) || img.Width <= 0 || img.Height <= 0)
        {
            return;
        }

        int b = e * 4;
        float ax = UiLayout.Snap(t.Border[b + Edge.Left]), ay = UiLayout.Snap(t.Border[b + Edge.Top]);
        float aw = w - ax - UiLayout.Snap(t.Border[b + Edge.Right]), ah = h - ay - UiLayout.Snap(t.Border[b + Edge.Bottom]);
        if (aw <= 0 || ah <= 0)
        {
            return;
        }

        uint tint = Pack(t.BackgroundTint[e], opacity);
        int sl = t.Slice[b + Edge.Left], st = t.Slice[b + Edge.Top], sr = t.Slice[b + Edge.Right], sb = t.Slice[b + Edge.Bottom];
        if (sl > 0 || st > 0 || sr > 0 || sb > 0)
        {
            NineSlice(list, m, img, tint, ax, ay, aw, ah, sl, st, sr, sb, t.SliceScale[e]);
            return;
        }

        // size
        float iw = img.Width, ih = img.Height, dw, dh;
        BackgroundSize size = t.BackgroundSize[e];
        if (size.Type == BackgroundSizeType.Cover || size.Type == BackgroundSizeType.Contain)
        {
            float s = size.Type == BackgroundSizeType.Cover ? Math.Max(aw / iw, ah / ih) : Math.Min(aw / iw, ah / ih);
            dw = iw * s;
            dh = ih * s;
        }
        else
        {
            bool autoX = size.X.IsAuto, autoY = size.Y.IsAuto;
            dw = autoX ? float.NaN : Resolve(size.X, aw);
            dh = autoY ? float.NaN : Resolve(size.Y, ah);
            if (autoX && autoY)
            {
                dw = iw;
                dh = ih;
            }
            else if (autoX)
            {
                dw = dh * iw / ih;
            }
            else if (autoY)
            {
                dh = dw * ih / iw;
            }
        }

        if (dw <= 0 || dh <= 0)
        {
            return;
        }

        float dx = ax + Place(t.BackgroundPositionX[e], aw, dw), dy = ay + Place(t.BackgroundPositionY[e], ah, dh);
        bool tileX = t.BackgroundRepeatX[e] != Repeat.NoRepeat, tileY = t.BackgroundRepeatY[e] != Repeat.NoRepeat;
        float startX = tileX ? dx - MathF.Ceiling((dx - ax) / dw) * dw : dx;
        float startY = tileY ? dy - MathF.Ceiling((dy - ay) / dh) * dh : dy;
        Span<float> r = stackalloc float[4];
        Radii(t, e, w, h, r);
        int tiles = 0;
        for (float y = startY; y < ay + ah && tiles < 256; y += dh)
        {
            for (float x = startX; x < ax + aw && tiles < 256; x += dw)
            {
                tiles++;
                // the part of the image inside the padding box
                float x0 = Math.Max(x, ax), y0 = Math.Max(y, ay), x1 = Math.Min(x + dw, ax + aw), y1 = Math.Min(y + dh, ay + ah);
                if (x1 > x0 && y1 > y0)
                {
                    ref UiQuad q = ref list.Add(img.Texture, false);
                    q.Kind = UiQuadKind.Image;
                    q.X = x0;
                    q.Y = y0;
                    q.W = x1 - x0;
                    q.H = y1 - y0;
                    q.U0 = (x0 - x) / dw;
                    q.V0 = (y0 - y) / dh;
                    q.U1 = (x1 - x) / dw;
                    q.V1 = (y1 - y) / dh;
                    q.Fill = tint;
                    SetTransform(ref q, m);
                    if (!tileX && !tileY)
                    {
                        // rounded corners of the inner box when the image fills it
                        q.Radius[0] = Math.Max(0, r[0] - Math.Max(ax, ay));
                        q.Radius[1] = Math.Max(0, r[1] - Math.Max(w - ax - aw, ay));
                        q.Radius[2] = Math.Max(0, r[2] - Math.Max(w - ax - aw, h - ay - ah));
                        q.Radius[3] = Math.Max(0, r[3] - Math.Max(ax, h - ay - ah));
                    }
                }

                if (!tileX)
                {
                    break;
                }
            }

            if (!tileY)
            {
                break;
            }
        }
    }

    /// <summary>Offset of the image along one axis from background-position (keyword and offset).</summary>
    private static float Place(BackgroundPosition p, float area, float size)
    {
        float off = Resolve(p.Offset, area - size);
        return p.Keyword switch
        {
            BackgroundPositionKeyword.Left or BackgroundPositionKeyword.Top => off,
            BackgroundPositionKeyword.Right or BackgroundPositionKeyword.Bottom => area - size - off,
            _ => (area - size) * 0.5f + off,
        };
    }

    private static void NineSlice(UiDrawList list, in UiAffine m, UiImage img, uint tint, float ax, float ay, float aw, float ah,
        int sl, int st, int sr, int sb, float scale)
    {
        float dl = sl * scale, dr = sr * scale, dt = st * scale, db = sb * scale;
        if (dl + dr > aw && dl + dr > 0)
        {
            float f = aw / (dl + dr);
            dl *= f;
            dr *= f;
        }

        if (dt + db > ah && dt + db > 0)
        {
            float f = ah / (dt + db);
            dt *= f;
            db *= f;
        }

        Span<float> xs = stackalloc float[] { ax, ax + dl, ax + aw - dr, ax + aw };
        Span<float> ys = stackalloc float[] { ay, ay + dt, ay + ah - db, ay + ah };
        Span<float> us = stackalloc float[] { 0, (float)sl / img.Width, 1 - (float)sr / img.Width, 1 };
        Span<float> vs = stackalloc float[] { 0, (float)st / img.Height, 1 - (float)sb / img.Height, 1 };
        for (int j = 0; j < 3; j++)
        {
            for (int i = 0; i < 3; i++)
            {
                float w = xs[i + 1] - xs[i], h = ys[j + 1] - ys[j];
                if (w <= 0 || h <= 0)
                {
                    continue;
                }

                ref UiQuad q = ref list.Add(img.Texture, false);
                q.Kind = UiQuadKind.Image;
                q.X = xs[i];
                q.Y = ys[j];
                q.W = w;
                q.H = h;
                q.U0 = us[i];
                q.U1 = us[i + 1];
                q.V0 = vs[j];
                q.V1 = vs[j + 1];
                q.Fill = tint;
                // edges shared with a drawn neighbour patch are hard (not anti-aliased), or the seam shows
                q.Aux = (i > 0 && xs[i] > xs[i - 1] ? UiQuadKind.HardLeft : 0) + (j > 0 && ys[j] > ys[j - 1] ? UiQuadKind.HardTop : 0)
                    + (i < 2 && xs[i + 2] > xs[i + 1] ? UiQuadKind.HardRight : 0) + (j < 2 && ys[j + 2] > ys[j + 1] ? UiQuadKind.HardBottom : 0);
                SetTransform(ref q, m);
            }
        }
    }

    // ------------------------------------------------------------------ text

    private unsafe void DrawText(UiTree t, int e, in UiAffine m, float w, float h, float opacity, UiDrawList list)
    {
        UiFont font = t.Fonts!.Get(t.FontDefinition[e], t.Font[e]);
        UiTextStyle st = UiTextStyle.Of(t, e, font);
        ReadOnlySpan<char> s = t.TextOf(e);
        int b = e * 4;
        int p = t.Parent[e];
        float pw = p >= 0 ? t.RectW[p] : w;
        float cx = UiLayout.Snap(t.Border[b + Edge.Left]) + Resolve(t.Padding[b + Edge.Left], pw);
        float cy = UiLayout.Snap(t.Border[b + Edge.Top]) + Resolve(t.Padding[b + Edge.Top], pw);
        float cw = w - cx - UiLayout.Snap(t.Border[b + Edge.Right]) - Resolve(t.Padding[b + Edge.Right], pw);
        float ch = h - cy - UiLayout.Snap(t.Border[b + Edge.Bottom]) - Resolve(t.Padding[b + Edge.Bottom], pw);

        // wrap against the unsnapped width that layout measured with: the snapped rectangle can be a fraction
        // of a pixel narrower and would break a line that fit
        float fitWidth = Math.Max(0, Math.Max(cw, t.LayoutW[e] - (w - cw)));
        UiText.Break(s, st, st.Wrap ? fitWidth : float.PositiveInfinity, text);
        float lh = st.LineHeight;
        bool ellipsis = t.TextOverflow[e] == TextOverflow.Ellipsis;
        int lines = text.Count;
        int cutLine = -1;
        if (ellipsis)
        {
            // keep the lines that fit; the last kept one ends with an ellipsis if text was cut
            int fit = Math.Max(1, (int)MathF.Floor((ch + 0.01f) / lh));
            if (lines > fit)
            {
                lines = fit;
                cutLine = fit - 1;
            }
            else
            {
                for (int k = 0; k < lines; k++)
                {
                    if (text.Lines[k].Width > fitWidth + 0.01f)
                    {
                        cutLine = k;
                        break;
                    }
                }

                if (cutLine >= 0)
                {
                    lines = cutLine + 1;
                }
            }
        }

        float blockH = lines * lh;
        TextAnchor anchor = t.TextAlign[e];
        int row = (int)anchor / 3, col = (int)anchor % 3;
        float y0 = row == 0 ? cy : row == 1 ? cy + (ch - blockH) * 0.5f : cy + ch - blockH;
        float baselineOffset = (lh - (font.Ascent + font.Descent) * st.Size) * 0.5f + font.Ascent * st.Size;

        FontStyle fs = t.FontStyle[e];
        bool bold = fs is FontStyle.Bold or FontStyle.BoldAndItalic;
        bool italic = fs is FontStyle.Italic or FontStyle.BoldAndItalic;
        float pixel = PixelSize(m);
        float weight = bold ? SyntheticBoldWeight * st.Size * pixel : 0;
        uint color = Pack(t.Color[e], opacity);
        float outlineW = t.OutlineWidth[e] * pixel;
        uint outline = outlineW > 0 ? Pack(t.OutlineColor[e], opacity) : 0;
        TextShadow shadow = t.TextShadow[e];
        bool hasShadow = shadow.X != 0 || shadow.Y != 0 || shadow.Blur != 0;
        uint shadowColor = hasShadow ? Pack(shadow.CurrentColor ? t.Color[e] : shadow.Color, opacity) : 0;

        bool caretHere = t.Caret.Element == e;
        if (caretHere && t.Caret.Index != t.Caret.Anchor)
        {
            int a = Math.Min(t.Caret.Index, t.Caret.Anchor), z = Math.Max(t.Caret.Index, t.Caret.Anchor);
            uint sel = Pack(t.Caret.SelectionColor, opacity);
            for (int k = 0; k < lines; k++)
            {
                UiTextLine line = text.Lines[k];
                int from = Math.Max(a, line.Start), to = Math.Min(z, line.End);
                if (from >= to)
                {
                    continue;
                }

                float lx = UiTextGeometry.LineX(t, e, cx, cw, line.Width);
                float x0 = lx + UiTextGeometry.RunX(s, line.Start, from, st), x1 = lx + UiTextGeometry.RunX(s, line.Start, to, st);
                FillRect(list, m, x0, y0 + k * lh, x1 - x0, lh, sel);
            }
        }

        for (int pass = hasShadow ? 0 : 1; pass < 2; pass++)
        {
            bool isShadow = pass == 0;
            for (int k = 0; k < lines; k++)
            {
                UiTextLine line = text.Lines[k];
                int end = line.End;
                float lw = line.Width;
                bool addEllipsis = k == cutLine;
                if (addEllipsis)
                {
                    end = UiText.FitWithEllipsis(s, line.Start, line.End, st, fitWidth);
                    lw = UiText.Width(s.Slice(line.Start, end - line.Start), st) + UiText.EllipsisWidth(st);
                }

                float x = col == 0 ? cx : col == 1 ? cx + (cw - lw) * 0.5f : cx + cw - lw;
                float baseline = y0 + k * lh + baselineOffset;
                if (isShadow)
                {
                    x += shadow.X;
                    baseline += shadow.Y;
                }

                UiAffine gm = italic ? m.Then(new UiAffine(1, -ItalicShear, 0, 1, ItalicShear * baseline, 0)) : m;
                int prev = -1;
                for (int i = line.Start; i < end; i++)
                {
                    char c = s[i];
                    if (c == '\r')
                    {
                        continue;
                    }

                    int g = font.Glyph(c);
                    if (prev >= 0 && font.HasKerning)
                    {
                        x += font.Kerning(prev, g) * st.Size;
                    }

                    Glyph(list, font, g, x, baseline, st.Size, gm, isShadow ? shadowColor : color, weight, isShadow ? 0 : outlineW, outline,
                        isShadow ? shadow.Blur * pixel : 0);
                    x += (g >= 0 ? font.Advance[g] * st.Size : 0) + st.LetterSpacing + st.BoldSpacing + (c == ' ' ? st.WordSpacing : 0);
                    prev = g;
                }

                if (addEllipsis)
                {
                    if (font.Ellipsis >= 0)
                    {
                        Glyph(list, font, font.Ellipsis, x, baseline, st.Size, gm, isShadow ? shadowColor : color, weight, isShadow ? 0 : outlineW, outline, 0);
                    }
                    else
                    {
                        for (int d = 0; d < 3 && font.Dot >= 0; d++)
                        {
                            Glyph(list, font, font.Dot, x, baseline, st.Size, gm, isShadow ? shadowColor : color, weight, isShadow ? 0 : outlineW, outline, 0);
                            x += font.Advance[font.Dot] * st.Size;
                        }
                    }
                }
            }
        }

        if (caretHere)
        {
            DrawCaret(t, e, m, opacity, list);
        }
    }

    // ------------------------------------------------------------------ caret, selection, scroll bars

    private static unsafe void FillRect(UiDrawList list, in UiAffine m, float x, float y, float w, float h, uint color, float radius = 0)
    {
        if (w <= 0 || h <= 0 || (color >> 24) == 0)
        {
            return;
        }

        ref UiQuad q = ref list.Add(0, true);
        q.W = w;
        q.H = h;
        q.Kind = UiQuadKind.Box;
        SetTransform(ref q, m.Translated(x, y));
        for (int k = 0; k < 4; k++)
        {
            q.Radius[k] = radius;
        }

        q.Fill = color;
    }

    private void DrawCaret(UiTree t, int e, in UiAffine m, float opacity, UiDrawList list)
    {
        if (!t.Caret.Visible || t.Caret.Index != t.Caret.Anchor)
        {
            return;
        }

        UiTextGeometry.CaretRect(t, e, t.Caret.Index, out float x, out float y, out float h);
        FillRect(list, m, x, y, 1, h, Pack(t.Caret.Color, opacity));
    }

    /// <summary>The thumbs of shown scrollers: a bar inside the scroller, sized by how much of the content is in view.</summary>
    private void DrawScrollBars(UiTree t, int e, float opacity, UiDrawList list, Clip outer)
    {
        ref UiScrollState s = ref t.ScrollViews[t.ControlSlot[e]];
        uint color = Pack(new Color4(0.55f, 0.55f, 0.55f, 0.9f), opacity);
        if (!t.Hidden[s.VScroller] && t.Display[s.VScroller] != Display.None && t.RectH[s.VScroller] > 0)
        {
            list.SetClip(outer.X, outer.Y, outer.W, outer.H);
            int sc = s.VScroller;
            float w = t.RectW[sc], h = t.RectH[sc], view = t.RectH[s.Viewport];
            float len = Math.Clamp(view * h / Math.Max(1, view + s.MaxY), Math.Min(16, h), h);
            float pos = s.MaxY > 0 ? Math.Clamp(s.Y / s.MaxY, 0, 1) * (h - len) : 0;
            UiAffine m = UiAffine.Scale(Scale).Then(UiHit.ToRoot(t, sc));
            float pad = Math.Min(2, w / 4);
            FillRect(list, m, pad, pos + pad, w - 2 * pad, len - 2 * pad, color, (w - 2 * pad) / 2);
        }

        if (!t.Hidden[s.HScroller] && t.Display[s.HScroller] != Display.None && t.RectW[s.HScroller] > 0)
        {
            list.SetClip(outer.X, outer.Y, outer.W, outer.H);
            int sc = s.HScroller;
            float w = t.RectW[sc], h = t.RectH[sc], view = t.RectW[s.Viewport];
            float len = Math.Clamp(view * w / Math.Max(1, view + s.MaxX), Math.Min(16, w), w);
            float pos = s.MaxX > 0 ? Math.Clamp(s.X / s.MaxX, 0, 1) * (w - len) : 0;
            UiAffine m = UiAffine.Scale(Scale).Then(UiHit.ToRoot(t, sc));
            float pad = Math.Min(2, h / 4);
            FillRect(list, m, pos + pad, pad, len - 2 * pad, h - 2 * pad, color, (h - 2 * pad) / 2);
        }
    }

    // ------------------------------------------------------------------ immediate helpers (pixels, no tree)

    /// <summary>A filled rounded rectangle in framebuffer pixels (overlays, debug drawing).</summary>
    public static unsafe void DrawRect(UiDrawList list, float x, float y, float w, float h, uint color, float radius = 0)
    {
        ref UiQuad q = ref list.Add(0, true);
        q.Kind = UiQuadKind.Box;
        q.X = x;
        q.Y = y;
        q.W = w;
        q.H = h;
        q.M00 = q.M11 = 1;
        q.Fill = color;
        for (int k = 0; k < 4; k++)
        {
            q.Radius[k] = radius;
        }
    }

    /// <summary>One line of text from a span (no strings needed); returns the x after the last glyph.</summary>
    public static float DrawText(UiDrawList list, UiFont font, ReadOnlySpan<char> text, float x, float baseline, float size, uint color)
    {
        var m = new UiAffine(1, 0, 0, 1, 0, 0);
        int prev = -1;
        foreach (char c in text)
        {
            int g = font.Glyph(c);
            if (prev >= 0 && font.HasKerning)
            {
                x += font.Kerning(prev, g) * size;
            }

            Glyph(list, font, g, x, baseline, size, m, color, 0, 0, 0, 0);
            x += g >= 0 ? font.Advance[g] * size : 0;
            prev = g;
        }

        return x;
    }

    /// <summary>Screen pixels per local unit of a transform.</summary>
    private static float PixelSize(in UiAffine m) => MathF.Sqrt(MathF.Abs(m.A * m.D - m.B * m.C)); // at the origin under perspective

    private static unsafe void Glyph(UiDrawList list, UiFont font, int g, float x, float baseline, float size, in UiAffine m, uint color, float weight,
        float outlineWidth, uint outline, float soft)
    {
        if (g < 0 || !font.Visible[g])
        {
            return;
        }

        ref UiQuad q = ref list.Add(font.Texture, false);
        q.Kind = UiQuadKind.Glyph;
        q.X = x + font.PlaneLeft[g] * size;
        q.Y = baseline + font.PlaneTop[g] * size;
        q.W = (font.PlaneRight[g] - font.PlaneLeft[g]) * size;
        q.H = (font.PlaneBottom[g] - font.PlaneTop[g]) * size;
        q.U0 = font.U0[g];
        q.V0 = font.V0[g];
        q.U1 = font.U1[g];
        q.V1 = font.V1[g];
        q.Fill = color;
        q.Radius[0] = weight;
        q.Aux = outlineWidth;
        q.BorderColor[0] = outline;
        q.RangeX = font.DistanceRange / font.AtlasWidth;
        q.RangeY = font.DistanceRange / font.AtlasHeight;
        q.Soft = soft;
        SetTransform(ref q, m);
    }
}
