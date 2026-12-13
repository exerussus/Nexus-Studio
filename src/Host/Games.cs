using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.Host;

/// <summary>A running game with a bridge the host talks to.</summary>
internal sealed class Game
{
    public required string Id;
    public required string App;
    public required string Platform;
    public required int Pid;
    /// <summary>Port on this machine (on Android, the adb forward to the device's port).</summary>
    public required int Port;
    public required string Token;
    public string? Device;
    public int DevicePort;
}

/// <summary>
/// Games the host is attached to. Attaching reads the game's command list and adds each command to the host's
/// registry as a proxy that forwards the call over the bridge (with <c>--game</c> to pick one when several run);
/// files a game sends back become artifacts of the host. A game that is gone is detached on the next call.
/// </summary>
internal sealed partial class Games
{
    private readonly object gate = new();
    private readonly Dictionary<string, Game> attached = new(StringComparer.Ordinal);
    private readonly CommandRegistry registry;
    private readonly Project project;
    private string? current;

    public Games(CommandRegistry registry, Project project)
    {
        this.registry = registry;
        this.project = project;
    }

    public static string DesktopDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusStudio", "games");

    public List<Game> Attached()
    {
        lock (gate)
        {
            return attached.Values.ToList();
        }
    }

    public string? Current
    {
        get
        {
            lock (gate)
            {
                return current;
            }
        }
    }

    /// <summary>Games on this machine that announced a bridge (stale files of dead processes are removed).</summary>
    public static List<Game> ScanDesktop()
    {
        var list = new List<Game>();
        if (!Directory.Exists(DesktopDir))
        {
            return list;
        }

        foreach (string f in Directory.GetFiles(DesktopDir, "*.json"))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(f));
                JsonElement e = doc.RootElement;
                int pid = e.GetProperty("pid").GetInt32();
                if (!Alive(pid))
                {
                    File.Delete(f);
                    continue;
                }

                list.Add(new Game
                {
                    Id = "win-" + pid,
                    App = Json.Str(e, "app") ?? "game",
                    Platform = "desktop",
                    Pid = pid,
                    Port = e.GetProperty("port").GetInt32(),
                    Token = Json.Str(e, "token") ?? "",
                });
            }
            catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException)
            {
            }
        }

        return list;
    }

    private static bool Alive(int pid)
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Connects to a game: reads its commands and adds them as proxies. Returns why not, or null.</summary>
    public string? Attach(Game g)
    {
        CommandResult r = Send(g, "game.commands", Array.Empty<string>(), 15, CancellationToken.None);
        if (!r.Ok || r.Data?["commands"] is not System.Text.Json.Nodes.JsonArray commands)
        {
            return "the game did not answer: " + (r.Error ?? "no command list");
        }

        lock (gate)
        {
            attached[g.Id] = g;
            current = g.Id;
        }

        using JsonDocument doc = JsonDocument.Parse(commands.ToJsonString());
        foreach (JsonElement spec in doc.RootElement.EnumerateArray())
        {
            string name = spec.GetProperty("name").GetString()!;
            if (name is "help" or "ping" || (registry.TryGet(name, out CommandSpec existing) && !ReferenceEquals(existing.Owner, this)))
            {
                continue; // the host's own command of that name wins
            }

            CommandSpec proxy = CommandRegistry.ReadSpec(spec, Forward, this);
            var args = new List<CommandArg>(proxy.Args) { CommandArg.Opt("--game", "which game (game.list); the last attached by default") };
            proxy.Args = args.ToArray();
            proxy.Summary = "[game] " + proxy.Summary;
            registry.Add(proxy);
        }

        return null;
    }

    /// <summary>Forgets a game; on Android also removes its adb forward. False when no such game is attached.</summary>
    public bool Detach(string id)
    {
        Game? g;
        lock (gate)
        {
            if (!attached.Remove(id, out g))
            {
                return false;
            }

            if (current == id)
            {
                current = attached.Keys.LastOrDefault();
            }

            if (attached.Count == 0)
            {
                registry.RemoveOwner(this);
            }
        }

        if (g.Platform == "android")
        {
            var args = new List<string>();
            if (g.Device != null)
            {
                args.AddRange(new[] { "-s", g.Device });
            }

            args.AddRange(new[] { "forward", "--remove", "tcp:" + g.Port });
            ProcessRunner.Run(project, project.Adb(), args, null, null, 15, CancellationToken.None);
        }

        return true;
    }

    /// <summary>The handler of every proxy: the call goes to the game, the result comes back as it is.</summary>
    private void Forward(CommandCall c)
    {
        Game? g;
        lock (gate)
        {
            string? id = c.Get("--game") ?? current;
            g = id != null && attached.TryGetValue(id, out Game? found) ? found : null;
            if (g == null && c.Get("--game") is { } want)
            {
                g = attached.Values.FirstOrDefault(x => x.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture) == want || x.App == want);
            }
        }

        if (g == null)
        {
            c.Fail(Exit.NoTarget, "no game attached (game.list, game.launch, game.attach)", Reasons.NoGame);
            return;
        }

        var args = new List<string>();
        for (int i = 0; i < c.RawArgs.Length; i++)
        {
            if (c.RawArgs[i] == "--game")
            {
                i++;
                continue;
            }

            if (!c.RawArgs[i].StartsWith("--game=", StringComparison.Ordinal))
            {
                args.Add(c.RawArgs[i]);
            }
        }

        CommandResult r = Send(g, c.Spec.Name, args.ToArray(), 300, c.Cancel);
        // игра ушла (или сама вышла по app.quit) — забыть её, чтобы следующая команда не шла в пустоту
        if (r.ExitCode == Exit.NoTarget || (r.ExitCode == Exit.Ok && c.Spec.Name == "app.quit"))
        {
            Detach(g.Id);
        }

        c.ExitCode = r.ExitCode;
        c.Reason = r.Reason;
        c.Error = r.Error;
        c.Out.Append(r.Output);
        if (r.Data != null)
        {
            foreach (KeyValuePair<string, System.Text.Json.Nodes.JsonNode?> kv in r.Data.ToList())
            {
                r.Data.Remove(kv.Key);
                c.Data[kv.Key] = kv.Value;
            }
        }

        c.Data["game"] = g.Id;
        c.Artifacts.AddRange(r.Artifacts);
    }

    /// <summary>One call over the bridge: a JSON line out, a JSON line back.</summary>
    public static CommandResult Send(Game g, string command, string[] args, double timeoutSeconds, CancellationToken cancel)
    {
        string request = Json.Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("token", g.Token);
            w.WriteString("command", command);
            w.WriteStartArray("args");
            foreach (string a in args)
            {
                w.WriteStringValue(a);
            }

            w.WriteEndArray();
            w.WriteNumber("timeout", timeoutSeconds);
            w.WriteEndObject();
        });
        try
        {
            using var client = new TcpClient();
            client.Connect("127.0.0.1", g.Port);
            client.ReceiveTimeout = (int)Math.Min(int.MaxValue, (timeoutSeconds + 10) * 1000);
            using NetworkStream s = client.GetStream();
            s.Write(Encoding.UTF8.GetBytes(request + "\n"));
            using var reader = new StreamReader(s, Encoding.UTF8);
            using CancellationTokenRegistration reg = cancel.Register(() => client.Close());
            string? line = reader.ReadLine();
            if (line == null)
            {
                return CommandResult.Fail(Exit.NoTarget, Reasons.NoGame, "the game closed the connection");
            }

            using JsonDocument doc = JsonDocument.Parse(line);
            return CommandResult.Read(doc.RootElement);
        }
        catch (Exception e) when (e is SocketException or IOException or ObjectDisposedException)
        {
            return cancel.IsCancellationRequested
                ? CommandResult.Fail(Exit.Cancelled, Reasons.Cancelled, "cancelled")
                : CommandResult.Fail(Exit.NoTarget, Reasons.NoGame, "the game does not answer on port " + g.Port + ": " + e.Message);
        }
    }

    // ------------------------------------------------------------------ Android

    [GeneratedRegex(@"NXBRIDGE (\{.*\})")]
    private static partial Regex Announce();

    /// <summary>A game on an Android device: its announcement in logcat, and an adb forward to its port.</summary>
    /// <summary>
    /// Finds the bridge of a running Android app by its announcement in logcat and forwards a local port to it.
    /// <paramref name="retry"/> says the failure may pass by itself (the app is still starting).
    /// </summary>
    public Game? FindAndroid(string package, string? device, CancellationToken cancel, out string? why, out bool retry)
    {
        why = null;
        retry = true;
        string adb = project.Adb();
        var baseArgs = new List<string>();
        if (device != null)
        {
            baseArgs.AddRange(new[] { "-s", device });
        }

        ProcessRunner.Result pid = ProcessRunner.Run(project, adb, baseArgs.Concat(new[] { "shell", "pidof", package }), null, null, 30, cancel);
        string p = pid.Output.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (pid.Code != 0 || p.Length == 0 || !p.All(char.IsAsciiDigit))
        {
            why = package + " is not running" + (pid.StartError != null ? " (" + pid.StartError + ")" : "");
            return null;
        }

        ProcessRunner.Result log = ProcessRunner.Run(project, adb, baseArgs.Concat(new[] { "logcat", "-d", "-v", "raw", "--pid=" + p }), null, null, 60, cancel);
        Match? last = null;
        foreach (Match m in Announce().Matches(log.Output))
        {
            last = m;
        }

        if (last == null)
        {
            why = package + " (pid " + p + ") has not announced a bridge: is it a build with NxBridge=true?";
            return null;
        }

        using JsonDocument doc = JsonDocument.Parse(last.Groups[1].Value);
        int devicePort = doc.RootElement.GetProperty("port").GetInt32();
        ProcessRunner.Result fwd = ProcessRunner.Run(project, adb, baseArgs.Concat(new[] { "forward", "tcp:0", "tcp:" + devicePort }), null, null, 30, cancel);
        if (fwd.Code != 0 || !int.TryParse(fwd.Output.Trim(), out int local))
        {
            why = "adb forward failed: " + fwd.Output.Trim();
            retry = false;
            return null;
        }

        return new Game
        {
            Id = "android-" + (device ?? "default") + "-" + p,
            App = Json.Str(doc.RootElement, "app") ?? package,
            Platform = "android",
            Pid = int.Parse(p, System.Globalization.CultureInfo.InvariantCulture),
            Port = local,
            Token = Json.Str(doc.RootElement, "token") ?? "",
            Device = device,
            DevicePort = devicePort,
        };
    }
}
