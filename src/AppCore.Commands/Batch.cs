using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace NexusStudio.AppCore.Commands;

/// <summary>
/// A batch: several commands in one call, with steps that refer to and check each other — the efc/1 format
/// (<c>{ "onError": "stop", "batch": [ { "id", "command", "args", "expect", "always", "onError", "timeout" } ] }</c>).
/// <c>${step.path}</c> in arguments and in <c>expect</c> takes a value from the data of a step already done (also
/// <c>exitCode</c>, <c>output</c>, <c>ok</c>); <c>expect</c> checks <c>exit</c>, <c>output</c>, <c>notOutput</c>,
/// <c>data</c>; <c>always</c> steps run after a stop (cleanup). The batch's code is the first failure's (cancel: 7).
/// </summary>
public static class Batch
{
    public delegate CommandResult Runner(string command, string[] args, CancellationToken cancel);

    public static CommandResult Run(JsonElement request, Runner run, CancellationToken cancel)
    {
        if (!request.TryGetProperty("batch", out JsonElement list) || list.ValueKind != JsonValueKind.Array)
        {
            return CommandResult.Fail(Exit.BadArgs, Reasons.BadRequest, "a batch is { \"batch\": [ steps ] }");
        }

        bool stopOnError = !(request.TryGetProperty("onError", out JsonElement oe) && oe.GetString() == "continue");
        var results = new Dictionary<string, CommandResult>(StringComparer.Ordinal);
        var items = new JsonArray();
        var output = new StringBuilder();
        int code = Exit.Ok;
        string? reason = null, error = null;
        bool stopped = false;
        int n = 0;
        long t0 = Stopwatch.GetTimestamp();
        foreach (JsonElement step in list.EnumerateArray())
        {
            n++;
            string id = step.TryGetProperty("id", out JsonElement sid) ? sid.GetString() ?? "s" + n : "s" + n;
            string command = step.TryGetProperty("command", out JsonElement cmd) ? cmd.GetString() ?? "" : "";
            bool always = step.TryGetProperty("always", out JsonElement al) && al.ValueKind == JsonValueKind.True;
            var item = new JsonObject { ["id"] = id, ["command"] = command };
            if ((stopped || cancel.IsCancellationRequested) && !always)
            {
                // exitCode обязателен у каждого элемента (efc 5.2.1): пропущенный — 0, отменённый — 7
                bool cancelled = cancel.IsCancellationRequested;
                item["status"] = cancelled ? "cancelled" : "skipped";
                item["ok"] = false;
                item["exitCode"] = cancelled ? Exit.Cancelled : Exit.Ok;
                Push(items, item);
                continue;
            }

            CommandResult r;
            var expectFailed = new JsonArray();
            if (!TryArgs(step, results, out string[] args, out string? badRef))
            {
                r = CommandResult.Fail(Exit.BadArgs, Reasons.BadReference, badRef!);
            }
            else
            {
                using var stepCancel = always ? new CancellationTokenSource() : CancellationTokenSource.CreateLinkedTokenSource(cancel);
                double limit = step.TryGetProperty("timeout", out JsonElement to) && to.ValueKind == JsonValueKind.Number ? to.GetDouble() : always && stopped ? 60 : 0;
                if (limit > 0)
                {
                    stepCancel.CancelAfter(TimeSpan.FromSeconds(limit));
                }

                r = run(command, args, stepCancel.Token);
                if (limit > 0 && stepCancel.IsCancellationRequested && !cancel.IsCancellationRequested && r.ExitCode == Exit.Cancelled)
                {
                    r.ExitCode = Exit.Timeout;
                    r.Reason = Reasons.StepTimeout;
                }

                if (step.TryGetProperty("expect", out JsonElement expect))
                {
                    Check(expect, r, results, expectFailed);
                }
            }

            // without expect a step succeeds with code 0; with it, when everything it lists matches (an expected error too)
            bool ok = step.TryGetProperty("expect", out _) && r.Reason != Reasons.BadReference ? expectFailed.Count == 0 : r.Ok;
            if (expectFailed.Count > 0 && r.ExitCode == Exit.Ok)
            {
                r.ExitCode = Exit.Failed;
                r.Reason = Reasons.ExpectFailed;
                r.Error = "expect failed";
            }

            results[id] = r;
            item["status"] = ok ? "ok" : "failed";
            item["ok"] = ok;
            item["exitCode"] = r.ExitCode;
            if (r.Error != null)
            {
                item["error"] = r.Error;
            }

            if (r.Reason != null)
            {
                item["reason"] = r.Reason;
            }

            if (r.Data != null)
            {
                item["data"] = JsonNode.Parse(r.Data.ToJsonString());
            }

            item["output"] = r.Output.Length > 4000 ? r.Output.Substring(0, 4000) : r.Output;
            if (expectFailed.Count > 0)
            {
                item["expectFailed"] = expectFailed;
            }

            item["seconds"] = Math.Round(r.Seconds, 3);
            Push(items, item);
            output.Append("▸ ").Append(id).Append(' ').Append(command).Append(ok ? " — ok\n" : " — failed\n").Append(r.Output);
            if (r.Output.Length > 0 && r.Output[^1] != '\n')
            {
                output.Append('\n');
            }

            if (!ok && code == Exit.Ok)
            {
                code = r.ExitCode == Exit.Ok ? Exit.Failed : r.ExitCode;
                reason = r.Reason;
                error = id + ": " + (r.Error ?? "failed");
            }

            bool stepStops = step.TryGetProperty("onError", out JsonElement soe) ? soe.GetString() != "continue" : stopOnError;
            if (!ok && stepStops)
            {
                stopped = true;
            }
        }

        if (cancel.IsCancellationRequested && code == Exit.Ok)
        {
            code = Exit.Cancelled;
            reason = Reasons.Cancelled;
            error = "cancelled";
        }

        return new CommandResult
        {
            ExitCode = code,
            Reason = reason,
            Error = error,
            Output = output.ToString(),
            Data = new JsonObject { ["items"] = items },
            Seconds = Stopwatch.GetElapsedTime(t0).TotalSeconds,
        };
    }

    private static void Push(JsonArray a, JsonNode? n) => a.Add(n);

    private static bool TryArgs(JsonElement step, Dictionary<string, CommandResult> results, out string[] args, out string? bad)
    {
        bad = null;
        var list = new List<string>();
        if (step.TryGetProperty("args", out JsonElement a) && a.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement x in a.EnumerateArray())
            {
                string text = x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : x.GetRawText();
                if (!Substitute(text, results, out string done, out bad))
                {
                    args = Array.Empty<string>();
                    return false;
                }

                list.Add(done);
            }
        }

        args = list.ToArray();
        return true;
    }

    /// <summary>Replaces every <c>${step.path}</c> in a text.</summary>
    public static bool Substitute(string text, Dictionary<string, CommandResult> results, out string done, out string? bad)
    {
        bad = null;
        var b = new StringBuilder();
        int i = 0;
        while (i < text.Length)
        {
            int start = text.IndexOf("${", i, StringComparison.Ordinal);
            if (start < 0)
            {
                b.Append(text, i, text.Length - i);
                break;
            }

            int end = text.IndexOf('}', start);
            if (end < 0)
            {
                b.Append(text, i, text.Length - i);
                break;
            }

            b.Append(text, i, start - i);
            string reference = text.Substring(start + 2, end - start - 2);
            if (!Resolve(reference, results, out JsonNode? value))
            {
                bad = "bad reference ${" + reference + "}";
                done = text;
                return false;
            }

            b.Append(value is JsonValue v && v.TryGetValue(out string? s) ? s : value?.ToJsonString() ?? "");
            i = end + 1;
        }

        done = b.ToString();
        return true;
    }

    private static bool Resolve(string reference, Dictionary<string, CommandResult> results, out JsonNode? value)
    {
        value = null;
        int dot = reference.IndexOf('.');
        string stepId = dot < 0 ? reference : reference.Substring(0, dot);
        if (!results.TryGetValue(stepId, out CommandResult? r) || dot < 0)
        {
            return false;
        }

        string path = reference.Substring(dot + 1);
        switch (path)
        {
            case "exitCode":
                value = r.ExitCode;
                return true;
            case "output":
                value = r.Output;
                return true;
            case "ok":
                value = r.Ok;
                return true;
        }

        JsonNode? node = r.Data;
        foreach (string part in path.Split('.'))
        {
            node = node switch
            {
                JsonObject o when o.TryGetPropertyValue(part, out JsonNode? next) => next,
                JsonArray arr when int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int k) && k < arr.Count => arr[k],
                _ => null,
            };
            if (node == null)
            {
                return false;
            }
        }

        value = node;
        return true;
    }

    private static void Check(JsonElement expect, CommandResult r, Dictionary<string, CommandResult> results, JsonArray failed)
    {
        int wantExit = expect.TryGetProperty("exit", out JsonElement e) && e.ValueKind == JsonValueKind.Number ? e.GetInt32() : Exit.Ok;
        if (r.ExitCode != wantExit)
        {
            Push(failed, "exit " + r.ExitCode + ", expected " + wantExit);
        }

        if (expect.TryGetProperty("output", out JsonElement o) && Text(o, results) is { } has && !r.Output.Contains(has, StringComparison.Ordinal))
        {
            Push(failed, "output has no \"" + has + "\"");
        }

        if (expect.TryGetProperty("notOutput", out JsonElement no) && Text(no, results) is { } hasNot && hasNot.Length > 0 && r.Output.Contains(hasNot, StringComparison.Ordinal))
        {
            Push(failed, "output has \"" + hasNot + "\"");
        }

        if (expect.TryGetProperty("data", out JsonElement data) && data.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty p in data.EnumerateObject())
            {
                JsonNode? actual = r.Data;
                foreach (string part in p.Name.Split('.'))
                {
                    actual = actual switch
                    {
                        JsonObject obj when obj.TryGetPropertyValue(part, out JsonNode? next) => next,
                        JsonArray arr when int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int k) && k < arr.Count => arr[k],
                        _ => null,
                    };
                }

                string want = p.Value.ValueKind == JsonValueKind.String && Text(p.Value, results) is { } t ? t : p.Value.GetRawText();
                if (!Same(actual, p.Value, want))
                {
                    Push(failed, "data." + p.Name + " is " + (actual?.ToJsonString() ?? "missing") + ", expected " + want);
                }
            }
        }
    }

    private static string? Text(JsonElement e, Dictionary<string, CommandResult> results) =>
        e.ValueKind == JsonValueKind.String && Substitute(e.GetString() ?? "", results, out string s, out _) ? s : null;

    private static bool Same(JsonNode? actual, JsonElement expected, string expectedText)
    {
        if (actual == null)
        {
            return false;
        }

        if (expected.ValueKind == JsonValueKind.Number && actual is JsonValue av && av.TryGetValue(out double d))
        {
            return Math.Abs(d - expected.GetDouble()) < 1e-9;
        }

        if (expected.ValueKind == JsonValueKind.String)
        {
            return actual is JsonValue sv && sv.TryGetValue(out string? s) ? s == expectedText : actual.ToJsonString() == expectedText;
        }

        return JsonNode.DeepEquals(actual, JsonNode.Parse(expected.GetRawText()));
    }
}
