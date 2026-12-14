using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.Host;

/// <summary>
/// Where the host runs from, and replacing it while it runs.
/// <para>
/// The host runs from its own copy in <c>.nexus/bin/</c>, never from a build folder: a build can then write a new
/// <c>nexus</c> while the old one serves. <c>nexus start</c> installs the copy it was started from and remembers it
/// as the source; <c>host.upgrade</c> puts the source's new build in place and restarts the host from it.
/// </para>
/// <para>
/// Upgrade: the running exe is renamed to <c>.old</c> (Windows allows renaming a running exe, not deleting it), the
/// new one is copied in and started with <c>--after &lt;pid&gt;</c>. The new host writes <c>.nexus/upgrade.json</c>
/// at once, so the old one knows it runs, then waits for the old one to exit before it takes the port and the efc
/// channel. The old host answers the call and stops. A new host that does not report in 15 s is killed and the old
/// exe is put back: the host is never left down.
/// </para>
/// </summary>
internal static class Upgrade
{
    public static string ExeName => OperatingSystem.IsWindows() ? "nexus.exe" : "nexus";

    public static string BinDir(Project p) => Path.Combine(p.Dir, "bin");

    public static string Installed(Project p) => Path.Combine(BinDir(p), ExeName);

    private static string SourceFile(Project p) => Path.Combine(BinDir(p), "source.txt");

    private static string Marker(Project p) => Path.Combine(p.Dir, "upgrade.json");

    /// <summary>
    /// Before a start with no host running: copies the running exe into <c>.nexus/bin/</c> (when it is another file)
    /// and remembers it as the source. Returns the exe to start: the installed copy, or this one when copying failed.
    /// </summary>
    public static string Install(Project p, string? from = null)
    {
        string self = from ?? Environment.ProcessPath ?? ExeName;
        string target = Installed(p);
        if (SamePath(self, target) || !SingleFile(self))
        {
            return self;
        }

        try
        {
            Directory.CreateDirectory(BinDir(p));
            File.Copy(self, target, overwrite: true);
            File.WriteAllText(SourceFile(p), Path.GetFullPath(self) + "\n");
            return target;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // the installed copy is busy (a host of an older layout still runs it): start this one
            return self;
        }
    }

    /// <summary>The build the host was installed from (the default of host.upgrade), or null.</summary>
    public static string? Source(Project p)
    {
        try
        {
            string s = File.ReadAllText(SourceFile(p)).Trim();
            return s.Length > 0 ? s : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Register(CommandRegistry r, HostState h) => r.Add(new CommandSpec
    {
        Name = "host.upgrade",
        Summary = "Replace the running host with a new build and restart it (the calls in the queue wait and go to the new one)",
        Args = new[]
        {
            CommandArg.Opt("--from", "the new nexus executable (default: the build the host was started from)"),
            CommandArg.Opt("--build", "a task to run first that builds it (e.g. host.win)"),
            CommandArg.Flag("--force", "even when other calls are running (they are cut off)"),
        },
        Flags = CommandFlags.Long,
        Handler = c => Run(c, h),
    });

    private static void Run(CommandCall c, HostState h)
    {
        Project p = h.Project;
        string? from = c.Get("--from") ?? Source(p);
        if (from == null)
        {
            c.Fail(Exit.BadArgs, "no --from, and the host does not know its build (start it once with nexus start)", Reasons.NotFound);
            return;
        }

        string src = Path.IsPathRooted(from) ? from : Path.Combine(p.Root, from);

        string self = Environment.ProcessPath ?? "";
        if (!SingleFile(self) || !SingleFile(src))
        {
            c.Fail(Exit.Failed, "only a published single-file host (NativeAOT) can be swapped in place", "not-single-file");
            return;
        }

        if (self.Length == 0 || SamePath(src, self))
        {
            c.Fail(Exit.Failed, "the host runs from " + self + " itself: stop it and run nexus start once, it then runs from .nexus/bin", "same-file");
            return;
        }

        int others = h.Calls.Running().Count() - 1;
        if (others > 0 && !c.Flag("--force"))
        {
            c.Fail(Exit.Busy, others + " other call(s) running: wait for them or give --force", Reasons.Busy);
            return;
        }

        if (c.Get("--build") is { } task)
        {
            c.Phase("building (" + task + ")");
            CommandResult built = h.Registry.Run("task.run", new[] { task }, c.Cancel);
            if (built.ExitCode != Exit.Ok)
            {
                c.Out.Append(built.Output);
                c.Fail(built.ExitCode, "the build failed (" + task + "): the host stays as it is", built.Reason ?? "build-failed");
                return;
            }
        }

        if (!File.Exists(src))
        {
            c.Fail(Exit.BadArgs, "no " + src + " (build the host first, or give --build)", Reasons.NotFound);
            return;
        }

        // новая сборка должна хотя бы запускаться
        c.Phase("checking the new build");
        string? version = VersionOf(src, c.Cancel);
        if (version == null)
        {
            c.Fail(Exit.Failed, src + " --version did not answer: not a working build", "bad-build");
            return;
        }

        c.Phase("swapping the executable");
        string old = self + ".old";
        try
        {
            if (File.Exists(old))
            {
                File.Delete(old);
            }

            File.Move(self, old);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            c.Fail(Exit.Failed, "cannot move the running host aside: " + e.Message, "locked");
            return;
        }

        try
        {
            File.Copy(src, self);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Restore(self, old);
            c.Fail(Exit.Failed, "cannot put the new build in place: " + e.Message, "locked");
            return;
        }

        TryDelete(Marker(p));
        c.Phase("starting " + version);
        string[] args = { "--project", p.Root, "--log", "serve", "--after", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        int pid = Detach.Start(self, args, p.Root);
        if (pid == 0)
        {
            pid = Client.StartAttached(self, args, p.Root, out string? why) ?? 0;
            if (pid == 0)
            {
                Restore(self, old);
                c.Fail(Exit.Failed, why ?? "could not start the new host", "not-started");
                return;
            }
        }

        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 15 && MarkerPid(p) != pid)
        {
            Thread.Sleep(50);
        }

        if (MarkerPid(p) != pid)
        {
            try
            {
                using var child = Process.GetProcessById(pid);
                child.Kill();
                child.WaitForExit(5000);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }

            Restore(self, old);
            c.Fail(Exit.Failed, "the new host (pid " + pid + ") did not report in 15 s: the old one goes on", "not-started");
            return;
        }

        c.Data["from"] = HostState.Version;
        c.Data["to"] = version;
        c.Data["pid"] = pid;
        c.Out.Append("upgrading ").Append(HostState.Version).Append(" → ").Append(version).Append(": the new host (pid ").Append(pid)
            .Append(") takes over when this one stops\n");

        // ответ должен уйти по всем транспортам до остановки
        h.StopSoon(1000);
    }

    /// <summary>
    /// In the new host, before it serves: reports in, then waits until the old host exits. False: the old one did
    /// not stop in 30 s, this one must not serve.
    /// </summary>
    public static bool Takeover(Project p, int oldPid)
    {
        Json.WriteAtomic(Marker(p), "{\"pid\":" + Environment.ProcessId + ",\"after\":" + oldPid + "}\n");
        try
        {
            using var old = Process.GetProcessById(oldPid);
            if (!old.WaitForExit(30000))
            {
                Console.Error.WriteLine("the old host (pid " + oldPid + ") did not stop in 30 s");
                return false;
            }
        }
        catch (ArgumentException)
        {
            // уже вышел
        }

        return true;
    }

    /// <summary>In the new host, once it serves: the marker and the old exe go away.</summary>
    public static void Cleanup(Project p)
    {
        TryDelete(Marker(p));
        string? self = Environment.ProcessPath;
        if (self == null)
        {
            return;
        }

        // старый процесс только что вышел: Windows может ещё держать файл
        for (int i = 0; i < 20 && File.Exists(self + ".old"); i++)
        {
            TryDelete(self + ".old");
            Thread.Sleep(100);
        }
    }

    private static int MarkerPid(Project p)
    {
        try
        {
            using JsonDocument d = JsonDocument.Parse(File.ReadAllText(Marker(p)));
            return d.RootElement.TryGetProperty("pid", out JsonElement e) && e.TryGetInt32(out int pid) ? pid : 0;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static string? VersionOf(string exe, CancellationToken cancel)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add("--version");
        try
        {
            using Process? proc = Process.Start(psi);
            if (proc == null)
            {
                return null;
            }

            var output = proc.StandardOutput.ReadToEndAsync(cancel);
            if (!proc.WaitForExit(15000))
            {
                proc.Kill();
                return null;
            }

            string v = output.GetAwaiter().GetResult().Trim();
            return proc.ExitCode == 0 && v.Length > 0 ? v : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or OperationCanceledException)
        {
            return null;
        }
    }

    private static void Restore(string self, string old)
    {
        TryDelete(self);
        try
        {
            File.Move(old, self);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("upgrade: could not put " + old + " back: " + e.Message);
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

    /// <summary>A published NativeAOT host is one file; a development build (dotnet + nexus.dll) is not and is run as it is.</summary>
    private static bool SingleFile(string exe) =>
        exe.Length > 0 && !Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
        && !File.Exists(Path.ChangeExtension(exe, ".dll"));

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
