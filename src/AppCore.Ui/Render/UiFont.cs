using System;
using System.Collections.Generic;
using System.Text.Json;

namespace NexusStudio.AppCore.Ui;

/// <summary>
/// A multi-channel signed distance field font: glyph metrics in em units (flat arrays) and the atlas
/// texture handle. Loaded from the JSON of msdf-atlas-gen. Positions are y-down from the baseline.
/// </summary>
public sealed class UiFont
{
    private const int FastRange = 0x500;

    private readonly short[] fast = new short[FastRange];
    private readonly Dictionary<int, short> slow = new();
    // pair kerning: open addressing over (first << 16 | second), linear probing, -1 = empty slot
    private int[] kernKeys = Array.Empty<int>();
    private float[] kernValues = Array.Empty<float>();
    private int kernMask;
    private int kernShift;
    private int kernCount;

    public float[] Advance = Array.Empty<float>();
    public float[] PlaneLeft = Array.Empty<float>(), PlaneTop = Array.Empty<float>(), PlaneRight = Array.Empty<float>(), PlaneBottom = Array.Empty<float>();
    public float[] U0 = Array.Empty<float>(), V0 = Array.Empty<float>(), U1 = Array.Empty<float>(), V1 = Array.Empty<float>();
    public bool[] Visible = Array.Empty<bool>();

    public string Name { get; }
    /// <summary>Texture handle of the atlas, set by the host after uploading it.</summary>
    public uint Texture { get; set; }
    public float AtlasWidth { get; private set; }
    public float AtlasHeight { get; private set; }
    /// <summary>Distance range of the atlas in atlas pixels.</summary>
    public float DistanceRange { get; private set; }
    /// <summary>Height above the baseline, em.</summary>
    public float Ascent { get; private set; }
    /// <summary>Depth below the baseline, em.</summary>
    public float Descent { get; private set; }
    public float LineHeight { get; private set; }
    public int Fallback { get; private set; } = -1;
    public int Ellipsis { get; private set; } = -1;
    public int Dot { get; private set; } = -1;
    public bool HasKerning => kernCount > 0;

    public UiFont(string name)
    {
        Name = name;
        Array.Fill(fast, (short)-1);
    }

    /// <summary>Reads msdf-atlas-gen JSON (any yOrigin). The atlas pixels are uploaded by the host.</summary>
    public static UiFont FromMsdfJson(string name, ReadOnlySpan<byte> json)
    {
        var f = new UiFont(name);
        using JsonDocument doc = JsonDocument.Parse(json.ToArray());
        JsonElement atlas = doc.RootElement.GetProperty("atlas");
        f.AtlasWidth = atlas.GetProperty("width").GetSingle();
        f.AtlasHeight = atlas.GetProperty("height").GetSingle();
        f.DistanceRange = atlas.GetProperty("distanceRange").GetSingle();
        bool yTop = atlas.TryGetProperty("yOrigin", out JsonElement yo) && yo.GetString() == "top";

        JsonElement m = doc.RootElement.GetProperty("metrics");
        float asc = m.GetProperty("ascender").GetSingle();
        float desc = m.GetProperty("descender").GetSingle();
        // y-up files have ascender > 0 and descender < 0; y-down ones the opposite
        f.Ascent = Math.Abs(asc);
        f.Descent = Math.Abs(desc);
        f.LineHeight = m.GetProperty("lineHeight").GetSingle();

        JsonElement glyphs = doc.RootElement.GetProperty("glyphs");
        int n = glyphs.GetArrayLength();
        f.Advance = new float[n];
        f.PlaneLeft = new float[n];
        f.PlaneTop = new float[n];
        f.PlaneRight = new float[n];
        f.PlaneBottom = new float[n];
        f.U0 = new float[n];
        f.V0 = new float[n];
        f.U1 = new float[n];
        f.V1 = new float[n];
        f.Visible = new bool[n];
        int i = 0;
        foreach (JsonElement g in glyphs.EnumerateArray())
        {
            int cp = g.GetProperty("unicode").GetInt32();
            f.Map(cp, i);
            f.Advance[i] = g.GetProperty("advance").GetSingle();
            if (g.TryGetProperty("planeBounds", out JsonElement pb) && g.TryGetProperty("atlasBounds", out JsonElement ab))
            {
                f.Visible[i] = true;
                float top = pb.GetProperty("top").GetSingle(), bottom = pb.GetProperty("bottom").GetSingle();
                float aTop = ab.GetProperty("top").GetSingle(), aBottom = ab.GetProperty("bottom").GetSingle();
                f.PlaneLeft[i] = pb.GetProperty("left").GetSingle();
                f.PlaneRight[i] = pb.GetProperty("right").GetSingle();
                f.PlaneTop[i] = yTop ? top : -top;
                f.PlaneBottom[i] = yTop ? bottom : -bottom;
                f.U0[i] = ab.GetProperty("left").GetSingle() / f.AtlasWidth;
                f.U1[i] = ab.GetProperty("right").GetSingle() / f.AtlasWidth;
                // atlas rows: y-down files count from the top, y-up ones from the bottom
                f.V0[i] = yTop ? aTop / f.AtlasHeight : 1 - aTop / f.AtlasHeight;
                f.V1[i] = yTop ? aBottom / f.AtlasHeight : 1 - aBottom / f.AtlasHeight;
            }

            i++;
        }

        if (doc.RootElement.TryGetProperty("kerning", out JsonElement kern) && kern.ValueKind == JsonValueKind.Array)
        {
            var pairs = new List<(int Key, float Value)>(kern.GetArrayLength());
            foreach (JsonElement k in kern.EnumerateArray())
            {
                int a = f.Find(k.GetProperty("unicode1").GetInt32());
                int b = f.Find(k.GetProperty("unicode2").GetInt32());
                float v = k.GetProperty("advance").GetSingle();
                if (a >= 0 && b >= 0 && a < 0x8000 && b < 0x10000 && v != 0)
                {
                    pairs.Add(((a << 16) | b, v));
                }
            }

            f.SetKerning(pairs);
        }

        f.Fallback = f.Find('?');
        f.Ellipsis = f.Find('…');
        f.Dot = f.Find('.');
        return f;
    }

    /// <summary>A font built in code (tests, procedural fonts).</summary>
    public static UiFont Create(string name, float ascent, float descent, float lineHeight, int glyphCapacity)
    {
        var f = new UiFont(name) { Ascent = ascent, Descent = descent, LineHeight = lineHeight, AtlasWidth = 1, AtlasHeight = 1, DistanceRange = 1 };
        f.Advance = new float[glyphCapacity];
        f.PlaneLeft = new float[glyphCapacity];
        f.PlaneTop = new float[glyphCapacity];
        f.PlaneRight = new float[glyphCapacity];
        f.PlaneBottom = new float[glyphCapacity];
        f.U0 = new float[glyphCapacity];
        f.V0 = new float[glyphCapacity];
        f.U1 = new float[glyphCapacity];
        f.V1 = new float[glyphCapacity];
        f.Visible = new bool[glyphCapacity];
        return f;
    }

    /// <summary>Defines glyph <paramref name="index"/> for a code point (fonts built in code).</summary>
    public void SetGlyph(int index, int codepoint, float advance, bool visible)
    {
        Map(codepoint, index);
        Advance[index] = advance;
        Visible[index] = visible;
        if (visible)
        {
            PlaneTop[index] = -Ascent;
            PlaneBottom[index] = Descent;
            PlaneRight[index] = advance;
        }

        Fallback = Find('?');
        Ellipsis = Find('…');
        Dot = Find('.');
    }

    private void Map(int cp, int glyph)
    {
        if (cp >= 0 && cp < FastRange)
        {
            fast[cp] = (short)glyph;
        }
        else
        {
            slow[cp] = (short)glyph;
        }
    }

    /// <summary>Glyph index of a code point, or -1.</summary>
    public int Find(int cp) => cp >= 0 && cp < FastRange ? fast[cp] : slow.TryGetValue(cp, out short g) ? g : -1;

    /// <summary>Glyph index, or the fallback glyph.</summary>
    public int Glyph(int cp)
    {
        int g = Find(cp);
        return g >= 0 ? g : Fallback;
    }

    /// <summary>Pair kerning in em between glyph indices a and b (0 when none).</summary>
    public float Kerning(int a, int b)
    {
        if (kernCount == 0 || (uint)a >= 0x8000 || (uint)b >= 0x10000)
        {
            return 0;
        }

        int key = (a << 16) | b;
        int[] keys = kernKeys;
        for (int i = (int)(((uint)key * 0x9E3779B1u) >> kernShift); ; i = (i + 1) & kernMask)
        {
            int k = keys[i];
            if (k == key)
            {
                return kernValues[i];
            }

            if (k < 0)
            {
                return 0;
            }
        }
    }

    private void SetKerning(List<(int Key, float Value)> pairs)
    {
        int size = 16;
        while (size < pairs.Count * 2)
        {
            size <<= 1;
        }

        kernKeys = new int[size];
        kernValues = new float[size];
        Array.Fill(kernKeys, -1);
        kernMask = size - 1;
        kernShift = 32 - System.Numerics.BitOperations.Log2((uint)size);
        kernCount = 0;
        foreach ((int key, float value) in pairs)
        {
            int i = (int)(((uint)key * 0x9E3779B1u) >> kernShift);
            while (kernKeys[i] >= 0 && kernKeys[i] != key)
            {
                i = (i + 1) & kernMask;
            }

            if (kernKeys[i] < 0)
            {
                kernCount++;
            }

            kernKeys[i] = key;
            kernValues[i] = value;
        }
    }
}

/// <summary>The fonts a tree uses: by -unity-font-definition / -unity-font name, with a default.</summary>
public sealed class UiFontSet
{
    private readonly Dictionary<int, UiFont> byName = new();

    public UiFont Default { get; set; }

    public UiFontSet(UiFont defaultFont)
    {
        Default = defaultFont;
    }

    /// <summary>Registers a font under the path or name a style uses (as in -unity-font-definition: url("...")).</summary>
    public void Add(string name, UiFont font)
    {
        byName[UiNames.Intern(name)] = font;
        byName[UiNames.Intern(UiPaths.Normalize(name))] = font;
        byName[UiNames.Intern("/" + UiPaths.Normalize(name))] = font;
    }

    public UiFont Get(int fontDefinition, int font)
    {
        if (fontDefinition != 0 && byName.TryGetValue(fontDefinition, out UiFont? a))
        {
            return a;
        }

        if (font != 0 && byName.TryGetValue(font, out UiFont? b))
        {
            return b;
        }

        return Default;
    }
}
