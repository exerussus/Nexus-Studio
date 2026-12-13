using System;
using System.Collections.Generic;
using System.Globalization;
using NexusStudio.AppCore;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Ui;

namespace NexusStudio.AppDemo;

/// <summary>
/// The screens of another project instead of the demo's own: a folder with app.rsp and the project's Assets/ tree
/// (Assets/App/app.json included). On a desktop NX_APP names the folder; on Android it is packed into the APK
/// (-p:NxApp=folder). app.rsp takes one argument per line: --theme Assets/x.tss, --ref-width 390,
/// --element Type=class1,class2[/labelClass], --layer Type, --safe-layer Type, --host-type Type.
/// Its views have no hooks: a flow (flow.txt) drives them.
/// </summary>
internal sealed class ExternalApp
{
    public required string Dir;
    public string? Theme;
    public float ReferenceWidth;
    public required UiElementRegistry Registry;
    public readonly List<string> HostTypes = new();

    public static ExternalApp? Load(string dir)
    {
        string? rsp = AppFiles.ReadText(dir, "app.rsp");
        if (rsp == null)
        {
            return null;
        }

        var app = new ExternalApp { Dir = dir, Registry = UiElementRegistry.CreateDefault() };
        var args = new List<string>();
        foreach (string line in rsp.Split('\n'))
        {
            string l = line.Trim();
            if (l.Length > 0 && l[0] != '#')
            {
                args.Add(l);
            }
        }

        for (int i = 0; i < args.Count; i++)
        {
            string Next() => i + 1 < args.Count ? args[++i] : "";
            switch (args[i])
            {
                case "--theme": app.Theme = Next(); break;
                case "--ref-width": float.TryParse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture, out app.ReferenceWidth); break;
                case "--element": app.Registry.RegisterStandIn(Next()); break;
                case "--layer": app.Registry.Register(Next(), UiElementRegistry.Layer(false)); break;
                case "--safe-layer": app.Registry.Register(Next(), UiElementRegistry.Layer(true)); break;
                case "--host-type": app.HostTypes.Add(Next()); break;
                default: NxUtil.Log("appdemo: app.rsp: unknown argument " + args[i]); break;
            }
        }

        return app;
    }
}
