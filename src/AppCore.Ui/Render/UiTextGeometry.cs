using System;

namespace NexusStudio.AppCore.Ui;

/// <summary>
/// Where characters of a text element are, by the same rules the renderer draws it with: content box,
/// line breaking, alignment. Used for the caret, selection and pointer-to-index.
/// </summary>
public static class UiTextGeometry
{
    [ThreadStatic]
    private static UiTextLayout? scratch;

    /// <summary>Content box of the element (inside border and padding), relative to its border box.</summary>
    public static void ContentBox(UiTree t, int e, out float cx, out float cy, out float cw, out float ch)
    {
        int b = e * 4;
        int p = t.Parent[e];
        float w = t.RectW[e], h = t.RectH[e];
        float pw = p >= 0 ? t.RectW[p] : w;
        cx = UiLayout.Snap(t.Border[b + Edge.Left]) + R(t.Padding[b + Edge.Left], pw);
        cy = UiLayout.Snap(t.Border[b + Edge.Top]) + R(t.Padding[b + Edge.Top], pw);
        cw = w - cx - UiLayout.Snap(t.Border[b + Edge.Right]) - R(t.Padding[b + Edge.Right], pw);
        ch = h - cy - UiLayout.Snap(t.Border[b + Edge.Bottom]) - R(t.Padding[b + Edge.Bottom], pw);
    }

    private static float R(Length l, float reference)
    {
        float v = UiLayout.Resolve(l, reference);
        return float.IsNaN(v) ? 0 : v;
    }

    /// <summary>Lays the element's text out as the renderer does; false without fonts.</summary>
    public static bool Layout(UiTree t, int e, out UiTextStyle st, out UiTextLayout layout, out float cx, out float cy, out float cw, out float ch)
    {
        layout = scratch ??= new UiTextLayout();
        ContentBox(t, e, out cx, out cy, out cw, out ch);
        if (t.Fonts == null)
        {
            st = default;
            layout.Count = 0;
            return false;
        }

        st = UiTextStyle.Of(t, e, t.Fonts.Get(t.FontDefinition[e], t.Font[e]));
        float fitWidth = Math.Max(0, Math.Max(cw, t.LayoutW[e] - (t.RectW[e] - cw)));
        UiText.Break(t.TextOf(e), st, st.Wrap ? fitWidth : float.PositiveInfinity, layout);
        return true;
    }

    /// <summary>Left edge of a line inside the border box, by text-align.</summary>
    public static float LineX(UiTree t, int e, float cx, float cw, float lineWidth)
    {
        int col = (int)t.TextAlign[e] % 3;
        return col == 0 ? cx : col == 1 ? cx + (cw - lineWidth) * 0.5f : cx + cw - lineWidth;
    }

    /// <summary>Top of the first line inside the border box, by text-align.</summary>
    public static float BlockY(UiTree t, int e, float cy, float ch, float blockHeight)
    {
        int row = (int)t.TextAlign[e] / 3;
        return row == 0 ? cy : row == 1 ? cy + (ch - blockHeight) * 0.5f : cy + ch - blockHeight;
    }

    /// <summary>Distance from the start of a run to the position before character <paramref name="index"/>.</summary>
    public static float RunX(ReadOnlySpan<char> text, int start, int index, in UiTextStyle st)
    {
        if (index <= start)
        {
            return 0;
        }

        return UiText.Width(text.Slice(start, index - start), st, false) + st.LetterSpacing + st.BoldSpacing;
    }

    /// <summary>Line that holds the caret position <paramref name="index"/>.</summary>
    public static int LineOf(UiTextLayout layout, int index)
    {
        for (int k = 0; k < layout.Count - 1; k++)
        {
            if (index < layout.Lines[k + 1].Start)
            {
                return k;
            }
        }

        return Math.Max(0, layout.Count - 1);
    }

    /// <summary>Caret x (border box of the element) before character <paramref name="index"/>.</summary>
    public static float CaretX(UiTree t, int e, int index)
    {
        if (!Layout(t, e, out UiTextStyle st, out UiTextLayout layout, out float cx, out _, out float cw, out _) || layout.Count == 0)
        {
            return 0;
        }

        ReadOnlySpan<char> text = t.TextOf(e);
        index = Math.Clamp(index, 0, text.Length);
        int k = LineOf(layout, index);
        UiTextLine line = layout.Lines[k];
        return LineX(t, e, cx, cw, line.Width) + RunX(text, line.Start, Math.Min(index, line.End), st);
    }

    /// <summary>Caret box (border box of the element): x, top and height of its line.</summary>
    public static void CaretRect(UiTree t, int e, int index, out float x, out float y, out float height)
    {
        x = y = height = 0;
        if (!Layout(t, e, out UiTextStyle st, out UiTextLayout layout, out float cx, out float cy, out float cw, out float ch) || layout.Count == 0)
        {
            return;
        }

        ReadOnlySpan<char> text = t.TextOf(e);
        index = Math.Clamp(index, 0, text.Length);
        int k = LineOf(layout, index);
        UiTextLine line = layout.Lines[k];
        float lh = st.LineHeight;
        x = LineX(t, e, cx, cw, line.Width) + RunX(text, line.Start, Math.Min(index, line.End), st);
        y = BlockY(t, e, cy, ch, layout.Count * lh) + k * lh;
        height = lh;
    }

    /// <summary>Width of the laid-out text plus the content box insets.</summary>
    public static float ContentWidth(UiTree t, int e)
    {
        if (!Layout(t, e, out _, out UiTextLayout layout, out float cx, out _, out float cw, out _))
        {
            return 0;
        }

        return layout.Width + cx + (t.RectW[e] - cx - cw);
    }

    /// <summary>Character boundary nearest to a point (border box coordinates of the element).</summary>
    public static int IndexAt(UiTree t, int e, float x, float y)
    {
        if (!Layout(t, e, out UiTextStyle st, out UiTextLayout layout, out float cx, out float cy, out float cw, out float ch) || layout.Count == 0)
        {
            return 0;
        }

        ReadOnlySpan<char> text = t.TextOf(e);
        float lh = st.LineHeight;
        float top = BlockY(t, e, cy, ch, layout.Count * lh);
        int k = Math.Clamp((int)MathF.Floor((y - top) / lh), 0, layout.Count - 1);
        UiTextLine line = layout.Lines[k];
        float rel = x - LineX(t, e, cx, cw, line.Width);
        int best = line.Start;
        float bestD = MathF.Abs(rel);
        for (int i = line.Start + 1; i <= line.End; i++)
        {
            float d = MathF.Abs(RunX(text, line.Start, i, st) - rel);
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }

        return best;
    }
}
