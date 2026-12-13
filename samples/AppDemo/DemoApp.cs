using System;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using NexusStudio.AppCore;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Ui;
using NexusStudio.AppCore.Views;

namespace NexusStudio.AppDemo;

/// <summary>
/// The app demo: screens described by Assets/App/app.json (a login page, a world page with a fragment, a settings
/// popup, a loading screen between pages), with code from the generated partial classes (see Screens.cs).
/// NX_APP=folder shows another project's screens instead (see <see cref="ExternalApp"/>); a flow (see
/// <see cref="Flow"/>) walks through the screens and measures each step. The system back key is «back»; on the
/// start page with nothing open it closes the app.
/// </summary>
internal struct DemoApp : IApp
{
    private static UiTree tree = null!;
    private static UiSurface surface = null!;
    private static AppViews views = null!;
    private static ExternalApp? external;
    private static Flow? flow;
    private static EventReader clicks;

    public static int Run()
    {
        try
        {
            return RunCore();
        }
        catch (Exception e)
        {
            NxUtil.Log("appdemo: " + e);
            return 1;
        }
    }

    private static int RunCore()
    {
        AppConfig config = AppConfig.Default("Nexus App Demo");
        (config.Width, config.Height) = (430, 880); // a phone-shaped window on a desktop
        config.Policy.Mode = FrameMode.OnDemand;
        config.Policy.Vsync = Environment.GetEnvironmentVariable("NX_VSYNC") != "0";
        if (AppLoop.Init(config) != 0)
        {
            NxUtil.Log("appdemo: nx_init failed");
            return 2;
        }

        UiFont? font = AppFiles.LoadMsdfFont("assets/font.json", "assets/font.rgba");
        if (font == null)
        {
            NxUtil.Log("appdemo: font not found");
            Nx.Shutdown();
            return 3;
        }

        external = ExternalApp.Load(Environment.GetEnvironmentVariable("NX_APP") ?? "");
        string dir = external?.Dir ?? "";
        string? json = AppFiles.ReadText(dir, AppManifest.DefaultPath);
        if (json == null)
        {
            NxUtil.Log("appdemo: " + AppManifest.DefaultPath + " not found");
            Nx.Shutdown();
            return 4;
        }

        // NX_HOTRELOAD=<project folder>: read the screens from the sources and reload them on change (builds with NxHotReload)
#if NX_HOTRELOAD
        string? watch = Environment.GetEnvironmentVariable("NX_HOTRELOAD");
        if (watch != null && external == null)
        {
            dir = watch;
        }
#endif
        var assets = new UiAssets(new AppAssetSource(dir));
        tree = new UiTree(2048) { Fonts = new UiFontSet(font) };
        int root = tree.Create();
        UiStyleSheet? theme = external?.Theme != null ? assets.LoadSheet(external.Theme) : UiTheme.Default;
        if (theme != null)
        {
            tree.AddStyleSheet(root, theme);
        }

        if (external != null)
        {
            tree.TypeName[root] = UiNames.Intern("UIDocumentRootElement");
        }

        views = new AppViews(AppManifest.Parse(json), tree, root, assets, external?.Registry);
        if (external != null)
        {
            foreach (string type in external.HostTypes)
            {
                views.RegisterHostType(type);
            }
        }
        else
        {
            Views.Connect(views);
        }

        surface = new UiSurface(tree, root) { ReferenceWidth = external is { ReferenceWidth: > 0 } ? external.ReferenceWidth : 390 };
        surface.Renderer.Images = new AppImages(dir);
        AppLoop.AddSurface(surface);
        clicks = Events<UiClick>.Subscribe();
        views.Start();
        Report();
        flow = Flow.Load(dir);
        if (double.TryParse(Environment.GetEnvironmentVariable("NX_SECONDS"), System.Globalization.CultureInfo.InvariantCulture, out double seconds) && seconds > 0)
        {
            quitAt = seconds;
        }
#if NX_HOTRELOAD
        if (watch != null)
        {
            reload = new AppHotReload(watch, assets, views, AppFrame.WakeFromAnyThread);
            NxUtil.Log("appdemo: hot reload " + (reload.Active ? "watches " + watch : "has no Assets/ in " + watch));
        }
#endif

        var app = new DemoApp();
        AppLoop.Run(ref app, new Vector4(0, 0, 0, 1));
        return 0;
    }

    public void OnEvent(ref NxEvent e)
    {
        if (e.Type == NxEventType.KeyDown && !surface.Input.KeyConsumed && e.Key is NxKey.Escape or NxKey.AcBack)
        {
            if (!views.Back(systemKey: true) && views.CurrentPage == views.StartPage && views.TopPopup.IsNone)
            {
                AppLoop.Quit();
            }
        }
    }

    public void OnUpdate(in AppTime time)
    {
        // the app's own handlers first; the actions of layout classes run after them, in views.Update
        foreach (ref readonly UiClick c in Events<UiClick>.Read(clicks))
        {
            if (external == null && c.Tree == tree.TreeId && tree.IsAlive(c.Element))
            {
                Click(c.Element.Index);
            }
        }

        if (time.Now >= quitAt)
        {
            NxUtil.Log("appdemo: NX_SECONDS is over" + (flow != null ? ", flow at: " + flow.Where(views) : ""));
            AppLoop.Quit();
        }

#if NX_HOTRELOAD
        if (reload != null && reload.Apply(time.Now) > 0)
        {
            foreach (string line in reload.Log)
            {
                NxUtil.Log("appdemo: " + line);
            }

            Report();
        }
#endif
        long t0 = Stopwatch.GetTimestamp();
        views.Update(time.Now);
        flow?.TrackUpdate(Flow.Microseconds(Stopwatch.GetTimestamp() - t0));

        // the flow acts like the app's own code: what it asks for runs at the next views.Update
        double wake = flow?.Update(time.Now, views) ?? double.PositiveInfinity;
        wake = Math.Min(Math.Min(wake, views.NextWake), quitAt);
#if NX_HOTRELOAD
        wake = Math.Min(wake, reload?.NextWake ?? double.PositiveInfinity);
#endif
        if (!double.IsPositiveInfinity(wake))
        {
            AppFrame.WakeAt(wake);
        }

        Report();
    }

    public unsafe void OnFrame(ref FrameContext frame)
    {
        frame.Draw(surface);
        if (flow?.Shot is { } shot)
        {
            fixed (byte* path = shot)
            {
                Nx.Capture(path);
            }

            flow.Shot = null;
        }
    }

    public void OnSuspend()
    {
    }

    public void OnResume()
    {
    }

    private static void Click(int e)
    {
        if (e == LoginPage.E.Enter)
        {
            LoginPage.Enter(views);
        }
        else if (e == WorldPage.E.Add)
        {
            WorldPage.Add(views);
        }
        else if (e == WorldPage.E.Logout)
        {
            WorldPage.LogOut(views);
        }
    }

#if NX_HOTRELOAD
    private static AppHotReload? reload;
#endif

    /// <summary>NX_SECONDS: quit after this time (a limit for scripted runs).</summary>
    private static double quitAt = double.PositiveInfinity;

    /// <summary>Problems found while setting up or building views go to the log once.</summary>
    private static int reported;

    private static void Report()
    {
        while (reported < views.Problems.Count)
        {
            NxUtil.Log("appdemo: " + views.Problems[reported++]);
        }
    }
}
