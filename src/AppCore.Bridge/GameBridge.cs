using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NexusStudio.AppCore.Commands;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Views;

namespace NexusStudio.AppCore.Bridge;

/// <summary>What the bridge's commands act on: set by the app after it builds (and rebuilds, after a restart) its UI.</summary>
public sealed class GameTarget
{
    public UiSurface? Surface;
    public AppViews? Views;
    public AppBoot? Boot;
}

/// <summary>
/// The game bridge: the commands of a running game for the host and agents, in development builds. A loopback TCP
/// server takes one JSON line per connection — <c>{ "token", "command", "args": [...], "timeout" }</c> — and answers
/// with one line, the result. Commands run on the main thread (<see cref="Update"/>, <see cref="AfterFrame"/>), so they
/// see the game as it is between frames; a command may continue over several updates (a screenshot, a transition).
/// The game announces itself with a log line <c>NXBRIDGE {...}</c> (port, token, pid: the host reads it from logcat on
/// Android) and, on a desktop, a file in <c>%LOCALAPPDATA%/NexusStudio/games/</c>. Nothing runs while nobody calls.
/// </summary>
public static class GameBridge
{
    private sealed class Pending
    {
        public required string Command;
        public required string[] Args;
        public readonly TaskCompletionSource<string> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly CancellationTokenSource Cancel = new();
        public CommandCall? Call;
    }

    private static readonly object Gate = new();
    private static readonly Queue<Pending> Queue = new();
    private static readonly List<Pending> Active = new();
    private static TcpListener? listener;
    private static Thread? thread;
    private static volatile bool running;
    private static string? instanceFile;

    public static readonly CommandRegistry Commands = new();
    public static readonly GameTarget Target = new();

    public static int Port { get; private set; }
    public static string Token { get; private set; } = "";
    public static string App { get; private set; } = "";
    public static bool Running => running;

    /// <summary>
    /// Android: <see cref="OperatingSystem.IsAndroid"/> is false in a NativeAOT build for linux-bionic, so the runtime
    /// identifier the app was built for decides.
    /// </summary>
    public static bool IsAndroid { get; } = OperatingSystem.IsAndroid()
        || System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier.StartsWith("linux-bionic", StringComparison.Ordinal)
        || System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier.StartsWith("android", StringComparison.Ordinal);

    /// <summary>Updates done since start: a command waits for the next one to see the effect of what it did.</summary>
    public static long UpdateCount { get; private set; }

    /// <summary>When the loop must run again: at once while a command is in progress.</summary>
    public static double NextWake => Active.Count > 0 || Volatile.Read(ref queued) > 0 ? AppFrame.Now : double.PositiveInfinity;

    private static int queued;

    /// <summary>Opens the bridge (NX_BRIDGE=0 keeps it closed) and adds the game's standard commands.</summary>
    public static bool Start(string app)
    {
        if (running || Environment.GetEnvironmentVariable("NX_BRIDGE") == "0")
        {
            return running;
        }

        App = app;
        GameCommands.Register(Commands);
        // Не RandomNumberGenerator: на Android (linux-bionic) он грузит OpenSSL, которого там нет, и процесс падает.
        // Guid.NewGuid берёт случайные байты системы (getrandom / arc4random) без OpenSSL.
        Token = Guid.NewGuid().ToString("N");
        int wanted = int.TryParse(Environment.GetEnvironmentVariable("NX_BRIDGE_PORT"), out int p) ? p : 0;
        try
        {
            listener = new TcpListener(IPAddress.Loopback, wanted);
            listener.Start();
        }
        catch (SocketException e)
        {
            NxUtil.Log("bridge: cannot listen: " + e.Message);
            return false;
        }

        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        running = true;
        GameLog.Start();
        thread = new Thread(Accept) { IsBackground = true, Name = "nexus-bridge" };
        thread.Start();
        string announce = "{\"app\":\"" + app + "\",\"pid\":" + Environment.ProcessId + ",\"port\":" + Port + ",\"token\":\"" + Token + "\"}";
        NxUtil.Log("NXBRIDGE " + announce);
        // Файл для хоста — только на десктопе; на Android хост читает строку NXBRIDGE из logcat
        string appData = IsAndroid ? "" : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (appData.Length > 0)
        {
            try
            {
                string dir = Path.Combine(appData, "NexusStudio", "games");
                Directory.CreateDirectory(dir);
                instanceFile = Path.Combine(dir, Environment.ProcessId + ".json");
                File.WriteAllText(instanceFile, announce);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                instanceFile = null;
                NxUtil.Log("bridge: no instance file: " + e.Message);
            }
        }

        return true;
    }

    public static void Stop()
    {
        if (!running)
        {
            return;
        }

        running = false;
        listener?.Stop();
        if (instanceFile != null)
        {
            try
            {
                File.Delete(instanceFile);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Runs the calls that came in and steps the ones in progress. Call at the end of every update.</summary>
    public static void Update()
    {
        UpdateCount++;
        if (Volatile.Read(ref queued) == 0 && Active.Count == 0)
        {
            return;
        }

        while (true)
        {
            Pending? p;
            lock (Gate)
            {
                if (!Queue.TryDequeue(out p))
                {
                    break;
                }

                queued--;
            }

            CommandCall? call = Commands.Prepare(p.Command, p.Args, out CommandResult? refused);
            if (call == null)
            {
                p.Done.TrySetResult(refused!.ToJson(inlineBytes: true));
                continue;
            }

            call.Cancel = p.Cancel.Token;
            p.Call = call;
            Active.Add(p);
        }

        Step();
    }

    /// <summary>Steps the calls that wait for a frame (a screenshot). Call after every frame is drawn.</summary>
    public static void AfterFrame()
    {
        if (Active.Count > 0)
        {
            Step();
        }
    }

    private static void Step()
    {
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            Pending p = Active[i];
            CommandCall call = p.Call!;
            if (p.Cancel.IsCancellationRequested && call.Continuation != null)
            {
                call.Continuation = null;
                call.Fail(Exit.Cancelled, "cancelled (the caller left or time ran out)", Reasons.Cancelled);
            }
            else
            {
                CommandRegistry.Invoke(call);
            }

            if (call.Continuation == null)
            {
                Active.RemoveAt(i);
                p.Done.TrySetResult(CommandResult.From(call).ToJson(inlineBytes: true));
            }
        }
    }

    private static void Accept()
    {
        while (running)
        {
            TcpClient client;
            try
            {
                client = listener!.AcceptTcpClient();
            }
            catch (SocketException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            ThreadPool.QueueUserWorkItem(static c => Serve((TcpClient)c!), client);
        }
    }

    private static void Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 10000;
                NetworkStream stream = client.GetStream();
                string? line = ReadLine(stream, 1 << 20);
                string answer = line == null ? Refuse("bad request") : Handle(line);
                byte[] bytes = Encoding.UTF8.GetBytes(answer + "\n");
                stream.Write(bytes);
            }
            catch (IOException)
            {
            }
        }
    }

    private static string Handle(string line)
    {
        string command;
        string[] args;
        double timeout;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(line);
            JsonElement r = doc.RootElement;
            if (!r.TryGetProperty("token", out JsonElement tok) || tok.GetString() != Token)
            {
                return CommandResult.Fail(Exit.Denied, "bad-token", "wrong token").ToJson();
            }

            command = r.GetProperty("command").GetString() ?? "";
            var list = new List<string>();
            if (r.TryGetProperty("args", out JsonElement a) && a.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement x in a.EnumerateArray())
                {
                    list.Add(x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : x.GetRawText());
                }
            }

            args = list.ToArray();
            timeout = r.TryGetProperty("timeout", out JsonElement t) && t.ValueKind == JsonValueKind.Number ? t.GetDouble() : 60;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return Refuse("bad request: " + e.Message);
        }

        var p = new Pending { Command = command, Args = args };
        lock (Gate)
        {
            Queue.Enqueue(p);
            queued++;
        }

        AppFrame.WakeFromAnyThread();
        if (p.Done.Task.Wait(TimeSpan.FromSeconds(Math.Clamp(timeout, 1, 3600))))
        {
            return p.Done.Task.Result;
        }

        p.Cancel.Cancel();
        AppFrame.WakeFromAnyThread();
        return p.Done.Task.Wait(TimeSpan.FromSeconds(5)) ? p.Done.Task.Result : CommandResult.Fail(Exit.Timeout, Reasons.Timeout, "the game did not finish in time").ToJson();
    }

    private static string Refuse(string why) => CommandResult.Fail(Exit.BadArgs, Reasons.BadRequest, why).ToJson();

    private static string? ReadLine(Stream s, int limit)
    {
        var buffer = new MemoryStream();
        Span<byte> one = stackalloc byte[1];
        while (buffer.Length < limit)
        {
            int n = s.Read(one);
            if (n <= 0)
            {
                return buffer.Length > 0 ? Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length) : null;
            }

            if (one[0] == (byte)'\n')
            {
                return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            }

            buffer.WriteByte(one[0]);
        }

        return null;
    }
}
