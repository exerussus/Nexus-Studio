using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Ui;

namespace NexusStudio.UiGallery;

/// <summary>Assets shipped with the app (next to the executable, or APK assets) by project path.</summary>
internal sealed class NxAssetSource : IUiAssetSource
{
    public bool TryReadText(string path, out string text)
    {
        byte[]? bytes = NxUtil.LoadFile(path);
        text = bytes == null ? string.Empty : Encoding.UTF8.GetString(bytes);
        return bytes != null;
    }
}

/// <summary>Background images: loaded and uploaded on first use, then cached by path.</summary>
internal sealed unsafe class NxImages : IUiImages
{
    private readonly Dictionary<int, UiImage> cache = new();

    public bool TryGet(int path, out UiImage image)
    {
        if (cache.TryGetValue(path, out image))
        {
            return image.Texture != 0;
        }

        image = default;
        byte[]? bytes = NxUtil.LoadFile(UiPaths.Normalize(UiNames.Get(path)));
        if (bytes != null)
        {
            int w, h;
            fixed (byte* p = bytes)
            {
                uint tex = Nx.TextureLoad(p, (nuint)bytes.Length, &w, &h);
                image = new UiImage(tex, w, h);
            }
        }
        else
        {
            NxUtil.Log("uigallery: image not found: " + UiNames.Get(path));
        }

        cache[path] = image;
        return image.Texture != 0;
    }
}

/// <summary>
/// The gallery: one UXML screen, restyled, laid out and drawn every frame by the UI core.
/// Measurement mode: NX_FRAMES=n runs n frames and prints numbers; NX_CAPTURE=file.bmp saves the last
/// frame; NX_VSYNC=0 turns vsync off; NX_HOVER=x,y hovers a point (pixels) for screenshots.
/// </summary>
internal static unsafe class App
{
    private const int Warmup = 60;

    private static readonly NxEvent[] Events = new NxEvent[64];
    private static readonly UiDrawList List = new();
    private static readonly UiRenderer Renderer = new();
    private static UiTree tree = null!;
    private static int root;
    private static NxInfo info;
    private static float scale = 1;
    private static bool running = true;
    private static int hovered = -1;
    private static bool pressed;

    private static long frame;
    private static int maxFrames;
    private static float[] frameTimes = Array.Empty<float>();
    private static double styleUs, layoutUs, drawUs;
    private static long allocSinceWarmup, allocBase;

    public static int Run()
    {
        try
        {
            return RunCore();
        }
        catch (Exception e)
        {
            NxUtil.Log("uigallery: " + e);
            return 1;
        }
    }

    private static int RunCore()
    {
        long start = Stopwatch.GetTimestamp();
        maxFrames = EnvInt("NX_FRAMES", 0);
        frameTimes = new float[Math.Max(maxFrames, 1)];
        string? capturePath = Environment.GetEnvironmentVariable("NX_CAPTURE");
        byte[]? capture = capturePath != null ? NxUtil.Utf8(capturePath) : null;

        byte[] title = NxUtil.Utf8("Nexus Studio UI gallery");
        fixed (byte* t = title)
        {
            var desc = new NxDesc { Title = t, Width = 1280, Height = 800, Vsync = EnvInt("NX_VSYNC", 1) };
            int rc = Nx.Init(&desc);
            if (rc != 0)
            {
                NxUtil.Log("uigallery: nx_init failed " + rc);
                return 2;
            }
        }

        RefreshInfo();
        UiFont? font = LoadFont("assets/font.json", "assets/font.rgba");
        if (font == null)
        {
            Nx.Shutdown();
            return 3;
        }

        var assets = new UiAssets(new NxAssetSource());
        UxmlAsset? doc = assets.LoadUxml("Assets/Ui/Gallery.uxml");
        if (doc == null)
        {
            NxUtil.Log("uigallery: Assets/Ui/Gallery.uxml not found");
            Nx.Shutdown();
            return 4;
        }

        foreach (UssDiagnostic d in doc.Diagnostics)
        {
            NxUtil.Log("uigallery: Gallery.uxml:" + d);
        }

        tree = new UiTree(1024) { Fonts = new UiFontSet(font) };
        root = tree.Create();
        var warnings = new List<string>();
        Uxml.CloneTree(tree, root, doc, assets, UiElementRegistry.CreateDefault(), warnings);
        foreach (UiStyleSheet s in assets.Sheets)
        {
            foreach (UssDiagnostic d in s.Diagnostics)
            {
                NxUtil.Log("uigallery: " + s.Path + ":" + d);
            }
        }

        foreach (string w in warnings)
        {
            NxUtil.Log("uigallery: " + w);
        }

        Renderer.Images = new NxImages();
        int stats = tree.FindByName(root, "stats");
        if (stats >= 0)
        {
            tree.SetText(stats, BackendName() + " · " + info.Width + "×" + info.Height + " · scale " + scale.ToString("0.##", CultureInfo.InvariantCulture));
        }

        HoverFromEnv();
        double initMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        double firstFrameMs = 0;
        double last = Nx.Time();
        while (running)
        {
            Poll();
            long t0 = Stopwatch.GetTimestamp();
            UiStyle.Update(tree, root);
            long t1 = Stopwatch.GetTimestamp();
            Viewport();
            UiLayout.Run(tree, root, info.Width / scale, info.Height / scale, scale);
            long t2 = Stopwatch.GetTimestamp();
            Renderer.Scale = scale;
            Renderer.Build(tree, root, List);
            long t3 = Stopwatch.GetTimestamp();
            if (frame >= Warmup)
            {
                styleUs += Stopwatch.GetElapsedTime(t0, t1).TotalMicroseconds;
                layoutUs += Stopwatch.GetElapsedTime(t1, t2).TotalMicroseconds;
                drawUs += Stopwatch.GetElapsedTime(t2, t3).TotalMicroseconds;
            }

            if (frame == maxFrames - 1 && capture != null)
            {
                fixed (byte* c = capture)
                {
                    Nx.Capture(c);
                }
            }

            fixed (UiQuad* q = List.Quads)
            fixed (UiBatch* b = List.Batches)
            {
                var fd = new NxFrameDesc
                {
                    Clear = new Vector4(0.086f, 0.102f, 0.125f, 1),
                    Quads = (NxUiQuad*)q,
                    QuadCount = List.QuadCount,
                    Batches = (NxUiBatch*)b,
                    BatchCount = List.BatchCount,
                };
                Nx.Frame(&fd);
            }

            if (frame == 0)
            {
                firstFrameMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }

            double now = Nx.Time();
            if (maxFrames > 0 && frame < frameTimes.Length)
            {
                frameTimes[frame] = (float)((now - last) * 1000);
            }

            last = now;
            long alloc = GC.GetAllocatedBytesForCurrentThread();
            if (frame >= Warmup)
            {
                allocSinceWarmup += alloc - allocBase;
            }

            allocBase = alloc;
            frame++;
            if (maxFrames > 0 && frame >= maxFrames)
            {
                running = false;
            }
        }

        if (maxFrames > 0)
        {
            Report(initMs, firstFrameMs);
        }

        Nx.Shutdown();
        return 0;
    }

    private static UiFont? LoadFont(string json, string rgba)
    {
        byte[]? meta = NxUtil.LoadFile(json);
        byte[]? pixels = NxUtil.LoadFile(rgba);
        if (meta == null || pixels == null)
        {
            NxUtil.Log("uigallery: font not found");
            return null;
        }

        UiFont font = UiFont.FromMsdfJson("default", meta);
        fixed (byte* p = pixels)
        {
            font.Texture = Nx.TextureCreate((int)font.AtlasWidth, (int)font.AtlasHeight, p);
        }

        return font.Texture != 0 ? font : null;
    }

    /// <summary>The root fills the window; set only when the size changes, so layout stays incremental.</summary>
    private static void Viewport()
    {
        float w = info.Width / scale, h = info.Height / scale;
        if (tree.Width[root].Value != w || tree.Height[root].Value != h || tree.Width[root].Unit != Unit.Px)
        {
            tree.SetSize(root, Length.Px(w), Length.Px(h));
        }
    }

    private static void RefreshInfo()
    {
        fixed (NxInfo* p = &info)
        {
            Nx.GetInfo(p);
        }

        scale = info.UiScale > 0 ? info.UiScale : 1;
    }

    // ------------------------------------------------------------------ input (minimal: hover and press)

    private static void Poll()
    {
        fixed (NxEvent* ev = Events)
        {
            int n = Nx.Poll(ev, Events.Length);
            for (int i = 0; i < n; i++)
            {
                ref NxEvent e = ref Events[i];
                switch (e.Type)
                {
                    case NxEventType.Quit:
                        running = false;
                        break;
                    case NxEventType.Resize:
                        RefreshInfo();
                        break;
                    case NxEventType.MouseMove:
                        Hover(Pick(root, e.X / scale, e.Y / scale));
                        break;
                    case NxEventType.MouseDown:
                        Hover(Pick(root, e.X / scale, e.Y / scale));
                        SetChain(hovered, PseudoState.Active, true);
                        pressed = true;
                        break;
                    case NxEventType.MouseUp:
                        SetChain(hovered, PseudoState.Active, false);
                        pressed = false;
                        break;
                    case NxEventType.KeyDown when e.Key is NxKey.Escape or NxKey.AcBack:
                        running = false;
                        break;
                }
            }
        }
    }

    private static void HoverFromEnv()
    {
        string? v = Environment.GetEnvironmentVariable("NX_HOVER");
        if (v == null)
        {
            return;
        }

        string[] p = v.Split(',');
        if (p.Length == 2 && float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
            float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
        {
            UiStyle.Update(tree, root);
            Viewport();
            UiLayout.Run(tree, root, info.Width / scale, info.Height / scale, scale);
            Hover(Pick(root, x / scale, y / scale));
        }
    }

    private static void Hover(int e)
    {
        if (e == hovered)
        {
            return;
        }

        SetChain(hovered, PseudoState.Hover | (pressed ? PseudoState.Active : 0), false);
        hovered = e;
        SetChain(hovered, PseudoState.Hover | (pressed ? PseudoState.Active : 0), true);
    }

    /// <summary>Hover applies to the element under the pointer and all its ancestors (as in UI Toolkit).</summary>
    private static void SetChain(int e, PseudoState state, bool on)
    {
        for (int a = e; a >= 0; a = tree.Parent[a])
        {
            tree.SetPseudoState(a, state, on);
        }
    }

    /// <summary>Topmost pickable element under the point (layout units); transforms are ignored for now.</summary>
    private static int Pick(int e, float x, float y)
    {
        if (tree.Display[e] == Display.None)
        {
            return -1;
        }

        bool inside = x >= tree.AbsX[e] && y >= tree.AbsY[e] && x < tree.AbsX[e] + tree.LayoutW[e] && y < tree.AbsY[e] + tree.LayoutH[e];
        if (!inside && tree.Overflow[e] == Overflow.Hidden)
        {
            return -1;
        }

        for (int c = tree.LastChild[e]; c >= 0; c = tree.PrevSibling[c])
        {
            int hit = Pick(c, x, y);
            if (hit >= 0)
            {
                return hit;
            }
        }

        return inside && tree.Picking[e] == PickingMode.Position && tree.Visibility[e] == Visibility.Visible ? e : -1;
    }

    // ------------------------------------------------------------------ report

    private static string BackendName() => info.Backend switch
    {
        NxBackend.D3D11 => "D3D11",
        NxBackend.Gles3 => "GLES3",
        NxBackend.GlCore => "GL",
        _ => "unknown",
    };

    private static void Report(double initMs, double firstFrameMs)
    {
        int n = (int)Math.Min(frame, frameTimes.Length);
        int skip = Math.Min(Warmup, n);
        float[] t = frameTimes.AsSpan(skip, n - skip).ToArray();
        Array.Sort(t);
        float avg = 0;
        foreach (float v in t)
        {
            avg += v;
        }

        avg = t.Length > 0 ? avg / t.Length : 0;
        float p99 = t.Length > 0 ? t[Math.Min(t.Length - 1, (int)(t.Length * 0.99f))] : 0;
        long measured = Math.Max(1, frame - Warmup);
        string report =
            $"nx.backend={BackendName()}\n" +
            $"nx.size={info.Width}x{info.Height}\n" +
            $"nx.scale={scale.ToString("0.###", CultureInfo.InvariantCulture)}\n" +
            $"nx.init_ms={initMs:F1}\n" +
            $"nx.first_frame_ms={firstFrameMs:F1}\n" +
            $"nx.frames={frame}\n" +
            $"nx.frame_ms_avg={avg:F2}\n" +
            $"nx.frame_ms_p99={p99:F2}\n" +
            $"ui.elements={tree.AliveCount}\n" +
            $"ui.quads={List.QuadCount}\n" +
            $"ui.batches={List.BatchCount}\n" +
            $"ui.style_us={styleUs / measured:F1}\n" +
            $"ui.layout_us={layoutUs / measured:F1}\n" +
            $"ui.draw_list_us={drawUs / measured:F1}\n" +
            $"nx.alloc_bytes_after_warmup={allocSinceWarmup}";
        Console.WriteLine(report);
        NxUtil.Log(report);
    }

    private static int EnvInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
}
