using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using NexusStudio.AppCore;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Overlay;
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
/// The gallery: one UXML screen on <see cref="AppLoop"/>. It sleeps while nothing changes (on demand);
/// buttons switch the frame mode and the stats overlay.
/// Measurement: NX_MODE=ondemand|continuous|limited, NX_FRAMES=n (frames, then quit) or NX_SECONDS=s
/// (wall time, then quit), NX_CAPTURE=file.bmp (last frame), NX_VSYNC=0, NX_HOVER=x,y, NX_OVERLAY=1.
/// </summary>
internal struct GalleryApp : IApp
{
    private static UiTree tree = null!;
    private static UiSurface surface = null!;
    private static UiFont font = null!;
    private static int hovered = -1, pressedOn = -1;
    private static bool pressed;
    private static int maxFrames;
    private static double quitAt = double.PositiveInfinity;
    private static byte[]? capture;
    private static double started;
    private static readonly int[] EventCounts = new int[32];
    private static readonly int[] ReasonCounts = new int[16];
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    private static long allocAfterWarmup = -1;
    private static int modeOnDemand, modeContinuous, modeLimited, overlayButton;
    private static readonly int OnClass = UiNames.Intern("btn--on");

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
        double start = 0;
        AppConfig config = AppConfig.Default("Nexus Studio UI gallery");
        config.Policy.Vsync = EnvInt("NX_VSYNC", 1) != 0;
        config.Policy.Mode = Environment.GetEnvironmentVariable("NX_MODE") switch
        {
            "continuous" => FrameMode.Continuous,
            "limited" => FrameMode.Limited,
            "manual" => FrameMode.Manual,
            _ => FrameMode.OnDemand,
        };
        maxFrames = EnvInt("NX_FRAMES", 0);
        if (maxFrames > 0 && Environment.GetEnvironmentVariable("NX_MODE") == null)
        {
            config.Policy.Mode = FrameMode.Continuous; // counting frames needs frames
        }

        string? capturePath = Environment.GetEnvironmentVariable("NX_CAPTURE");
        capture = capturePath != null ? NxUtil.Utf8(capturePath) : null;
        StatsOverlay.Enabled = EnvInt("NX_OVERLAY", 0) != 0;

        int rc = AppLoop.Init(config);
        if (rc != 0)
        {
            NxUtil.Log("uigallery: nx_init failed " + rc);
            return 2;
        }

        start = AppFrame.Now;
        started = start;
        if (AppLoop.Info.Backend == NxBackend.Gles3 && Environment.GetEnvironmentVariable("NX_OVERLAY") == null)
        {
            StatsOverlay.Enabled = true; // on the phone the sample shows its numbers from the start (button or 'o' toggles)
        }
        UiFont? f = LoadFont("assets/font.json", "assets/font.rgba");
        if (f == null)
        {
            Nx.Shutdown();
            return 3;
        }

        font = f;
        var assets = new UiAssets(new NxAssetSource());
        UxmlAsset? doc = assets.LoadUxml("Assets/Ui/Gallery.uxml");
        if (doc == null)
        {
            NxUtil.Log("uigallery: Assets/Ui/Gallery.uxml not found");
            Nx.Shutdown();
            return 4;
        }

        tree = new UiTree(1024) { Fonts = new UiFontSet(font) };
        int root = tree.Create();
        var warnings = new List<string>();
        Uxml.CloneTree(tree, root, doc, assets, UiElementRegistry.CreateDefault(), warnings);
        foreach (string w in warnings)
        {
            NxUtil.Log("uigallery: " + w);
        }

        foreach (UiStyleSheet s in assets.Sheets)
        {
            foreach (UssDiagnostic d in s.Diagnostics)
            {
                NxUtil.Log("uigallery: " + s.Path + ":" + d);
            }
        }

        surface = new UiSurface(tree, root);
        surface.Renderer.Images = new NxImages();
        AppLoop.AddSurface(surface);
        modeOnDemand = tree.FindByName(root, "mode-ondemand");
        modeContinuous = tree.FindByName(root, "mode-continuous");
        modeLimited = tree.FindByName(root, "mode-limited");
        overlayButton = tree.FindByName(root, "overlay");
        ShowMode();

        NxInfo info = AppLoop.Info;
        int stats = tree.FindByName(root, "stats");
        if (stats >= 0)
        {
            tree.SetText(stats, Backend(info.Backend) + " · " + info.Width + "×" + info.Height + " · scale " +
                                surface.Scale.ToString("0.##", CultureInfo.InvariantCulture));
        }

        double seconds = EnvInt("NX_SECONDS", 0);
        if (seconds > 0)
        {
            quitAt = start + seconds;
            AppFrame.WakeAt(quitAt);
        }

        HoverFromEnv();
        double cpu0 = Environment.CpuUsage.TotalTime.TotalMilliseconds;
        double wall0 = Clock.Elapsed.TotalSeconds;
        var app = new GalleryApp();
        AppLoop.Run(ref app, new Vector4(0.086f, 0.102f, 0.125f, 1));
        if (maxFrames > 0 || seconds > 0)
        {
            long alloc = allocAfterWarmup < 0 ? -1 : GC.GetAllocatedBytesForCurrentThread() - allocAfterWarmup;
            Report(Clock.Elapsed.TotalSeconds - wall0, Environment.CpuUsage.TotalTime.TotalMilliseconds - cpu0, alloc);
        }

        return 0;
    }

    // ------------------------------------------------------------------ IApp

    public void OnEvent(ref NxEvent e)
    {
        EventCounts[Math.Min((int)e.Type, 31)]++;
        float s = surface.Scale;
        switch (e.Type)
        {
            case NxEventType.MouseMove:
                Hover(Pick(surface.Root, e.X / s, e.Y / s));
                break;
            case NxEventType.MouseDown:
                Hover(Pick(surface.Root, e.X / s, e.Y / s));
                SetChain(hovered, PseudoState.Active, true);
                pressed = true;
                pressedOn = hovered;
                break;
            case NxEventType.MouseUp:
            {
                int under = Pick(surface.Root, e.X / s, e.Y / s);
                SetChain(hovered, PseudoState.Active, false);
                pressed = false;
                if (under >= 0 && under == pressedOn)
                {
                    Click(under);
                }

                pressedOn = -1;
                break;
            }

            case NxEventType.KeyDown when e.Key is NxKey.Escape or NxKey.AcBack:
                AppLoop.Quit();
                break;
            case NxEventType.KeyDown when e.Key == 'o':
                StatsOverlay.Toggle();
                AppFrame.Request();
                break;
        }
    }

    public void OnUpdate(in AppTime time)
    {
        if (allocAfterWarmup < 0 && (time.Now - started > 1.0 || time.Frame > 60))
        {
            allocAfterWarmup = GC.GetAllocatedBytesForCurrentThread(); // after images and first layouts
        }

        if (time.Now >= quitAt)
        {
            AppLoop.Quit();
        }
    }

    public void OnFrame(ref FrameContext frame)
    {
        for (int b = 0; b < 16; b++)
        {
            if (((int)frame.Reasons & (1 << b)) != 0)
            {
                ReasonCounts[b]++;
            }
        }

        frame.Draw(surface);
        StatsOverlay.Draw(ref frame, font, surface.Scale);
        if (maxFrames > 0 && frame.Time.Frame == maxFrames - 1 || capture != null && frame.Time.Now + 0.05 >= quitAt)
        {
            if (capture != null)
            {
                unsafe
                {
                    fixed (byte* c = capture)
                    {
                        Nx.Capture(c);
                    }
                }
            }

            if (maxFrames > 0 && frame.Time.Frame >= maxFrames - 1)
            {
                AppLoop.Quit();
            }
        }
    }

    public void OnSuspend()
    {
    }

    public void OnResume()
    {
    }

    // ------------------------------------------------------------------ buttons

    private static void Click(int e)
    {
        for (int a = e; a >= 0; a = tree.Parent[a])
        {
            if (a == modeOnDemand)
            {
                AppFrame.Policy.Mode = FrameMode.OnDemand;
            }
            else if (a == modeContinuous)
            {
                AppFrame.Policy.Mode = FrameMode.Continuous;
            }
            else if (a == modeLimited)
            {
                AppFrame.Policy.Mode = FrameMode.Limited;
                AppFrame.Policy.LimitedFps = 30;
            }
            else if (a == overlayButton)
            {
                StatsOverlay.Toggle();
                AppFrame.Request();
            }
            else
            {
                continue;
            }

            ShowMode();
            return;
        }
    }

    private static void ShowMode()
    {
        FrameMode m = AppFrame.Policy.Mode;
        tree.EnableClass(modeOnDemand, OnClass, m == FrameMode.OnDemand);
        tree.EnableClass(modeContinuous, OnClass, m == FrameMode.Continuous);
        tree.EnableClass(modeLimited, OnClass, m == FrameMode.Limited);
        tree.EnableClass(overlayButton, OnClass, StatsOverlay.Enabled);
    }

    // ------------------------------------------------------------------ hover and picking (minimal until the input step)

    private static void HoverFromEnv()
    {
        string? v = Environment.GetEnvironmentVariable("NX_HOVER");
        string[]? p = v?.Split(',');
        if (p is { Length: 2 } && float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
            float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
        {
            UiStyle.Update(tree, surface.Root);
            UiLayout.Run(tree, surface.Root, AppLoop.Info.Width / surface.Scale, AppLoop.Info.Height / surface.Scale, surface.Scale);
            Hover(Pick(surface.Root, x / surface.Scale, y / surface.Scale));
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

    private static void SetChain(int e, PseudoState state, bool on)
    {
        for (int a = e; a >= 0; a = tree.Parent[a])
        {
            tree.SetPseudoState(a, state, on);
        }
    }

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

    // ------------------------------------------------------------------ setup and report

    private static unsafe UiFont? LoadFont(string json, string rgba)
    {
        byte[]? meta = NxUtil.LoadFile(json);
        byte[]? pixels = NxUtil.LoadFile(rgba);
        if (meta == null || pixels == null)
        {
            NxUtil.Log("uigallery: font not found");
            return null;
        }

        UiFont f = UiFont.FromMsdfJson("default", meta);
        fixed (byte* p = pixels)
        {
            f.Texture = Nx.TextureCreate((int)f.AtlasWidth, (int)f.AtlasHeight, p);
        }

        return f.Texture != 0 ? f : null;
    }

    private static string Backend(int b) => b switch
    {
        NxBackend.D3D11 => "D3D11",
        NxBackend.Gles3 => "GLES3",
        NxBackend.GlCore => "GL",
        _ => "unknown",
    };

    private static void Report(double seconds, double cpuMs, long allocBytes)
    {
        ref readonly FrameStats s = ref AppFrame.Stats;
        string report =
            $"nx.backend={Backend(AppLoop.Info.Backend)}\n" +
            $"nx.size={AppLoop.Info.Width}x{AppLoop.Info.Height}\n" +
            $"loop.mode={AppFrame.Policy.Mode}\n" +
            $"loop.seconds={seconds:F2}\n" +
            $"loop.iterations={s.Iterations}\n" +
            $"loop.frames={s.Frames}\n" +
            $"loop.events={s.Events}\n" +
            $"loop.empty_wakes={s.EmptyWakes}\n" +
            $"loop.cpu_ms={cpuMs:F1}\n" +
            $"loop.cpu_percent={cpuMs / 10.0 / seconds:F2}\n" +
            $"loop.alloc_bytes_after_warmup={allocBytes}\n" +
            $"ui.elements={tree.AliveCount}\n" +
            $"ui.quads={s.Quads}\n" +
            $"ui.batches={s.Batches}\n" +
            $"ui.style_us={s.StyleUs:F1}\n" +
            $"ui.layout_us={s.LayoutUs:F1}\n" +
            $"ui.draw_us={s.BuildUs:F1}\n" +
            $"ui.submit_us={s.SubmitUs:F1}\n" +
            $"loop.events_by_type={Histogram(EventCounts)}\n" +
            $"loop.frames_by_reason={Histogram(ReasonCounts)}";
        Console.WriteLine(report);
        NxUtil.Log(report);
    }

    private static string Histogram(int[] counts)
    {
        var b = new StringBuilder();
        for (int i = 0; i < counts.Length; i++)
        {
            if (counts[i] > 0)
            {
                b.Append(i).Append(':').Append(counts[i]).Append(' ');
            }
        }

        return b.ToString();
    }

    private static int EnvInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
}
