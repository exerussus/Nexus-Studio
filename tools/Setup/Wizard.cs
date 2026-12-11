using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NexusStudio.Setup;

/// <summary>What a person sees after a double click: platforms, licenses, plan, install, result.</summary>
internal static class Wizard
{
    private static readonly Dictionary<string, string> PlatformNames = new()
    {
        ["windows"] = "Windows desktop",
        ["android"] = "Android",
        ["web"] = "Web",
        ["engine"] = "Engine development (native core: CMake, Ninja)",
    };

    public static async Task<int> Run(Manifest manifest)
    {
        Layout.Init(manifest);
        Steps.Bind(manifest);

        Tui.Header("Nexus Studio setup");
        Out.Line("  Installs the tools Nexus Studio needs to build games.");
        Out.Line("  Everything goes to one folder of your user account; no administrator rights are needed:");
        Out.Line("    " + Layout.Root);
        if (Layout.Repo != null)
        {
            Out.Line("  Project: " + Layout.Repo);
        }

        Out.Line();

        // 1. платформы
        string[] platforms = manifest.AllPlatforms;
        bool[] chosen = platforms.Select(p => manifest.DefaultPlatforms.Contains(p)).ToArray();
        string[] labels = platforms.Select(p => PlatformNames.TryGetValue(p, out string? n) ? n : p).ToArray();
        if (!Tui.Checklist("Which platforms do you want to build for?", labels, chosen))
        {
            return Cancelled();
        }

        string[] selected = platforms.Where((_, i) => chosen[i]).ToArray();
        if (selected.Length == 0)
        {
            Out.Line("Nothing selected; nothing was changed.");
            return ExitCodes.Ok;
        }

        // 2. что уже есть
        List<(ToolSpec Tool, Status Status)> rows = manifest.Select(selected).Select(t => (t, Steps.Check(t))).ToList();
        Out.Line("Checking this computer:");
        Commands.PrintRows(rows);
        Out.Line();
        List<ToolSpec> todo = rows.Where(r => r.Status.State == State.Missing).Select(r => r.Tool).ToList();
        List<(ToolSpec Tool, Status Status)> manual = rows.Where(r => r.Status.State == State.Manual).ToList();
        if (todo.Count == 0)
        {
            EnvFiles.Write(manifest);
            return Commands.Finish(manual) == ExitCodes.Ok ? Done("Everything is already installed.") : ExitCodes.NeedsUser;
        }

        // 3. лицензии
        if (!await Licenses(todo).ConfigureAwait(false))
        {
            todo = WithoutAndroid(manifest, todo);
            if (todo.Count == 0)
            {
                Out.Line("Nothing else to install; nothing was changed.");
                return ExitCodes.Ok;
            }
        }

        // 4. план
        Tui.Header("Plan");
        foreach (ToolSpec t in todo)
        {
            Out.Line($"  - {t.Title}" + (t.SizeMb > 0 ? $"  (~{t.SizeMb} MB)" : ""));
        }

        Out.Line($"  about {todo.Sum(t => t.SizeMb)} MB to download. If the connection breaks, run setup again: it continues.");
        Out.Line();
        if (Tui.Choose("Install now?", new[] { "Install", "Cancel" }) != 0)
        {
            return Cancelled();
        }

        // 5. установка
        await Commands.InstallAll(manifest, todo).ConfigureAwait(false);
        return Commands.Finish(manual);
    }

    /// <summary>True when every license that needs consent was accepted.</summary>
    private static async Task<bool> Licenses(List<ToolSpec> todo)
    {
        Tui.Header("Licenses");
        foreach (ToolSpec t in todo.Where(t => t.License != "android"))
        {
            string text = t.Kind switch
            {
                "dotnet" or "workload" => "MIT license (.NET)",
                "adoptium" => "GPLv2 with Classpath Exception (Eclipse Temurin)",
                _ => "see the tool's site",
            };
            Out.Line($"  {t.Title}: {text}");
        }

        if (!todo.Any(t => t.License == "android"))
        {
            Out.Line();
            return true;
        }

        Out.Line();
        Out.Warn("  Android SDK packages are distributed by Google under the license below.");
        Out.Line("  Read it; setup installs them only if you accept it.");
        Out.Line();
        string? text2 = await AndroidLicense.Fetch().ConfigureAwait(false);
        if (text2 != null)
        {
            Tui.Pager(text2);
        }
        else
        {
            Out.Line("  The text could not be downloaded right now. Read it here before you answer:");
            Out.Line("  " + AndroidLicense.Url);
            Out.Line();
        }

        int answer = Tui.Choose("Do you accept the Android Software Development Kit License Agreement?",
            new[] { "I do not accept", "I accept" });
        if (answer == 1)
        {
            Out.Ok("  Accepted.");
            Out.Line();
            return true;
        }

        Out.Warn("  Not accepted: Android will not be prepared. Everything else can still be installed.");
        Out.Line();
        return false;
    }

    /// <summary>Drops the tools that need the Android license and everything that depends on them.</summary>
    private static List<ToolSpec> WithoutAndroid(Manifest manifest, List<ToolSpec> todo)
    {
        var blocked = new HashSet<string>();
        foreach (ToolSpec t in manifest.Tools)
        {
            if (t.License == "android" || t.Needs.Any(blocked.Contains))
            {
                blocked.Add(t.Id);
            }
        }

        // workload android без SDK бесполезен
        foreach (ToolSpec t in manifest.Tools.Where(t => t.Kind == "workload" && t.For.All(p => p == "android")))
        {
            blocked.Add(t.Id);
        }

        return todo.Where(t => !blocked.Contains(t.Id)).ToList();
    }

    private static int Cancelled()
    {
        Out.Line("Cancelled; nothing was changed.");
        return ExitCodes.Ok;
    }

    private static int Done(string text)
    {
        Out.Ok(text);
        return ExitCodes.Ok;
    }
}
