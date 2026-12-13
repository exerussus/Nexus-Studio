using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.Host;

/// <summary>The host of one project: registry, calls, games, and the transports (HTTP, efc). One per project folder.</summary>
internal sealed class HostState
{
    public static readonly string Version = typeof(HostState).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0";

    private readonly ManualResetEventSlim stop = new(false);
    private HttpApi? http;
    private EfcServer? efc;

    public HostState(Project project)
    {
        Project = project;
        Registry = new CommandRegistry();
        Calls = new Calls(Registry, project);
        Games = new Games(Registry, project);
        Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
    }

    public Project Project { get; }

    public CommandRegistry Registry { get; }

    public Calls Calls { get; }

    public Games Games { get; }

    public string Token { get; }

    public DateTime Started { get; } = DateTime.UtcNow;

    public int HttpPort => http?.Port ?? 0;

    public string ChannelDir => efc?.Dir ?? Path.Combine(Project.Dir, "efc");

    /// <summary>Stops after <paramref name="delayMs"/>: the answer to the call that asked goes out first.</summary>
    public void StopSoon(int delayMs = 300) => new Thread(() =>
    {
        Thread.Sleep(delayMs);
        stop.Set();
    }) { IsBackground = true }.Start();

    /// <summary>Serves until host.stop or Ctrl+C. Returns the process exit code.</summary>
    /// <param name="afterPid">Upgrade: the old host, to wait for before serving (0: none).</param>
    public int Run(int afterPid = 0)
    {
        Directory.CreateDirectory(Project.Dir);
        if (afterPid > 0 && !Upgrade.Takeover(Project, afterPid))
        {
            return Exit.Busy;
        }

        if (Instance.Read(Project) is { } other && Instance.Alive(other))
        {
            Console.Error.WriteLine("a host already serves " + Project.Root + " (pid " + other.Pid + ")");
            return Exit.Busy;
        }

        // один хост на проект, даже когда двое стартуют разом (страж и клиент): замок держится, пока жив процесс
        FileStream lk;
        try
        {
            lk = new FileStream(Path.Combine(Project.Dir, "host.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            Console.Error.WriteLine("another host is starting for " + Project.Root);
            return Exit.Busy;
        }

        using FileStream held = lk;
        HostCommands.Register(Registry, this);
        Upgrade.Register(Registry, this);
        Guard.Register(Registry, this);
        http = new HttpApi(this);
        http.Start();
        efc = new EfcServer(this);
        efc.Start();
        Instance.Write(Project, new Instance.Info(Environment.ProcessId, http.Port, Token, Version));
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Set();
        };
        Console.WriteLine("nexus host " + Version + " — " + Project.Root);
        Console.WriteLine("http 127.0.0.1:" + http.Port + ", efc " + Project.Relative(efc.Dir) + ", pid " + Environment.ProcessId);
        if (afterPid > 0)
        {
            Console.WriteLine("took over from pid " + afterPid);
            Upgrade.Cleanup(Project);
        }

        stop.Wait();
        efc.Stop();
        http.Stop();
        Instance.Remove(Project);
        return Exit.Ok;
    }
}

/// <summary><c>.nexus/host.json</c>: how clients reach the running host (port and token; the folder is git-ignored).</summary>
internal static class Instance
{
    public sealed record Info(int Pid, int Port, string Token, string Version);

    public static Info? Read(Project p)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(p.InstanceFile));
            var e = doc.RootElement;
            return new Info(e.GetProperty("pid").GetInt32(), e.GetProperty("port").GetInt32(), Json.Str(e, "token") ?? "", Json.Str(e, "version") ?? "");
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or System.Collections.Generic.KeyNotFoundException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static bool Alive(Info i)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(i.Pid);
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

    public static void Write(Project p, Info i) => Json.WriteAtomic(p.InstanceFile, Json.Write(w =>
    {
        w.WriteStartObject();
        w.WriteNumber("pid", i.Pid);
        w.WriteNumber("port", i.Port);
        w.WriteString("token", i.Token);
        w.WriteString("version", i.Version);
        w.WriteString("project", p.Root);
        w.WriteString("started", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        w.WriteEndObject();
    }, indented: true));

    public static void Remove(Project p)
    {
        try
        {
            File.Delete(p.InstanceFile);
        }
        catch (IOException)
        {
        }
    }
}
