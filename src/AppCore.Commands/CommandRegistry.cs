using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace NexusStudio.AppCore.Commands;

/// <summary>
/// The commands of one process (the host, a game). A command is described once; every transport — CLI, HTTP, efc,
/// MCP, the game bridge — reaches it by name with command-line style arguments, and help, the efc passport and the
/// MCP tool list are made from the same descriptions (<see cref="WriteCatalog"/>).
/// </summary>
public sealed class CommandRegistry
{
    private readonly Dictionary<string, CommandSpec> byName = new(StringComparer.Ordinal);
    private readonly object gate = new();
    private int version;

    public CommandRegistry(bool withHelp = true)
    {
        if (withHelp)
        {
            Add(new CommandSpec
            {
                Name = "help",
                Summary = "Commands, or how to call one",
                Args = new[] { CommandArg.Pos("command", "a command's name", required: false) },
                Flags = CommandFlags.ReadOnly,
                Handler = Help,
            });
        }
    }

    /// <summary>Grows when commands are added or removed (a game connected): transports refresh their lists.</summary>
    public int Version => Volatile.Read(ref version);

    /// <summary>Adds a command; one with the same name is replaced.</summary>
    public void Add(CommandSpec spec)
    {
        if (!ValidName(spec.Name))
        {
            throw new ArgumentException("command names are area.verb in lower case: " + spec.Name);
        }

        lock (gate)
        {
            byName[spec.Name] = spec;
            version++;
        }
    }

    public bool Remove(string name)
    {
        lock (gate)
        {
            version++;
            return byName.Remove(name);
        }
    }

    /// <summary>Removes every command <paramref name="owner"/> added.</summary>
    public int RemoveOwner(object owner)
    {
        lock (gate)
        {
            var gone = new List<string>();
            foreach (KeyValuePair<string, CommandSpec> kv in byName)
            {
                if (ReferenceEquals(kv.Value.Owner, owner))
                {
                    gone.Add(kv.Key);
                }
            }

            foreach (string n in gone)
            {
                byName.Remove(n);
            }

            version++;
            return gone.Count;
        }
    }

    public bool TryGet(string name, out CommandSpec spec)
    {
        lock (gate)
        {
            return byName.TryGetValue(name, out spec!);
        }
    }

    /// <summary>All commands by name.</summary>
    public List<CommandSpec> All()
    {
        lock (gate)
        {
            var list = new List<CommandSpec>(byName.Values);
            list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            return list;
        }
    }

    public static bool ValidName(string name)
    {
        if (name.Length == 0 || name.Length > 64 || name[0] == '.' || name[^1] == '.')
        {
            return false;
        }

        foreach (char c in name)
        {
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A call ready to run, or the result that says why it cannot (no such command, bad arguments).</summary>
    public CommandCall? Prepare(string name, string[] args, out CommandResult? refused)
    {
        refused = null;
        if (!TryGet(name, out CommandSpec spec))
        {
            refused = CommandResult.Fail(Exit.NoCommand, Reasons.UnknownCommand, "no command \"" + name + "\" (see help)");
            return null;
        }

        var call = new CommandCall(spec, args);
        if (call.Parse() is { } bad)
        {
            refused = CommandResult.Fail(Exit.BadArgs, Reasons.BadRequest, bad);
            return null;
        }

        return call;
    }

    /// <summary>Runs the handler of a prepared call; an exception becomes <see cref="Exit.Crashed"/>.</summary>
    public static void Invoke(CommandCall call)
    {
        long t0 = Stopwatch.GetTimestamp();
        try
        {
            if (call.Continuation == null)
            {
                call.Spec.Handler(call);
            }
            else if (call.Continuation(call))
            {
                call.Continuation = null;
            }
        }
        catch (OperationCanceledException) when (call.Cancel.IsCancellationRequested)
        {
            call.Continuation = null;
            call.Fail(Exit.Cancelled, "cancelled", Reasons.Cancelled);
        }
        catch (Exception e)
        {
            call.Continuation = null;
            call.Fail(Exit.Crashed, e.GetType().Name + ": " + e.Message, Reasons.Crashed);
            call.Out.Append(e).Append('\n');
        }

        call.Seconds += Stopwatch.GetElapsedTime(t0).TotalSeconds;
    }

    /// <summary>Runs a command to its end on this thread (a handler that continues is polled every 10 ms).</summary>
    public CommandResult Run(string name, string[] args, CancellationToken cancel = default, object? context = null, Action<string, double?>? phase = null)
    {
        CommandCall? call = Prepare(name, args, out CommandResult? refused);
        if (call == null)
        {
            return refused!;
        }

        call.Cancel = cancel;
        call.Context = context;
        call.PhaseSink = phase;
        Invoke(call);
        while (call.Continuation != null)
        {
            Thread.Sleep(10);
            Invoke(call);
        }

        return CommandResult.From(call);
    }

    // ------------------------------------------------------------------ descriptions

    /// <summary>
    /// The commands as JSON: <c>[{ name, summary, usage, readOnly, long, confirm, idempotent, args: [{ name, kind,
    /// required, rest, help }] }]</c> — the source of help, the efc passport, MCP tools and proxies of another process.
    /// </summary>
    public void WriteCatalog(Utf8JsonWriter w)
    {
        w.WriteStartArray();
        foreach (CommandSpec s in All())
        {
            WriteSpec(w, s);
        }

        w.WriteEndArray();
    }

    public static void WriteSpec(Utf8JsonWriter w, CommandSpec s)
    {
        w.WriteStartObject();
        w.WriteString("name", s.Name);
        w.WriteString("summary", s.Summary);
        w.WriteString("usage", s.Usage);
        w.WriteBoolean("readOnly", s.Is(CommandFlags.ReadOnly));
        w.WriteBoolean("long", s.Is(CommandFlags.Long));
        w.WriteBoolean("confirm", s.Is(CommandFlags.Confirm));
        w.WriteBoolean("idempotent", s.Is(CommandFlags.Idempotent));
        w.WriteStartArray("args");
        foreach (CommandArg a in s.Args)
        {
            w.WriteStartObject();
            w.WriteString("name", a.Name);
            w.WriteString("kind", a.Kind.ToString().ToLowerInvariant());
            w.WriteBoolean("required", a.Required);
            if (a.Rest)
            {
                w.WriteBoolean("rest", true);
            }

            w.WriteString("help", a.Help);
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteEndObject();
    }

    /// <summary>A command described by <see cref="WriteSpec"/> (another process), with a handler that forwards it.</summary>
    public static CommandSpec ReadSpec(JsonElement e, CommandHandler handler, object? owner)
    {
        var args = new List<CommandArg>();
        if (e.TryGetProperty("args", out JsonElement list))
        {
            foreach (JsonElement a in list.EnumerateArray())
            {
                args.Add(new CommandArg
                {
                    Name = a.GetProperty("name").GetString()!,
                    Kind = Enum.TryParse(a.GetProperty("kind").GetString(), true, out ArgKind k) ? k : ArgKind.Text,
                    Required = a.TryGetProperty("required", out JsonElement r) && r.ValueKind == JsonValueKind.True,
                    Rest = a.TryGetProperty("rest", out JsonElement rest) && rest.ValueKind == JsonValueKind.True,
                    Help = a.TryGetProperty("help", out JsonElement h) ? h.GetString() ?? "" : "",
                });
            }
        }

        CommandFlags flags = CommandFlags.None;
        flags |= Bool(e, "readOnly") ? CommandFlags.ReadOnly : 0;
        flags |= Bool(e, "long") ? CommandFlags.Long : 0;
        flags |= Bool(e, "confirm") ? CommandFlags.Confirm : 0;
        flags |= Bool(e, "idempotent") ? CommandFlags.Idempotent : 0;
        return new CommandSpec
        {
            Name = e.GetProperty("name").GetString()!,
            Summary = e.TryGetProperty("summary", out JsonElement sum) ? sum.GetString() ?? "" : "",
            Args = args.ToArray(),
            Flags = flags,
            Handler = handler,
            Owner = owner,
        };
    }

    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;

    /// <summary>JSON Schema of a command's arguments (MCP <c>inputSchema</c>): one property per argument, by name without "--".</summary>
    public static void WriteInputSchema(Utf8JsonWriter w, CommandSpec s)
    {
        w.WriteStartObject();
        w.WriteString("type", "object");
        w.WriteStartObject("properties");
        foreach (CommandArg a in s.Args)
        {
            w.WriteStartObject(PropertyName(a));
            if (a.Rest)
            {
                w.WriteString("type", "array");
                w.WriteStartObject("items");
                w.WriteString("type", "string");
                w.WriteEndObject();
            }
            else
            {
                w.WriteString("type", a.Kind switch { ArgKind.Int => "integer", ArgKind.Number => "number", ArgKind.Flag => "boolean", _ => "string" });
            }

            w.WriteString("description", a.Help);
            w.WriteEndObject();
        }

        w.WriteEndObject();
        w.WriteStartArray("required");
        foreach (CommandArg a in s.Args)
        {
            if (a.Required)
            {
                w.WriteStringValue(PropertyName(a));
            }
        }

        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static string PropertyName(CommandArg a) => a.IsOption ? a.Name.Substring(2) : a.Name;

    /// <summary>Command-line arguments from a JSON object of named values (MCP <c>arguments</c>).</summary>
    public static string[] ArgsFromObject(CommandSpec s, JsonElement obj)
    {
        var args = new List<string>();
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return args.ToArray();
        }

        // positionals first, in their order; a missing optional one ends them
        foreach (CommandArg a in s.Args)
        {
            if (a.IsOption)
            {
                continue;
            }

            if (!obj.TryGetProperty(a.Name, out JsonElement v))
            {
                break;
            }

            if (a.Rest && v.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement x in v.EnumerateArray())
                {
                    args.Add(Scalar(x));
                }
            }
            else
            {
                args.Add(Scalar(v));
            }
        }

        foreach (CommandArg a in s.Args)
        {
            if (!a.IsOption || !obj.TryGetProperty(a.Name.Substring(2), out JsonElement v))
            {
                continue;
            }

            if (a.Kind == ArgKind.Flag)
            {
                if (v.ValueKind == JsonValueKind.True)
                {
                    args.Add(a.Name);
                }
            }
            else
            {
                args.Add(a.Name);
                args.Add(Scalar(v));
            }
        }

        return args.ToArray();
    }

    private static string Scalar(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString() ?? "",
        JsonValueKind.Number => v.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => v.GetRawText(),
    };

    // ------------------------------------------------------------------ help

    private void Help(CommandCall c)
    {
        string? name = c.Get("command");
        if (name != null)
        {
            if (!TryGet(name, out CommandSpec s))
            {
                c.Fail(Exit.NoCommand, "no command \"" + name + "\"", Reasons.UnknownCommand);
                return;
            }

            c.Out.Append(s.Usage).Append('\n').Append("  ").Append(s.Summary).Append('\n');
            foreach (CommandArg a in s.Args)
            {
                c.Out.Append("  ").Append(a.IsOption ? a.Name : "<" + a.Name + ">").Append(a.Required ? "" : " (optional)")
                    .Append(a.Kind is ArgKind.Int or ArgKind.Number ? " " + a.Kind.ToString().ToLowerInvariant() : "")
                    .Append(" — ").Append(a.Help).Append('\n');
            }

            var flags = new StringBuilder();
            foreach (CommandFlags f in new[] { CommandFlags.ReadOnly, CommandFlags.Long, CommandFlags.Confirm })
            {
                if (s.Is(f))
                {
                    flags.Append(flags.Length > 0 ? ", " : "").Append(f switch { CommandFlags.ReadOnly => "read-only", CommandFlags.Long => "long", _ => "asks a human" });
                }
            }

            if (flags.Length > 0)
            {
                c.Out.Append("  ").Append(flags).Append('\n');
            }

            return;
        }

        List<CommandSpec> all = All();
        int width = 0;
        foreach (CommandSpec s in all)
        {
            width = Math.Max(width, s.Name.Length);
        }

        foreach (CommandSpec s in all)
        {
            c.Out.Append(s.Name.PadRight(width + 2)).Append(s.Summary).Append('\n');
        }

        c.Data["count"] = all.Count;
    }
}
