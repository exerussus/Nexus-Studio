using System;
using NexusStudio.AppCore.Native;

namespace NexusStudio.Prototype;

/// <summary>Per-frame UI batch: a flat array of quads, rebuilt every frame without allocations.</summary>
internal static class Ui
{
    public const int MaxQuads = 8192;
    public static readonly NxQuad[] Quads = new NxQuad[MaxQuads];
    public static int Count;

    public static void Begin() => Count = 0;

    public static uint Rgba(byte r, byte g, byte b, byte a = 255) => r | ((uint)g << 8) | ((uint)b << 16) | ((uint)a << 24);

    public static void Rect(float x, float y, float w, float h, uint color, float radius = 0)
    {
        if (Count >= MaxQuads)
        {
            return;
        }

        ref NxQuad q = ref Quads[Count++];
        q.X = x;
        q.Y = y;
        q.W = w;
        q.H = h;
        q.U0 = q.V0 = q.U1 = q.V1 = 0;
        q.Color = color;
        q.Radius = radius;
        q.Kind = 0;
        q.PxRange = 0;
    }

    /// <summary>Draws text on a baseline; returns the x after the last glyph.</summary>
    public static float Text(ReadOnlySpan<char> s, float x, float baseline, float size, uint color)
    {
        foreach (char c in s)
        {
            int g = Font.Glyph(c);
            if (Count < MaxQuads && Font.Quad(g, x, baseline, size, color, ref Quads[Count]))
            {
                Count++;
            }

            x += Font.Advance(g) * size;
        }

        return x;
    }

    public static float Measure(ReadOnlySpan<char> s, float size)
    {
        float w = 0;
        foreach (char c in s)
        {
            w += Font.Advance(Font.Glyph(c)) * size;
        }

        return w;
    }

    /// <summary>Text wrapped at word boundaries within maxWidth; returns the baseline of the last line.</summary>
    public static float TextWrapped(ReadOnlySpan<char> s, float x, float baseline, float maxWidth, float size, float lineHeight, uint color)
    {
        float space = Measure(" ", size);
        float cx = 0;
        while (!s.IsEmpty)
        {
            int cut = s.IndexOf(' ');
            ReadOnlySpan<char> word = cut < 0 ? s : s[..cut];
            s = cut < 0 ? ReadOnlySpan<char>.Empty : s[(cut + 1)..];
            float w = Measure(word, size);
            if (cx > 0 && cx + space + w > maxWidth)
            {
                baseline += lineHeight;
                cx = 0;
            }
            else if (cx > 0)
            {
                cx += space;
            }

            Text(word, x + cx, baseline, size, color);
            cx += w;
        }

        return baseline;
    }

    /// <summary>The size at which the text fits maxWidth, but not larger than size.</summary>
    public static float Fit(ReadOnlySpan<char> s, float size, float maxWidth)
    {
        float w = Measure(s, size);
        return w > maxWidth && w > 0 ? size * maxWidth / w : size;
    }

    /// <summary>Baseline that centers a line of text vertically in a box.</summary>
    public static float CenterBaseline(float top, float height, float size) => top + height * 0.5f + size * 0.35f;

    public static bool Inside(float px, float py, float x, float y, float w, float h) => px >= x && py >= y && px < x + w && py < y + h;
}
