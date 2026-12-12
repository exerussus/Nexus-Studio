using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace NexusStudio.UiTool;

/// <summary>
/// Reads pair kerning from a TrueType/OpenType font: the GPOS 'kern' feature (pair adjustment lookups, also wrapped in
/// extension lookups) and the legacy 'kern' table, and writes it into an msdf-atlas-gen JSON as its "kerning" array.
/// msdf-atlas-gen reads only the legacy table, while most current fonts (Noto among them) keep kerning in GPOS only.
/// Values are in em, the unit of the atlas JSON. Only pairs of characters present in the atlas are written.
/// </summary>
internal static class FontKerning
{
    private sealed class Font
    {
        public required byte[] Data;
        public required Dictionary<string, int> Tables;
        public int UnitsPerEm;
    }

    public static int Run(string fontPath, string jsonPath)
    {
        if (!File.Exists(fontPath) || !File.Exists(jsonPath))
        {
            Console.Error.WriteLine("not found: " + (File.Exists(fontPath) ? jsonPath : fontPath));
            return 2;
        }

        Font font;
        try
        {
            font = Open(File.ReadAllBytes(fontPath));
        }
        catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            Console.Error.WriteLine("bad font: " + e.Message);
            return 1;
        }

        byte[] json = File.ReadAllBytes(jsonPath);
        var unicodes = new List<int>();
        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            foreach (JsonElement g in doc.RootElement.GetProperty("glyphs").EnumerateArray())
            {
                unicodes.Add(g.GetProperty("unicode").GetInt32());
            }
        }

        // glyph id -> characters of the atlas that map to it
        Dictionary<int, int> cmap = ReadCmap(font);
        var byGlyph = new Dictionary<int, List<int>>();
        foreach (int u in unicodes)
        {
            if (cmap.TryGetValue(u, out int gid) && gid != 0)
            {
                if (!byGlyph.TryGetValue(gid, out List<int>? list))
                {
                    byGlyph[gid] = list = new List<int>();
                }

                list.Add(u);
            }
        }

        // pair of glyph ids -> adjustment in font units
        var pairs = new Dictionary<long, int>();
        int legacy = ReadLegacyKern(font, byGlyph, pairs);
        int gpos = ReadGpos(font, byGlyph, pairs);

        var outPairs = new List<(int A, int B, float V)>();
        foreach ((long key, int v) in pairs)
        {
            if (v == 0)
            {
                continue;
            }

            foreach (int ua in byGlyph[(int)(key >> 32)])
            {
                foreach (int ub in byGlyph[(int)(uint)key])
                {
                    outPairs.Add((ua, ub, v / (float)font.UnitsPerEm));
                }
            }
        }

        outPairs.Sort((x, y) => x.A != y.A ? x.A.CompareTo(y.A) : x.B.CompareTo(y.B));
        Write(json, jsonPath, outPairs);
        Console.WriteLine($"kerning: {outPairs.Count} pairs ({gpos} from GPOS, {legacy} from the kern table) -> {jsonPath}");
        if (secondValues > 0)
        {
            Console.WriteLine($"note: {secondValues} pair subtables also adjust the second glyph; only the first glyph's advance is used");
        }
        return 0;
    }

    private static void Write(byte[] json, string path, List<(int A, int B, float V)> pairs)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            foreach (JsonProperty p in doc.RootElement.EnumerateObject())
            {
                if (p.NameEquals("kerning"))
                {
                    continue;
                }

                p.WriteTo(w);
            }

            w.WriteStartArray("kerning");
            foreach ((int a, int b, float v) in pairs)
            {
                w.WriteStartObject();
                w.WriteNumber("unicode1", a);
                w.WriteNumber("unicode2", b);
                w.WriteNumber("advance", MathF.Round(v, 6));
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        File.WriteAllBytes(path, ms.ToArray());
    }

    // ---- font tables --------------------------------------------------------------------------------------------------

    private static ushort U16(byte[] d, int o) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(o, 2));
    private static short S16(byte[] d, int o) => BinaryPrimitives.ReadInt16BigEndian(d.AsSpan(o, 2));
    private static uint U32(byte[] d, int o) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(o, 4));

    private static Font Open(byte[] d)
    {
        uint tag = U32(d, 0);
        if (tag == 0x74746366) // 'ttcf': first font of a collection
        {
            return Open(d, (int)U32(d, 12));
        }

        return Open(d, 0);
    }

    private static Font Open(byte[] d, int start)
    {
        uint version = U32(d, start);
        if (version != 0x00010000 && version != 0x4F54544F && version != 0x74727565)
        {
            throw new InvalidDataException("not a TrueType/OpenType font");
        }

        int n = U16(d, start + 4);
        var tables = new Dictionary<string, int>();
        for (int i = 0; i < n; i++)
        {
            int rec = start + 12 + i * 16;
            string name = System.Text.Encoding.ASCII.GetString(d, rec, 4);
            tables[name] = (int)U32(d, rec + 8);
        }

        if (!tables.TryGetValue("head", out int head) || !tables.ContainsKey("cmap"))
        {
            throw new InvalidDataException("no head or cmap table");
        }

        return new Font { Data = d, Tables = tables, UnitsPerEm = U16(d, head + 18) };
    }

    private static Dictionary<int, int> ReadCmap(Font f)
    {
        byte[] d = f.Data;
        int cmap = f.Tables["cmap"];
        int n = U16(d, cmap + 2);
        int best = -1, bestScore = -1;
        for (int i = 0; i < n; i++)
        {
            int rec = cmap + 4 + i * 8;
            int platform = U16(d, rec), encoding = U16(d, rec + 2);
            int sub = cmap + (int)U32(d, rec + 4);
            int format = U16(d, sub);
            bool unicode = platform == 0 || (platform == 3 && (encoding == 1 || encoding == 10));
            int score = !unicode ? -1 : format == 12 ? 2 : format == 4 ? 1 : -1;
            if (score > bestScore)
            {
                best = sub;
                bestScore = score;
            }
        }

        var map = new Dictionary<int, int>();
        if (best < 0)
        {
            return map;
        }

        if (U16(d, best) == 12)
        {
            int groups = (int)U32(d, best + 12);
            for (int i = 0; i < groups; i++)
            {
                int g = best + 16 + i * 12;
                uint first = U32(d, g), last = U32(d, g + 4), gid = U32(d, g + 8);
                for (uint c = first; c <= last && c <= 0x10FFFF; c++)
                {
                    map[(int)c] = (int)(gid + c - first);
                }
            }

            return map;
        }

        int segX2 = U16(d, best + 6);
        int ends = best + 14, starts = ends + segX2 + 2, deltas = starts + segX2, offsets = deltas + segX2;
        for (int s = 0; s < segX2 / 2; s++)
        {
            int end = U16(d, ends + s * 2), begin = U16(d, starts + s * 2);
            int delta = S16(d, deltas + s * 2), ro = U16(d, offsets + s * 2);
            for (int c = begin; c <= end && c != 0xFFFF; c++)
            {
                int gid;
                if (ro == 0)
                {
                    gid = (c + delta) & 0xFFFF;
                }
                else
                {
                    int at = offsets + s * 2 + ro + (c - begin) * 2;
                    gid = U16(d, at);
                    if (gid != 0)
                    {
                        gid = (gid + delta) & 0xFFFF;
                    }
                }

                map[c] = gid;
            }
        }

        return map;
    }

    private static int ReadLegacyKern(Font f, Dictionary<int, List<int>> glyphs, Dictionary<long, int> pairs)
    {
        if (!f.Tables.TryGetValue("kern", out int kern))
        {
            return 0;
        }

        byte[] d = f.Data;
        if (U16(d, kern) != 0) // only the Microsoft (version 0) layout
        {
            return 0;
        }

        int count = 0, n = U16(d, kern + 2), sub = kern + 4;
        for (int t = 0; t < n; t++)
        {
            int length = U16(d, sub + 2), coverage = U16(d, sub + 4);
            bool horizontal = (coverage & 1) != 0, minimum = (coverage & 2) != 0, cross = (coverage & 4) != 0;
            if ((coverage >> 8) == 0 && horizontal && !minimum && !cross)
            {
                int np = U16(d, sub + 6);
                for (int i = 0; i < np; i++)
                {
                    int p = sub + 14 + i * 6;
                    int a = U16(d, p), b = U16(d, p + 2);
                    if (glyphs.ContainsKey(a) && glyphs.ContainsKey(b))
                    {
                        pairs[((long)a << 32) | (uint)b] = S16(d, p + 4);
                        count++;
                    }
                }
            }

            sub += length;
        }

        return count;
    }

    // ---- GPOS ---------------------------------------------------------------------------------------------------------

    private static int ReadGpos(Font f, Dictionary<int, List<int>> glyphs, Dictionary<long, int> pairs)
    {
        if (!f.Tables.TryGetValue("GPOS", out int gpos))
        {
            return 0;
        }

        byte[] d = f.Data;
        int features = gpos + U16(d, gpos + 6), lookups = gpos + U16(d, gpos + 8);

        // every lookup of every 'kern' feature (all scripts and languages: Latin, Cyrillic and Greek share them in practice)
        var kernLookups = new SortedSet<int>();
        int nf = U16(d, features);
        for (int i = 0; i < nf; i++)
        {
            int rec = features + 2 + i * 6;
            if (System.Text.Encoding.ASCII.GetString(d, rec, 4) != "kern")
            {
                continue;
            }

            int feature = features + U16(d, rec + 4);
            int nl = U16(d, feature + 2);
            for (int j = 0; j < nl; j++)
            {
                kernLookups.Add(U16(d, feature + 4 + j * 2));
            }
        }

        // GPOS pair values of one lookup apply once; separate lookups add up
        var found = new Dictionary<long, int>();
        var ids = new List<int>(glyphs.Keys);
        ids.Sort();
        foreach (int li in kernLookups)
        {
            var lookupPairs = new Dictionary<long, int>();
            int lookup = lookups + U16(d, lookups + 2 + li * 2);
            int type = U16(d, lookup), ns = U16(d, lookup + 4);
            for (int s = 0; s < ns; s++)
            {
                int sub = lookup + U16(d, lookup + 6 + s * 2);
                int subType = type;
                if (type == 9) // extension
                {
                    subType = U16(d, sub + 2);
                    sub += (int)U32(d, sub + 4);
                }

                if (subType == 2)
                {
                    PairSubtable(d, sub, ids, glyphs, lookupPairs);
                }
            }

            foreach ((long key, int v) in lookupPairs)
            {
                found[key] = found.GetValueOrDefault(key) + v;
            }
        }

        foreach ((long key, int v) in found)
        {
            pairs[key] = v; // GPOS wins over the legacy table where both have a pair
        }

        return found.Count;
    }

    private static int ValueSize(int format)
    {
        int n = 0;
        for (int b = 0; b < 8; b++)
        {
            n += (format >> b) & 1;
        }

        return n * 2;
    }

    /// <summary>Pair subtables whose second value record is not empty (its adjustments are not written).</summary>
    private static int secondValues;

    /// <summary>Horizontal advance adjustment of the first glyph's value record.</summary>
    private static int XAdvance(byte[] d, int at, int format)
    {
        int v = 0, o = at;
        if ((format & 1) != 0)
        {
            o += 2; // x placement of the first glyph moves only that glyph: ignored
        }

        if ((format & 2) != 0)
        {
            o += 2;
        }

        if ((format & 4) != 0)
        {
            v += S16(d, o);
        }

        return v;
    }

    private static void PairSubtable(byte[] d, int sub, List<int> ids, Dictionary<int, List<int>> glyphs, Dictionary<long, int> pairs)
    {
        int format = U16(d, sub), coverage = sub + U16(d, sub + 2);
        int vf1 = U16(d, sub + 4), vf2 = U16(d, sub + 6);
        int s1 = ValueSize(vf1), s2 = ValueSize(vf2);
        if (vf2 != 0)
        {
            secondValues++;
        }

        foreach (int a in ids)
        {
            int ci = CoverageIndex(d, coverage, a);
            if (ci < 0)
            {
                continue;
            }

            if (format == 1)
            {
                int set = sub + U16(d, sub + 10 + ci * 2);
                int n = U16(d, set), rec = 2 + s1 + s2;
                for (int i = 0; i < n; i++)
                {
                    int r = set + 2 + i * rec;
                    int b = U16(d, r);
                    if (!glyphs.ContainsKey(b))
                    {
                        continue;
                    }

                    // the first subtable that covers the pair decides it
                    pairs.TryAdd(((long)a << 32) | (uint)b, XAdvance(d, r + 2, vf1));
                }
            }
            else if (format == 2)
            {
                int cd1 = sub + U16(d, sub + 8), cd2 = sub + U16(d, sub + 10);
                int c2count = U16(d, sub + 14);
                int c1 = ClassOf(d, cd1, a);
                int row = sub + 16 + c1 * c2count * (s1 + s2);
                foreach (int b in ids)
                {
                    int c2 = ClassOf(d, cd2, b);
                    if (c2 >= c2count)
                    {
                        continue;
                    }

                    int r = row + c2 * (s1 + s2);
                    pairs.TryAdd(((long)a << 32) | (uint)b, XAdvance(d, r, vf1));
                }
            }
        }
    }

    private static int CoverageIndex(byte[] d, int cov, int g)
    {
        int format = U16(d, cov), n = U16(d, cov + 2);
        if (format == 1)
        {
            int lo = 0, hi = n - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1, v = U16(d, cov + 4 + mid * 2);
                if (v == g)
                {
                    return mid;
                }

                if (v < g)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            return -1;
        }

        for (int i = 0; i < n; i++)
        {
            int r = cov + 4 + i * 6;
            int start = U16(d, r), end = U16(d, r + 2);
            if (g >= start && g <= end)
            {
                return U16(d, r + 4) + g - start;
            }
        }

        return -1;
    }

    private static int ClassOf(byte[] d, int cd, int g)
    {
        int format = U16(d, cd);
        if (format == 1)
        {
            int start = U16(d, cd + 2), n = U16(d, cd + 4);
            return g >= start && g < start + n ? U16(d, cd + 6 + (g - start) * 2) : 0;
        }

        int ranges = U16(d, cd + 2);
        for (int i = 0; i < ranges; i++)
        {
            int r = cd + 4 + i * 6;
            if (g >= U16(d, r) && g <= U16(d, r + 2))
            {
                return U16(d, r + 4);
            }
        }

        return 0;
    }
}
