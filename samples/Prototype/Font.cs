using System;
using System.Text.Json;
using NexusStudio.AppCore.Native;

namespace NexusStudio.Prototype;

/// <summary>MTSDF font atlas made by msdf-atlas-gen (yOrigin top): glyph metrics in flat arrays.</summary>
internal static class Font
{
    private const int MaxCodepoint = 0x2200;

    private static readonly short[] Map = new short[MaxCodepoint];
    private static float[] advance = Array.Empty<float>();
    private static float[] planeL = Array.Empty<float>(), planeT = Array.Empty<float>(), planeR = Array.Empty<float>(), planeB = Array.Empty<float>();
    private static float[] u0 = Array.Empty<float>(), v0 = Array.Empty<float>(), u1 = Array.Empty<float>(), v1 = Array.Empty<float>();
    private static bool[] visible = Array.Empty<bool>();
    private static short fallback = -1;

    public static uint Texture { get; private set; }
    public static float AtlasW { get; private set; }
    public static float AtlasH { get; private set; }
    public static float PxRange { get; private set; }
    public static float Ascender { get; private set; }
    public static float LineHeight { get; private set; }

    public static unsafe bool Load(string json, string rgba)
    {
        byte[]? meta = NxUtil.LoadFile(json);
        byte[]? pixels = NxUtil.LoadFile(rgba);
        if (meta == null || pixels == null)
        {
            NxUtil.Log("prototype: font atlas not found");
            return false;
        }

        using JsonDocument doc = JsonDocument.Parse(meta);
        JsonElement atlas = doc.RootElement.GetProperty("atlas");
        AtlasW = atlas.GetProperty("width").GetSingle();
        AtlasH = atlas.GetProperty("height").GetSingle();
        PxRange = atlas.GetProperty("distanceRange").GetSingle();
        JsonElement metrics = doc.RootElement.GetProperty("metrics");
        Ascender = metrics.GetProperty("ascender").GetSingle();
        LineHeight = metrics.GetProperty("lineHeight").GetSingle();

        JsonElement glyphs = doc.RootElement.GetProperty("glyphs");
        int n = glyphs.GetArrayLength();
        advance = new float[n];
        planeL = new float[n]; planeT = new float[n]; planeR = new float[n]; planeB = new float[n];
        u0 = new float[n]; v0 = new float[n]; u1 = new float[n]; v1 = new float[n];
        visible = new bool[n];
        Array.Fill(Map, (short)-1);
        int i = 0;
        foreach (JsonElement g in glyphs.EnumerateArray())
        {
            int cp = g.GetProperty("unicode").GetInt32();
            if (cp < MaxCodepoint)
            {
                Map[cp] = (short)i;
            }

            advance[i] = g.GetProperty("advance").GetSingle();
            if (g.TryGetProperty("planeBounds", out JsonElement pb) && g.TryGetProperty("atlasBounds", out JsonElement ab))
            {
                visible[i] = true;
                planeL[i] = pb.GetProperty("left").GetSingle();
                planeT[i] = pb.GetProperty("top").GetSingle();
                planeR[i] = pb.GetProperty("right").GetSingle();
                planeB[i] = pb.GetProperty("bottom").GetSingle();
                u0[i] = ab.GetProperty("left").GetSingle() / AtlasW;
                v0[i] = ab.GetProperty("top").GetSingle() / AtlasH;
                u1[i] = ab.GetProperty("right").GetSingle() / AtlasW;
                v1[i] = ab.GetProperty("bottom").GetSingle() / AtlasH;
            }

            i++;
        }

        fallback = Map['?'];
        int w = (int)AtlasW, h = (int)AtlasH;
        if (pixels.Length < w * h * 4)
        {
            NxUtil.Log("prototype: font atlas size mismatch");
            return false;
        }

        fixed (byte* p = pixels)
        {
            Texture = Nx.TextureCreate(w, h, p);
        }

        return Texture != 0;
    }

    public static int Glyph(char c)
    {
        int g = c < MaxCodepoint ? Map[c] : -1;
        return g >= 0 ? g : fallback;
    }

    public static float Advance(int g) => g >= 0 ? advance[g] : 0;

    /// <summary>Appends the glyph quad; false for glyphs without an image (space).</summary>
    public static bool Quad(int g, float x, float baseline, float size, uint color, ref NxUiQuad q)
    {
        if (g < 0 || !visible[g])
        {
            return false;
        }

        q = default;
        q.M00 = q.M11 = 1;
        q.X = x + planeL[g] * size;
        q.Y = baseline + planeT[g] * size;
        q.W = (planeR[g] - planeL[g]) * size;
        q.H = (planeB[g] - planeT[g]) * size;
        q.U0 = u0[g];
        q.V0 = v0[g];
        q.U1 = u1[g];
        q.V1 = v1[g];
        q.Fill = color;
        q.Kind = NxQuadKind.Glyph;
        q.RangeX = PxRange / AtlasW;
        q.RangeY = PxRange / AtlasH;
        return true;
    }
}
