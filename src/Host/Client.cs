using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.Host;

/// <summary>Talks to the running host of a project over its HTTP API (the CLI and the MCP adapter use it).</summary>
internal sealed class Client : IDisposable
{
    private readonly HttpClient http;
    private readonly Instance.Info info;

    private Client(Instance.Info info)
    {
        this.info = info;
        http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:" + info.Port + "/"), Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.Add("Authorization", "Bearer " + info.Token);
    }

    public void Dispose() => http.Dispose();

    /// <summary>The host of the project; started in the background when it is not running (unless <paramref name="start"/> is false).</summary>
    public static Client? Connect(Project project, bool start, out string? why)
    {
        why = null;
        if (Instance.Read(project) is { } i && Instance.Alive(i))
        {
            return new Client(i);
        }

        if (!start)
        {
            why = "no host runs for " + project.Root + " (nexus start)";
            return null;
        }

        if (StartHost(project, out why) is { } started)
        {
            return new Client(started);
        }

        return null;
    }

    /// <summary>Starts <c>nexus serve</c> for the project in the background and waits until it answers.</summary>
    public static Instance.Info? StartHost(Project project, out string? why) => StartHost(project, null, null, out why);

    public static Instance.Info? StartHost(Project project, string? exe, out string? why) => StartHost(project, exe, null, out why);

    /// <param name="exe">The host to start; null: a build installed into .nexus/bin first.</param>
    /// <param name="installFrom">The build to install (default: this program).</param>
    public static Instance.Info? StartHost(Project project, string? exe, string? installFrom, out string? why)
    {
        why = null;
        Directory.CreateDirectory(project.Dir);
        exe ??= Upgrade.Install(project, installFrom);
        string[] args = { "--project", project.Root, "--log", "serve" };
        if (Detach.Start(exe, args, project.Root) == 0 && StartAttached(exe, args, project.Root, out why) == null)
        {
            return null;
        }

        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 15)
        {
            if (Instance.Read(project) is { } i && Instance.Alive(i))
            {
                return i;
            }

            Thread.Sleep(100);
        }

        why = "the host did not start in 15 s";
        return null;
    }

    /// <summary>Starts the host without Detach (not Windows, or the job does not allow breaking away). The pid, or null.</summary>
    public static int? StartAttached(string exe, string[] args, string cwd, out string? why)
    {
        why = null;
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = cwd };
        foreach (string a in args)
        {
            psi.ArgumentList.Add(a);
        }

        // the host gets pipes of its own, closed at once (it writes to .nexus/host.log): it must not hold the
        // caller's output open, or whoever waits for the caller's output (a task runner) would wait for the host
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.RedirectStandardInput = true;
        using Process? p = Process.Start(psi);
        if (p == null)
        {
            why = "could not start " + exe;
            return null;
        }

        p.StandardInput.Close();
        p.StandardOutput.Close();
        p.StandardError.Close();
        return p.Id;
    }

    public JsonDocument Get(string path) => JsonDocument.Parse(http.GetStringAsync(path).GetAwaiter().GetResult());

    public JsonDocument Post(string path, string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using HttpResponseMessage r = http.PostAsync(path, content).GetAwaiter().GetResult();
        return JsonDocument.Parse(r.Content.ReadAsStringAsync().GetAwaiter().GetResult());
    }

    /// <summary>Calls a command; waits for the result up to <paramref name="wait"/> seconds, then polls until it is done (unless <paramref name="noWait"/>).</summary>
    public JsonDocument Call(string command, string[] args, double wait, bool noWait, string from)
    {
        string body = Json.Write(w =>
        {
            w.WriteStartObject();
            w.WriteString("command", command);
            w.WriteStartArray("args");
            foreach (string a in args)
            {
                w.WriteStringValue(a);
            }

            w.WriteEndArray();
            w.WriteNumber("wait", noWait ? 0 : Math.Min(wait, 60));
            w.WriteString("from", from);
            w.WriteEndObject();
        });
        JsonDocument doc = Post("v1/call", body);
        return noWait ? doc : Follow(doc, wait);
    }

    public JsonDocument Batch(string batchJson, double wait)
    {
        using JsonDocument batch = JsonDocument.Parse(batchJson);
        string body = Json.Write(w =>
        {
            w.WriteStartObject();
            foreach (JsonProperty p in batch.RootElement.EnumerateObject())
            {
                p.WriteTo(w);
            }

            w.WriteNumber("wait", Math.Min(wait, 60));
            w.WriteString("from", "cli");
            w.WriteEndObject();
        });
        return Follow(Post("v1/batch", body), wait);
    }

    public JsonDocument Follow(JsonDocument doc, double wait)
    {
        var watch = Stopwatch.StartNew();
        while (Json.Str(doc.RootElement, "state") is "running" or "waiting" && watch.Elapsed.TotalSeconds < wait)
        {
            string id = Json.Str(doc.RootElement, "id")!;
            double step = Math.Min(30, wait - watch.Elapsed.TotalSeconds);
            doc.Dispose();
            doc = Get("v1/calls/" + id + "?wait=" + step.ToString("F1", CultureInfo.InvariantCulture));
        }

        return doc;
    }

    /// <summary>A call's answer as a result (state running → exit 5 with the id, as efc wait does).</summary>
    public static CommandResult ResultOf(JsonElement answer)
    {
        if (answer.TryGetProperty("result", out JsonElement r))
        {
            return CommandResult.Read(r);
        }

        string id = Json.Str(answer, "id") ?? "?";
        return CommandResult.Fail(Exit.Timeout, Reasons.Timeout, "still running: nexus wait " + id + (Json.Str(answer, "phase") is { } ph ? " (" + ph + ")" : "") +
            (Json.Str(answer, "asks") is { } asks ? " — waits for a human: " + asks : ""));
    }
}
