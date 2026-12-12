using System;

namespace NexusStudio.AppCore.Ui;

/// <summary>One laid-out line: characters [Start, End) and its width without trailing spaces.</summary>
public struct UiTextLine
{
    public int Start, End;
    public float Width;
}

/// <summary>Scratch for text layout; lines grow on demand and are reused.</summary>
public sealed class UiTextLayout
{
    public UiTextLine[] Lines = new UiTextLine[16];
    public int Count;
    public float Width;
    public float Height;

    internal void Add(int start, int end, float width)
    {
        if (Count == Lines.Length)
        {
            Array.Resize(ref Lines, Lines.Length * 2);
        }

        Lines[Count++] = new UiTextLine { Start = start, End = end, Width = width };
        Width = Math.Max(Width, width);
    }
}

/// <summary>Text metrics of one element: what layout and drawing need.</summary>
public readonly struct UiTextStyle
{
    public readonly UiFont Font;
    public readonly float Size;
    public readonly float LetterSpacing;
    public readonly float WordSpacing;
    public readonly float ParagraphSpacing;
    public readonly bool Wrap;
    /// <summary>Extra advance per character of simulated bold (0 for regular text).</summary>
    public readonly float BoldSpacing;

    /// <summary>Simulated bold widens every gap between characters by this share of the font size (as UI Toolkit's text does).</summary>
    public const float BoldAdvance = 0.07f;

    public UiTextStyle(UiFont font, float size, float letterSpacing, float wordSpacing, float paragraphSpacing, bool wrap, bool bold = false)
    {
        Font = font;
        Size = size;
        LetterSpacing = letterSpacing;
        WordSpacing = wordSpacing;
        ParagraphSpacing = paragraphSpacing;
        Wrap = wrap;
        BoldSpacing = bold ? BoldAdvance * size : 0;
    }

    public float LineHeight => Font.LineHeight * Size;

    public static UiTextStyle Of(UiTree t, int e, UiFont font) => new(font, t.FontSize[e], t.LetterSpacing[e], t.WordSpacing[e], t.ParagraphSpacing[e],
        t.WhiteSpace[e] is WhiteSpace.Normal or WhiteSpace.PreWrap, t.FontStyle[e] is FontStyle.Bold or FontStyle.BoldAndItalic);
}

/// <summary>Text layout: line breaking at spaces (a word longer than the line overflows it), measuring, ellipsis.</summary>
public static class UiText
{
    [ThreadStatic]
    private static UiTextLayout? scratch;

    /// <summary>Breaks text into lines no wider than <paramref name="maxWidth"/> (when the style wraps). '\n' always breaks.</summary>
    public static void Break(ReadOnlySpan<char> text, in UiTextStyle st, float maxWidth, UiTextLayout layout)
    {
        layout.Count = 0;
        layout.Width = 0;
        int paragraphs = 0;
        bool wrap = st.Wrap && maxWidth < float.PositiveInfinity;
        int lineStart = 0, lastBreak = -1, prev = -1;
        float x = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\n')
            {
                layout.Add(lineStart, i, Width(text.Slice(lineStart, i - lineStart), st));
                paragraphs++;
                lineStart = i + 1;
                lastBreak = -1;
                prev = -1;
                x = 0;
                continue;
            }

            if (c == '\r')
            {
                continue;
            }

            int g = st.Font.Glyph(c);
            float adv = Advance(st, g, prev, c);
            // lines break at spaces only: a word longer than the line overflows it (as in UI Toolkit)
            if (wrap && c != ' ' && lastBreak > lineStart && x + adv - st.LetterSpacing - st.BoldSpacing > maxWidth + 0.01f)
            {
                int cut = lastBreak;
                layout.Add(lineStart, cut, Width(text.Slice(lineStart, cut - lineStart), st));
                lineStart = cut;
                lastBreak = -1;
                x = Width(text.Slice(lineStart, i - lineStart), st, false);
                prev = i > lineStart ? st.Font.Glyph(text[i - 1]) : -1;
                adv = Advance(st, g, prev, c);
            }

            x += adv;
            if (c == ' ')
            {
                lastBreak = i + 1;
            }

            prev = g;
        }

        layout.Add(lineStart, text.Length, Width(text.Slice(lineStart), st));
        layout.Height = layout.Count * st.LineHeight + paragraphs * st.ParagraphSpacing;
    }

    private static float Advance(in UiTextStyle st, int g, int prev, char c)
    {
        float a = g >= 0 ? st.Font.Advance[g] * st.Size : 0;
        a += st.LetterSpacing + st.BoldSpacing;
        if (c == ' ')
        {
            a += st.WordSpacing;
        }

        if (prev >= 0 && st.Font.HasKerning)
        {
            a += st.Font.Kerning(prev, g) * st.Size;
        }

        return a;
    }

    /// <summary>Width of a run; trailing spaces are not counted unless <paramref name="trim"/> is false.</summary>
    public static float Width(ReadOnlySpan<char> run, in UiTextStyle st, bool trim = true)
    {
        if (trim)
        {
            run = run.TrimEnd(' ');
        }

        float w = 0;
        int prev = -1;
        foreach (char c in run)
        {
            if (c == '\r')
            {
                continue;
            }

            int g = st.Font.Glyph(c);
            w += Advance(st, g, prev, c);
            prev = g;
        }

        // the last glyph's letter spacing (and bold spacing: it widens the gaps between characters) is not part of the width
        return run.Length > 0 ? w - st.LetterSpacing - st.BoldSpacing : 0;
    }

    /// <summary>Width of the ellipsis that replaces cut text.</summary>
    public static float EllipsisWidth(in UiTextStyle st) =>
        st.Font.Ellipsis >= 0 ? st.Font.Advance[st.Font.Ellipsis] * st.Size : st.Font.Dot >= 0 ? 3 * st.Font.Advance[st.Font.Dot] * st.Size : 0;

    /// <summary>Longest prefix end of [start, end) that fits <paramref name="width"/> together with an ellipsis.</summary>
    public static int FitWithEllipsis(ReadOnlySpan<char> text, int start, int end, in UiTextStyle st, float width)
    {
        float room = width - EllipsisWidth(st);
        float x = 0;
        int prev = -1;
        for (int i = start; i < end; i++)
        {
            int g = st.Font.Glyph(text[i]);
            float adv = Advance(st, g, prev, text[i]);
            if (x + adv - st.LetterSpacing - st.BoldSpacing > room + 0.01f)
            {
                return i;
            }

            x += adv;
            prev = g;
        }

        return end;
    }

    private static bool InTextInput(UiTree t, int e)
    {
        int owner = t.ControlOwner[e];
        return owner >= 0 && t.Control[owner] == UiControl.TextField;
    }

    /// <summary>Measure function for text elements: plug into <see cref="UiTree.Measure"/>.</summary>
    public static void Measure(UiTree t, int e, float width, MeasureMode widthMode, float height, MeasureMode heightMode, out float measuredWidth,
        out float measuredHeight)
    {
        UiFontSet? fonts = t.Fonts;
        if (fonts == null)
        {
            measuredWidth = widthMode == MeasureMode.Exactly ? width : 0;
            measuredHeight = heightMode == MeasureMode.Exactly ? height : 0;
            return;
        }

        UiTextStyle st = UiTextStyle.Of(t, e, fonts.Get(t.FontDefinition[e], t.Font[e]));
        UiTextLayout layout = scratch ??= new UiTextLayout();
        float max = widthMode == MeasureMode.Undefined || float.IsNaN(width) ? float.PositiveInfinity : width;
        ReadOnlySpan<char> text = t.TextOf(e);
        Break(text, st, max, layout);
        float w = UiLayout.Ceil(layout.Width), h = UiLayout.Ceil(layout.Height);
        if (text.Length == 0 && !InTextInput(t, e))
        {
            w = h = 0; // an empty label takes no room (UI Toolkit); a text input keeps its line
        }

        measuredWidth = widthMode switch
        {
            MeasureMode.Exactly => width,
            MeasureMode.AtMost => Math.Min(w, width),
            _ => w,
        };
        measuredHeight = heightMode switch
        {
            MeasureMode.Exactly => height,
            MeasureMode.AtMost => Math.Min(h, height),
            _ => h,
        };
    }
}
