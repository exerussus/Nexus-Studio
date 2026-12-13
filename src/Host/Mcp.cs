using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.Host;

/// <summary>
/// <c>nexus mcp</c>: the host's commands as MCP tools over stdio (JSON-RPC 2.0, one message per line). Tool names are
/// the command names with '.' as '_' (ui.click → ui_click); arguments are the command's arguments by name without
/// "--"; images (screenshots) come back as image content. The list follows the host: a game attached adds its tools.
/// </summary>
internal static class Mcp
{
    public static int Run(Project project)
    {
        using var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        Client? client = null;
        int registryVersion = -1;
        string? line;
        while ((line = stdin.ReadLine()) != null)
        {
            if (line.Length == 0)
            {
                continue;
            }

            JsonDocument msg;
            try
            {
                msg = JsonDocument.Parse(line);
            }
            catch (JsonException)
            {
                stdout.WriteLine(Error(null, -32700, "parse error"));
                continue;
            }

            using (msg)
            {
                JsonElement m = msg.RootElement;
                string method = Json.Str(m, "method") ?? "";
                bool hasId = m.TryGetProperty("id", out JsonElement id);
                if (!hasId)
                {
                    continue; // notifications
                }

                try
                {
                    client ??= Client.Connect(project, start: true, out string? why) ?? throw new IOException(why);
                    string reply = method switch
                    {
                        "initialize" => Result(id, w =>
                        {
                            w.WriteString("protocolVersion", m.TryGetProperty("params", out JsonElement p) && Json.Str(p, "protocolVersion") is { } v ? v : "2025-06-18");
                            w.WriteStartObject("capabilities");
                            w.WriteStartObject("tools");
                            w.WriteBoolean("listChanged", true);
                            w.WriteEndObject();
                            w.WriteEndObject();
                            w.WriteStartObject("serverInfo");
                            w.WriteString("name", "nexus");
                            w.WriteString("version", HostState.Version);
                            w.WriteEndObject();
                            w.WriteString("instructions", "Commands of the Nexus host of " + project.Name + ": tasks, Android, running games (game_launch / game_attach add the game's tools: ui_*, views_*, app_*).");
                        }),
                        "ping" => Result(id, _ => { }),
                        "tools/list" => ToolsList(id, client, ref registryVersion),
                        "tools/call" => ToolsCall(id, m.GetProperty("params"), client),
                        _ => Error(id, -32601, "no method " + method),
                    };
                    stdout.WriteLine(reply);
                    if (method == "tools/call" && registryVersion >= 0)
                    {
                        // a call that attached a game (or detached one) changed the tools
                        using JsonDocument now = client.Get("v1/commands");
                        int v = (int)Json.Num(now.RootElement, "registry", 0);
                        if (v != registryVersion)
                        {
                            registryVersion = v;
                            stdout.WriteLine("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/tools/list_changed\"}");
                        }
                    }
                }
                catch (Exception e) when (e is IOException or System.Net.Http.HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException)
                {
                    stdout.WriteLine(Error(id, -32603, e.Message));
                    client?.Dispose();
                    client = null;
                }
            }
        }

        client?.Dispose();
        return 0;
    }

    private static string ToolName(string command) => command.Replace('.', '_');

    private static string ToolsList(JsonElement id, Client client, ref int version)
    {
        using JsonDocument doc = client.Get("v1/commands");
        version = (int)Json.Num(doc.RootElement, "registry", 0);
        JsonElement commands = doc.RootElement.GetProperty("commands");
        return Result(id, w =>
        {
            w.WriteStartArray("tools");
            foreach (JsonElement c in commands.EnumerateArray())
            {
                CommandSpec spec = CommandRegistry.ReadSpec(c, _ => { }, null);
                w.WriteStartObject();
                w.WriteString("name", ToolName(spec.Name));
                w.WriteString("description", spec.Summary + " (" + spec.Usage + ")");
                w.WritePropertyName("inputSchema");
                CommandRegistry.WriteInputSchema(w, spec);
                if (spec.Is(CommandFlags.ReadOnly))
                {
                    w.WriteStartObject("annotations");
                    w.WriteBoolean("readOnlyHint", true);
                    w.WriteEndObject();
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
        });
    }

    private static string ToolsCall(JsonElement id, JsonElement p, Client client)
    {
        string tool = Json.Str(p, "name") ?? "";
        using JsonDocument doc = client.Get("v1/commands");
        CommandSpec? spec = null;
        foreach (JsonElement c in doc.RootElement.GetProperty("commands").EnumerateArray())
        {
            if (ToolName(c.GetProperty("name").GetString()!) == tool)
            {
                spec = CommandRegistry.ReadSpec(c, _ => { }, null);
                break;
            }
        }

        if (spec == null)
        {
            return Error(id, -32602, "no tool " + tool);
        }

        string[] args = p.TryGetProperty("arguments", out JsonElement a) ? CommandRegistry.ArgsFromObject(spec, a) : Array.Empty<string>();
        using JsonDocument answer = client.Call(spec.Name, args, 3600, false, "mcp");
        CommandResult r = Client.ResultOf(answer.RootElement);
        return Result(id, w =>
        {
            w.WriteStartArray("content");
            w.WriteStartObject();
            w.WriteString("type", "text");
            var text = new StringBuilder(r.Describe());
            if (r.Data != null)
            {
                text.Append("data: ").Append(r.Data.ToJsonString());
            }

            w.WriteString("text", text.ToString());
            w.WriteEndObject();
            foreach (Artifact art in r.Artifacts)
            {
                if (art.Kind == "image/png" && art.Path != null && File.Exists(art.Path))
                {
                    w.WriteStartObject();
                    w.WriteString("type", "image");
                    w.WriteBase64String("data", File.ReadAllBytes(art.Path));
                    w.WriteString("mimeType", "image/png");
                    w.WriteEndObject();
                }
            }

            w.WriteEndArray();
            w.WriteBoolean("isError", !r.Ok);
        });
    }

    private static string Result(JsonElement id, Action<Utf8JsonWriter> body) => Json.Write(w =>
    {
        w.WriteStartObject();
        w.WriteString("jsonrpc", "2.0");
        w.WritePropertyName("id");
        id.WriteTo(w);
        w.WriteStartObject("result");
        body(w);
        w.WriteEndObject();
        w.WriteEndObject();
    });

    private static string Error(JsonElement? id, int code, string message) => Json.Write(w =>
    {
        w.WriteStartObject();
        w.WriteString("jsonrpc", "2.0");
        w.WritePropertyName("id");
        if (id is { } i)
        {
            i.WriteTo(w);
        }
        else
        {
            w.WriteNullValue();
        }

        w.WriteStartObject("error");
        w.WriteNumber("code", code);
        w.WriteString("message", message);
        w.WriteEndObject();
        w.WriteEndObject();
    });
}
