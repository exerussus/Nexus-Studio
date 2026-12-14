using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using NexusStudio.AppCore.Audio;
using NexusStudio.AppCore.Ui;
using NexusStudio.AppCore.Views;

namespace NexusStudio.UiTool;

/// <summary>
/// What an app ships, found from what it uses: <c>files</c> lists the app's layouts, styles and themes (text), the
/// images and fonts they point to, app.json and the sound catalog with its clips; <c>fonts</c> makes an MSDF atlas
/// for each font in such a list and writes the font manifest the app runner loads.
/// </summary>
internal static class AppContent
{
    /// <summary>nexus-ui files &lt;project&gt; &lt;out.txt&gt;: one "kind path" per line, kind = text, file, font or sound.</summary>
    public static int Files(string project, string output)
    {
        string manifestPath = Path.Combine(project, AppManifest.DefaultPath);
        if (!File.Exists(manifestPath))
        {
            Console.Error.WriteLine(manifestPath + ": not found");
            return 1;
        }

        AppManifest manifest = AppManifest.Parse(File.ReadAllText(manifestPath));
        var assets = new UiAssets(new DirectoryAssetSource(project));
        var queue = new Queue<string>(Entries(project, manifest));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var text = new SortedSet<string>(StringComparer.Ordinal);
        var urls = new SortedSet<string>(StringComparer.Ordinal);
        int missing = 0;
        while (queue.Count > 0)
        {
            string next = queue.Dequeue();
            if (next.StartsWith("unity-theme://", StringComparison.Ordinal))
            {
                continue; // the engine's built-in theme
            }

            string path = UiPaths.Normalize(next);
            if (!seen.Add(path))
            {
                continue;
            }

            if (path.EndsWith(".uxml", StringComparison.OrdinalIgnoreCase))
            {
                UxmlAsset? doc = assets.LoadUxml(path);
                if (doc == null)
                {
                    missing++;
                    Console.WriteLine("missing " + path);
                    continue;
                }

                text.Add(path);
                foreach (string dep in doc.Dependencies())
                {
                    queue.Enqueue(dep);
                }

                urls.UnionWith(doc.InlineUrls());
            }
            else
            {
                UiStyleSheet? sheet = assets.LoadSheet(path);
                if (sheet == null)
                {
                    missing++;
                    Console.WriteLine("missing " + path);
                    continue;
                }

                text.Add(path);
                foreach (string import in sheet.Imports)
                {
                    queue.Enqueue(UiPaths.Resolve(path, import));
                }

                urls.UnionWith(sheet.Urls());
            }
        }

        var lines = new List<string> { "file " + AppManifest.DefaultPath };
        foreach (string t in text)
        {
            lines.Add("text " + t);
        }

        foreach (string u in urls)
        {
            if (!File.Exists(Path.Combine(project, u)))
            {
                missing++;
                Console.WriteLine("missing " + u + " (a style points to it)");
                continue;
            }

            lines.Add((IsFont(u) ? "font " : "file ") + u);
        }

        string sounds = Path.Combine(project, SoundCatalog.DefaultPath);
        if (File.Exists(sounds))
        {
            SoundCatalog cat = SoundCatalog.Parse(File.ReadAllText(sounds));
            lines.Add("sound " + SoundCatalog.DefaultPath);
            var clips = new SortedSet<string>(StringComparer.Ordinal);
            foreach (SoundEntry s in cat.Sounds)
            {
                foreach (SoundClip c in s.Clips)
                {
                    clips.Add(cat.ClipsRoot.TrimEnd('/') + "/" + c.File);
                }
            }

            foreach (string c in clips)
            {
                if (File.Exists(Path.Combine(project, c)))
                {
                    lines.Add("sound " + c);
                }
            }
        }

        WriteIfChanged(output, lines);
        Console.WriteLine(output + ": " + text.Count + " layouts and styles, " + (lines.Count - text.Count - 1) + " other files" + (missing > 0 ? ", " + missing + " missing" : ""));
        return missing > 0 ? 1 : 0;
    }

    /// <summary>The views' layouts, the app's own screens and its themes (the one app.json names, otherwise every .tss).</summary>
    private static IEnumerable<string> Entries(string project, AppManifest manifest)
    {
        foreach (List<AppManifest.Entry> list in new[] { manifest.Pages, manifest.Popups, manifest.Fragments })
        {
            foreach (AppManifest.Entry e in list)
            {
                yield return AppManifest.UxmlPath(e.Kind, e.Id);
            }
        }

        foreach (AppScreen screen in new[] { AppScreen.Loading, AppScreen.Error, AppScreen.Critical })
        {
            string layout = AppViews.ScreenLayoutPath(screen);
            if (File.Exists(Path.Combine(project, layout)))
            {
                yield return layout;
            }
        }

        if (manifest.Ui.Theme != null)
        {
            yield return manifest.Ui.Theme;
            yield break;
        }

        string assets = Path.Combine(project, "Assets");
        foreach (string f in Directory.EnumerateFiles(assets, "*.tss", SearchOption.AllDirectories))
        {
            yield return Path.GetRelativePath(project, f).Replace('\\', '/');
        }
    }

    private static bool IsFont(string path) => path.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".otf", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// nexus-ui fonts &lt;project&gt; &lt;files.txt&gt; &lt;out-dir&gt; [--charset file] [--atlas-gen exe] [--size px] [--default path]:
    /// an MTSDF atlas (PNG + JSON with kerning) per "font" line of the list, made again only when the font or the
    /// charset is newer, and &lt;out-dir&gt;/fonts.json. The default font: --default, else the first font the
    /// app's theme names, else the first font.
    /// </summary>
    public static int Fonts(string project, string list, string outDir, string[] options)
    {
        string? charset = Option(options, "--charset");
        string atlasGen = Option(options, "--atlas-gen") ?? "msdf-atlas-gen";
        string size = Option(options, "--size") ?? "32";
        string? defaultFont = Option(options, "--default");
        var fonts = new List<string>();
        foreach (string line in File.ReadAllLines(list))
        {
            if (line.StartsWith("font ", StringComparison.Ordinal))
            {
                fonts.Add(line.Substring(5));
            }
        }

        string atlasDir = Path.Combine(outDir, "fonts");
        Directory.CreateDirectory(atlasDir);
        var json = new StringBuilder("{\n");
        defaultFont ??= ThemeFont(project, fonts) ?? (fonts.Count > 0 ? fonts[0] : null);
        if (defaultFont != null)
        {
            json.Append("  \"default\": \"").Append(defaultFont).Append("\",\n");
        }

        json.Append("  \"fonts\": [");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int made = 0;
        for (int i = 0; i < fonts.Count; i++)
        {
            string font = fonts[i];
            string ttf = Path.Combine(project, font);
            string name = Path.GetFileNameWithoutExtension(font);
            for (int n = 2; !names.Add(name); n++)
            {
                name = Path.GetFileNameWithoutExtension(font) + "-" + n;
            }

            string png = Path.Combine(atlasDir, name + ".png");
            string meta = Path.Combine(atlasDir, name + ".json");
            DateTime source = File.GetLastWriteTimeUtc(ttf);
            if (charset != null && File.GetLastWriteTimeUtc(charset) > source)
            {
                source = File.GetLastWriteTimeUtc(charset);
            }

            if (!File.Exists(png) || !File.Exists(meta) || File.GetLastWriteTimeUtc(meta) < source)
            {
                int code = MakeAtlas(atlasGen, ttf, charset, size, png, meta);
                if (code != 0)
                {
                    return code;
                }

                made++;
            }

            json.Append(i == 0 ? "\n" : ",\n").Append("    { \"font\": \"").Append(font).Append("\", \"atlas\": \"fonts/").Append(name)
                .Append(".json\", \"image\": \"fonts/").Append(name).Append(".png\" }");
        }

        // atlases of fonts the app no longer uses do not ship
        foreach (string f in Directory.EnumerateFiles(atlasDir))
        {
            if (!names.Contains(Path.GetFileNameWithoutExtension(f)))
            {
                File.Delete(f);
            }
        }

        json.Append(fonts.Count > 0 ? "\n  ]\n}\n" : "]\n}\n");
        WriteIfChanged(Path.Combine(outDir, "fonts.json"), new List<string> { json.ToString().TrimEnd('\n') });
        Console.WriteLine(outDir + ": " + fonts.Count + " fonts (" + made + " atlases made)");
        return 0;
    }

    private static int MakeAtlas(string atlasGen, string ttf, string? charset, string size, string png, string meta)
    {
        var start = new ProcessStartInfo(atlasGen) { UseShellExecute = false };
        foreach (string a in new[] { "-font", ttf, "-type", "mtsdf", "-format", "png", "-imageout", png, "-json", meta,
                     "-size", size, "-pxrange", "6", "-yorigin", "top", "-pxalign", "on" })
        {
            start.ArgumentList.Add(a);
        }

        if (charset != null)
        {
            start.ArgumentList.Add("-charset");
            start.ArgumentList.Add(charset);
        }

        try
        {
            using Process p = Process.Start(start)!;
            p.WaitForExit();
            if (p.ExitCode != 0)
            {
                Console.Error.WriteLine(atlasGen + " failed (" + p.ExitCode + ") for " + ttf);
                return 1;
            }
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Console.Error.WriteLine("cannot run " + atlasGen + " (the engine's toolchain has it; run the build through the host or put it on PATH): " + e.Message);
            return 1;
        }

        return FontKerning.Run(ttf, meta) == 0 ? 0 : 1;
    }

    /// <summary>The first of the fonts that the app's theme(s) point to.</summary>
    private static string? ThemeFont(string project, List<string> fonts)
    {
        string manifestPath = Path.Combine(project, AppManifest.DefaultPath);
        AppManifest manifest = AppManifest.Parse(File.ReadAllText(manifestPath));
        var assets = new UiAssets(new DirectoryAssetSource(project));
        var themes = new List<string>();
        if (manifest.Ui.Theme != null)
        {
            themes.Add(manifest.Ui.Theme);
        }

        foreach (string theme in themes)
        {
            UiStyleSheet? sheet = assets.LoadSheet(theme);
            if (sheet == null)
            {
                continue;
            }

            foreach (string url in sheet.Urls())
            {
                if (fonts.Contains(url))
                {
                    return url;
                }
            }
        }

        return null;
    }

    internal static string? Option(string[] options, string name)
    {
        int i = Array.IndexOf(options, name);
        return i >= 0 && i + 1 < options.Length ? options[i + 1] : null;
    }

    /// <summary>Writes only when the text changed, so an unchanged list keeps its time and the build stays incremental.</summary>
    private static void WriteIfChanged(string path, List<string> lines)
    {
        string text = string.Join("\n", lines) + "\n";
        if (File.Exists(path) && File.ReadAllText(path) == text)
        {
            return;
        }

        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir != null)
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(path, text);
    }
}
