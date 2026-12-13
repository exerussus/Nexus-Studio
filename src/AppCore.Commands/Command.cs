using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;

namespace NexusStudio.AppCore.Commands;

public enum ArgKind : byte
{
    Text = 0,
    Int = 1,
    Number = 2,
    /// <summary>An option without a value: present or not.</summary>
    Flag = 3,
}

/// <summary>
/// One argument of a command. A name starting with "--" is an option (<c>--last 50</c>, <c>--last=50</c>, a flag
/// alone); any other name is positional, in the order of the list. <see cref="Rest"/> takes all remaining positionals.
/// </summary>
public sealed class CommandArg
{
    public required string Name;
    public ArgKind Kind;
    public bool Required;
    public bool Rest;
    public string Help = "";

    public bool IsOption => Name.StartsWith("--", StringComparison.Ordinal);

    public static CommandArg Pos(string name, string help, bool required = true) => new() { Name = name, Help = help, Required = required };

    public static CommandArg Opt(string name, string help, ArgKind kind = ArgKind.Text) => new() { Name = name, Help = help, Kind = kind };

    public static CommandArg Flag(string name, string help) => new() { Name = name, Help = help, Kind = ArgKind.Flag };
}

[Flags]
public enum CommandFlags
{
    None = 0,
    /// <summary>Changes nothing: passes through locks, needs no confirmation.</summary>
    ReadOnly = 1,
    /// <summary>Takes long: callers should not block on it (efc --no-wait, HTTP wait=0).</summary>
    Long = 2,
    /// <summary>Dangerous: a human confirms each call; refused = <see cref="Exit.Denied"/>.</summary>
    Confirm = 4,
    /// <summary>Safe to run again after the server restarted.</summary>
    Idempotent = 8,
}

public delegate void CommandHandler(CommandCall call);

/// <summary>A command: name <c>area.verb</c>, arguments, flags, the handler. Help, the efc passport and MCP tools come from it.</summary>
public sealed class CommandSpec
{
    public required string Name;
    public string Summary = "";
    public CommandArg[] Args = Array.Empty<CommandArg>();
    public CommandFlags Flags;
    public required CommandHandler Handler;
    /// <summary>Who added it (a game's proxies, a plugin): <see cref="CommandRegistry.RemoveOwner"/> takes them away together.</summary>
    public object? Owner;

    public bool Is(CommandFlags flag) => (Flags & flag) != 0;

    public string Usage
    {
        get
        {
            var b = new StringBuilder(Name);
            foreach (CommandArg a in Args)
            {
                b.Append(' ');
                string body = a.IsOption ? (a.Kind == ArgKind.Flag ? a.Name : a.Name + " <" + a.Name.Substring(2) + ">") : "<" + a.Name + ">" + (a.Rest ? "…" : "");
                b.Append(a.Required ? body : "[" + body + "]");
            }

            return b.ToString();
        }
    }
}

/// <summary>A file a command made. <see cref="Bytes"/> travels inline (from a game over the bridge); the host stores it and sets <see cref="Path"/>.</summary>
public sealed class Artifact
{
    /// <summary>File name for the receiver (no folders).</summary>
    public required string Name;
    public string? Kind;
    /// <summary>Where it is on the machine of the host (absolute), once stored.</summary>
    public string? Path;
    public byte[]? Bytes;
}

/// <summary>
/// One call of a command: its parsed arguments, and what it reports — text, data (JSON), artifacts, exit code and
/// reason. A handler on a main thread may <see cref="Continue"/> to finish later (a frame to capture, a transition).
/// </summary>
public sealed class CommandCall
{
    private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);
    private readonly List<string> rest = new();

    public CommandCall(CommandSpec spec, string[] args)
    {
        Spec = spec;
        RawArgs = args;
    }

    public CommandSpec Spec { get; }

    public string[] RawArgs { get; }

    public readonly StringBuilder Out = new();
    public readonly JsonObject Data = new();
    public readonly List<Artifact> Artifacts = new();
    public int ExitCode;
    public string? Reason;
    public string? Error;
    public CancellationToken Cancel;
    /// <summary>The transport's or the host's own object for this call (the handler knows what to expect).</summary>
    public object? Context;
    /// <summary>Reports a phase ("compiling", 0.4) while a long command runs.</summary>
    public Action<string, double?>? PhaseSink;
    /// <summary>Set by <see cref="Continue"/>: polled until it returns true, then the call is over.</summary>
    public Func<CommandCall, bool>? Continuation;
    public double Seconds;

    public IReadOnlyList<string> Rest => rest;

    public bool Ok => ExitCode == 0;

    public void Phase(string text, double? progress = null) => PhaseSink?.Invoke(text, progress);

    public void Fail(int code, string error, string? reason = null)
    {
        ExitCode = code;
        Error = error;
        Reason = reason;
    }

    /// <summary>Not done yet: <paramref name="poll"/> is called again (on the same thread) until it returns true.</summary>
    public void Continue(Func<CommandCall, bool> poll) => Continuation = poll;

    public bool Has(string name) => values.ContainsKey(name);

    public string? Get(string name) => values.TryGetValue(name, out string? v) ? v : null;

    public string Text(string name, string fallback = "") => Get(name) ?? fallback;

    public int Int(string name, int fallback = 0) => Get(name) is { } v ? int.Parse(v, CultureInfo.InvariantCulture) : fallback;

    public double Number(string name, double fallback = 0) => Get(name) is { } v ? double.Parse(v, CultureInfo.InvariantCulture) : fallback;

    public bool Flag(string name) => values.ContainsKey(name);

    /// <summary>Reads the arguments by the spec; an error text when they do not fit.</summary>
    internal string? Parse()
    {
        int positional = 0;
        CommandArg[] specArgs = Spec.Args;
        var positionals = new List<CommandArg>();
        foreach (CommandArg x in specArgs)
        {
            if (!x.IsOption)
            {
                positionals.Add(x);
            }
        }

        for (int i = 0; i < RawArgs.Length; i++)
        {
            string a = RawArgs[i];
            if (a.StartsWith("--", StringComparison.Ordinal) && a.Length > 2)
            {
                string name = a, value = "";
                int eq = a.IndexOf('=');
                bool inline = eq > 0;
                if (inline)
                {
                    name = a.Substring(0, eq);
                    value = a.Substring(eq + 1);
                }

                CommandArg? opt = Array.Find(specArgs, x => x.Name == name);
                if (opt == null)
                {
                    return "unknown option " + name + " (usage: " + Spec.Usage + ")";
                }

                if (opt.Kind == ArgKind.Flag)
                {
                    values[name] = "true";
                    continue;
                }

                if (!inline)
                {
                    if (i + 1 >= RawArgs.Length)
                    {
                        return name + " needs a value";
                    }

                    value = RawArgs[++i];
                }

                if (Check(opt, value) is { } bad)
                {
                    return bad;
                }

                values[name] = value;
                continue;
            }

            CommandArg? pos = positional < positionals.Count ? positionals[positional] : null;
            if (pos == null)
            {
                return "too many arguments: " + a + " (usage: " + Spec.Usage + ")";
            }

            if (pos.Rest)
            {
                rest.Add(a);
                values[pos.Name] = values.TryGetValue(pos.Name, out string? had) ? had + " " + a : a;
                continue;
            }

            if (Check(pos, a) is { } wrong)
            {
                return wrong;
            }

            values[pos.Name] = a;
            positional++;
        }

        foreach (CommandArg x in specArgs)
        {
            if (x.Required && !values.ContainsKey(x.Name))
            {
                return "missing " + (x.IsOption ? x.Name : "<" + x.Name + ">") + " (usage: " + Spec.Usage + ")";
            }
        }

        return null;
    }

    private static string? Check(CommandArg arg, string value) => arg.Kind switch
    {
        ArgKind.Int when !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) => arg.Name + " is a whole number, not \"" + value + "\"",
        ArgKind.Number when !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _) => arg.Name + " is a number, not \"" + value + "\"",
        _ => null,
    };
}
