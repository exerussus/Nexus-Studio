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

/// <summary>Assets shipped with the app (next to the executable, or APK assets), or of a folder, by project path.</summary>
internal sealed class NxAssetSource(string dir = "") : IUiAssetSource
{
    public bool TryReadText(string path, out string text)
    {
        byte[]? bytes = PreviewFiles.Read(dir, path);
        text = bytes == null ? string.Empty : Encoding.UTF8.GetString(bytes);
        return bytes != null;
    }
}

/// <summary>Background images: loaded and uploaded on first use, then cached by path.</summary>
internal sealed unsafe class NxImages(string dir = "") : IUiImages
{
    private readonly Dictionary<int, UiImage> cache = new();

    public bool TryGet(int path, out UiImage image)
    {
        if (cache.TryGetValue(path, out image))
        {
            return image.Texture != 0;
        }

        image = default;
        byte[]? bytes = PreviewFiles.Read(dir, UiPaths.Normalize(UiNames.Get(path)));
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
/// buttons switch the frame mode and the stats overlay, controls report their values through UI events.
/// Measurement: NX_MODE=ondemand|continuous|limited, NX_FRAMES=n (frames, then quit) or NX_SECONDS=s
/// (wall time, then quit), NX_CAPTURE=file.bmp (last frame), NX_VSYNC=0, NX_HOVER=x,y, NX_OVERLAY=1,
/// NX_SCROLL=y (page scroll in layout units), NX_TYPE=text (typed into the name field).
/// NX_PREVIEW=folder shows a screen of another project instead (see <see cref="Preview"/>).
/// </summary>
internal struct GalleryApp : IApp
{
    private static UiTree tree = null!;
    private static UiSurface surface = null!;
    private static UiFont font = null!;
    private static int maxFrames;
    private static double quitAt = double.PositiveInfinity;
    private static byte[]? capture;
    private static double started;
    private static readonly int[] EventCounts = new int[32];
    private static readonly int[] ReasonCounts = new int[16];
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    private static long allocAfterWarmup = -1;
    private static int modeOnDemand, modeContinuous, modeLimited, overlayButton;
    private static int sound, vibration, volume, quality, nameField, password, count, values, picked, page, big, chosen, expand, panel;
    private static readonly int OpenClass = UiNames.Intern("panel--open");
    private static EventReader rowClicks;
    private static readonly int[] Scores = new int[10000];
    private static readonly int OnClass = UiNames.Intern("btn--on");
    private static EventReader clicks, changes, texts, submits;
    private static Preview? preview;
    private static readonly char[] Line = new char[256];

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
        preview = Preview.Load(Environment.GetEnvironmentVariable("NX_PREVIEW") ?? "");
        if (preview?.Bench == true)
        {
            StatsOverlay.Enabled = false; // the overlay redraws every second
        }

        string dir = preview?.Dir ?? "";
        string screen = preview?.Screen ?? "Assets/Ui/Gallery.uxml";
        var assets = new UiAssets(new NxAssetSource(dir));
        UxmlAsset? doc = assets.LoadUxml(screen);
        if (doc == null)
        {
            NxUtil.Log("uigallery: " + screen + " not found");
            Nx.Shutdown();
            return 4;
        }

        tree = new UiTree(1024) { Fonts = new UiFontSet(font) };
        int root = tree.Create();
        UiStyleSheet? theme = preview?.Theme != null ? assets.LoadSheet(preview.Theme) : UiTheme.Default;
        if (theme != null)
        {
            tree.AddStyleSheet(root, theme);
        }
        else
        {
            NxUtil.Log("uigallery: theme not found: " + preview?.Theme);
        }

        if (preview != null)
        {
            tree.TypeName[root] = UiNames.Intern("UIDocumentRootElement");
        }

        var warnings = new List<string>();
        Uxml.CloneTree(tree, root, doc, assets, preview?.Registry ?? UiElementRegistry.CreateDefault(), warnings);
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

        surface = new UiSurface(tree, root) { ReferenceWidth = preview?.ReferenceWidth ?? 0 };
        surface.Renderer.Images = new NxImages(dir);
        if (preview == null)
        {
            surface.Renderer.SyntheticBoldWeight = 0.045f; // the gallery thickens simulated bold (UI Toolkit only widens it)
        }

        AppLoop.AddSurface(surface);
        if (preview == null)
        {
            SetUpGallery(root);
        }

        double seconds = EnvInt("NX_SECONDS", 0);
        if (seconds > 0)
        {
            quitAt = start + seconds;
            AppFrame.WakeAt(quitAt);
        }

        PrepareFromEnv();
        double cpu0 = Environment.CpuUsage.TotalTime.TotalMilliseconds;
        double wall0 = Clock.Elapsed.TotalSeconds;
        var app = new GalleryApp();
        // a preview clears to black, as a UI Toolkit panel over a black camera does
        AppLoop.Run(ref app, preview != null ? new Vector4(0, 0, 0, 1) : new Vector4(0.086f, 0.102f, 0.125f, 1));
        if (maxFrames > 0 || seconds > 0)
        {
            long alloc = allocAfterWarmup < 0 ? -1 : GC.GetAllocatedBytesForCurrentThread() - allocAfterWarmup;
            Report(Clock.Elapsed.TotalSeconds - wall0, Environment.CpuUsage.TotalTime.TotalMilliseconds - cpu0, alloc);
        }

        return 0;
    }

    private static void SetUpGallery(int root)
    {
        modeOnDemand = tree.FindByName(root, "mode-ondemand");
        modeContinuous = tree.FindByName(root, "mode-continuous");
        modeLimited = tree.FindByName(root, "mode-limited");
        overlayButton = tree.FindByName(root, "overlay");
        sound = tree.FindByName(root, "sound");
        vibration = tree.FindByName(root, "vibration");
        volume = tree.FindByName(root, "volume");
        quality = tree.FindByName(root, "quality");
        nameField = tree.FindByName(root, "name");
        password = tree.FindByName(root, "password");
        count = tree.FindByName(root, "count");
        values = tree.FindByName(root, "values");
        picked = tree.FindByName(root, "picked");
        page = tree.FindByName(root, "scroll");
        big = tree.FindByName(root, "big");
        chosen = tree.FindByName(root, "chosen");
        expand = tree.FindByName(root, "expand");
        panel = tree.FindByName(root, "panel");
        for (int i = 0; i < Scores.Length; i++)
        {
            Scores[i] = (int)((i * 2654435761u) % 10000);
        }

        unsafe
        {
            UiControls.SetTextFieldFilter(tree, nameField, &NameChar); // a synchronous hook: letters, spaces, hyphens
            UiControls.SetListItems(tree, big, Scores.Length, &MakeRow, &BindRow);
        }

        rowClicks = Events<UiItemClicked>.Subscribe();

        clicks = Events<UiClick>.Subscribe();
        changes = Events<UiValueChanged>.Subscribe();
        texts = Events<UiTextChanged>.Subscribe();
        submits = Events<UiSubmit>.Subscribe();
        ShowMode();
        ShowValues();

        NxInfo info = AppLoop.Info;
        int stats = tree.FindByName(root, "stats");
        if (stats >= 0)
        {
            tree.SetText(stats, Backend(info.Backend) + " · " + info.Width + "×" + info.Height + " · scale " +
                                surface.Scale.ToString("0.##", CultureInfo.InvariantCulture));
        }

    }

    // ------------------------------------------------------------------ IApp

    public void OnEvent(ref NxEvent e)
    {
        EventCounts[Math.Min((int)e.Type, 31)]++;
        // the surface has already passed the event to the UI; keys a text field took are not shortcuts
        if (e.Type == NxEventType.KeyDown && !surface.Input.KeyConsumed)
        {
            if (e.Key is NxKey.Escape or NxKey.AcBack)
            {
                AppLoop.Quit();
            }
            else if (e.Key == 'o')
            {
                StatsOverlay.Toggle();
                AppFrame.Request();
                ShowMode();
            }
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

        if (preview?.Bench == true)
        {
            Bench.Update(time.Now);
        }

        foreach (ref readonly UiClick c in Events<UiClick>.Read(clicks))
        {
            if (preview == null && c.Tree == tree.TreeId && tree.IsAlive(c.Element))
            {
                Click(c.Element.Index);
            }
        }

        bool show = Events<UiValueChanged>.Read(changes).Count > 0;
        show |= Events<UiTextChanged>.Read(texts).Count > 0;
        show |= Events<UiSubmit>.Read(submits).Count > 0;
        foreach (ref readonly UiItemClicked c in Events<UiItemClicked>.Read(rowClicks))
        {
            if (preview == null && c.Is(tree, big))
            {
                Span<char> b = Line;
                int n = Put(b, 0, "Selected: row ");
                (c.Index + 1).TryFormat(b.Slice(n), out int w, default, CultureInfo.InvariantCulture);
                n += w;
                n = Put(b, n, " · score ");
                Scores[c.Index].TryFormat(b.Slice(n), out w, default, CultureInfo.InvariantCulture);
                tree.SetTextChars(chosen, b.Slice(0, n + w));
            }
        }
        if (show && preview == null)
        {
            ShowValues();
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

        if (preview?.Bench == true)
        {
            Bench.Frame();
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
        if (e == expand)
        {
            bool open = !tree.HasClass(panel, OpenClass);
            tree.EnableClass(panel, OpenClass, open);
            tree.SetText(expand, open ? "Close the panel" : "Open the panel");
            return;
        }

        if (tree.HasClass(e, RowClass))
        {
            Span<char> b = Line;
            int n = Put(b, 0, "Tapped: ");
            n = Put(b, n, tree.TextOf(e));
            tree.SetTextChars(picked, b.Slice(0, n));
            return;
        }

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
        if (preview != null)
        {
            return;
        }

        FrameMode m = AppFrame.Policy.Mode;
        tree.EnableClass(modeOnDemand, OnClass, m == FrameMode.OnDemand);
        tree.EnableClass(modeContinuous, OnClass, m == FrameMode.Continuous);
        tree.EnableClass(modeLimited, OnClass, m == FrameMode.Limited);
        tree.EnableClass(overlayButton, OnClass, StatsOverlay.Enabled);
    }

    private static readonly int RowClass = UiNames.Intern("row");

    private static readonly int BigRowClass = UiNames.Intern("big-row");
    private static readonly int BigTitleClass = UiNames.Intern("big-row__title");
    private static readonly int BigValueClass = UiNames.Intern("big-row__value");
    private static readonly int LabelClass = UiNames.Intern("unity-label");

    /// <summary>Builds a row once: a box with a title and a value (the list reuses it for other indices).</summary>
    private static void MakeRow(UiTree t, int list, int row)
    {
        int box = t.Create();
        t.AddClass(box, BigRowClass);
        t.Picking[box] = PickingMode.Ignore;
        t.AppendChild(row, box);
        for (int k = 0; k < 2; k++)
        {
            int label = t.Create();
            t.AddClass(label, LabelClass);
            t.AddClass(label, k == 0 ? BigTitleClass : BigValueClass);
            t.HasMeasure[label] = true;
            t.Picking[label] = PickingMode.Ignore;
            t.AppendChild(box, label);
        }
    }

    /// <summary>Fills a row with the data of an index: no strings, the numbers are formatted into the row's own buffers.</summary>
    private static void BindRow(UiTree t, int list, int row, int index)
    {
        int box = t.FirstChild[row];
        int title = t.FirstChild[box], value = t.NextSibling[title];
        Span<char> b = stackalloc char[32];
        int n = Put(b, 0, "Row ");
        (index + 1).TryFormat(b.Slice(n), out int w, default, CultureInfo.InvariantCulture);
        t.SetTextChars(title, b.Slice(0, n + w));
        Scores[index].TryFormat(b, out w, default, CultureInfo.InvariantCulture);
        n = Put(b, w, " pts");
        t.SetTextChars(value, b.Slice(0, n));
    }

    private static bool NameChar(int cp) => cp is ' ' or '-' || (cp <= 0xFFFF && char.IsLetter((char)cp));

    /// <summary>The values of the controls in one line, written into a char buffer (no strings per change).</summary>
    private static void ShowValues()
    {
        Span<char> b = Line;
        int n = Put(b, 0, "Sound ");
        n = Put(b, n, UiControls.GetToggle(tree, sound) ? "on" : "off");
        n = Put(b, n, " · vibration ");
        n = Put(b, n, UiControls.GetToggle(tree, vibration) ? "on" : "off");
        n = Put(b, n, " · volume ");
        UiControls.GetSlider(tree, volume).TryFormat(b.Slice(n), out int w, "0", CultureInfo.InvariantCulture);
        n += w;
        n = Put(b, n, " · quality ");
        UiControls.GetSlider(tree, quality).TryFormat(b.Slice(n), out w, "0", CultureInfo.InvariantCulture);
        n += w;
        n = Put(b, n, " · count ");
        n = Put(b, n, UiControls.GetTextFieldValue(tree, count));
        n = Put(b, n, " · password ");
        UiControls.GetTextFieldValue(tree, password).Length.TryFormat(b.Slice(n), out w, default, CultureInfo.InvariantCulture);
        n += w;
        n = Put(b, n, " chars\nName: ");
        n = Put(b, n, UiControls.GetTextFieldValue(tree, nameField));
        tree.SetTextChars(values, b.Slice(0, n));
    }

    private static int Put(Span<char> b, int at, ReadOnlySpan<char> s)
    {
        int n = Math.Min(s.Length, b.Length - at);
        s.Slice(0, n).CopyTo(b.Slice(at));
        return at + n;
    }

    private static void PrepareFromEnv()
    {
        string? v = Environment.GetEnvironmentVariable("NX_HOVER");
        string? scroll = Environment.GetEnvironmentVariable("NX_SCROLL");
        string? type = Environment.GetEnvironmentVariable("NX_TYPE");
        if (v == null && scroll == null && type == null)
        {
            return;
        }

        UiStyle.Update(tree, surface.Root);
        UiLayout.Run(tree, surface.Root, AppLoop.Info.Width / surface.Scale, AppLoop.Info.Height / surface.Scale, surface.Scale);
        UiControls.AfterLayout(tree);
        if (scroll != null && float.TryParse(scroll, NumberStyles.Float, CultureInfo.InvariantCulture, out float sy))
        {
            UiControls.ScrollTo(tree, page, 0, sy);
        }

        if (type != null)
        {
            surface.Input.Focus(tree.TextFields[tree.ControlSlot[nameField]].Input);
            surface.Input.TextInput(Encoding.UTF8.GetBytes(type));
        }

        string[]? p = v?.Split(',');
        if (p is { Length: 2 } && float.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
            float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
        {
            surface.Input.PointerMove(x / surface.Scale, y / surface.Scale);
        }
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
