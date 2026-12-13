using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Ui;

namespace NexusStudio.UiGallery;

/// <summary>
/// Preview mode: the gallery shows one screen of another project instead of its own, to measure it on a device.
/// It starts when a folder holds preview.rsp next to the project's Assets/ tree: on a desktop the folder named by
/// NX_PREVIEW, on Android the APK assets (built with -p:NxPreview=folder). preview.rsp takes the arguments of
/// nexus-uishot, one per line: --theme, --ref-width, --element, --layer, --safe-layer and
/// name=Assets/screen.uxml, and --bench (see <see cref="Bench"/>); the first screen is shown (NX_PREVIEW_SCREEN=name picks another). Other options are ignored.
/// </summary>
internal sealed class Preview
{
    public required string Dir;
    public required string Screen;
    public string? Theme;
    public float ReferenceWidth;
    /// <summary>--bench: the scripted measurement of <see cref="Bench"/>.</summary>
    public bool Bench;
    public required UiElementRegistry Registry;

    /// <summary>The preview of a folder ("" = APK assets), or null when it has no preview.rsp.</summary>
    public static Preview? Load(string dir)
    {
        byte[]? rsp = PreviewFiles.Read(dir, "preview.rsp");
        if (rsp == null)
        {
            return null;
        }

        string? pick = Environment.GetEnvironmentVariable("NX_PREVIEW_SCREEN");
        var registry = UiElementRegistry.CreateDefault();
        string? theme = null, screen = null;
        float refWidth = 0;
        bool bench = false;
        var args = new List<string>();
        foreach (string line in Encoding.UTF8.GetString(rsp).Split('\n'))
        {
            string l = line.Trim();
            if (l.Length > 0 && l[0] != '#')
            {
                args.Add(l);
            }
        }

        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Count ? args[++i] : "";
            switch (a)
            {
                case "--theme": theme = Next(); break;
                case "--ref-width": float.TryParse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture, out refWidth); break;
                case "--element": registry.RegisterStandIn(Next()); break;
                case "--layer": registry.Register(Next(), UiElementRegistry.Layer(false)); break;
                case "--safe-layer": registry.Register(Next(), UiElementRegistry.Layer(true)); break;
                case "--bench": bench = true; break;
                case "--project" or "--size" or "--out": Next(); break;
                default:
                    int eq = a.IndexOf('=');
                    if (eq > 0 && (screen == null && pick == null || pick == a.Substring(0, eq)))
                    {
                        screen = a.Substring(eq + 1);
                    }

                    break;
            }
        }

        if (screen == null)
        {
            NxUtil.Log("uigallery: preview.rsp names no screen" + (pick != null ? " called " + pick : ""));
            return null;
        }

        return new Preview { Dir = dir, Screen = screen, Theme = theme, ReferenceWidth = refWidth, Registry = registry, Bench = bench };
    }
}

/// <summary>Files of the gallery: APK assets / files next to the executable, or a folder given by an absolute path.</summary>
internal static class PreviewFiles
{
    public static byte[]? Read(string dir, string path)
    {
        if (dir.Length == 0)
        {
            return NxUtil.LoadFile(path);
        }

        string full = Path.Combine(dir, path);
        return File.Exists(full) ? File.ReadAllBytes(full) : null;
    }
}
