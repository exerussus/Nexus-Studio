using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace NexusStudio.Setup;

internal static class Commands
{

    public static int Check(Manifest manifest, Options opts)
    {
        Steps.Bind(manifest);
        List<ToolSpec> tools = manifest.Select(Platforms(manifest, opts));
        List<(ToolSpec Tool, Status Status)> rows = tools.Select(t => (t, Steps.Check(t))).ToList();
        if (opts.Json)
        {
            PrintJson(rows);
        }
        else
        {
            Out.Title($"Nexus Studio toolchain - {Layout.Host}, platforms: {string.Join(", ", Platforms(manifest, opts))}");
            Out.Line("  root: " + Layout.Root);
            PrintRows(rows);
        }

        EnvFiles.Write(manifest);
        if (rows.Any(r => r.Status.State == State.Missing))
        {
            if (!opts.Json)
            {
                Out.Line();
                Out.Line("Run 'setup install' to get what is missing.");
            }

            return ExitCodes.Missing;
        }

        return rows.Any(r => r.Status.State == State.Manual) ? ExitCodes.NeedsUser : ExitCodes.Ok;
    }

    public static async Task<int> Install(Manifest manifest, Options opts)
    {
        Steps.Bind(manifest);
        string[] platforms = Platforms(manifest, opts);
        List<ToolSpec> tools = manifest.Select(platforms);
        Out.Title($"Nexus Studio setup - {Layout.Host}, platforms: {string.Join(", ", platforms)}");
        Out.Line("  everything goes to " + Layout.Root);
        List<(ToolSpec Tool, Status Status)> rows = tools.Select(t => (t, Steps.Check(t))).ToList();
        PrintRows(rows);

        List<ToolSpec> todo = rows.Where(r => r.Status.State == State.Missing).Select(r => r.Tool).ToList();
        List<(ToolSpec Tool, Status Status)> manual = rows.Where(r => r.Status.State == State.Manual).ToList();
        if (todo.Count == 0)
        {
            EnvFiles.Write(manifest);
            Out.Line();
            if (manual.Count > 0)
            {
                PrintManual(manual);
                return ExitCodes.NeedsUser;
            }

            Out.Ok("Everything is installed.");
            return ExitCodes.Ok;
        }

        Out.Line();
        Out.Line("Will install:");
        foreach (ToolSpec t in todo)
        {
            Out.Line($"  - {t.Title}" + (t.SizeMb > 0 ? $"  (~{t.SizeMb} MB)" : ""));
        }

        int total = todo.Sum(t => t.SizeMb);
        if (total > 0)
        {
            Out.Line($"  about {total} MB of downloads; nothing needs administrator rights");
        }

        if (!opts.Yes)
        {
            if (Console.IsInputRedirected)
            {
                throw new SetupException(ExitCodes.NeedsUser, "Nobody to ask: add --yes to install without a prompt.");
            }

            if (!Out.Ask("Continue?", true))
            {
                Out.Line("Nothing was changed.");
                return ExitCodes.Ok;
            }
        }

        if (todo.Any(t => t.License == "android") && !AcceptAndroid(opts))
        {
            return ExitCodes.NeedsUser;
        }

        await InstallAll(manifest, todo).ConfigureAwait(false);
        return Finish(manual);
    }

    internal static async Task InstallAll(Manifest manifest, List<ToolSpec> todo)
    {
        int step = 0;
        foreach (ToolSpec t in todo)
        {
            step++;
            Out.Line();
            Out.Title($"[{step}/{todo.Count}] {t.Title}");
            await Steps.Install(t).ConfigureAwait(false);
            Status after = Steps.Check(t);
            if (after.State != State.Ok)
            {
                EnvFiles.Write(manifest);
                throw new SetupException(ExitCodes.Failed, $"{t.Title} is still missing after install: {after.Detail}");
            }

            Out.Ok("  ok: " + after.Detail);
            EnvFiles.Write(manifest);
        }
    }

    internal static int Finish(List<(ToolSpec Tool, Status Status)> manual)
    {
        Out.Line();
        if (manual.Count > 0)
        {
            PrintManual(manual);
            return ExitCodes.NeedsUser;
        }

        Out.Ok(Layout.Repo != null ? "Done. The toolchain is ready; build settings are in .nexus/." : "Done. The toolchain is ready.");
        return ExitCodes.Ok;
    }

    public static int Licenses(Manifest manifest, Options opts)
    {
        Steps.Bind(manifest);
        List<ToolSpec> tools = manifest.Select(Platforms(manifest, opts));
        Out.Title("Licenses of the tools setup installs");
        foreach (ToolSpec t in tools)
        {
            string text = t.Kind switch
            {
                "dotnet" or "workload" => "MIT (.NET); https://github.com/dotnet/core/blob/main/LICENSE.TXT",
                "adoptium" => "GPLv2 with Classpath Exception (Eclipse Temurin); https://adoptium.net/about/",
                "msvc" => "Microsoft Visual Studio license; installed by you, not by setup",
                _ when t.License == "android" => "Android Software Development Kit License Agreement; " + AndroidLicense.Url,
                _ => "see the tool's site",
            };
            Out.Line($"  {t.Title}");
            Out.Line($"      {text}");
        }

        Out.Line();
        Out.Line("Only the Android SDK license needs your explicit consent; setup asks for it (or pass --accept-licenses).");
        return ExitCodes.Ok;
    }

    public static int Env(Manifest manifest)
    {
        Steps.Bind(manifest);
        EnvFiles.Write(manifest);
        if (Layout.EnvDir == null)
        {
            throw new SetupException(ExitCodes.BadArgs, "'env' works inside a project: run it from the repository.");
        }

        Out.Line(System.IO.File.ReadAllText(System.IO.Path.Combine(Layout.EnvDir, "toolchain.env.json")));
        return ExitCodes.Ok;
    }

    private static bool AcceptAndroid(Options opts)
    {
        Out.Line();
        Out.Warn("Android SDK packages are distributed under the Android Software Development Kit License Agreement:");
        Out.Line("  " + AndroidLicense.Url);
        if (opts.AcceptLicenses)
        {
            Out.Line("  accepted with --accept-licenses");
            return true;
        }

        if (Console.IsInputRedirected)
        {
            Out.Error("Read the license and run again with --accept-licenses to accept it.");
            return false;
        }

        if (Out.Ask("Do you accept it?", false))
        {
            return true;
        }

        Out.Line("Not accepted; nothing was changed. Without it the Android platform cannot be prepared.");
        return false;
    }

    private static string[] Platforms(Manifest manifest, Options opts) =>
        opts.Platforms.Count > 0 ? opts.Platforms.Distinct().ToArray() : manifest.DefaultPlatforms;

    internal static void PrintRows(List<(ToolSpec Tool, Status Status)> rows)
    {
        int width = rows.Count == 0 ? 0 : rows.Max(r => r.Tool.Title.Length);
        foreach ((ToolSpec t, Status s) in rows)
        {
            (string mark, ConsoleColor color) = s.State switch
            {
                State.Ok => ("[ok]", ConsoleColor.Green),
                State.Missing => ("[--]", ConsoleColor.Yellow),
                _ => ("[!!]", ConsoleColor.Magenta),
            };
            ConsoleColor old = Console.ForegroundColor;
            Console.ForegroundColor = color;
            Console.Write("  " + mark + " ");
            Console.ForegroundColor = old;
            Console.WriteLine(t.Title.PadRight(width) + "  " + (s.State == State.Manual ? "needs you" : s.Detail));
        }
    }

    internal static void PrintManual(List<(ToolSpec Tool, Status Status)> manual)
    {
        Out.Warn("These need you (setup cannot install them without administrator rights):");
        foreach ((ToolSpec t, Status s) in manual)
        {
            Out.Line($"  {t.Title}:");
            Out.Line($"    {s.Detail}");
        }

        Out.Line("Then run setup again.");
    }

    private static void PrintJson(List<(ToolSpec Tool, Status Status)> rows)
    {
        using var w = new Utf8JsonWriter(Console.OpenStandardOutput(), new JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        w.WriteString("host", Layout.Host);
        w.WriteString("root", Layout.Root);
        w.WriteStartArray("tools");
        foreach ((ToolSpec t, Status s) in rows)
        {
            w.WriteStartObject();
            w.WriteString("id", t.Id);
            w.WriteString("title", t.Title);
            w.WriteString("state", s.State.ToString().ToLowerInvariant());
            w.WriteString("detail", s.Detail);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
        Console.WriteLine();
    }
}
