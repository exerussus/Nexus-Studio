using System;
using NexusStudio.AppCore;
using NexusStudio.AppCore.App;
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
/// under the loading screen, signal buttons, the error and critical screens and a restart in the same process —
/// all run by <see cref="AppRunner"/>; this file holds only the demo's hooks. NX_APP=folder shows another project's
/// screens instead (see <see cref="ExternalApp"/>); a flow (see <see cref="Flow"/>) walks through the screens and
/// measures each step.
/// </summary>
internal static unsafe class DemoApp
{
    private static ExternalApp? external;
    private static Flow? flow;

    public static int Run()
    {
        external = ExternalApp.Load(Environment.GetEnvironmentVariable("NX_APP") ?? "");
        AppSpec spec = AppSpec.Default("appdemo");
        spec.Title = "Nexus App Demo";
        (spec.Width, spec.Height) = (430, 880); // a phone-shaped window on a desktop
        spec.Hooks = new AppHooks { Setup = &Setup, Restart = &Restart, LateUpdate = &LateUpdate, Frame = &Frame };
        if (external != null)
        {
            spec.Dir = external.Dir;
            spec.Theme = external.Theme;
            spec.ReferenceWidth = external.ReferenceWidth;
            spec.Registry = external.Registry;
            spec.HostTypes = external.HostTypes.ToArray();
            spec.RootType = "UIDocumentRootElement";
            spec.Hooks.Signal = &ExternalSignal;
        }
        else
        {
            spec.Hooks.Click = &Click;
            spec.Hooks.Signal = &Signal;
#if NX_AUDIO
            spec.Hooks.Value = &Value;
#endif
        }

#if NX_HOTRELOAD
        // NX_HOTRELOAD=<project folder>: read the screens from the sources and reload them on change (builds with NxHotReload)
        spec.HotReloadDir = external == null ? Environment.GetEnvironmentVariable("NX_HOTRELOAD") : null;
#endif
        var modules = new System.Collections.Generic.List<AppModule>();
#if NX_HOTRELOAD
        modules.Add(HotReloadModule.Create());
#endif
#if NX_AUDIO
        modules.Add(AudioModule.Create());
#endif
#if NX_BRIDGE
#if NX_AUDIO
        AudioCommands.Register(GameBridge.Commands);
#endif
        modules.Add(BridgeModule.Create("appdemo"));
#endif
        spec.Modules = modules.ToArray();
        flow = Flow.Load(external?.Dir ?? "");
        return AppRunner.Run(spec);
    }

    private static void Setup()
    {
        if (external == null)
        {
            Views.Connect(AppRunner.Views);
            LoginPage.Reset();
            WorldPage.Reset();
        }

        Boot.Add(AppRunner.Boot);
    }

    private static void Restart(in RestartInfo info)
    {
        if (external == null && info.Reason == RestartReason.User)
        {
            WorldPage.CarryOver();
        }
    }

    private static void Click(int e)
    {
        AppViews views = AppRunner.Views;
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

    private static void Signal(in AppSignal s)
    {
        if (s.Id == Signals.Restart)
        {
            AppRestart.Request(RestartReason.User);
        }
        else
        {
            WorldPage.Signal(AppRunner.Views, s);
        }
    }

    private static void ExternalSignal(in AppSignal s) => NxUtil.Log("appdemo: signal " + UiNames.Get(s.Id));

#if NX_AUDIO
    /// <summary>The settings popup: the sound toggle and the volume slider.</summary>
    private static void Value(in UiValueChanged v)
    {
        UiTree tree = AppRunner.Tree;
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
    /// <summary>The flow acts like the app's own code: what it asks for runs at the next views' update.</summary>
    private static double LateUpdate(in AppTime time)
    {
        if (flow == null)
        {
            return double.PositiveInfinity;
        }

        flow.TrackUpdate(AppRunner.UpdateMicroseconds);
        return flow.Update(time.Now, AppRunner.Views, AppRunner.Boot.State == BootState.Running || AppRestart.IsRequested);
    }

    private static void Frame(ref FrameContext frame)
    {
        if (flow?.Shot is { } shot)
        {
            fixed (byte* path = shot)
            {
                Nx.Capture(path);
            }

            flow.Shot = null;
        }
    }
}
