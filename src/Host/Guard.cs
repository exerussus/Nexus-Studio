using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.Host;

/// <summary>
/// The guard: a small process that starts the host when somebody asks for it, so the host need not run all the
/// time and comes back after a crash or a stop.
/// <para>
/// The command line and MCP start the host themselves. A client of the efc channel cannot (it may run in a VM), so
/// while the host is down the guard keeps the channel's pulse with <c>state: "busy"</c> (the request is taken,
/// it runs later) and starts the host as soon as a request appears in <c>requests/</c>. The host then takes over
/// the pulse. Once the host runs, the guard only looks every half second whether it still does.
/// </para>
/// <para>
/// One guard per project (<c>.nexus/guard.lock</c>). It runs from its own copy, <c>.nexus/bin/guard/</c>, so
/// <c>host.upgrade</c> can replace the host's executable under it. On Windows <c>guard.install</c> adds it to the
/// user's autostart (HKCU Run); <c>guard.uninstall</c> takes it out and stops it.
/// </para>
/// </summary>
internal static class Guard
{
    private static string Dir(Project p) => Path.Combine(Upgrade.BinDir(p), "guard");

    private static string Exe(Project p) => Path.Combine(Dir(p), Upgrade.ExeName);

    private static string LockFile(Project p) => Path.Combine(p.Dir, "guard.lock");

    private static string StopFile(Project p) => Path.Combine(p.Dir, "guard.stop");

    private static string PidFile(Project p) => Path.Combine(p.Dir, "guard.pid");

    private static string Log(Project p) => Path.Combine(p.Dir, "guard.log");

    private static string RunValue(Project p) => "Nexus host guard (" + p.Name + ")";

    /// <summary><c>nexus guard</c>: runs until <c>guard.uninstall</c> (or another guard holds the lock).</summary>
    public static int Run(Project p)
    {
        Directory.CreateDirectory(p.Dir);
        FileStream lk;
        try
        {
            lk = new FileStream(LockFile(p), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return Exit.Busy;
        }

        using (lk)
        {
            TryDelete(StopFile(p));
            File.WriteAllText(PidFile(p), Environment.ProcessId + "\n");
            Write(p, "guard " + HostState.Version + " started (pid " + Environment.ProcessId + ")");
            string requests = Path.Combine(p.Dir, "efc", "requests");
            string alive = Path.Combine(p.Dir, "efc", "alive.json");
            long seq = 0;
            DateTime nextPulse = DateTime.MinValue, quietUntil = DateTime.MinValue;
            while (!File.Exists(StopFile(p)))
            {
                Thread.Sleep(500);
                if (Instance.Read(p) is { } i && Instance.Alive(i))
                {
                    continue;
                }

                // хост лежит: канал отвечает «принято, выполнится позже», пока он не поднимется
                bool asked = Directory.Exists(requests) && Directory.EnumerateFiles(requests, "*.json").Any();
                if (DateTime.UtcNow < quietUntil || UpgradeRunning(p))
                {
                    continue;
                }

                if (DateTime.UtcNow >= nextPulse && Directory.Exists(Path.GetDirectoryName(alive)))
                {
                    seq++;
                    Pulse(alive, seq);
                    nextPulse = DateTime.UtcNow.AddSeconds(2);
                }

                if (!asked)
                {
                    continue;
                }

                Write(p, "a request is waiting: starting the host");
                if (Client.StartHost(p, File.Exists(Upgrade.Installed(p)) ? Upgrade.Installed(p) : null, out string? why) is { } started)
                {
                    Write(p, "host started (pid " + started.Pid + ")");
                }
                else
                {
                    // не поднялся: пульс убрать, чтобы клиенты не ждали зря (они выйдут с кодом 13), и не биться чаще раза в 30 с
                    Write(p, "the host did not start: " + why);
                    TryDelete(alive);
                    quietUntil = DateTime.UtcNow.AddSeconds(30);
                }
            }

            Write(p, "guard stopped");
            TryDelete(StopFile(p));
            TryDelete(PidFile(p));
        }

        return Exit.Ok;
    }

    public static void Register(CommandRegistry r, HostState h)
    {
        r.Add(new CommandSpec
        {
            Name = "guard.status",
            Summary = "The guard that starts the host on demand: running, autostart",
            Flags = CommandFlags.ReadOnly,
            Handler = c => Status(c, h.Project),
        });
        r.Add(new CommandSpec
        {
            Name = "guard.install",
            Summary = "Install the guard (a copy of this host's build), add it to the user's autostart (Windows) and start it",
            Flags = CommandFlags.Idempotent,
            Handler = c => Install(c, h.Project),
        });
        r.Add(new CommandSpec
        {
            Name = "guard.uninstall",
            Summary = "Stop the guard and take it out of autostart (the host itself keeps running)",
            Flags = CommandFlags.Idempotent,
            Handler = c => Uninstall(c, h.Project),
        });
    }

    private static int? RunningPid(Project p)
    {
        try
        {
            int pid = int.Parse(File.ReadAllText(PidFile(p)).Trim(), System.Globalization.CultureInfo.InvariantCulture);
            using var proc = Process.GetProcessById(pid);
            return proc.HasExited ? null : pid;
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Status(CommandCall c, Project p)
    {
        int? pid = RunningPid(p);
        string? autostart = Autostart.Get(RunValue(p));
        c.Data["running"] = pid != null;
        c.Data["pid"] = pid;
        c.Data["autostart"] = autostart != null;
        c.Out.Append("guard: ").Append(pid != null ? "running (pid " + pid + ")" : "not running").Append('\n');
        c.Out.Append("autostart: ").Append(autostart ?? (OperatingSystem.IsWindows() ? "off" : "not on this system")).Append('\n');
    }

    private static void Install(CommandCall c, Project p)
    {
        string? self = Environment.ProcessPath;
        if (self == null || File.Exists(Path.ChangeExtension(self, ".dll")))
        {
            c.Fail(Exit.Failed, "only a published host (NativeAOT) can be installed as the guard", "not-single-file");
            return;
        }

        // старый страж отпускает свой exe, прежде чем его заменить
        if (RunningPid(p) is { } old)
        {
            StopGuard(p, old);
        }

        try
        {
            Directory.CreateDirectory(Dir(p));
            File.Copy(self, Exe(p), overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            c.Fail(Exit.Failed, "cannot copy the guard: " + e.Message, "locked");
            return;
        }

        string[] args = { "--project", p.Root, "guard" };
        if (OperatingSystem.IsWindows())
        {
            var line = new StringBuilder(Detach.Quote(Exe(p)));
            foreach (string a in args.Append("--detach"))
            {
                line.Append(' ').Append(Detach.Quote(a));
            }

            Autostart.Set(RunValue(p), line.ToString());
            c.Out.Append("autostart: ").Append(line).Append('\n');
        }

        int pid = Detach.Start(Exe(p), args, p.Root);
        if (pid == 0)
        {
            pid = Client.StartAttached(Exe(p), args, p.Root, out _) ?? 0;
        }

        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 5 && RunningPid(p) == null)
        {
            Thread.Sleep(100);
        }

        if (RunningPid(p) is not { } running)
        {
            c.Fail(Exit.Failed, "the guard did not start (see .nexus/guard.log)", "not-started");
            return;
        }

        c.Data["pid"] = running;
        c.Out.Append("guard running (pid ").Append(running).Append("): it starts the host when a request comes and the host is down\n");
    }

    private static void Uninstall(CommandCall c, Project p)
    {
        Autostart.Remove(RunValue(p));
        if (RunningPid(p) is { } pid)
        {
            StopGuard(p, pid);
            c.Out.Append("guard stopped\n");
        }

        c.Out.Append("autostart removed\n");
    }

    private static void StopGuard(Project p, int pid)
    {
        File.WriteAllText(StopFile(p), "stop\n");
        try
        {
            using var proc = Process.GetProcessById(pid);
            proc.WaitForExit(5000);
        }
        catch (ArgumentException)
        {
        }
    }

    /// <summary><c>guard --detach</c> from autostart: the same guard without a console window.</summary>
    public static int Detached(Project p)
    {
        string exe = Environment.ProcessPath ?? Upgrade.ExeName;
        string[] args = { "--project", p.Root, "guard" };
        return Detach.Start(exe, args, p.Root) != 0 ? Exit.Ok : Run(p);
    }

    private static bool UpgradeRunning(Project p)
    {
        string marker = Path.Combine(p.Dir, "upgrade.json");
        return File.Exists(marker) && DateTime.UtcNow - File.GetLastWriteTimeUtc(marker) < TimeSpan.FromSeconds(60);
    }

    private static void Pulse(string file, long seq)
    {
        try
        {
            Json.WriteAtomic(file, Json.Write(w =>
            {
                w.WriteStartObject();
                w.WriteNumber("v", 1);
                w.WriteNumber("seq", seq);
                w.WriteString("at", DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
                w.WriteNumber("beat", 2);
                w.WriteString("server", "nexus-guard");
                w.WriteString("version", HostState.Version);
                w.WriteNumber("pid", Environment.ProcessId);
                w.WriteString("state", "busy");
                w.WriteStartObject("detail");
                w.WriteString("host", "asleep: starts on the first request");
                w.WriteEndObject();
                w.WriteEndObject();
            }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void Write(Project p, string line)
    {
        try
        {
            File.AppendAllText(Log(p), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + " " + line + "\n");
        }
        catch (IOException)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>The user's autostart on Windows (HKCU\Software\Microsoft\Windows\CurrentVersion\Run); nothing elsewhere.</summary>
internal static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string? Get(string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key);
        return k?.GetValue(name) as string;
    }

    public static void Set(string name, string command)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key);
        k.SetValue(name, command);
    }

    public static void Remove(string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key, writable: true);
        k?.DeleteValue(name, throwOnMissingValue: false);
    }
}
