using System;
using System.Diagnostics;
using System.Numerics;
using NexusStudio.AppCore;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Ui;
using NexusStudio.AppCore.Views;
#if NX_AUDIO
using NexusStudio.AppCore.Audio;
#endif
#if NX_BRIDGE
using NexusStudio.AppCore.Bridge;
#endif

namespace NexusStudio.AppDemo;

/// <summary>
/// The app demo: screens described by Assets/App/app.json (a login page, a world page with a fragment, a settings
/// popup, a loading screen between pages), with code from the generated partial classes (see Screens.cs), a boot
/// under the loading screen, signal buttons, the error and critical screens and a restart in the same process.
/// NX_APP=folder shows another project's screens instead (see <see cref="ExternalApp"/>); a flow (see
/// <see cref="Flow"/>) walks through the screens and measures each step. The system back key is «back»; on the
/// start page with nothing open it closes the app.
/// </summary>
internal struct DemoApp : IApp
{
    // what lives as long as the process: the font, the flow, the leak check's first counts
    private static UiFont font = null!;
    private static ExternalApp? external;
    private static Flow? flow;
    private static string? json;
    private static (int Readers, int Textures, int Surfaces) fresh;

    // what one run of the app builds; a restart tears it down and builds it again
    private static UiTree tree = null!;
    private static UiSurface surface = null!;
    private static AppViews views = null!;
    private static AppBoot boot = null!;
    private static AppImages images = null!;
    private static EventReader clicks, signals, screens;
#if NX_AUDIO
    private static EventReader values;
#endif
#if NX_HOTRELOAD
    private static AppHotReload? reload;
    private static string? watch;
#endif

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

        UiFont? loaded = AppFiles.LoadMsdfFont("assets/font.json", "assets/font.rgba");
        if (loaded == null)
        {
            NxUtil.Log("appdemo: font not found");
            Nx.Shutdown();
            return 3;
        }

        font = loaded;
        external = ExternalApp.Load(Environment.GetEnvironmentVariable("NX_APP") ?? "");
        json = AppFiles.ReadText(external?.Dir ?? "", AppManifest.DefaultPath);
        if (json == null)
        {
            NxUtil.Log("appdemo: " + AppManifest.DefaultPath + " not found");
            Nx.Shutdown();
            return 4;
        }

#if NX_HOTRELOAD
        // NX_HOTRELOAD=<project folder>: read the screens from the sources and reload them on change (builds with NxHotReload)
        watch = external == null ? Environment.GetEnvironmentVariable("NX_HOTRELOAD") : null;
#endif
        AppRestart.Wake = AppFrame.WakeFromAnyThread;
        Setup();
        fresh = Counts();
        flow = Flow.Load(external?.Dir ?? "");
        if (double.TryParse(Environment.GetEnvironmentVariable("NX_SECONDS"), System.Globalization.CultureInfo.InvariantCulture, out double seconds) && seconds > 0)
        {
            quitAt = seconds;
        }

#if NX_AUDIO
        StartAudio(external?.Dir ?? "");
#endif
#if NX_BRIDGE
#if NX_AUDIO
        AudioCommands.Register(GameBridge.Commands);
#endif
        GameBridge.Start("appdemo");
#endif
        var app = new DemoApp();
        AppLoop.Run(ref app, new Vector4(0, 0, 0, 1));
#if NX_BRIDGE
        GameBridge.Stop();
#endif
#if NX_AUDIO
        AppAudio.Stop();
#endif
        return 0;
    }

#if NX_AUDIO
    /// <summary>The sound catalog (Assets/App/sounds.json) and its clips; the module lives across restarts.</summary>
    private static void StartAudio(string dir)
    {
        long t0 = Stopwatch.GetTimestamp();
        string? json = AppFiles.ReadText(dir, SoundCatalog.DefaultPath);
        if (json == null)
        {
            NxUtil.Log("appdemo: no " + SoundCatalog.DefaultPath + ", no sound");
            return;
        }

        bool on = AppAudio.Start(SoundCatalog.Parse(json), path => AppFiles.Read(dir, path));
        NxAudioStats st = AppAudio.Stats();
        NxUtil.Log("appdemo: sound " + (on ? "on" : "off") + ", " + AppAudio.Count + " events, " + st.Clips + " clips ("
            + (st.ClipBytes / 1024) + " KB decoded) in " + Stopwatch.GetElapsedTime(t0).TotalMilliseconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " ms");
        foreach (string p in AppAudio.Problems)
        {
            NxUtil.Log("appdemo: sound: " + p);
        }
    }

#endif
    /// <summary>Builds one run of the app: assets, tree, views, surface, readers, the boot.</summary>
    private static void Setup()
    {
        long t0 = Stopwatch.GetTimestamp();
        string dir = external?.Dir ?? "";
#if NX_HOTRELOAD
        dir = watch ?? dir;
#endif
        UiAssets assets = AppFiles.LoadUi(dir, out int packBytes);
        double packMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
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

        views = new AppViews(AppManifest.Parse(json!), tree, root, assets, external?.Registry);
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
            LoginPage.Reset();
            WorldPage.Reset();
        }

        surface = new UiSurface(tree, root) { ReferenceWidth = external is { ReferenceWidth: > 0 } ? external.ReferenceWidth : 390 };
        images = new AppImages(dir);
        surface.Renderer.Images = images;
        views.Platform = surface.Input.Platform;
        AppLoop.AddSurface(surface);
        clicks = Events<UiClick>.Subscribe();
        signals = Events<AppSignal>.Subscribe();
        screens = Events<AppScreenEvent>.Subscribe();
#if NX_AUDIO
        values = Events<UiValueChanged>.Subscribe();
#endif
        boot = new AppBoot(views);
        Boot.Add(boot);
        boot.Start();
        reported = 0;
#if NX_BRIDGE
        GameBridge.Target.Surface = surface;
        GameBridge.Target.Views = views;
        GameBridge.Target.Boot = boot;
#endif
#if NX_HOTRELOAD
        if (watch != null)
        {
            reload = new AppHotReload(watch, assets, views, AppFrame.WakeFromAnyThread);
            NxUtil.Log("appdemo: hot reload " + (reload.Active ? "watches " + watch : "has no Assets/ in " + watch));
        }
#endif
        NxUtil.Log("appdemo: set up in " + Stopwatch.GetElapsedTime(t0).TotalMilliseconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " ms; UI "
            + (packBytes > 0 ? "from app.uipack, " + packBytes + " bytes read in " + packMs.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " ms" : "from text"));
    }

    /// <summary>Everything <see cref="Setup"/> built, released in reverse order.</summary>
    private static void Teardown()
    {
#if NX_HOTRELOAD
        reload?.Dispose();
        reload = null;
#endif
        Events<AppScreenEvent>.Unsubscribe(ref screens);
#if NX_AUDIO
        Events<UiValueChanged>.Unsubscribe(ref values);
#endif
        Events<AppSignal>.Unsubscribe(ref signals);
        Events<UiClick>.Unsubscribe(ref clicks);
        AppLoop.RemoveSurface(surface);
        images.Dispose();
        views.Dispose();
        tree = null!;
        views = null!;
        surface = null!;
        boot = null!;
        AppFrame.ResetTimers();
    }

    private static (int, int, int) Counts() => (EventReaders.Total, Nx.TextureLive(), AppLoop.SurfaceCount);

    private static void Restart(in RestartInfo info)
    {
        long t0 = Stopwatch.GetTimestamp();
        if (external == null && info.Reason == RestartReason.User)
        {
            WorldPage.CarryOver();
        }

        Teardown();
        Setup();
        (int readers, int textures, int surfaces) = Counts();
        bool clean = (readers, textures, surfaces) == fresh;
        NxUtil.Log("appdemo: restart #" + info.Count + " (" + info.Reason + ") in "
            + Stopwatch.GetElapsedTime(t0).TotalMilliseconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " ms; "
            + (clean ? "nothing left over" : "LEAK: readers " + fresh.Readers + "->" + readers + ", textures " + fresh.Textures + "->" + textures + ", surfaces " + fresh.Surfaces + "->" + surfaces));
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
        if (AppRestart.TryTake(out RestartInfo info))
        {
            Restart(info);
        }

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
        boot.Update(time.Now);
        views.Update(time.Now);
        flow?.TrackUpdate(Flow.Microseconds(Stopwatch.GetTimestamp() - t0));

#if NX_AUDIO
        // the settings popup: the sound toggle and the volume slider
        foreach (ref readonly UiValueChanged v in Events<UiValueChanged>.Read(values))
        {
            if (v.Is(tree, SettingsPopup.E.Sound))
            {
                AppAudio.Muted = v.Value < 0.5f;
            }
            else if (v.Is(tree, SettingsPopup.E.Volume))
            {
                AppAudio.MasterVolume = v.Value / 100f;
            }
        }

#endif
        // signals and screen buttons: clicks the views turned into events in this update
        foreach (ref readonly AppSignal s in Events<AppSignal>.Read(signals))
        {
            OnSignal(s);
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

        // the flow acts like the app's own code: what it asks for runs at the next views.Update
        double wake = flow?.Update(time.Now, views, boot.State == BootState.Running || AppRestart.IsRequested) ?? double.PositiveInfinity;
        wake = Math.Min(Math.Min(Math.Min(wake, views.NextWake), boot.NextWake), quitAt);
#if NX_HOTRELOAD
        wake = Math.Min(wake, reload?.NextWake ?? double.PositiveInfinity);
#endif
#if NX_BRIDGE
        GameBridge.Update();
        wake = Math.Min(wake, GameBridge.NextWake);
#endif
#if NX_AUDIO
        AppAudio.Update();
        wake = Math.Min(wake, AppAudio.NextWake);
#endif
        if (AppRestart.IsRequested)
        {
            wake = time.Now;
        }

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
#if NX_BRIDGE
        GameBridge.AfterFrame();
#endif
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

    private static void OnSignal(in AppSignal s)
    {
        if (external != null)
        {
            NxUtil.Log("appdemo: signal " + UiNames.Get(s.Id));
            return;
        }

        if (s.Id == Signals.Restart)
        {
            AppRestart.Request(RestartReason.User);
        }
        else
        {
            WorldPage.Signal(views, s);
        }
    }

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
