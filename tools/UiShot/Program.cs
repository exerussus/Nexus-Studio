using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Ui;

namespace NexusStudio.UiShot;

/// <summary>
/// nexus-uishot [@args.rsp] --project DIR [--theme PATH] [--size 720x1600] [--ref-width 390] [--out DIR]
///   [--element Full.Type.Name=class1,class2[/childLabelClass]]... [--layer Full.Type.Name]... [--safe-layer Full.Type.Name]...
///   name=Assets/path/screen.uxml ...
/// Each screen is laid out at ref-width layout units across (the panel scales to the image width, as a
/// "scale with screen size, match width" panel does), drawn offscreen and saved as NAME.bmp, with NAME.json listing
/// every element: tree path, name, type, classes, rectangle in layout units and resolved style.
/// </summary>
internal static unsafe class Program
{
    private static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("uishot: " + e.Message);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        args = Expand(args);
        string? project = null, theme = null, outDir = "uishot";
        int width = 720, height = 1600;
        float refWidth = 390;
        var registry = UiElementRegistry.CreateDefault();
        var shots = new List<(string Name, string Path)>();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("value expected after " + a);
            switch (a)
            {
                case "--project": project = Next(); break;
                case "--theme": theme = Next(); break;
                case "--out": outDir = Next(); break;
                case "--ref-width": refWidth = float.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--size":
                    string[] wh = Next().Split('x');
                    width = int.Parse(wh[0], CultureInfo.InvariantCulture);
                    height = int.Parse(wh[1], CultureInfo.InvariantCulture);
                    break;
                case "--element": registry.RegisterStandIn(Next()); break;
                case "--layer": registry.Register(Next(), UiElementRegistry.Layer(false)); break;
                case "--safe-layer": registry.Register(Next(), UiElementRegistry.Layer(true)); break;
                default:
                    int eq = a.IndexOf('=');
                    if (eq <= 0)
                    {
                        throw new ArgumentException("unknown argument " + a);
                    }

                    shots.Add((a.Substring(0, eq), a.Substring(eq + 1)));
                    break;
            }
        }

        if (project == null || shots.Count == 0)
        {
            Console.Error.WriteLine("usage: nexus-uishot --project DIR [--theme PATH] [--size WxH] [--ref-width N] [--out DIR] name=Assets/screen.uxml ...");
            return 2;
        }

        Directory.CreateDirectory(outDir);
        byte[] title = NxUtil.Utf8("nexus-uishot");
        fixed (byte* t = title)
        {
            var desc = new NxDesc { Title = t, Width = width, Height = height, Vsync = 0, Flags = NxInit.Offscreen };
            int rc = Nx.Init(&desc);
            if (rc != 0)
            {
                Console.Error.WriteLine("uishot: nx_init failed " + rc);
                return 3;
            }
        }

        string exeDir = AppContext.BaseDirectory;
        UiFont font = LoadFont(Path.Combine(exeDir, "assets", "font.json"), Path.Combine(exeDir, "assets", "font.rgba"));
        var assets = new UiAssets(new DirectoryAssetSource(project));
        var images = new FileImages(project);
        var renderer = new UiRenderer { Images = images };
        var list = new UiDrawList();
        float scale = width / refWidth;
        float lw = refWidth, lh = height / scale;
        int failed = 0;
        foreach ((string name, string path) in shots)
        {
            UxmlAsset? doc = assets.LoadUxml(path);
            if (doc == null)
            {
                Console.Error.WriteLine("uishot: not found: " + path);
                failed++;
                continue;
            }

            var tree = new UiTree(1024) { Fonts = new UiFontSet(font) };
            int root = tree.Create();
            tree.TypeName[root] = UiNames.Intern("UIDocumentRootElement");
            tree.SetSize(root, Length.Px(lw), Length.Px(lh));
            if (theme != null)
            {
                UiStyleSheet? sheet = assets.LoadSheet(theme);
                if (sheet == null)
                {
                    Console.Error.WriteLine("uishot: theme not found: " + theme);
                }
                else
                {
                    tree.AddStyleSheet(root, sheet);
                }
            }

            var warnings = new List<string>();
            Uxml.CloneTree(tree, root, doc, assets, registry, warnings);
            foreach (string w in warnings)
            {
                Console.WriteLine("  " + name + ": " + w);
            }

            Frame(tree, root, lw, lh, scale);
            renderer.Scale = scale;
            renderer.Build(tree, root, list);
            string bmp = Path.GetFullPath(Path.Combine(outDir, name + ".bmp"));
            byte[] capture = NxUtil.Utf8(bmp);
            fixed (byte* c = capture)
            {
                Nx.Capture(c);
            }

            fixed (UiQuad* q = list.Quads)
            fixed (UiBatch* b = list.Batches)
            {
                var fd = new NxFrameDesc
                {
                    Clear = new System.Numerics.Vector4(0, 0, 0, 1),
                    Quads = (NxUiQuad*)q,
                    QuadCount = list.QuadCount,
                    Batches = (NxUiBatch*)b,
                    BatchCount = list.BatchCount,
                };
                Nx.Frame(&fd);
            }

            File.WriteAllText(Path.Combine(outDir, name + ".json"), Dump(tree, root));
            Console.WriteLine($"{name}: {bmp} · {tree.AliveCount} elements, {list.QuadCount} quads, {list.BatchCount} batches");
        }

        foreach (UiStyleSheet s in assets.Sheets)
        {
            foreach (UssDiagnostic d in s.Diagnostics)
            {
                Console.WriteLine("  " + s.Path + ":" + d);
            }
        }

        Nx.Shutdown();
        return failed == 0 ? 0 : 1;
    }

    /// <summary>@file arguments: one argument per line (empty lines and # comments skipped).</summary>
    private static string[] Expand(string[] args)
    {
        var all = new List<string>();
        foreach (string a in args)
        {
            if (!a.StartsWith('@'))
            {
                all.Add(a);
                continue;
            }

            foreach (string line in File.ReadAllLines(a.Substring(1)))
            {
                string l = line.Trim();
                if (l.Length > 0 && !l.StartsWith('#'))
                {
                    all.Add(l);
                }
            }
        }

        return all.ToArray();
    }

    private static void Frame(UiTree t, int root, float w, float h, float scale)
    {
        UiControls.UpdateLists(t);
        UiStyle.Update(t, root);
        UiLayout.Run(t, root, w, h, scale);
        if (UiControls.AfterLayout(t))
        {
            UiControls.UpdateLists(t);
            UiStyle.Update(t, root);
            UiLayout.Run(t, root, w, h, scale);
            UiControls.AfterLayout(t);
        }
    }

    private static UiFont LoadFont(string json, string rgba)
    {
        UiFont f = UiFont.FromMsdfJson("default", File.ReadAllBytes(json));
        byte[] pixels = File.ReadAllBytes(rgba);
        fixed (byte* p = pixels)
        {
            f.Texture = Nx.TextureCreate((int)f.AtlasWidth, (int)f.AtlasHeight, p);
        }

        return f;
    }

    private sealed class FileImages : IUiImages
    {
        private readonly string root;
        private readonly Dictionary<int, UiImage> cache = new();

        public FileImages(string root) => this.root = root;

        public bool TryGet(int path, out UiImage image)
        {
            if (cache.TryGetValue(path, out image))
            {
                return image.Texture != 0;
            }

            image = default;
            string file = Path.Combine(root, UiPaths.Normalize(UiNames.Get(path)));
            if (File.Exists(file))
            {
                byte[] bytes = File.ReadAllBytes(file);
                int w, h;
                fixed (byte* p = bytes)
                {
                    uint tex = Nx.TextureLoad(p, (nuint)bytes.Length, &w, &h);
                    image = new UiImage(tex, w, h);
                }
            }
            else
            {
                Console.WriteLine("  image not found: " + UiNames.Get(path));
            }

            cache[path] = image;
            return image.Texture != 0;
        }
    }

    // ------------------------------------------------------------------ JSON (same fields as the reference dump)

    private static string Dump(UiTree t, int root)
    {
        var b = new StringBuilder("[\n");
        Walk(t, root, "0", b);
        b.Length -= 2;
        b.Append("\n]\n");
        return b.ToString();
    }

    private static void Walk(UiTree t, int e, string path, StringBuilder b)
    {
        var classes = new StringBuilder();
        foreach (int c in t.ClassesOf(e))
        {
            classes.Append(classes.Length > 0 ? " " : "").Append(UiNames.Get(c));
        }

        int p = t.Parent[e];
        float pw = p >= 0 ? t.LayoutW[p] : t.LayoutW[e];
        UiAffine origin = UiHit.ToRoot(t, e);
        b.Append("  {\"path\":\"").Append(path).Append("\",\"name\":\"").Append(Esc(UiNames.Get(t.ElementName[e]))).Append("\",\"type\":\"")
            .Append(UiNames.Get(t.TypeName[e])).Append("\",\"classes\":\"").Append(Esc(classes.ToString())).Append("\",\"display\":")
            .Append(t.Display[e] == Display.Flex && !t.Hidden[e] ? 1 : 0)
            .Append(",\"x\":").Append(F(origin.X(0, 0))).Append(",\"y\":").Append(F(origin.Y(0, 0))).Append(",\"w\":").Append(F(t.RectW[e])).Append(",\"h\":").Append(F(t.RectH[e]))
            .Append(",\"fs\":").Append(F(t.FontSize[e])).Append(",\"color\":\"").Append(Hex(t.Color[e])).Append("\",\"bg\":\"").Append(Hex(t.BackgroundColor[e]))
            .Append("\",\"pad\":[").Append(Edges(t.Padding, e, pw)).Append("],\"mar\":[").Append(Edges(t.Margin, e, pw)).Append("],\"bw\":[")
            .Append(F(UiLayout.Snap(t.Border[e * 4]))).Append(',').Append(F(UiLayout.Snap(t.Border[e * 4 + 1]))).Append(',').Append(F(UiLayout.Snap(t.Border[e * 4 + 2]))).Append(',').Append(F(UiLayout.Snap(t.Border[e * 4 + 3])))
            .Append("],\"rad\":[").Append(Edges(t.BorderRadius, e, t.LayoutW[e], false)).Append("],\"align\":\"").Append(t.TextAlign[e]).Append("\",\"fstyle\":\"")
            .Append(t.FontStyle[e]).Append("\",\"opacity\":").Append(F(t.Opacity[e]))
            .Append(",\"grow\":").Append(F(t.Grow[e])).Append(",\"shrink\":").Append(F(t.Shrink[e]));
        if (t.TextLength[e] >= 0 || t.Text[e] != null)
        {
            b.Append(",\"text\":\"").Append(Esc(t.TextOf(e).ToString())).Append('"');
        }

        b.Append("},\n");
        int i = 0;
        for (int c = t.FirstChild[e]; c >= 0; c = t.NextSibling[c])
        {
            Walk(t, c, path + "." + i++, b);
        }
    }

    private static string Edges(Length[] values, int e, float reference, bool aligned = true)
    {
        var b = new StringBuilder();
        for (int k = 0; k < 4; k++)
        {
            float v = aligned ? UiLayout.Resolve(values[e * 4 + k], reference) : values[e * 4 + k].Resolve(reference);
            b.Append(k > 0 ? "," : "").Append(F(float.IsNaN(v) ? 0 : v));
        }

        return b.ToString();
    }

    private static string Hex(Color4 c)
    {
        static int B(float v) => Math.Clamp((int)MathF.Round(v * 255), 0, 255);
        return "#" + B(c.R).ToString("X2") + B(c.G).ToString("X2") + B(c.B).ToString("X2") + B(c.A).ToString("X2");
    }

    private static string F(float v) => float.IsNaN(v) ? "null" : v.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Esc(string? s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");
}
