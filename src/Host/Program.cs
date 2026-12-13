using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.Host;

/// <summary>
/// nexus — the host of a project and its command-line client.
/// <code>
/// nexus serve                 run the host here (HTTP on 127.0.0.1, efc channel .nexus/efc)
/// nexus start | stop          start the host in the background (from its copy in .nexus/bin) / stop it
/// nexus --version             the version of this build
/// nexus guard                 the guard: starts the host when a request comes to the efc channel (guard.install)
/// nexus mcp                   the host's commands as MCP tools (stdio)
/// nexus wait &lt;id&gt;            the result of a call that was still running
/// nexus batch &lt;file.json&gt;     a batch of steps (the efc format)
/// nexus &lt;command&gt; [args…]    any command of the host (nexus help); the host is started when needed
/// options before the command: --project &lt;dir&gt;, --json, --no-wait, --wait &lt;s&gt; (600)
/// </code>
/// The exit code is the command's (0 ok, 1 failed, 2 bad arguments, 3 no command, 5 still running, 8 denied, 10 no host...).
/// </summary>
internal static class Program
{
    private static int Main(string[] argv)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var args = new List<string>(argv);
        if (args.Count == 1 && args[0] == "--version")
        {
            Console.WriteLine(HostState.Version);
            return Exit.Ok;
        }

        string? projectDir = Take(args, "--project");
        bool json = TakeFlag(args, "--json");
        bool noWait = TakeFlag(args, "--no-wait");
        bool log = TakeFlag(args, "--log");
        double wait = double.TryParse(Take(args, "--wait"), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) ? w : 600;
        Project? project = projectDir != null ? new Project(projectDir) : Project.Find(Environment.CurrentDirectory);
        if (args.Count == 0)
        {
            Console.Error.WriteLine("usage: nexus [--project <dir>] [--json] [--no-wait] [--wait <s>] <command> [args…] | serve | start | stop | mcp | wait <id> | batch <file>");
            return Exit.BadArgs;
        }

        if (project == null)
        {
            Console.Error.WriteLine("no project here: run in a folder with nexus.tasks.json, or give --project <dir>");
            return Exit.BadArgs;
        }

        try
        {
            switch (args[0])
            {
                case "serve":
                    if (log)
                    {
                        // started in the background: its output goes to .nexus/host.log
                        Directory.CreateDirectory(project.Dir);
                        var file = new StreamWriter(new FileStream(Path.Combine(project.Dir, "host.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
                        Console.SetOut(file);
                        Console.SetError(file);
                    }

                    // serve --after <pid>: an option of serve itself, after the command
                    int at = args.IndexOf("--after");
                    int after = at > 0 && at + 1 < args.Count && int.TryParse(args[at + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int a) ? a : 0;
                    return new HostState(project).Run(after);
                case "start":
                {
                    if (Instance.Read(project) is { } running && Instance.Alive(running))
                    {
                        Console.WriteLine("the host runs (pid " + running.Pid + ", port " + running.Port + ")");
                        return Exit.Ok;
                    }

                    Instance.Info? started = Client.StartHost(project, out string? why);
                    Console.WriteLine(started != null ? "the host started (pid " + started.Pid + ", port " + started.Port + ")" : why);
                    return started != null ? Exit.Ok : Exit.NoServer;
                }

                case "mcp":
                    return Mcp.Run(project);
                case "guard":
                    return args.Contains("--detach") ? Guard.Detached(project) : Guard.Run(project);
            }

            using Client? client = Client.Connect(project, start: args[0] != "stop", out string? whyNot);
            if (client == null)
            {
                Console.Error.WriteLine(whyNot);
                return args[0] == "stop" ? Exit.Ok : Exit.NoServer;
            }

            JsonDocument answer;
            switch (args[0])
            {
                case "stop":
                    answer = client.Call("host.stop", Array.Empty<string>(), 10, false, "cli");
                    break;
                case "wait" when args.Count >= 2:
                    answer = client.Follow(client.Get("v1/calls/" + args[1] + "?wait=" + Math.Min(wait, 60).ToString("F0", CultureInfo.InvariantCulture)), wait);
                    break;
                case "batch" when args.Count >= 2:
                    answer = client.Batch(File.ReadAllText(args[1]), wait);
                    break;
                default:
                    answer = client.Call(args[0], args.GetRange(1, args.Count - 1).ToArray(), wait, noWait, "cli");
                    break;
            }

            using (answer)
            {
                if (json)
                {
                    Console.WriteLine(answer.RootElement.GetRawText());
                    return answer.RootElement.TryGetProperty("result", out JsonElement res) ? (int)Json.Num(res, "exitCode", 1) : Exit.Timeout;
                }

                if (noWait && Json.Str(answer.RootElement, "id") is { } id && !answer.RootElement.TryGetProperty("result", out _))
                {
                    Console.WriteLine(id);
                    return Exit.Ok;
                }

                CommandResult r = Client.ResultOf(answer.RootElement);
                Console.Write(r.Describe());
                return r.ExitCode;
            }
        }
        catch (Exception e) when (e is IOException or System.Net.Http.HttpRequestException or JsonException)
        {
            Console.Error.WriteLine("nexus: " + e.Message);
            return Exit.NoServer;
        }
    }

    private static string? Take(List<string> args, string name)
    {
        // options before the command only: the command's own options are its arguments
        for (int i = 0; i < args.Count && args[i].StartsWith("--", StringComparison.Ordinal); i++)
        {
            if (args[i] == name && i + 1 < args.Count)
            {
                string v = args[i + 1];
                args.RemoveRange(i, 2);
                return v;
            }
        }

        return null;
    }

    private static bool TakeFlag(List<string> args, string name)
    {
        for (int i = 0; i < args.Count && args[i].StartsWith("--", StringComparison.Ordinal); i++)
        {
            if (args[i] == name)
            {
                args.RemoveAt(i);
                return true;
            }
        }

        return false;
    }
}
