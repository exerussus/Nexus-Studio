using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.Host;

/// <summary>
/// The host's efc/1 channel (<c>.nexus/efc</c>): agents in a VM or a sandbox that see only the project folder call the
/// same commands through files (efc SPEC.md). Requests are taken by rename into <c>active/</c>, run as host calls
/// (a command marked Confirm shows <c>state: waiting</c> while the human decides), and answered in <c>done/</c>;
/// cancel, batches with steps, artifacts (paths in the project), pulse, trash and clean-up as the standard says.
/// </summary>
internal sealed partial class EfcServer
{
    private const double Beat = 2;
    private const int RequestBytes = 1 << 20;
    private const double DefaultTimeout = 600, DefaultKeep = 300, MinKeep = 60, MaxKeep = 86400;
    private readonly HostState host;
    private readonly string instance;
    private readonly ConcurrentDictionary<string, (Call Call, double Keep, DateTime LastWrite)> active = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<Call> finished = new();
    private volatile bool running;
    private bool foreign;
    private long seq;
    private int passportVersion = -1;

    public EfcServer(HostState host)
    {
        this.host = host;
        Dir = Path.Combine(host.Project.Dir, "efc");
        instance = "nexus-host@" + Environment.MachineName + ":" + host.Project.Root;
    }

    public string Dir { get; }

    private string Sub(string name) => Path.Combine(Dir, name);

    [GeneratedRegex("^[a-z0-9_-]{1,64}$")]
    private static partial Regex IdPattern();

    private static bool ValidId(string id) => IdPattern().IsMatch(id) && !Regex.IsMatch(id, "^(con|prn|aux|nul|com[0-9]|lpt[0-9])$");

    public void Start()
    {
        foreach (string d in new[] { "", "requests", "cancel", "active", "done", "trash", "artifacts", "state" })
        {
            Directory.CreateDirectory(Sub(d));
        }

        File.WriteAllText(Sub(".gitignore"), "*\n");
        if (File.Exists(Sub("channel.json")) && ReadInstance() is { } other && other != instance)
        {
            foreign = true;
            Console.Error.WriteLine("efc: the channel belongs to " + other + "; not serving it");
        }

        WritePassport();
        Json.WriteAtomic(Sub("README.txt"), "efc/1 channel of the Nexus host of " + host.Project.Name + ".\nCall: efc --channel <this folder> call help\nStart the host: nexus start (in the project folder)\n");
        WritePointer();
        CloseLeftovers();
        running = true;
        new Thread(Loop) { IsBackground = true, Name = "nexus-efc" }.Start();
        host.Registry.Add(new CommandSpec
        {
            Name = "trash.clean",
            Summary = "Empty the efc channel's trash",
            Args = new[] { CommandArg.Flag("--dry", "only count") },
            Handler = CleanTrash,
        });
    }

    public void Stop()
    {
        running = false;
        foreach ((Call call, _, _) in active.Values)
        {
            call.Cancel.Cancel();
        }

        Pulse("stopping");
        Thread.Sleep(200);
        try
        {
            File.Delete(Sub("alive.json"));
        }
        catch (IOException)
        {
        }
    }

    private string? ReadInstance()
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Sub("channel.json")));
            return Json.Str(doc.RootElement, "instance");
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return null;
        }
    }

    private void WritePassport()
    {
        passportVersion = host.Registry.Version;
        Json.WriteAtomic(Sub("channel.json"), Json.Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("protocol", "efc/1");
            w.WriteString("instance", instance);
            w.WriteString("server", "nexus-host");
            w.WriteString("version", HostState.Version);
            w.WriteNumber("pid", Environment.ProcessId);
            w.WriteString("started", host.Started.ToString("o", CultureInfo.InvariantCulture));
            w.WriteString("title", "Nexus host — " + host.Project.Name);
            w.WriteString("howToStart", "Start the Nexus host on the project's machine: nexus start (in " + host.Project.Root + ")");
            w.WriteStartObject("roots");
            w.WriteString("channel", ".");
            w.WriteString("project", "../..");
            w.WriteEndObject();
            w.WriteNumber("beat", Beat);
            w.WriteStartObject("limits");
            w.WriteNumber("requestBytes", RequestBytes);
            w.WriteNumber("outputChars", CommandResult.OutputLimit);
            w.WriteNumber("defaultTimeout", DefaultTimeout);
            w.WriteNumber("defaultKeep", DefaultKeep);
            w.WriteNumber("minKeep", MinKeep);
            w.WriteNumber("maxKeep", MaxKeep);
            w.WriteNumber("trashMaxAge", 86400);
            w.WriteNumber("artifactKeep", 86400);
            w.WriteNumber("queue", 100);
            w.WriteEndObject();
            w.WriteStartArray("features");
            foreach (string f in new[] { "cancel", "batch", "steps", "artifacts" })
            {
                w.WriteStringValue(f);
            }

            w.WriteEndArray();
            w.WriteStartArray("commands");
            foreach (CommandSpec s in host.Registry.All())
            {
                w.WriteStartObject();
                w.WriteString("name", s.Name);
                w.WriteString("summary", s.Summary);
                w.WriteString("usage", s.Usage);
                w.WriteBoolean("long", s.Is(CommandFlags.Long));
                w.WriteBoolean("readOnly", s.Is(CommandFlags.ReadOnly));
                w.WriteBoolean("idempotent", s.Is(CommandFlags.Idempotent));
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteStartArray("reasons");
            foreach (string r in new[] { Reasons.Expired, Reasons.Cancelled, Reasons.ServerRestarted, Reasons.NoApproval, Reasons.BadRequest, Reasons.UnknownCommand, Reasons.Timeout, Reasons.NoGame, Reasons.NotFound, Reasons.Crashed, Reasons.BadReference, Reasons.ExpectFailed, Reasons.StepTimeout, Reasons.TooLarge })
            {
                w.WriteStringValue(r);
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }, indented: true));
    }

    /// <summary><c>.efc-channels.json</c> at the project root: how a client in a VM finds the channel.</summary>
    private void WritePointer()
    {
        string file = Path.Combine(host.Project.Root, ".efc-channels.json");
        Json.WriteAtomic(file, Json.Write(w =>
        {
            w.WriteStartArray();
            w.WriteStartObject();
            w.WriteString("name", "nexus");
            w.WriteString("path", ".nexus/efc");
            w.WriteString("title", "Nexus host — " + host.Project.Name);
            w.WriteEndObject();
            w.WriteEndArray();
        }, indented: true));
    }

    /// <summary>Calls of a previous host left in active/: closed as interrupted.</summary>
    private void CloseLeftovers()
    {
        foreach (string f in Directory.GetFiles(Sub("active"), "*.json"))
        {
            string id = Path.GetFileNameWithoutExtension(f);
            WriteDone(id, CommandResult.Fail(Exit.Crashed, Reasons.ServerRestarted, "the host restarted while the call ran"), DateTime.UtcNow, DefaultKeep, null);
            TryDelete(f);
        }
    }

    private void Loop()
    {
        DateTime nextPulse = DateTime.MinValue, nextSweep = DateTime.UtcNow.AddSeconds(10), nextCheck = DateTime.UtcNow.AddSeconds(60);
        while (running)
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                if (now >= nextPulse)
                {
                    Pulse(foreign ? "degraded" : "ready");
                    nextPulse = now.AddSeconds(Beat);
                }

                if (now >= nextCheck)
                {
                    nextCheck = now.AddSeconds(60);
                    string? owner = ReadInstance();
                    foreign = owner != null && owner != instance;
                    if (owner == null)
                    {
                        WritePassport();
                    }
                }

                if (!foreign)
                {
                    if (host.Registry.Version != passportVersion)
                    {
                        WritePassport();
                    }

                    TakeRequests();
                    TakeCancels();
                    Finish();
                    Refresh();
                }

                if (now >= nextSweep)
                {
                    nextSweep = now.AddSeconds(10);
                    Sweep();
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("efc: " + e.Message);
            }

            Thread.Sleep(20);
        }
    }

    private void Pulse(string state)
    {
        seq++;
        Json.WriteAtomic(Sub("alive.json"), Json.Write(w =>
        {
            w.WriteStartObject();
            w.WriteNumber("v", 1);
            w.WriteNumber("seq", seq);
            w.WriteString("at", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            w.WriteNumber("beat", Beat);
            w.WriteString("server", "nexus-host");
            w.WriteString("version", HostState.Version);
            w.WriteNumber("pid", Environment.ProcessId);
            w.WriteString("state", state);
            w.WriteStartObject("detail");
            w.WriteNumber("calls", active.Count);
            w.WriteNumber("games", host.Games.Attached().Count);
            if (foreign)
            {
                w.WriteBoolean("foreignInstance", true);
            }

            w.WriteEndObject();
            w.WriteEndObject();
        }));
    }

    private void TakeRequests()
    {
        string[] files = Directory.GetFiles(Sub("requests"), "*.json");
        if (files.Length == 0)
        {
            return;
        }

        Array.Sort(files, StringComparer.Ordinal);
        foreach (string file in files)
        {
            string id = Path.GetFileNameWithoutExtension(file);
            if (Path.GetFileName(file).StartsWith('.') || !ValidId(id))
            {
                continue;
            }

            if (active.ContainsKey(id) || File.Exists(Path.Combine(Sub("done"), id + ".json")))
            {
                TryDelete(file); // the same id again: never run twice
                continue;
            }

            DateTime written;
            string text;
            try
            {
                var info = new FileInfo(file);
                written = info.LastWriteTimeUtc;
                if (info.Length > RequestBytes)
                {
                    Claim(file, id);
                    WriteDone(id, CommandResult.Fail(Exit.BadArgs, Reasons.TooLarge, "request larger than " + RequestBytes + " bytes"), DateTime.UtcNow, DefaultKeep, null);
                    TryDelete(Path.Combine(Sub("active"), id + ".json"));
                    continue;
                }

                text = File.ReadAllText(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue; // not whole yet, or taken
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(text.TrimStart('﻿'));
            }
            catch (JsonException)
            {
                if ((DateTime.UtcNow - written).TotalSeconds < 2)
                {
                    continue;
                }

                if (Claim(file, id))
                {
                    WriteDone(id, CommandResult.Fail(Exit.BadArgs, Reasons.BadRequest, "the request is not JSON"), DateTime.UtcNow, DefaultKeep, null);
                    TryDelete(Path.Combine(Sub("active"), id + ".json"));
                }

                continue;
            }

            using (doc)
            {
                if (!Claim(file, id))
                {
                    continue;
                }

                Accept(id, doc.RootElement, written);
            }
        }
    }

    /// <summary>Taking a request = renaming it into active/: a rename that fails means another took it, or the client withdrew it.</summary>
    private bool Claim(string file, string id)
    {
        try
        {
            File.Move(file, Path.Combine(Sub("active"), id + ".json"));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Accept(string id, JsonElement r, DateTime written)
    {
        DateTime accepted = DateTime.UtcNow;
        double timeout = Json.Num(r, "timeout", DefaultTimeout);
        double keep = Math.Clamp(Json.Num(r, "keep", DefaultKeep), MinKeep, MaxKeep);
        if ((accepted - written).TotalSeconds > timeout + 60)
        {
            WriteDone(id, CommandResult.Fail(Exit.Timeout, Reasons.Expired, "the request waited too long and was not run"), accepted, keep, null);
            TryDelete(Path.Combine(Sub("active"), id + ".json"));
            return;
        }

        string from = "efc:" + (Json.Str(r, "from") ?? "client");
        bool isBatch = r.TryGetProperty("batch", out _);
        string command = Json.Str(r, "command") ?? "";
        if (!isBatch && command.Length == 0)
        {
            WriteDone(id, CommandResult.Fail(Exit.BadArgs, Reasons.BadRequest, "no command"), accepted, keep, null);
            TryDelete(Path.Combine(Sub("active"), id + ".json"));
            return;
        }

        Call call = host.Calls.Start(id, command, Json.Args(r, "args"), from, timeout, isBatch ? r.GetRawText() : null, changed: c => Changed(c));
        active[id] = (call, keep, DateTime.MinValue);
        WriteActive(call);
    }

    private void Changed(Call call)
    {
        if (call.IsDone)
        {
            finished.Enqueue(call);
        }
        else if (active.TryGetValue(call.Id, out var a) && (call.State == "waiting" || (DateTime.UtcNow - a.LastWrite).TotalMilliseconds > 250))
        {
            WriteActive(call);
        }
    }

    /// <summary>Phases changed since the last write (throttled in <see cref="Changed"/>) are written here at the next tick.</summary>
    private void Refresh()
    {
        foreach ((string id, var a) in active)
        {
            if (!a.Call.IsDone && (DateTime.UtcNow - a.LastWrite).TotalSeconds > 1)
            {
                WriteActive(a.Call);
            }
        }
    }

    private void WriteActive(Call call)
    {
        if (!active.TryGetValue(call.Id, out var a))
        {
            return;
        }

        active[call.Id] = (a.Call, a.Keep, DateTime.UtcNow);
        string file = Path.Combine(Sub("active"), call.Id + ".json");
        try
        {
            Json.WriteAtomic(file, Json.Write(w =>
            {
                w.WriteStartObject();
                w.WriteNumber("v", 1);
                w.WriteString("id", call.Id);
                w.WriteString("state", call.State == "waiting" ? "waiting" : "running");
                w.WriteString("command", call.Command);
                if (call.Phase.Length > 0)
                {
                    w.WriteString("phase", call.Phase);
                }

                if (call.Progress is { } p)
                {
                    w.WriteNumber("progress", p);
                }

                if (call.Asks != null)
                {
                    w.WriteStartObject("asks");
                    w.WriteString("who", "human");
                    w.WriteString("text", call.Asks + " (a window on the host's machine)");
                    w.WriteEndObject();
                }

                w.WriteString("accepted", call.Accepted.ToString("o", CultureInfo.InvariantCulture));
                w.WriteString("updated", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                w.WriteEndObject();
            }));
        }
        catch (IOException)
        {
        }
    }

    private void Finish()
    {
        while (finished.TryDequeue(out Call? call))
        {
            if (!active.TryRemove(call.Id, out var a))
            {
                continue;
            }

            WriteDone(call.Id, call.Result!, call.Accepted, a.Keep, call);
            TryDelete(Path.Combine(Sub("active"), call.Id + ".json"));
        }
    }

    private void WriteDone(string id, CommandResult r, DateTime accepted, double keep, Call? call)
    {
        DateTime done = DateTime.UtcNow;
        string json = Json.Write(w =>
        {
            w.WriteStartObject();
            w.WriteNumber("v", 1);
            w.WriteString("id", id);
            w.WriteString("state", "done");
            w.WriteBoolean("ok", r.Ok);
            w.WriteNumber("exitCode", r.ExitCode);
            if (r.Error != null)
            {
                w.WriteString("error", r.Error);
            }

            if (r.Reason != null)
            {
                w.WriteString("reason", r.Reason);
            }

            w.WriteString("output", r.Output);
            w.WriteBoolean("truncated", r.Truncated);
            if (r.Data != null)
            {
                w.WritePropertyName("data");
                r.Data.WriteTo(w);
                if (call?.Command == "batch" && r.Data["items"] is { } items)
                {
                    w.WritePropertyName("items");
                    items.WriteTo(w);
                }
            }

            if (r.Artifacts.Count > 0)
            {
                w.WriteStartArray("artifacts");
                foreach (Artifact a in r.Artifacts)
                {
                    w.WriteStartObject();
                    if (a.Path != null && host.Project.TryInside(host.Project.Relative(a.Path), out _))
                    {
                        w.WriteString("root", "project");
                        w.WriteString("path", host.Project.Relative(a.Path));
                    }
                    else
                    {
                        w.WriteString("path", a.Name);
                    }

                    if (a.Kind != null)
                    {
                        w.WriteString("kind", a.Kind);
                    }

                    w.WriteEndObject();
                }

                w.WriteEndArray();
            }

            w.WriteString("accepted", accepted.ToString("o", CultureInfo.InvariantCulture));
            w.WriteString("finished", done.ToString("o", CultureInfo.InvariantCulture));
            w.WriteNumber("seconds", Math.Round((done - accepted).TotalSeconds, 3));
            w.WriteString("expires", done.AddSeconds(keep).ToString("o", CultureInfo.InvariantCulture));
            w.WriteEndObject();
        });
        for (int i = 0; i < 20; i++)
        {
            try
            {
                Json.WriteAtomic(Path.Combine(Sub("done"), id + ".json"), json);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }

    private void TakeCancels()
    {
        foreach (string file in Directory.GetFiles(Sub("cancel"), "*.json"))
        {
            string id = Path.GetFileNameWithoutExtension(file);
            if (active.TryGetValue(id, out var a))
            {
                a.Call.Cancel.Cancel();
            }
            else
            {
                string request = Path.Combine(Sub("requests"), id + ".json");
                if (File.Exists(request) && Claim(request, id))
                {
                    WriteDone(id, CommandResult.Fail(Exit.Cancelled, Reasons.Cancelled, "cancelled before it started"), DateTime.UtcNow, DefaultKeep, null);
                    TryDelete(Path.Combine(Sub("active"), id + ".json"));
                }
            }

            TryDelete(file);
        }
    }

    /// <summary>Every 10 s: results past their time, stray temporaries, old trash; a cancel file with no call.</summary>
    private void Sweep()
    {
        DateTime now = DateTime.UtcNow;
        foreach (string f in Directory.GetFiles(Sub("done"), "*.json"))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(f));
                string? expires = Json.Str(doc.RootElement, "expires");
                bool old = expires != null ? DateTime.Parse(expires, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind) < now : File.GetLastWriteTimeUtc(f) < now.AddHours(-1);
                if (old)
                {
                    TryDelete(f);
                }
            }
            catch (Exception e) when (e is IOException or JsonException or FormatException)
            {
            }
        }

        foreach (string d in new[] { "", "requests", "active", "done", "cancel" })
        {
            foreach (string f in Directory.GetFiles(Sub(d), "*.tmp*"))
            {
                if (File.GetLastWriteTimeUtc(f) < now.AddMinutes(-10))
                {
                    TryDelete(f);
                }
            }
        }

        foreach (string f in Directory.GetFiles(Sub("trash")))
        {
            if (File.GetLastWriteTimeUtc(f) < now.AddDays(-1))
            {
                TryDelete(f);
            }
        }

        foreach (string f in Directory.GetFiles(host.Project.Artifacts.Length > 0 && Directory.Exists(host.Project.Artifacts) ? host.Project.Artifacts : Sub("artifacts")))
        {
            if (File.GetLastWriteTimeUtc(f) < now.AddDays(-1))
            {
                TryDelete(f);
            }
        }
    }

    private void CleanTrash(CommandCall c)
    {
        int files = 0;
        long bytes = 0;
        foreach (string f in Directory.GetFiles(Sub("trash")))
        {
            if ((File.GetAttributes(f) & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            bytes += new FileInfo(f).Length;
            files++;
            if (!c.Flag("--dry"))
            {
                TryDelete(f);
            }
        }

        c.Data["files"] = files;
        c.Data["bytes"] = bytes;
        c.Out.Append(c.Flag("--dry") ? "Trash: " : "Trash: removed ").Append(files).Append(" files, ").Append(bytes / 1024).Append(" KB\n");
    }

    private static void TryDelete(string f)
    {
        for (int i = 0; i < 10; i++)
        {
            try
            {
                File.Delete(f);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(30);
            }
        }
    }
}
