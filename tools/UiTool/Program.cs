using System;
using System.Collections.Generic;
using System.IO;
using NexusStudio.AppCore.Ui;

namespace NexusStudio.UiTool;

/// <summary>
/// nexus-ui: checks and packs UI assets of a project.
///   nexus-ui check &lt;project&gt; [--verbose]          compile every .uxml, .uss and .tss under Assets and report problems
///   nexus-ui pack &lt;project&gt; &lt;out&gt; [entry.uxml...]  compile the entries and everything they use (all when none given) into a pack
///   nexus-ui kern &lt;font.ttf&gt; &lt;atlas.json&gt;          write the font's pair kerning (GPOS and kern table) into an msdf-atlas-gen JSON
///   nexus-ui gen &lt;project&gt; &lt;out.cs&gt; [namespace]     code for the app's screens from Assets/App/app.json (see AppGen)
///   nexus-ui pack-app &lt;project&gt; &lt;out&gt;              pack what the app's views and screens use, and the project's themes
///   nexus-ui files &lt;project&gt; &lt;out.txt&gt;            list what the app ships: layouts, styles, images, fonts, sounds
///   nexus-ui fonts &lt;project&gt; &lt;files.txt&gt; &lt;dir&gt;      MSDF atlases of the listed fonts and the font manifest
///   nexus-ui textures &lt;project&gt; &lt;list.txt&gt; &lt;dir&gt;   the texture import step: resize, mipmaps, GPU compression (see Textures)
/// Exit codes: 0 ok, 1 errors in the assets, 2 bad arguments.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "check")
        {
            return Check(args[1], Array.IndexOf(args, "--verbose") >= 0);
        }

        if (args.Length >= 3 && args[0] == "pack")
        {
            return Pack(args[1], args[2], args[3..]);
        }

        if (args.Length == 3 && args[0] == "kern")
        {
            return FontKerning.Run(args[1], args[2]);
        }

        if (args.Length == 3 && args[0] == "pack-app")
        {
            return PackApp(args[1], args[2]);
        }

        if (args.Length == 3 && args[0] == "files")
        {
            return AppContent.Files(args[1], args[2]);
        }

        if (args.Length >= 4 && args[0] == "fonts")
        {
            return AppContent.Fonts(args[1], args[2], args[3], args[4..]);
        }

        if (args.Length >= 4 && args[0] == "textures")
        {
            return Textures.Run(args[1], args[2], args[3], args[4..]);
        }

        if (args.Length is 3 or 4 && args[0] == "gen")
        {
            return AppGen.Run(args[1], args[2], args.Length == 4 ? args[3] : "App");
        }

        Console.Error.WriteLine("usage: nexus-ui check <project> [--verbose]");
        Console.Error.WriteLine("       nexus-ui pack <project> <out.uipack> [Assets/entry.uxml ...]");
        Console.Error.WriteLine("       nexus-ui kern <font.ttf> <atlas.json>");
        Console.Error.WriteLine("       nexus-ui gen <project> <out.cs> [namespace]");
        Console.Error.WriteLine("       nexus-ui pack-app <project> <out.uipack>");
        Console.Error.WriteLine("       nexus-ui files <project> <out.txt>");
        Console.Error.WriteLine("       nexus-ui fonts <project> <files.txt> <out-dir> [--charset file] [--atlas-gen exe] [--size px] [--default path]");
        Console.Error.WriteLine("       nexus-ui textures <project> <list.txt> <out-dir> --platform windows|android|ios|linux|web --lib <nx_texenc> [--rules file] [--report file]");
        return 2;
    }

    /// <summary>
    /// The UI an app ships: the layouts of the views in app.json, its screens (when it has its own), everything they
    /// use, and every theme (.tss) of the project, which an app loads by itself.
    /// </summary>
    private static int PackApp(string project, string output)
    {
        string manifestPath = Path.Combine(project, NexusStudio.AppCore.Views.AppManifest.DefaultPath);
        if (!File.Exists(manifestPath))
        {
            Console.Error.WriteLine(manifestPath + ": not found");
            return 1;
        }

        var manifest = NexusStudio.AppCore.Views.AppManifest.Parse(File.ReadAllText(manifestPath));
        var entries = new List<string>();
        foreach (var list in new[] { manifest.Pages, manifest.Popups, manifest.Fragments })
        {
            foreach (var e in list)
            {
                entries.Add(NexusStudio.AppCore.Views.AppManifest.UxmlPath(e.Kind, e.Id));
            }
        }

        foreach (var screen in new[] { NexusStudio.AppCore.Views.AppScreen.Loading, NexusStudio.AppCore.Views.AppScreen.Error, NexusStudio.AppCore.Views.AppScreen.Critical })
        {
            string layout = NexusStudio.AppCore.Views.AppViews.ScreenLayoutPath(screen);
            if (File.Exists(Path.Combine(project, layout)))
            {
                entries.Add(layout);
            }
        }

        foreach (string path in Find(project))
        {
            if (path.EndsWith(".tss", StringComparison.OrdinalIgnoreCase))
            {
                entries.Add(path);
            }
        }

        return Pack(project, output, entries.ToArray());
    }

    private static IEnumerable<string> Find(string project)
    {
        string assets = Path.Combine(project, "Assets");
        if (!Directory.Exists(assets))
        {
            yield break;
        }

        foreach (string f in Directory.EnumerateFiles(assets, "*.*", SearchOption.AllDirectories))
        {
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext is ".uxml" or ".uss" or ".tss")
            {
                yield return Path.GetRelativePath(project, f).Replace('\\', '/');
            }
        }
    }

    private static int Check(string project, bool verbose)
    {
        if (!Directory.Exists(Path.Combine(project, "Assets")))
        {
            Console.Error.WriteLine("no Assets folder in " + project);
            return 2;
        }

        var assets = new UiAssets(new DirectoryAssetSource(project));
        int files = 0, errors = 0, warnings = 0;
        foreach (string path in Find(project))
        {
            files++;
            IReadOnlyList<UssDiagnostic> diagnostics = path.EndsWith(".uxml", StringComparison.OrdinalIgnoreCase)
                ? assets.LoadUxml(path)!.Diagnostics
                : assets.LoadSheet(path)!.Diagnostics;
            foreach (UssDiagnostic d in diagnostics)
            {
                if (d.Severity == DiagnosticSeverity.Error)
                {
                    errors++;
                }
                else
                {
                    warnings++;
                }

                if (verbose || d.Severity == DiagnosticSeverity.Error)
                {
                    Console.WriteLine($"{path}:{d}");
                }
            }
        }

        // Every referenced sheet and template must exist.
        foreach (UxmlAsset doc in new List<UxmlAsset>(assets.Documents))
        {
            foreach (string dep in doc.Dependencies())
            {
                if (dep.EndsWith(".uxml", StringComparison.OrdinalIgnoreCase) ? assets.LoadUxml(dep) == null : assets.LoadSheet(dep) == null)
                {
                    errors++;
                    Console.WriteLine($"{doc.Path}: missing {dep}");
                }
            }
        }

        foreach (string p in assets.Problems)
        {
            if (verbose)
            {
                Console.WriteLine(p);
            }
        }

        Console.WriteLine($"{files} files, {errors} errors, {warnings} warnings");
        return errors > 0 ? 1 : 0;
    }

    private static int Pack(string project, string output, string[] entries)
    {
        var assets = new UiAssets(new DirectoryAssetSource(project));
        var queue = new Queue<string>(entries.Length > 0 ? entries : Find(project));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int errors = 0;
        while (queue.Count > 0)
        {
            string path = UiPaths.Normalize(queue.Dequeue());
            if (!seen.Add(path))
            {
                continue;
            }

            if (path.EndsWith(".uxml", StringComparison.OrdinalIgnoreCase))
            {
                UxmlAsset? doc = assets.LoadUxml(path);
                if (doc == null)
                {
                    errors++;
                    Console.WriteLine("missing " + path);
                    continue;
                }

                errors += Report(path, doc.Diagnostics);
                foreach (string dep in doc.Dependencies())
                {
                    queue.Enqueue(dep);
                }
            }
            else if (!path.StartsWith("unity-theme://", StringComparison.Ordinal))
            {
                UiStyleSheet? sheet = assets.LoadSheet(path);
                if (sheet == null)
                {
                    errors++;
                    Console.WriteLine("missing " + path);
                    continue;
                }

                errors += Report(path, sheet.Diagnostics);
            }
        }

        if (errors > 0)
        {
            Console.WriteLine($"{errors} errors; pack not written");
            return 1;
        }

        string? dir = Path.GetDirectoryName(Path.GetFullPath(output));
        if (dir != null)
        {
            Directory.CreateDirectory(dir);
        }

        var sheets = new List<UiStyleSheet>(assets.Sheets);
        var docs = new List<UxmlAsset>(assets.Documents);
        using (FileStream f = File.Create(output))
        {
            UiPack.Write(f, sheets, docs);
        }

        Console.WriteLine($"{output}: {docs.Count} documents, {sheets.Count} sheets, {new FileInfo(output).Length} bytes");
        return 0;
    }

    private static int Report(string path, IReadOnlyList<UssDiagnostic> diagnostics)
    {
        int errors = 0;
        foreach (UssDiagnostic d in diagnostics)
        {
            if (d.Severity == DiagnosticSeverity.Error)
            {
                errors++;
                Console.WriteLine($"{path}:{d}");
            }
        }

        return errors;
    }
}
