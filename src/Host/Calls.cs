using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.Host;

/// <summary>One call in the host: accepted, running (or waiting for a human), done. Long ones are waited for by id.</summary>
internal sealed class Call
{
    public required string Id;
    public required string Command;
    public required string[] Args;
    public string From = "";
    public DateTime Accepted = DateTime.UtcNow;
    public DateTime Finished;
    public volatile string State = "running";
    public string Phase = "";
    public double? Progress;
    public string? Asks;
    public CommandResult? Result;
    public readonly CancellationTokenSource Cancel = new();
    public readonly ManualResetEventSlim Done = new(false);
    /// <summary>Phase or state changed (the efc channel rewrites active/&lt;id&gt;.json).</summary>
    public Action<Call>? Changed;

    public bool IsDone => Done.IsSet;
}

/// <summary>
/// Calls of the host, from every transport: each runs on its own thread; a command marked Confirm waits for the
/// human first; artifacts that came as bytes (from a game) are stored in <c>.nexus/artifacts/</c>. Finished calls are
/// kept for <see cref="KeepMinutes"/> so a client can come back for the result.
/// </summary>
internal sealed class Calls
{
    public const int KeepMinutes = 30;
    private readonly ConcurrentDictionary<string, Call> all = new(StringComparer.Ordinal);

    public Calls(CommandRegistry registry, Project project)
    {
        Registry = registry;
        Project = project;
    }

    public CommandRegistry Registry { get; }

    public Project Project { get; }

    public static string NewId() => DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture) + "-" +
        Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();

    public Call? Get(string id) => all.TryGetValue(id, out Call? c) ? c : null;

    public IEnumerable<Call> Running()
    {
        foreach (Call c in all.Values)
        {
            if (!c.IsDone)
            {
                yield return c;
            }
        }
    }

    /// <summary>Starts a call; <paramref name="batch"/> (raw JSON) makes it a batch of steps.</summary>
    public Call Start(string? id, string command, string[] args, string from, double timeoutSeconds, string? batch = null, Action<Call>? changed = null)
    {
        var call = new Call { Id = id ?? NewId(), Command = batch != null ? "batch" : command, Args = args, From = from, Changed = changed };
        all[call.Id] = call;
        if (timeoutSeconds > 0)
        {
            call.Cancel.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        }

        Task.Factory.StartNew(() => Execute(call, batch), TaskCreationOptions.LongRunning);
        Sweep();
        return call;
    }

    /// <summary>Runs a command on the calling thread (a step of a batch, a game proxy's local work).</summary>
    public CommandResult RunNow(Call owner, string command, string[] args, CancellationToken cancel)
    {
        if (Registry.TryGet(command, out CommandSpec spec) && spec.Is(CommandFlags.Confirm) && !Approve(owner, spec, args))
        {
            return CommandResult.Fail(Exit.Denied, Reasons.NoApproval, "the human did not allow " + command);
        }

        CommandResult r = Registry.Run(command, args, cancel, owner, (text, progress) =>
        {
            owner.Phase = text;
            owner.Progress = progress;
            owner.Changed?.Invoke(owner);
        });
        Store(owner, r);
        return r;
    }

    private void Execute(Call call, string? batch)
    {
        CommandResult r;
        try
        {
            if (batch != null)
            {
                using JsonDocument doc = JsonDocument.Parse(batch);
                r = Batch.Run(doc.RootElement, (cmd, a, ct) => RunNow(call, cmd, a, ct), call.Cancel.Token);
            }
            else
            {
                r = RunNow(call, call.Command, call.Args, call.Cancel.Token);
            }
        }
        catch (Exception e)
        {
            r = CommandResult.Fail(Exit.Crashed, Reasons.Crashed, e.GetType().Name + ": " + e.Message);
        }

        if (call.Cancel.IsCancellationRequested && r.ExitCode == Exit.Ok && r.Reason == null)
        {
            // finished anyway: keep the result
        }

        call.Result = r;
        call.Finished = DateTime.UtcNow;
        call.State = "done";
        call.Done.Set();
        call.Changed?.Invoke(call);
    }

    private static bool Approve(Call call, CommandSpec spec, string[] args)
    {
        call.State = "waiting";
        call.Asks = "Allow " + spec.Name + " " + string.Join(' ', args) + "?";
        call.Changed?.Invoke(call);
        bool yes = Confirm.Ask(spec.Name, spec.Summary + "\n\n" + spec.Name + " " + string.Join(' ', args) + "\n\nfrom: " + call.From);
        call.State = "running";
        call.Asks = null;
        call.Changed?.Invoke(call);
        return yes;
    }

    /// <summary>Artifacts that came as bytes become files in .nexus/artifacts/ (named after the call).</summary>
    private void Store(Call call, CommandResult r)
    {
        foreach (Artifact a in r.Artifacts)
        {
            if (a.Bytes == null)
            {
                continue;
            }

            Directory.CreateDirectory(Project.Artifacts);
            string name = call.Id + "-" + Path.GetFileName(a.Name);
            string file = Path.Combine(Project.Artifacts, name);
            File.WriteAllBytes(file, a.Bytes);
            a.Path = file;
            a.Bytes = null;
        }
    }

    private void Sweep()
    {
        DateTime limit = DateTime.UtcNow.AddMinutes(-KeepMinutes);
        foreach (Call c in all.Values)
        {
            if (c.IsDone && c.Finished < limit)
            {
                all.TryRemove(c.Id, out _);
            }
        }
    }
}
