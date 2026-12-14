using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NexusStudio.AppCore.Views;

namespace NexusStudio.UiTool;

/// <summary>
/// The texture import step of the build (Unity's Texture Import Settings): every image the app ships is resized to its
/// rule's Max Size, given mipmaps if asked, premultiplied by alpha for the app's colour space and compressed to the
/// platform's GPU format — BC1 / BC3 / BC7 on Windows, ASTC on Android and iOS — into the texture container the runtime
/// loads (nx_core.h, "NXTX"). Rules live in the project (Assets/App/textures.json): a default and rules by path mask,
/// later rules over earlier ones, per-platform overrides inside a rule. Results are cached by content and settings.
///   nexus-ui textures &lt;project&gt; &lt;list.txt&gt; &lt;out-dir&gt; --platform windows|android|ios|linux|web --lib &lt;nx_texenc&gt;
///                    [--rules file] [--report file]
/// list.txt: one project path per line (the images the app ships); each comes out as out-dir/&lt;the same path&gt;.
/// </summary>
internal static unsafe class Textures
{
    public const string DefaultRules = "Assets/App/textures.json";

    // container formats (nx_core.h NX_TEXFMT_*, nx_texenc.h NX_TE_*)
    private const int Rgba8 = 1, Bc1 = 2, Bc3 = 3, Bc7 = 4, Astc4 = 16, Astc5 = 17, Astc6 = 18, Astc8 = 19;
    private const int FlagPremultiplied = 1, FlagPremultipliedLinear = 2, FlagColor = 4, FlagAlpha = 8;
    private const int FilterMitchell = 0, FilterBilinear = 1, FilterBox = 2, FilterKaiser = 3;

    /// <summary> One image's settings after every rule that matches it. </summary>
    internal sealed class Settings
    {
        public bool Import = true;
        public int MaxSize = 2048;
        public string Resize = "mitchell";
        public string Compression = "normal";
        public string Format = "auto";
        public string Quality = "normal";
        public bool Mipmaps;
        public string MipFilter = "box";
        public bool AlphaIsTransparency = true;
        public bool Srgb = true;

        public Settings Clone() => (Settings)MemberwiseClone();

        public string Key() => string.Join("|", Import, MaxSize, Resize, Compression, Format, Quality, Mipmaps, MipFilter,
            AlphaIsTransparency, Srgb);
    }

    internal sealed class Rule
    {
        public string Path = "**";
        public Regex? Mask;
        public JsonElement Body;
    }

    internal sealed class RuleSet
    {
        public readonly List<Rule> Rules = new();
        public JsonElement? Default;

        /// <summary> The settings of a project path on a platform (the rules were checked when parsed). </summary>
        public Settings For(string path, string platform)
        {
            var s = new Settings();
            if (Default is JsonElement d)
            {
                Apply(s, d, platform, "default", null);
            }

            foreach (Rule r in Rules)
            {
                if (r.Mask!.IsMatch(path))
                {
                    Apply(s, r.Body, platform, r.Path, null);
                }
            }

            return s;
        }
    }

    private static readonly string[] Platforms = { "windows", "android", "ios", "linux", "web" };

    public static int Run(string project, string list, string outDir, string[] options)
    {
        string? platform = AppContent.Option(options, "--platform");
        string? lib = AppContent.Option(options, "--lib");
        string rulesPath = AppContent.Option(options, "--rules") ?? Path.Combine(project, DefaultRules);
        string report = AppContent.Option(options, "--report") ?? Path.Combine(outDir, "textures-report.txt");
        if (platform == null || Array.IndexOf(Platforms, platform) < 0 || lib == null)
        {
            Console.Error.WriteLine("textures: --platform (" + string.Join(", ", Platforms) + ") and --lib are required");
            return 2;
        }

        var problems = new List<string>();
        RuleSet rules = File.Exists(rulesPath) ? ParseRules(File.ReadAllText(rulesPath), rulesPath, problems) : new RuleSet();
        bool linear = ColorSpaceIsLinear(project);
        if (problems.Count > 0)
        {
            foreach (string p in problems)
            {
                Console.Error.WriteLine(p);
            }

            return 1;
        }

        if (!TexEnc.Load(lib))
        {
            Console.Error.WriteLine(lib + ": the texture import library is not built (native/texenc: cmake --workflow --preset texenc-win-x64)");
            return 1;
        }

        Directory.CreateDirectory(outDir);
        var rows = new List<ReportRow>();
        int made = 0, cached = 0, failed = 0;
        foreach (string raw in File.ReadAllLines(list))
        {
            string path = raw.Trim();
            if (path.Length == 0)
            {
                continue;
            }

            Settings s = rules.For(path, platform);
            string source = Path.Combine(project, path);
            string output = Path.Combine(outDir, path);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(source);
            }
            catch (IOException e)
            {
                Console.Error.WriteLine(path + ": " + e.Message);
                failed++;
                continue;
            }

            string key = CacheKey(bytes, s, platform, linear);
            string keyFile = output + ".nxkey";
            if (File.Exists(output) && File.Exists(keyFile) && File.ReadAllText(keyFile) == key)
            {
                rows.Add(ReportRow.FromContainer(path, bytes.Length, output));
                cached++;
                continue;
            }

            ReportRow? row = Import(path, bytes, s, platform, linear, output, problems);
            if (row == null)
            {
                failed++;
                continue;
            }

            File.WriteAllText(keyFile, key);
            rows.Add(row);
            made++;
        }

        foreach (string p in problems)
        {
            Console.Error.WriteLine(p);
        }

        WriteReport(report, rows, platform);
        long src = 0, disk = 0, gpu = 0;
        foreach (ReportRow r in rows)
        {
            src += r.SourceBytes;
            disk += r.DiskBytes;
            gpu += r.GpuBytes;
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"textures ({platform}): {rows.Count} images, {Mb(src)} → {Mb(disk)} on disk, {Mb(gpu)} video memory; {made} imported, {cached} cached{(failed > 0 ? ", " + failed + " failed" : "")}"));
        return failed > 0 || problems.Count > 0 ? 1 : 0;
    }

    private static string Mb(long bytes) => (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";

    private static bool ColorSpaceIsLinear(string project)
    {
        string manifest = Path.Combine(project, AppManifest.DefaultPath);
        return File.Exists(manifest) && AppManifest.Parse(File.ReadAllText(manifest)).Ui.Linear;
    }

    private static string CacheKey(byte[] source, Settings s, string platform, bool linear)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(source);
        h.AppendData(Encoding.UTF8.GetBytes(s.Key() + "|" + platform + "|" + (linear ? "linear" : "gamma") + "|" + TexEnc.Version));
        return Convert.ToHexString(h.GetHashAndReset());
    }

    // ── rules ──

    internal static RuleSet ParseRules(string json, string file, List<string> problems)
    {
        var set = new RuleSet();
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException e)
        {
            problems.Add(file + ": " + e.Message);
            return set;
        }

        JsonElement root = doc.RootElement;
        if (root.TryGetProperty("default", out JsonElement d))
        {
            set.Default = d.Clone();
            Check(d, "default", problems);
        }

        if (root.TryGetProperty("rules", out JsonElement rules))
        {
            foreach (JsonElement r in rules.EnumerateArray())
            {
                if (!r.TryGetProperty("path", out JsonElement p) || p.ValueKind != JsonValueKind.String)
                {
                    problems.Add(file + ": a rule without \"path\"");
                    continue;
                }

                string mask = p.GetString()!;
                set.Rules.Add(new Rule { Path = mask, Mask = Glob(mask), Body = r.Clone() });
                Check(r, mask, problems);
            }
        }

        return set;
    }

    /// <summary> A path mask: ** — any folders, * — any name part, ? — one character; '/' separates folders. </summary>
    internal static Regex Glob(string mask)
    {
        var sb = new StringBuilder("^");
        for (int i = 0; i < mask.Length; i++)
        {
            char c = mask[i];
            if (c == '*' && i + 1 < mask.Length && mask[i + 1] == '*')
            {
                bool slash = i + 2 < mask.Length && mask[i + 2] == '/';
                sb.Append(slash ? "(?:.*/)?" : ".*");
                i += slash ? 2 : 1;
            }
            else if (c == '*')
            {
                sb.Append("[^/]*");
            }
            else if (c == '?')
            {
                sb.Append("[^/]");
            }
            else
            {
                sb.Append(Regex.Escape(c.ToString()));
            }
        }

        return new Regex(sb.Append('$').ToString(), RegexOptions.CultureInvariant);
    }

    /// <summary> Every value of a rule and of its platform sections, once (unknown names, values out of range). </summary>
    private static void Check(JsonElement body, string where, List<string> problems)
    {
        Read(new Settings(), body, where, problems);
        foreach (string platform in Platforms)
        {
            if (body.TryGetProperty(platform, out JsonElement over))
            {
                Read(new Settings(), over, where + " / " + platform, problems);
            }
        }
    }

    private static void Apply(Settings s, JsonElement body, string platform, string where, List<string>? problems)
    {
        Read(s, body, where, problems);
        if (body.TryGetProperty(platform, out JsonElement over))
        {
            Read(s, over, where + " / " + platform, problems);
        }
    }

    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        "path", "import", "maxSize", "resize", "compression", "format", "quality", "mipmaps", "mipFilter",
        "alphaIsTransparency", "srgb", "windows", "android", "ios", "linux", "web",
    };

    private static void Read(Settings s, JsonElement e, string where, List<string>? problems)
    {
        foreach (JsonProperty p in e.EnumerateObject())
        {
            if (!Known.Contains(p.Name))
            {
                problems?.Add(DefaultRules + " (" + where + "): unknown setting \"" + p.Name + "\"");
            }
        }

        if (e.TryGetProperty("import", out JsonElement v)) s.Import = v.GetBoolean();
        if (e.TryGetProperty("maxSize", out v))
        {
            s.MaxSize = v.GetInt32();
            if (s.MaxSize < 1 || s.MaxSize > 16384) problems?.Add(DefaultRules + " (" + where + "): maxSize 1..16384");
        }

        if (e.TryGetProperty("resize", out v)) s.Resize = OneOf(v, where, "resize", problems, "mitchell", "bilinear");
        if (e.TryGetProperty("compression", out v)) s.Compression = OneOf(v, where, "compression", problems, "none", "low", "normal", "high");
        if (e.TryGetProperty("format", out v))
        {
            s.Format = OneOf(v, where, "format", problems, "auto", "rgba32", "bc1", "bc3", "bc7", "astc4x4", "astc5x5", "astc6x6", "astc8x8");
        }

        if (e.TryGetProperty("quality", out v)) s.Quality = OneOf(v, where, "quality", problems, "fast", "normal", "best");
        if (e.TryGetProperty("mipmaps", out v)) s.Mipmaps = v.GetBoolean();
        if (e.TryGetProperty("mipFilter", out v)) s.MipFilter = OneOf(v, where, "mipFilter", problems, "box", "kaiser");
        if (e.TryGetProperty("alphaIsTransparency", out v)) s.AlphaIsTransparency = v.GetBoolean();
        if (e.TryGetProperty("srgb", out v)) s.Srgb = v.GetBoolean();
    }

    private static string OneOf(JsonElement v, string where, string name, List<string>? problems, params string[] values)
    {
        string? text = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (text == null || Array.IndexOf(values, text) < 0)
        {
            problems?.Add(DefaultRules + " (" + where + "): " + name + " is one of " + string.Join(", ", values));
            return values[0];
        }

        return text;
    }

    // ── one image ──

    /// <summary> The container format for the settings, the platform and whether the image has transparency. </summary>
    internal static int FormatOf(Settings s, string platform, bool alpha)
    {
        switch (s.Format)
        {
            case "rgba32": return Rgba8;
            case "bc1": return Bc1;
            case "bc3": return Bc3;
            case "bc7": return Bc7;
            case "astc4x4": return Astc4;
            case "astc5x5": return Astc5;
            case "astc6x6": return Astc6;
            case "astc8x8": return Astc8;
        }

        if (s.Compression == "none" || platform == "web")
        {
            return Rgba8;
        }

        if (platform is "android" or "ios")
        {
            return s.Compression switch { "low" => Astc8, "high" => Astc4, _ => Astc6 };
        }

        // desktop: Unity's DXT1 / DXT5 for low, BC1 for opaque and BC7 for transparency at normal, BC7 at high
        return s.Compression switch
        {
            "low" => alpha ? Bc3 : Bc1,
            "high" => Bc7,
            _ => alpha ? Bc7 : Bc1,
        };
    }

    private static bool IsBc(int format) => format is Bc1 or Bc3 or Bc7;

    internal static string FormatName(int format) => format switch
    {
        Rgba8 => "RGBA32",
        Bc1 => "BC1",
        Bc3 => "BC3",
        Bc7 => "BC7",
        Astc4 => "ASTC 4x4",
        Astc5 => "ASTC 5x5",
        Astc6 => "ASTC 6x6",
        Astc8 => "ASTC 8x8",
        _ => "?",
    };

    /// <summary> Size after Max Size: the longer side at most max, the aspect kept; BC — sides a multiple of 4. </summary>
    internal static (int W, int H) TargetSize(int w, int h, int max, int format)
    {
        double scale = Math.Min(1.0, (double)max / Math.Max(w, h));
        int tw = Math.Max(1, (int)Math.Round(w * scale)), th = Math.Max(1, (int)Math.Round(h * scale));
        if (IsBc(format))
        {
            // D3D11 needs the top level of a block texture in whole blocks: the nearest multiple of 4
            tw = Math.Max(4, (tw + 2) / 4 * 4);
            th = Math.Max(4, (th + 2) / 4 * 4);
        }

        return (tw, th);
    }

    private static ReportRow? Import(string path, byte[] bytes, Settings s, string platform, bool linear, string output, List<string> problems)
    {
        if (!s.Import)
        {
            File.WriteAllBytes(output, bytes);
            return new ReportRow(path, bytes.Length, bytes.Length, 0, 0, 0, 0, 0, "as is", 1);
        }

        int w, h;
        byte* px;
        fixed (byte* data = bytes)
        {
            px = TexEnc.Load(data, (nuint)bytes.Length, &w, &h);
        }

        if (px == null)
        {
            problems.Add(path + ": not an image the import step reads");
            return null;
        }

        try
        {
            bool alpha = TexEnc.HasAlpha(px, w, h) != 0;
            int format = FormatOf(s, platform, alpha);
            (int tw, int th) = TargetSize(w, h, s.MaxSize, format);
            bool colour = s.Srgb;
            if (alpha && s.AlphaIsTransparency && !colour)
            {
                // a straight-alpha texture: the colour under transparency is filtered and block-compressed with its
                // neighbours, so it takes theirs (colour textures are premultiplied: that colour is zero anyway)
                TexEnc.Dilate(px, w, h);
            }

            byte* level = px;
            if (tw != w || th != h)
            {
                level = TexEnc.Resize(px, w, h, tw, th, s.Resize == "bilinear" ? FilterBilinear : FilterMitchell, colour ? 1 : 0);
                if (level == null)
                {
                    problems.Add(path + ": resizing failed");
                    return null;
                }
            }

            // the levels: straight alpha for filtering, premultiplied (colour textures) for the GPU
            var levels = new List<(int W, int H, IntPtr Px)> { (tw, th, (IntPtr)level) };
            if (s.Mipmaps)
            {
                int lw = tw, lh = th;
                byte* prev = level;
                while (lw > 1 || lh > 1)
                {
                    int nw = Math.Max(1, lw / 2), nh = Math.Max(1, lh / 2);
                    byte* next = TexEnc.Resize(prev, lw, lh, nw, nh, s.MipFilter == "kaiser" ? FilterKaiser : FilterBox, colour ? 1 : 0);
                    if (next == null)
                    {
                        break;
                    }

                    levels.Add((nw, nh, (IntPtr)next));
                    prev = next;
                    lw = nw;
                    lh = nh;
                }
            }

            int effort = s.Quality switch { "fast" => 0, "best" => 2, _ => 1 };
            var blobs = new List<byte[]>(levels.Count);
            long gpu = 0;
            foreach ((int lw, int lh, IntPtr lp) in levels)
            {
                byte* p = (byte*)lp;
                if (colour)
                {
                    TexEnc.Premultiply(p, lw, lh, linear ? 1 : 0);
                }

                byte[] blob = Encode(format, p, lw, lh, effort, alpha, colour);
                blobs.Add(blob);
                gpu += blob.Length;
            }

            int flags = (colour ? FlagColor : 0) | (alpha ? FlagAlpha : 0) | (colour ? (linear ? FlagPremultipliedLinear : FlagPremultiplied) : 0);
            byte[] container = Container(format, flags, tw, th, blobs);
            File.WriteAllBytes(output, container);
            foreach ((_, _, IntPtr lp) in levels)
            {
                if ((byte*)lp != px)
                {
                    TexEnc.Free((byte*)lp);
                }
            }

            return new ReportRow(path, bytes.Length, container.Length, gpu, w, h, tw, th, FormatName(format), levels.Count);
        }
        finally
        {
            TexEnc.Free(px);
        }
    }

    private static byte[] Encode(int format, byte* px, int w, int h, int effort, bool alpha, bool perceptual)
    {
        int bw, bh;
        TexEnc.Block(format, &bw, &bh);
        int rows = (h + bh - 1) / bh;
        var blob = new byte[(int)TexEnc.LevelSize(format, w, h)];
        fixed (byte* outp = blob)
        {
            byte* o = outp;
            // block rows are independent: a few rows per task over every core
            int chunk = Math.Max(1, rows / (Environment.ProcessorCount * 4));
            Parallel.For(0, (rows + chunk - 1) / chunk, i =>
            {
                int r0 = i * chunk, r1 = Math.Min(rows, r0 + chunk);
                TexEnc.EncodeRows(format, px, w, h, effort, alpha ? 1 : 0, perceptual ? 1 : 0, r0, r1, o);
            });
        }

        return blob;
    }

    internal static byte[] Container(int format, int flags, int w, int h, List<byte[]> levels)
    {
        int size = 16 + 4 * levels.Count;
        foreach (byte[] l in levels)
        {
            size += l.Length;
        }

        var c = new byte[size];
        c[0] = (byte)'N';
        c[1] = (byte)'X';
        c[2] = (byte)'T';
        c[3] = (byte)'X';
        c[4] = 1;
        c[5] = (byte)format;
        c[6] = (byte)flags;
        c[7] = (byte)levels.Count;
        BitConverter.TryWriteBytes(c.AsSpan(8), (uint)w);
        BitConverter.TryWriteBytes(c.AsSpan(12), (uint)h);
        int at = 16 + 4 * levels.Count;
        for (int i = 0; i < levels.Count; i++)
        {
            BitConverter.TryWriteBytes(c.AsSpan(16 + i * 4), (uint)levels[i].Length);
            levels[i].CopyTo(c, at);
            at += levels[i].Length;
        }

        return c;
    }

    // ── report ──

    internal sealed record ReportRow(string Path, long SourceBytes, long DiskBytes, long GpuBytes, int SourceW, int SourceH,
        int W, int H, string Format, int Mips)
    {
        public static ReportRow FromContainer(string path, long source, string file)
        {
            byte[] head = new byte[16];
            using (FileStream f = File.OpenRead(file))
            {
                f.ReadExactly(head);
            }

            long disk = new FileInfo(file).Length;
            if (head[0] != 'N' || head[1] != 'X' || head[2] != 'T' || head[3] != 'X')
            {
                return new ReportRow(path, source, disk, 0, 0, 0, 0, 0, "as is", 1);
            }

            int mips = head[7];
            return new ReportRow(path, source, disk, disk - 16 - 4 * mips, 0, 0, (int)BitConverter.ToUInt32(head, 8),
                (int)BitConverter.ToUInt32(head, 12), FormatName(head[5]), mips);
        }
    }

    private static void WriteReport(string file, List<ReportRow> rows, string platform)
    {
        rows.Sort((a, b) => b.GpuBytes.CompareTo(a.GpuBytes));
        var sb = new StringBuilder();
        sb.Append("textures for ").Append(platform).Append(" (largest in video memory first)\n");
        sb.Append("path\tsize\tformat\tmips\tsource bytes\tdisk bytes\tvideo bytes\n");
        foreach (ReportRow r in rows)
        {
            sb.Append(r.Path).Append('\t').Append(r.W).Append('x').Append(r.H).Append('\t').Append(r.Format).Append('\t')
                .Append(r.Mips).Append('\t').Append(r.SourceBytes).Append('\t').Append(r.DiskBytes).Append('\t').Append(r.GpuBytes).Append('\n');
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        File.WriteAllText(file, sb.ToString());
    }
}

/// <summary> nx_texenc, the native half of the import step (native/texenc), loaded by path. </summary>
internal static unsafe class TexEnc
{
    private static delegate* unmanaged<int> _version;
    private static delegate* unmanaged<void*, nuint, int*, int*, byte*> _load;
    private static delegate* unmanaged<void*, void> _free;
    private static delegate* unmanaged<byte*, int, int, int> _hasAlpha;
    private static delegate* unmanaged<byte*, int, int, int, int, int, int, byte*> _resize;
    private static delegate* unmanaged<byte*, int, int, int, void> _premultiply;
    private static delegate* unmanaged<byte*, int, int, void> _dilate;
    private static delegate* unmanaged<int, int*, int*, int> _block;
    private static delegate* unmanaged<int, int, int, nuint> _levelSize;
    private static delegate* unmanaged<int, byte*, int, int, int, int, int, int, int, byte*, int> _encodeRows;
    private static delegate* unmanaged<byte*, int, int, int, int, int, byte*, int> _decodeAstc;
    private static delegate* unmanaged<int, byte*, int, int, int, byte*, int> _decode;

    public static int Version => _version();

    public static bool Load(string path)
    {
        if (_load != null)
        {
            return true;
        }

        if (!File.Exists(path) || !NativeLibrary.TryLoad(Path.GetFullPath(path), out IntPtr lib))
        {
            return false;
        }

        _version = (delegate* unmanaged<int>)NativeLibrary.GetExport(lib, "nx_te_version");
        _load = (delegate* unmanaged<void*, nuint, int*, int*, byte*>)NativeLibrary.GetExport(lib, "nx_te_load");
        _free = (delegate* unmanaged<void*, void>)NativeLibrary.GetExport(lib, "nx_te_free");
        _hasAlpha = (delegate* unmanaged<byte*, int, int, int>)NativeLibrary.GetExport(lib, "nx_te_has_alpha");
        _resize = (delegate* unmanaged<byte*, int, int, int, int, int, int, byte*>)NativeLibrary.GetExport(lib, "nx_te_resize");
        _premultiply = (delegate* unmanaged<byte*, int, int, int, void>)NativeLibrary.GetExport(lib, "nx_te_premultiply");
        _dilate = (delegate* unmanaged<byte*, int, int, void>)NativeLibrary.GetExport(lib, "nx_te_dilate");
        _block = (delegate* unmanaged<int, int*, int*, int>)NativeLibrary.GetExport(lib, "nx_te_block");
        _levelSize = (delegate* unmanaged<int, int, int, nuint>)NativeLibrary.GetExport(lib, "nx_te_level_size");
        _encodeRows = (delegate* unmanaged<int, byte*, int, int, int, int, int, int, int, byte*, int>)NativeLibrary.GetExport(lib, "nx_te_encode_rows");
        _decodeAstc = (delegate* unmanaged<byte*, int, int, int, int, int, byte*, int>)NativeLibrary.GetExport(lib, "nx_te_decode_astc");
        _decode = (delegate* unmanaged<int, byte*, int, int, int, byte*, int>)NativeLibrary.GetExport(lib, "nx_te_decode");
        return true;
    }

    public static byte* Load(byte* data, nuint size, int* w, int* h) => _load(data, size, w, h);

    public static void Free(byte* p) => _free(p);

    public static int HasAlpha(byte* px, int w, int h) => _hasAlpha(px, w, h);

    public static byte* Resize(byte* px, int w, int h, int dw, int dh, int filter, int srgb) => _resize(px, w, h, dw, dh, filter, srgb);

    public static void Premultiply(byte* px, int w, int h, int linear) => _premultiply(px, w, h, linear);

    public static void Dilate(byte* px, int w, int h) => _dilate(px, w, h);

    public static int Block(int format, int* bw, int* bh) => _block(format, bw, bh);

    public static nuint LevelSize(int format, int w, int h) => _levelSize(format, w, h);

    public static int EncodeRows(int format, byte* px, int w, int h, int effort, int alpha, int perceptual, int r0, int r1, byte* o) =>
        _encodeRows(format, px, w, h, effort, alpha, perceptual, r0, r1, o);

    public static int DecodeAstc(byte* blocks, int w, int h, int bw, int bh, int srgb, byte* o) => _decodeAstc(blocks, w, h, bw, bh, srgb, o);

    /// <summary> A level of any format back to RGBA8 (checks and tests). </summary>
    public static int Decode(int format, byte* blocks, int w, int h, int srgb, byte* o) => _decode(format, blocks, w, h, srgb, o);
}
