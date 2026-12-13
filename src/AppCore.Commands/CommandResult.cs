using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NexusStudio.AppCore.Commands;

/// <summary>What a call ended with; the same shape on every transport (it is the efc/1 result without the envelope).</summary>
public sealed class CommandResult
{
    /// <summary>Longer text is cut here (<see cref="Truncated"/>); more goes in an artifact.</summary>
    public const int OutputLimit = 512 * 1024;

    public int ExitCode;
    public string? Reason;
    public string? Error;
    public string Output = "";
    public bool Truncated;
    public JsonObject? Data;
    public List<Artifact> Artifacts = new();
    public double Seconds;

    public bool Ok => ExitCode == Exit.Ok;

    public static CommandResult Fail(int code, string reason, string error) => new() { ExitCode = code, Reason = reason, Error = error };

    public static CommandResult From(CommandCall c)
    {
        string text = c.Out.ToString();
        bool cut = text.Length > OutputLimit;
        return new CommandResult
        {
            ExitCode = c.ExitCode,
            Reason = c.Reason,
            Error = c.Error,
            Output = cut ? text.Substring(0, OutputLimit) : text,
            Truncated = cut,
            Data = c.Data.Count > 0 ? c.Data : null,
            Artifacts = c.Artifacts,
            Seconds = c.Seconds,
        };
    }

    /// <summary>The result as JSON fields (into an object the caller opened). Artifact bytes go inline as base64 when asked.</summary>
    public void WriteFields(Utf8JsonWriter w, bool inlineBytes)
    {
        w.WriteBoolean("ok", Ok);
        w.WriteNumber("exitCode", ExitCode);
        if (Error != null)
        {
            w.WriteString("error", Error);
        }

        if (Reason != null)
        {
            w.WriteString("reason", Reason);
        }

        w.WriteString("output", Output);
        if (Truncated)
        {
            w.WriteBoolean("truncated", true);
        }

        if (Data != null)
        {
            w.WritePropertyName("data");
            Data.WriteTo(w);
        }

        if (Artifacts.Count > 0)
        {
            w.WriteStartArray("artifacts");
            foreach (Artifact a in Artifacts)
            {
                w.WriteStartObject();
                w.WriteString("name", a.Name);
                if (a.Kind != null)
                {
                    w.WriteString("kind", a.Kind);
                }

                if (a.Path != null)
                {
                    w.WriteString("path", a.Path);
                }

                if (inlineBytes && a.Bytes != null)
                {
                    w.WriteBase64String("bytes", a.Bytes);
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
        }

        w.WriteNumber("seconds", Math.Round(Seconds, 3));
    }

    public string ToJson(bool inlineBytes = false)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            WriteFields(w, inlineBytes);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>A result written by <see cref="WriteFields"/> (another process: a game, the host).</summary>
    public static CommandResult Read(JsonElement e)
    {
        var r = new CommandResult
        {
            ExitCode = e.TryGetProperty("exitCode", out JsonElement code) ? code.GetInt32() : Exit.Failed,
            Reason = e.TryGetProperty("reason", out JsonElement reason) ? reason.GetString() : null,
            Error = e.TryGetProperty("error", out JsonElement error) ? error.GetString() : null,
            Output = e.TryGetProperty("output", out JsonElement output) ? output.GetString() ?? "" : "",
            Truncated = e.TryGetProperty("truncated", out JsonElement t) && t.ValueKind == JsonValueKind.True,
            Seconds = e.TryGetProperty("seconds", out JsonElement s) && s.ValueKind == JsonValueKind.Number ? s.GetDouble() : 0,
        };
        if (e.TryGetProperty("data", out JsonElement data) && data.ValueKind == JsonValueKind.Object)
        {
            r.Data = JsonNode.Parse(data.GetRawText()) as JsonObject;
        }

        if (e.TryGetProperty("artifacts", out JsonElement arts) && arts.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement a in arts.EnumerateArray())
            {
                r.Artifacts.Add(new Artifact
                {
                    Name = a.GetProperty("name").GetString() ?? "artifact",
                    Kind = a.TryGetProperty("kind", out JsonElement k) ? k.GetString() : null,
                    Path = a.TryGetProperty("path", out JsonElement p) ? p.GetString() : null,
                    Bytes = a.TryGetProperty("bytes", out JsonElement b) ? b.GetBytesFromBase64() : null,
                });
            }
        }

        return r;
    }

    /// <summary>For a terminal: the output, then the error, then where artifacts went.</summary>
    public string Describe()
    {
        var b = new StringBuilder(Output);
        if (b.Length > 0 && b[^1] != '\n')
        {
            b.Append('\n');
        }

        if (!Ok)
        {
            b.Append("✗ ").Append(Error ?? "failed").Append(" (exit ").Append(ExitCode);
            if (Reason != null)
            {
                b.Append(", ").Append(Reason);
            }

            b.Append(")\n");
        }

        foreach (Artifact a in Artifacts)
        {
            b.Append("→ ").Append(a.Path ?? a.Name).Append('\n');
        }

        return b.ToString();
    }
}
