using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.Host;

/// <summary>The host's own commands: its state, the project's tasks (nexus.tasks.json), Android devices and apps, games.</summary>
internal static class HostCommands
{
    public static void Register(CommandRegistry r, HostState h)
    {
        string deviceFile = Path.Combine(h.Project.Dir, "device.txt");
        DefaultDevice = File.Exists(deviceFile) ? File.ReadAllText(deviceFile).Trim() is { Length: > 0 } saved ? saved : null : null;
        r.Add(new CommandSpec { Name = "ping", Summary = "pong: the path to the host works", Flags = CommandFlags.ReadOnly | CommandFlags.Idempotent, Handler = c => c.Out.Append("pong\n") });
        r.Add(new CommandSpec { Name = "host.status", Summary = "The host: project, transports, running calls, attached games", Flags = CommandFlags.ReadOnly, Handler = c => Status(c, h) });
        r.Add(new CommandSpec { Name = "host.stop", Summary = "Stop the host", Handler = c => { c.Out.Append("stopping\n"); h.StopSoon(); } });

        r.Add(new CommandSpec { Name = "task.list", Summary = "Tasks of the project (nexus.tasks.json)", Flags = CommandFlags.ReadOnly, Handler = c => TaskList(c, h.Project) });
        r.Add(new CommandSpec
        {
            Name = "task.run",
            Summary = "Run a task of the project (build, publish, tests...)",
            Args = new[] { CommandArg.Pos("task", "task name (task.list)"), new CommandArg { Name = "args", Help = "more arguments for its program", Rest = true } },
            Flags = CommandFlags.Long,
            Handler = c => TaskRun(c, h.Project),
        });

        r.Add(new CommandSpec
        {
            Name = "device.use",
            Summary = "The device Android commands use when they get no --device (kept in .nexus/device.txt)",
            Args = new[] { CommandArg.Pos("id", "device id (device.list); \"none\" forgets it", required: false) },
            Handler = c =>
            {
                if (c.Has("id"))
                {
                    DefaultDevice = c.Text("id") == "none" ? null : c.Text("id");
                    if (DefaultDevice == null)
                    {
                        File.Delete(deviceFile);
                    }
                    else
                    {
                        Json.WriteAtomic(deviceFile, DefaultDevice + "\n");
                    }
                }

                c.Data["device"] = DefaultDevice;
                c.Out.Append("device: ").Append(DefaultDevice ?? "adb's default").Append('\n');
            },
        });
        r.Add(new CommandSpec { Name = "device.list", Summary = "Android devices (adb devices -l)", Flags = CommandFlags.ReadOnly, Handler = c => Adb(c, h.Project, null, 30, "devices", "-l") });
        r.Add(new CommandSpec
        {
            Name = "apk.install",
            Summary = "Install an APK of the project on a device",
            Args = new[] { CommandArg.Pos("apk", "path in the project"), CommandArg.Opt("--device", "device id (device.list)") },
            Flags = CommandFlags.Long,
            Handler = c => ApkInstall(c, h.Project),
        });
        r.Add(new CommandSpec
        {
            Name = "app.start",
            Summary = "Start an Android app and measure its start (am start -W)",
            Args = new[] { CommandArg.Pos("package", "package name"), CommandArg.Flag("--cold", "stop it first"), CommandArg.Opt("--device", "device id") },
            Handler = c => AppStart(c, h.Project),
        });
        r.Add(new CommandSpec
        {
            Name = "app.stop",
            Summary = "Stop an Android app (am force-stop)",
            Args = new[] { CommandArg.Pos("package", "package name"), CommandArg.Opt("--device", "device id") },
            Handler = c => Adb(c, h.Project, c.Get("--device"), 30, "shell", "am", "force-stop", c.Text("package")),
        });
        r.Add(new CommandSpec
        {
            Name = "logcat",
            Summary = "The device log (of one app's process with --pkg)",
            Args = new[] { CommandArg.Opt("--pkg", "package name"), CommandArg.Opt("--last", "lines (300)", ArgKind.Int), CommandArg.Opt("--device", "device id") },
            Flags = CommandFlags.ReadOnly,
            Handler = c => Logcat(c, h.Project),
        });
        r.Add(new CommandSpec
        {
            Name = "app.cpu",
            Summary = "CPU an app uses over some seconds, in % of one core (from /proc/<pid>/stat)",
            Args = new[] { CommandArg.Pos("package", "package name"), CommandArg.Opt("--seconds", "how long to measure (5)", ArgKind.Number), CommandArg.Opt("--device", "device id") },
            Flags = CommandFlags.ReadOnly,
            Handler = c => Cpu(c, h.Project),
        });
        r.Add(new CommandSpec
        {
            Name = "device.wake",
            Summary = "Turn the device's screen on and take away a lock screen without a PIN (an app behind a dark screen is paused)",
            Args = new[] { CommandArg.Opt("--device", "device id") },
            Flags = CommandFlags.Idempotent,
            Handler = c => Wake(c, h.Project),
        });
        r.Add(new CommandSpec
        {
            Name = "device.screen",
            Summary = "Screenshot of a device (PNG artifact)",
            Args = new[] { CommandArg.Opt("--device", "device id") },
            Flags = CommandFlags.ReadOnly,
            Handler = c => Screen(c, h.Project),
        });
        r.Add(new CommandSpec
        {
            Name = "app.meminfo",
            Summary = "Memory of an Android app (dumpsys meminfo)",
            Args = new[] { CommandArg.Pos("package", "package name"), CommandArg.Opt("--device", "device id") },
            Flags = CommandFlags.ReadOnly,
            Handler = c => MemInfo(c, h.Project),
        });

        r.Add(new CommandSpec { Name = "game.list", Summary = "Running games with a bridge, and which are attached", Flags = CommandFlags.ReadOnly, Handler = c => GameList(c, h) });
        r.Add(new CommandSpec
        {
            Name = "game.launch",
            Summary = "Start a game of the project on this machine and attach to its bridge",
            Args = new[]
            {
                CommandArg.Pos("exe", "the game's executable, in the project"),
                CommandArg.Opt("--env", "environment for it, NAME=value;NAME2=value2"),
                CommandArg.Opt("--wait", "seconds to wait for its bridge (30)", ArgKind.Number),
            },
            Handler = c => GameLaunch(c, h),
        });
        r.Add(new CommandSpec
        {
            Name = "game.attach",
            Summary = "Attach to a running game: by pid on this machine, or --android <package> on a device",
            Args = new[] { CommandArg.Pos("pid", "process id (game.list); the newest when left out", required: false), CommandArg.Opt("--android", "package name of an app on a device"), CommandArg.Opt("--device", "device id"), CommandArg.Opt("--wait", "Android: seconds to wait for the bridge to announce itself (20)", ArgKind.Number) },
            Handler = c => GameAttach(c, h),
        });
        r.Add(new CommandSpec
        {
            Name = "game.detach",
            Summary = "Forget a game (its commands go away when none is left); without an id, the current one",
            Args = new[] { CommandArg.Pos("id", "game id (game.list); default: the current game", required: false), CommandArg.Flag("--all", "every attached game") },
            Handler = c => GameDetach(c, h),
        });
    }

    private static void GameDetach(CommandCall c, HostState h)
    {
        List<string> ids = c.Flag("--all") ? h.Games.Attached().Select(x => x.Id).ToList()
            : c.Get("id") is { } one ? new List<string> { one }
            : h.Games.Current is { } cur ? new List<string> { cur } : new List<string>();
        if (ids.Count == 0)
        {
            c.Out.Append("no game attached\n");
            return;
        }

        foreach (string id in ids)
        {
            if (!h.Games.Detach(id))
            {
                c.Fail(Exit.NoTarget, "no attached game " + id + " (game.list)", Reasons.NoGame);
                return;
            }

            c.Out.Append("detached ").Append(id).Append('\n');
        }
    }

    // ------------------------------------------------------------------ host

    private static void Status(CommandCall c, HostState h)
    {
        c.Data["project"] = h.Project.Root;
        c.Data["pid"] = Environment.ProcessId;
        c.Data["version"] = HostState.Version;
        c.Data["exe"] = Environment.ProcessPath;
        c.Data["http"] = h.HttpPort;
        c.Data["efc"] = h.Project.Relative(h.ChannelDir);
        int running = h.Calls.Running().Count();
        c.Data["running"] = running;
        var games = new JsonArray();
        foreach (Game g in h.Games.Attached())
        {
            games.Add((JsonNode)g.Id);
        }

        c.Data["games"] = games;
        c.Out.Append("nexus host ").Append(HostState.Version).Append(", pid ").Append(Environment.ProcessId).Append('\n')
            .Append("project ").Append(h.Project.Root).Append('\n')
            .Append("http 127.0.0.1:").Append(h.HttpPort).Append(", efc ").Append(h.Project.Relative(h.ChannelDir)).Append('\n')
            .Append("calls running: ").Append(running).Append('\n')
            .Append("games: ").Append(games.Count == 0 ? "none" : string.Join(", ", h.Games.Attached().Select(g => g.Id + (g.Id == h.Games.Current ? " (current)" : "")))).Append('\n');
    }

    // ------------------------------------------------------------------ tasks

    private static JsonElement? Tasks(Project p, CommandCall c)
    {
        string file = Path.Combine(p.Root, Project.TasksFile);
        if (!File.Exists(file))
        {
            c.Fail(Exit.Failed, Project.TasksFile + " not found in " + p.Root, Reasons.NotFound);
            return null;
        }

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        JsonElement root = doc.RootElement.TryGetProperty("tasks", out JsonElement t) ? t : doc.RootElement;
        return root.Clone();
    }

    private static void TaskList(CommandCall c, Project p)
    {
        if (Tasks(p, c) is not { } tasks)
        {
            return;
        }

        var list = new JsonArray();
        int width = tasks.EnumerateObject().Select(x => x.Name.Length).DefaultIfEmpty(0).Max();
        foreach (JsonProperty t in tasks.EnumerateObject())
        {
            list.Add((JsonNode)t.Name);
            c.Out.Append(t.Name.PadRight(width + 2)).Append(Json.Str(t.Value, "summary") ?? "").Append('\n');
        }

        c.Data["tasks"] = list;
    }

    private static void TaskRun(CommandCall c, Project p)
    {
        if (Tasks(p, c) is not { } tasks)
        {
            return;
        }

        string name = c.Text("task");
        if (!tasks.TryGetProperty(name, out JsonElement t))
        {
            c.Fail(Exit.BadArgs, "no task \"" + name + "\" (task.list)", Reasons.NotFound);
            return;
        }

        string program = Json.Str(t, "program") ?? "";
        var args = Json.Args(t, "args").ToList();
        args.AddRange(c.Rest);
        string cwd = Path.GetFullPath(Path.Combine(p.Root, Json.Str(t, "cwd") ?? "."));
        if (!p.TryInside(Path.GetRelativePath(p.Root, cwd), out _))
        {
            c.Fail(Exit.Denied, "the task's folder is outside the project", "outside");
            return;
        }

        if ((program.Contains('/') || program.Contains('\\')) && !Path.IsPathRooted(program))
        {
            string full = Path.GetFullPath(Path.Combine(cwd, program));
            if (!p.TryInside(Path.GetRelativePath(p.Root, full), out _))
            {
                c.Fail(Exit.Denied, "the task's program is outside the project", "outside");
                return;
            }

            program = full;
        }

        var env = new Dictionary<string, string>();
        if (t.TryGetProperty("env", out JsonElement e) && e.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty kv in e.EnumerateObject())
            {
                env[kv.Name] = Environment.ExpandEnvironmentVariables(kv.Value.GetString() ?? "");
            }
        }

        double timeout = Json.Num(t, "timeout", 1800);
        c.Phase(name);
        var watch = Stopwatch.StartNew();
        ProcessRunner.Result run = ProcessRunner.Run(p, program, args, cwd, env, timeout, c.Cancel, onLine: line => c.Phase(name + ": " + (line.Length > 80 ? line.Substring(0, 80) : line)));
        double seconds = watch.Elapsed.TotalSeconds;
        c.Out.Append(run.Output);
        c.Data["task"] = name;
        c.Data["exitCode"] = run.Code;
        c.Data["seconds"] = Math.Round(seconds, 1);
        var outputs = new JsonArray();
        foreach (string o in Json.Args(t, "outputs"))
        {
            string f = Path.Combine(p.Root, o);
            long? bytes = File.Exists(f) ? new FileInfo(f).Length : null;
            outputs.Add((JsonNode)new JsonObject { ["path"] = o, ["bytes"] = bytes });
            c.Out.Append("  ").Append(o).Append(": ").Append(bytes is { } b ? (b / 1048576.0).ToString("F2", CultureInfo.InvariantCulture) + " MB" : "missing").Append('\n');
        }

        c.Data["outputs"] = outputs;
        c.Out.Append("— ").Append(name).Append(": ").Append(seconds.ToString("F1", CultureInfo.InvariantCulture)).Append(" s\n");
        if (run.NotStarted)
        {
            c.Fail(Exit.Failed, run.StartError ?? "did not start", "not-started");
        }
        else if (run.Cancelled)
        {
            c.Fail(Exit.Cancelled, "cancelled", Reasons.Cancelled);
        }
        else if (run.TimedOut)
        {
            c.Fail(Exit.Timeout, name + ": longer than " + timeout + " s", Reasons.Timeout);
        }
        else if (run.Code != 0)
        {
            c.Fail(Exit.Failed, name + ": exit code " + run.Code, "task-failed");
        }
    }

    // ------------------------------------------------------------------ Android

    /// <summary>Set by device.use: the device of Android commands without --device.</summary>
    public static volatile string? DefaultDevice;

    private static List<string> AdbBase(string? device)
    {
        device ??= DefaultDevice;
        return device == null ? new List<string>() : new List<string> { "-s", device };
    }

    private static ProcessRunner.Result? Adb(CommandCall c, Project p, string? device, double timeout, params string[] args)
    {
        ProcessRunner.Result r = ProcessRunner.Run(p, p.Adb(), AdbBase(device).Concat(args), null, null, timeout, c.Cancel);
        c.Out.Append(r.Output);
        if (r.NotStarted)
        {
            c.Fail(Exit.Failed, "adb: " + r.StartError, "no-adb");
            return null;
        }

        if (r.Code != 0)
        {
            c.Fail(Exit.Failed, "adb " + args[0] + ": exit code " + r.Code, "adb-failed");
            return null;
        }

        return r;
    }

    private static void Cpu(CommandCall c, Project p)
    {
        string? device = c.Get("--device");
        double seconds = Math.Clamp(c.Number("--seconds", 5), 0.5, 120);
        ProcessRunner.Result? pid = Adb(c, p, device, 30, "shell", "pidof", c.Text("package"));
        if (pid == null)
        {
            c.Out.Clear();
            c.Fail(Exit.Failed, c.Text("package") + " is not running", "not-running");
            return;
        }

        string id = pid.Output.Trim().Split(' ')[0];
        c.Out.Clear();
        (long Ticks, double At)? Sample()
        {
            ProcessRunner.Result r = ProcessRunner.Run(p, p.Adb(), AdbBase(device).Concat(new[] { "shell", "cat", "/proc/" + id + "/stat" }), null, null, 30, c.Cancel);
            double at = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            // fields after the name (which may hold spaces): state is the 3rd field, utime the 14th, stime the 15th
            int close = r.Output.LastIndexOf(')');
            if (r.Code != 0 || close < 0)
            {
                return null;
            }

            string[] f = r.Output[(close + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return f.Length > 12 && long.TryParse(f[11], out long u) && long.TryParse(f[12], out long s2) ? (u + s2, at) : null;
        }

        var a = Sample();
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        var b = Sample();
        if (a == null || b == null)
        {
            c.Fail(Exit.Failed, "cannot read /proc/" + id + "/stat", "no-stat");
            return;
        }

        // USER_HZ is 100 on Android
        double busy = (b.Value.Ticks - a.Value.Ticks) / 100.0;
        double pct = busy / (b.Value.At - a.Value.At) * 100;
        c.Data["pid"] = int.Parse(id, CultureInfo.InvariantCulture);
        c.Data["cpuPercent"] = Math.Round(pct, 2);
        c.Data["seconds"] = Math.Round(b.Value.At - a.Value.At, 2);
        c.Out.Append(c.Text("package")).Append(": ").Append(pct.ToString("F2", CultureInfo.InvariantCulture)).Append(" % of a core over ")
            .Append((b.Value.At - a.Value.At).ToString("F1", CultureInfo.InvariantCulture)).Append(" s\n");
    }

    private static void Wake(CommandCall c, Project p)
    {
        string? device = c.Get("--device");
        // Попытки, не требования: часть прошивок (MIUI) запрещает adb вводить события без отдельной настройки.
        // Итог решает проверка ниже — экран включён и не заперт.
        ProcessRunner.Result key = ProcessRunner.Run(p, p.Adb(), AdbBase(device).Concat(new[] { "shell", "input", "keyevent", "KEYCODE_WAKEUP" }), null, null, 30, c.Cancel);
        if (key.NotStarted)
        {
            c.Fail(Exit.Failed, "adb: " + key.StartError, "no-adb");
            return;
        }

        bool injected = key.Code == 0 && !key.Output.Contains("SecurityException", StringComparison.Ordinal);
        if (injected)
        {
            ProcessRunner.Run(p, p.Adb(), AdbBase(device).Concat(new[] { "shell", "wm", "dismiss-keyguard" }), null, null, 30, c.Cancel);
            Thread.Sleep(500);
        }

        ProcessRunner.Result? power = Adb(c, p, device, 30, "shell", "dumpsys", "power");
        if (power == null)
        {
            return;
        }

        c.Out.Clear();
        bool awake = power.Output.Contains("mWakefulness=Awake", StringComparison.Ordinal);
        ProcessRunner.Result window = ProcessRunner.Run(p, p.Adb(), AdbBase(device).Concat(new[] { "shell", "dumpsys", "window" }), null, null, 30, c.Cancel);
        bool locked = window.Output.Contains("mDreamingLockscreen=true", StringComparison.Ordinal)
            || window.Output.Contains("isKeyguardShowing=true", StringComparison.Ordinal)
            || window.Output.Contains("mShowingLockscreen=true", StringComparison.Ordinal);
        c.Data["awake"] = awake;
        c.Data["locked"] = locked;
        if (!awake || locked)
        {
            c.Fail(Exit.Failed, (awake ? "the screen is on but locked" : "the screen is off") + (injected ? "" : " (this device does not let adb press keys)") + ": a person has to unlock it", "locked");
            return;
        }

        c.Out.Append("awake, unlocked\n");
    }

    private static void ApkInstall(CommandCall c, Project p)
    {
        if (!p.TryInside(c.Text("apk"), out string apk) || !File.Exists(apk))
        {
            c.Fail(Exit.BadArgs, "no APK " + c.Text("apk") + " in the project", Reasons.NotFound);
            return;
        }

        c.Phase("installing");
        if (Adb(c, p, c.Get("--device"), 600, "install", "-r", "-t", apk) != null)
        {
            c.Data["bytes"] = new FileInfo(apk).Length;
        }
    }

    private static void AppStart(CommandCall c, Project p)
    {
        string pkg = c.Text("package");
        string? device = c.Get("--device");
        ProcessRunner.Result? resolve = Adb(c, p, device, 30, "shell", "cmd", "package", "resolve-activity", "--brief", "-c", "android.intent.category.LAUNCHER", pkg);
        if (resolve == null)
        {
            return;
        }

        string? component = resolve.Output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith(pkg, StringComparison.Ordinal) && l.Contains('/'));
        if (component == null)
        {
            c.Fail(Exit.Failed, pkg + ": no launcher activity (is it installed?)", Reasons.NotFound);
            return;
        }

        c.Out.Clear();
        if (c.Flag("--cold") && Adb(c, p, device, 30, "shell", "am", "force-stop", pkg) == null)
        {
            return;
        }

        Thread.Sleep(c.Flag("--cold") ? 500 : 0);
        ProcessRunner.Result? start = Adb(c, p, device, 120, "shell", "am", "start", "-W", "-n", component);
        if (start == null)
        {
            return;
        }

        long? total = start.Output.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("TotalTime:", StringComparison.Ordinal))
            .Select(l => long.TryParse(l.Substring(10).Trim(), out long v) ? v : (long?)null).FirstOrDefault();
        c.Data["component"] = component;
        c.Data["totalTimeMs"] = total;
        if (total != null)
        {
            c.Out.Append("start: ").Append(total).Append(" ms\n");
        }
    }

    private static void Logcat(CommandCall c, Project p)
    {
        string? device = c.Get("--device");
        var args = new List<string> { "logcat", "-d", "-v", "time", "-t", Math.Clamp(c.Int("--last", 300), 1, 20000).ToString(CultureInfo.InvariantCulture) };
        if (c.Get("--pkg") is { } pkg)
        {
            ProcessRunner.Result? pid = Adb(c, p, device, 30, "shell", "pidof", pkg);
            if (pid == null)
            {
                c.Fail(Exit.Failed, pkg + " is not running", "not-running");
                return;
            }

            c.Out.Clear();
            args.Add("--pid=" + pid.Output.Trim().Split(' ')[0]);
        }

        Adb(c, p, device, 60, args.ToArray());
    }

    private static void Screen(CommandCall c, Project p)
    {
        ProcessRunner.Result r = ProcessRunner.Run(p, p.Adb(), AdbBase(c.Get("--device")).Concat(new[] { "exec-out", "screencap", "-p" }), null, null, 60, c.Cancel, binaryStdout: true);
        if (r.Code != 0 || r.Stdout.Length < 8 || r.Stdout[1] != (byte)'P')
        {
            c.Fail(Exit.Failed, "screencap failed: " + r.Output.Trim(), "adb-failed");
            return;
        }

        c.Artifacts.Add(new Artifact { Name = "screen.png", Kind = "image/png", Bytes = r.Stdout });
        c.Out.Append("screenshot, ").Append(r.Stdout.Length / 1024).Append(" KB\n");
    }

    private static void MemInfo(CommandCall c, Project p)
    {
        ProcessRunner.Result? r = Adb(c, p, c.Get("--device"), 60, "shell", "dumpsys", "meminfo", c.Text("package"));
        if (r == null)
        {
            return;
        }

        string? pss = r.Output.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("TOTAL PSS:", StringComparison.Ordinal));
        if (pss != null && long.TryParse(pss.Substring(10).Trim().Split(' ')[0], out long kb))
        {
            c.Data["totalPssKb"] = kb;
        }
    }

    // ------------------------------------------------------------------ games

    private static void GameList(CommandCall c, HostState h)
    {
        var list = new JsonArray();
        var attached = h.Games.Attached();
        foreach (Game g in Games.ScanDesktop().Concat(attached.Where(a => a.Platform == "android")))
        {
            bool isAttached = attached.Any(a => a.Id == g.Id);
            list.Add((JsonNode)new JsonObject { ["id"] = g.Id, ["app"] = g.App, ["pid"] = g.Pid, ["platform"] = g.Platform, ["attached"] = isAttached, ["current"] = g.Id == h.Games.Current });
            c.Out.Append(g.Id).Append("  ").Append(g.App).Append(isAttached ? "  attached" : "").Append(g.Id == h.Games.Current ? " (current)" : "").Append('\n');
        }

        c.Data["games"] = list;
        if (list.Count == 0)
        {
            c.Out.Append("no games running\n");
        }
    }

    private static void GameLaunch(CommandCall c, HostState h)
    {
        Project p = h.Project;
        if (!p.TryInside(c.Text("exe"), out string exe) || !File.Exists(exe))
        {
            c.Fail(Exit.BadArgs, "no program " + c.Text("exe") + " in the project", Reasons.NotFound);
            return;
        }

        var env = new Dictionary<string, string>();
        foreach (string pair in c.Text("--env").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq > 0)
            {
                env[pair.Substring(0, eq).Trim()] = pair.Substring(eq + 1);
            }
        }

        Process? proc = ProcessRunner.StartDetached(p, exe, Array.Empty<string>(), p.Root, env);
        if (proc == null)
        {
            c.Fail(Exit.Failed, "could not start " + c.Text("exe"), "not-started");
            return;
        }

        int pid = proc.Id;
        double wait = c.Number("--wait", 30);
        var watch = Stopwatch.StartNew();
        c.Phase("waiting for the bridge");
        while (watch.Elapsed.TotalSeconds < wait && !c.Cancel.IsCancellationRequested)
        {
            if (proc.HasExited)
            {
                c.Fail(Exit.Failed, c.Text("exe") + " exited with code " + proc.ExitCode, "exited");
                return;
            }

            Game? g = Games.ScanDesktop().FirstOrDefault(x => x.Pid == pid);
            if (g != null)
            {
                if (h.Games.Attach(g) is { } why)
                {
                    c.Fail(Exit.NoTarget, why, Reasons.NoGame);
                    return;
                }

                c.Data["game"] = g.Id;
                c.Data["pid"] = pid;
                c.Out.Append("started ").Append(g.App).Append(" (pid ").Append(pid).Append("), attached as ").Append(g.Id).Append('\n');
                return;
            }

            Thread.Sleep(100);
        }

        c.Fail(Exit.Timeout, "the game started (pid " + pid + ") but did not open a bridge in " + wait + " s: is it a build with NxBridge=true?", Reasons.Timeout);
    }

    private static void GameAttach(CommandCall c, HostState h)
    {
        Game? g;
        if (c.Get("--android") is { } pkg)
        {
            // Сразу после app.start объявления моста ещё нет: ждём его до --wait секунд
            double wait = c.Number("--wait", 20);
            var watch = Stopwatch.StartNew();
            c.Phase("looking for the bridge");
            string? why;
            while (true)
            {
                g = h.Games.FindAndroid(pkg, c.Get("--device") ?? DefaultDevice, c.Cancel, out why, out bool retry);
                if (g != null || !retry || watch.Elapsed.TotalSeconds >= wait || c.Cancel.IsCancellationRequested)
                {
                    break;
                }

                Thread.Sleep(250);
            }

            if (g == null)
            {
                c.Fail(Exit.NoTarget, why ?? "not found", Reasons.NoGame);
                return;
            }
        }
        else
        {
            List<Game> games = Games.ScanDesktop();
            g = c.Has("pid") ? games.FirstOrDefault(x => x.Pid.ToString(CultureInfo.InvariantCulture) == c.Text("pid")) : games.OrderBy(x => x.Pid).LastOrDefault();
            if (g == null)
            {
                c.Fail(Exit.NoTarget, "no running game with a bridge" + (c.Has("pid") ? " with pid " + c.Text("pid") : ""), Reasons.NoGame);
                return;
            }
        }

        if (h.Games.Attach(g) is { } failed)
        {
            c.Fail(Exit.NoTarget, failed, Reasons.NoGame);
            return;
        }

        c.Data["game"] = g.Id;
        c.Out.Append("attached ").Append(g.Id).Append(" (").Append(g.App).Append(")\n");
    }
}
