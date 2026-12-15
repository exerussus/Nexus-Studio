using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Ui;
using NexusStudio.AppCore.Views;

namespace NexusStudio.AppCore.App;

/// <summary>
/// Runs an app made of screens: opens the window, loads the fonts (the SDK's <c>fonts.json</c>), reads
/// <c>Assets/App/app.json</c>, and for each run builds the UI tree with its theme, the views, the surface and the boot
/// (under the loading screen), then gives the app its hooks (<see cref="AppHooks"/>). It handles the system back key,
/// the buttons of the error and critical screens, a restart in the same process (with a check that nothing was left
/// over) and the modules (<see cref="AppModule"/>: the game bridge, sound, <see cref="HotReloadModule"/>). One app per process: what a run builds is here for the app's code to use.
/// </summary>
public static unsafe class AppRunner
{
    // what lives as long as the process
    private static AppSpec spec;
    private static UiFontSet fonts = null!;
    private static string json = "";
    private static (int Readers, int Textures, int Surfaces) fresh;
    private static double quitAt = double.PositiveInfinity;
    private static FixedStep ticks;

    // what one run builds; a restart tears it down and builds it again
    private static EventReader clicks, signals, values, screens;
    private static int reported;

    /// <summary>The app as given to <see cref="Run"/>.</summary>
    public static ref readonly AppSpec Spec => ref spec;

    public static AppManifest Manifest { get; private set; } = null!;
    public static UiAssets Assets { get; private set; } = null!;
    public static UiTree Tree { get; private set; } = null!;
    public static int Root { get; private set; }
    public static AppViews Views { get; private set; } = null!;
    public static UiSurface Surface { get; private set; } = null!;
    public static AppBoot Boot { get; private set; } = null!;
    public static AppImages Images { get; private set; } = null!;
    public static UiFontSet Fonts => fonts;

    /// <summary>Folder the run reads its screens and images from ("" = shipped with the app).</summary>
    public static string Dir { get; private set; } = "";

    /// <summary>The fixed step of <see cref="AppHooks.Tick"/>: rate, steps given and dropped (unset without ticks).</summary>
    public static ref readonly FixedStep Ticks => ref ticks;

    /// <summary>Time of the last update of the boot and the views (where views are built and switched), µs.</summary>
    public static double UpdateMicroseconds { get; private set; }

    /// <summary>Runs the app until it quits; returns the process exit code (0 = it quit normally).</summary>
    public static int Run(in AppSpec app)
    {
        try
        {
            return RunCore(app);
        }
        catch (Exception e)
        {
            NxUtil.Log(app.Name + ": " + e);
            return 1;
        }
    }

    private static bool WindowSize(string? text, out int width, out int height)
    {
        width = height = 0;
        int x = text?.IndexOfAny(['x', 'X']) ?? -1;
        return x > 0
            && int.TryParse(text!.AsSpan(0, x), NumberStyles.None, CultureInfo.InvariantCulture, out width)
            && int.TryParse(text.AsSpan(x + 1), NumberStyles.None, CultureInfo.InvariantCulture, out height)
            && width > 0 && height > 0;
    }

    private static int RunCore(in AppSpec app)
    {
        spec = app;
        // NX_WINDOW=WxH: the window's size for a run (checks and screenshots at a given size or aspect, e.g. portrait)
        if (WindowSize(Environment.GetEnvironmentVariable("NX_WINDOW"), out int w, out int h))
        {
            (spec.Width, spec.Height) = (w, h);
        }

        AppConfig config = AppConfig.Default(spec.Title ?? spec.Name);
        (config.Width, config.Height) = (spec.Width, spec.Height);
        config.Policy.Mode = spec.Mode;
        config.Policy.Vsync = spec.Vsync;
        if (AppLoop.Init(config) != 0)
        {
            NxUtil.Log(spec.Name + ": nx_init failed");
            return 2;
        }

        var problems = new List<string>();
        UiFontSet? set = AppFiles.LoadFonts(spec.Dir, problems);
        foreach (string p in problems)
        {
            NxUtil.Log(spec.Name + ": " + p);
        }

        if (set == null && AppFiles.LoadMsdfFont(spec.FallbackFontJson, spec.FallbackFontRgba) is { } fallback)
        {
            set = new UiFontSet(fallback);
        }

        if (set == null)
        {
            NxUtil.Log(spec.Name + ": no font (" + AppFiles.FontsPath + " or " + spec.FallbackFontJson + ")");
            Nx.Shutdown();
            return 3;
        }

        fonts = set;
        string? text = AppFiles.ReadText(spec.Dir, AppManifest.DefaultPath);
        if (text == null)
        {
            NxUtil.Log(spec.Name + ": " + AppManifest.DefaultPath + " not found");
            Nx.Shutdown();
            return 4;
        }

        json = text;
        if (double.TryParse(Environment.GetEnvironmentVariable("NX_SECONDS"), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && seconds > 0)
        {
            quitAt = seconds;
        }

        if (spec.TickRate > 0 && spec.Hooks.Tick != null)
        {
            ticks = new FixedStep(spec.TickRate, spec.TickCatchUp > 0 ? spec.TickCatchUp : 4);
        }

        AppRestart.Wake = AppFrame.WakeFromAnyThread;
        Setup();
        fresh = Counts();
        for (int i = 0; i < (spec.Modules?.Length ?? 0); i++)
        {
            if (spec.Modules![i].Start != null)
            {
                spec.Modules[i].Start();
            }
        }

        var loop = new Loop();
        AppLoop.Run(ref loop, new Vector4(0, 0, 0, 1));
        for (int i = (spec.Modules?.Length ?? 0) - 1; i >= 0; i--)
        {
            if (spec.Modules![i].Stop != null)
            {
                spec.Modules[i].Stop();
            }
        }

        return 0;
    }

    /// <summary>Asks the app to quit after the current update.</summary>
    public static void Quit() => AppLoop.Quit();

    /// <summary>Builds one run of the app: assets, tree, views, surface, readers, the app's setup, the boot.</summary>
    private static void Setup()
    {
        long t0 = Stopwatch.GetTimestamp();
        Dir = spec.HotReloadDir ?? spec.Dir;
        Manifest = AppManifest.Parse(json);
        Assets = AppFiles.LoadUi(Dir, out int packBytes);
        double packMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        Tree = new UiTree(Math.Max(spec.TreeCapacity, 64)) { Fonts = fonts };
        Root = Tree.Create();
        AppManifest.UiSettings ui = Manifest.Ui;
        // before any image is loaded: colour textures follow the colour space they are loaded in
        if (Nx.SetColorSpace(ui.Linear ? Nx.ColorSpaceLinear : Nx.ColorSpaceGamma) != 0)
        {
            NxUtil.Log(spec.Name + ": no linear colour space on this device; drawing in gamma");
        }

        string? themePath = spec.Theme ?? ui.Theme;
        UiStyleSheet? theme = themePath != null ? Assets.LoadSheet(themePath) : UiTheme.Default;
        if (theme == null)
        {
            NxUtil.Log(spec.Name + ": theme " + themePath + " not found; the built-in theme is used");
            theme = UiTheme.Default;
        }

        Tree.AddStyleSheet(Root, theme);
        if ((spec.RootType ?? ui.RootType) is { } rootType)
        {
            Tree.TypeName[Root] = UiNames.Intern(rootType);
        }

        UiElementRegistry? registry = spec.Registry ?? (ui.Layers.Count + ui.SafeLayers.Count + ui.Elements.Count > 0 ? ui.MakeRegistry() : null);
        Views = new AppViews(Manifest, Tree, Root, Assets, registry);
        foreach (string type in ui.HostTypes)
        {
            Views.RegisterHostType(type);
        }

        foreach (string type in spec.HostTypes ?? Array.Empty<string>())
        {
            Views.RegisterHostType(type);
        }

        float width = spec.ReferenceWidth > 0 ? spec.ReferenceWidth : ui.ReferenceWidth > 0 ? ui.ReferenceWidth : 390;
        Surface = new UiSurface(Tree, Root) { ReferenceWidth = width };
        Images = new AppImages(Dir);
        Surface.Renderer.Images = Images;
        Views.Platform = Surface.Input.Platform;
        AppLoop.AddSurface(Surface);
        if (spec.Hooks.Click != null)
        {
            clicks = Events<UiClick>.Subscribe();
        }

        if (spec.Hooks.Signal != null)
        {
            signals = Events<AppSignal>.Subscribe();
        }

        if (spec.Hooks.Value != null)
        {
            values = Events<UiValueChanged>.Subscribe();
        }

        screens = Events<AppScreenEvent>.Subscribe();
        Boot = new AppBoot(Views);
        if (spec.Hooks.Setup != null)
        {
            spec.Hooks.Setup();
        }

        Boot.Start();
        for (int i = 0; i < (spec.Modules?.Length ?? 0); i++)
        {
            if (spec.Modules![i].Setup != null)
            {
                spec.Modules[i].Setup();
            }
        }

        reported = 0;
        ticks.Reset(); // a new run ticks from its first update
        foreach (string p in Manifest.Problems)
        {
            NxUtil.Log(spec.Name + ": " + p);
        }

        NxUtil.Log(spec.Name + ": set up in " + Ms(Stopwatch.GetElapsedTime(t0).TotalMilliseconds) + " ms; UI "
            + (packBytes > 0 ? "from app.uipack, " + packBytes + " bytes read in " + Ms(packMs) + " ms" : "from text"));
    }

    /// <summary>Everything <see cref="Setup"/> built, released in reverse order.</summary>
    private static void Teardown()
    {
        for (int i = (spec.Modules?.Length ?? 0) - 1; i >= 0; i--)
        {
            if (spec.Modules![i].Teardown != null)
            {
                spec.Modules[i].Teardown();
            }
        }

        if (spec.Hooks.Teardown != null)
        {
            spec.Hooks.Teardown();
        }

        Events<AppScreenEvent>.Unsubscribe(ref screens);
        Events<UiValueChanged>.Unsubscribe(ref values);
        Events<AppSignal>.Unsubscribe(ref signals);
        Events<UiClick>.Unsubscribe(ref clicks);
        UiMotion.CancelAll(); // they hold the old tree and the app's listeners
        AppLoop.RemoveSurface(Surface);
        Images.Dispose();
        Views.Dispose();
        Tree = null!;
        Views = null!;
        Surface = null!;
        Boot = null!;
        Images = null!;
        AppFrame.ResetTimers();
    }

    private static (int, int, int) Counts() => (EventReaders.Total, Nx.TextureLive(), AppLoop.SurfaceCount);

    private static void Restart(in RestartInfo info)
    {
        long t0 = Stopwatch.GetTimestamp();
        if (spec.Hooks.Restart != null)
        {
            spec.Hooks.Restart(info);
        }

        Teardown();
        Setup();
        (int readers, int textures, int surfaces) = Counts();
        bool clean = (readers, textures, surfaces) == fresh;
        NxUtil.Log(spec.Name + ": restart #" + info.Count + " (" + info.Reason + ") in " + Ms(Stopwatch.GetElapsedTime(t0).TotalMilliseconds) + " ms; "
            + (clean ? "nothing left over" : "LEAK: readers " + fresh.Readers + "->" + readers + ", textures " + fresh.Textures + "->" + textures + ", surfaces " + fresh.Surfaces + "->" + surfaces));
    }

    /// <summary>Problems found while setting up or building views go to the log once.</summary>
    private static void Report()
    {
        while (reported < Views.Problems.Count)
        {
            NxUtil.Log(spec.Name + ": " + Views.Problems[reported++]);
        }
    }

    private static string Ms(double ms) => ms.ToString("F1", CultureInfo.InvariantCulture);

    /// <summary>The loop's side: events, updates and frames go to the run and the app's hooks.</summary>
    private struct Loop : IApp
    {
        public void OnEvent(ref NxEvent e)
        {
            if (e.Type == NxEventType.KeyDown && !Surface.Input.KeyConsumed && e.Key is NxKey.Escape or NxKey.AcBack)
            {
                if (!Views.Back(systemKey: true) && Views.CurrentPage == Views.StartPage && Views.TopPopup.IsNone
                    && (spec.Hooks.BackAtStart == null || !spec.Hooks.BackAtStart()))
                {
                    AppLoop.Quit();
                }
            }
        }

        public void OnUpdate(in AppTime time)
        {
            if (AppRestart.TryTake(out RestartInfo info))
            {
                Restart(info);
            }

            // the app's own handlers first; the actions of layout classes run after them, in Views.Update
            if (spec.Hooks.Click != null)
            {
                foreach (ref readonly UiClick c in Events<UiClick>.Read(clicks))
                {
                    if (c.Tree == Tree.TreeId && Tree.IsAlive(c.Element))
                    {
                        spec.Hooks.Click(c.Element.Index);
                    }
                }
            }

            if (time.Now >= quitAt)
            {
                NxUtil.Log(spec.Name + ": NX_SECONDS is over");
                AppLoop.Quit();
            }

            if (ticks.IsSet)
            {
                if (AppLoop.Suspended)
                {
                    ticks.Reset();
                }
                else
                {
                    for (int n = ticks.Advance(time.Now); n > 0; n--)
                    {
                        spec.Hooks.Tick(ticks.Step);
                    }
                }
            }

            if (spec.Hooks.Update != null)
            {
                spec.Hooks.Update(time);
            }

            long t0 = Stopwatch.GetTimestamp();
            Boot.Update(time.Now);
            Views.Update(time.Now);
            UpdateMicroseconds = Stopwatch.GetElapsedTime(t0).Ticks / 10.0;
            if (spec.Hooks.Value != null)
            {
                foreach (ref readonly UiValueChanged v in Events<UiValueChanged>.Read(values))
                {
                    if (v.Tree == Tree.TreeId)
                    {
                        spec.Hooks.Value(v);
                    }
                }
            }

            // signals and screen buttons: clicks the views turned into events in this update
            if (spec.Hooks.Signal != null)
            {
                foreach (ref readonly AppSignal s in Events<AppSignal>.Read(signals))
                {
                    spec.Hooks.Signal(s);
                }
            }

            foreach (ref readonly AppScreenEvent s in Events<AppScreenEvent>.Read(screens))
            {
                if (s.Action == AppScreenAction.Reboot)
                {
                    AppRestart.Request(RestartReason.Critical);
                }
                else if (s.Action == AppScreenAction.Quit)
                {
                    AppLoop.Quit();
                }
            }

            double wake = Math.Min(Math.Min(Views.NextWake, Boot.NextWake), Math.Min(quitAt, ticks.Next));
            if (spec.Hooks.LateUpdate != null)
            {
                wake = Math.Min(wake, spec.Hooks.LateUpdate(time));
            }

            if (spec.Modules != null)
            {
                for (int i = 0; i < spec.Modules.Length; i++)
                {
                    if (spec.Modules[i].Update != null)
                    {
                        wake = Math.Min(wake, spec.Modules[i].Update());
                    }
                }
            }

            if (AppRestart.IsRequested)
            {
                wake = time.Now;
            }

            // an update, not a frame: one is drawn then only if something changed on screen
            if (!double.IsPositiveInfinity(wake))
            {
                AppFrame.TickAt(wake);
            }

            Report();
        }

        public void OnFrame(ref FrameContext frame)
        {
            frame.Draw(Surface);
            if (spec.Hooks.Frame != null)
            {
                spec.Hooks.Frame(ref frame);
            }

            if (spec.Modules != null)
            {
                for (int i = 0; i < spec.Modules.Length; i++)
                {
                    if (spec.Modules[i].AfterFrame != null)
                    {
                        spec.Modules[i].AfterFrame();
                    }
                }
            }
        }

        public void OnSuspend()
        {
        }

        public void OnResume()
        {
        }
    }
}
