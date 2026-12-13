using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using NexusStudio.AppCore.Commands;

namespace NexusStudio.AppCore.Ui.Tests;

/// <summary>The command registry: arguments, results, descriptions, batches.</summary>
internal static class CommandsTests
{
    private static CommandRegistry Registry()
    {
        var r = new CommandRegistry();
        r.Add(new CommandSpec
        {
            Name = "math.add",
            Summary = "Adds",
            Args = new[] { CommandArg.Pos("a", "first"), CommandArg.Pos("b", "second", required: false), CommandArg.Opt("--times", "repeat", ArgKind.Int), CommandArg.Flag("--loud", "shout") },
            Flags = CommandFlags.ReadOnly,
            Handler = c =>
            {
                int sum = (int.Parse(c.Text("a")) + int.Parse(c.Text("b", "0"))) * c.Int("--times", 1);
                c.Data["sum"] = sum;
                c.Out.Append(c.Flag("--loud") ? "SUM " : "sum ").Append(sum).Append('\n');
            },
        });
        r.Add(new CommandSpec
        {
            Name = "say.all",
            Args = new[] { new CommandArg { Name = "words", Required = true, Rest = true, Help = "words" } },
            Handler = c => c.Out.Append(c.Text("words")).Append(" (").Append(c.Rest.Count).Append(")\n"),
        });
        r.Add(new CommandSpec { Name = "boom.now", Handler = _ => throw new InvalidOperationException("boom") });
        return r;
    }

    public static void Register()
    {
        Program.Add("commands: arguments by the spec — positionals, options, flags, rest, errors", () =>
        {
            CommandRegistry r = Registry();
            CommandResult ok = r.Run("math.add", new[] { "2", "3", "--times=2", "--loud" });
            Assert.True(ok.Ok && ok.Output == "SUM 10\n" && ok.Data!["sum"]!.GetValue<int>() == 10, "parsed: " + ok.Output);
            Assert.True(r.Run("math.add", new[] { "2" }).Output == "sum 2\n", "an optional positional left out");
            Assert.True(r.Run("say.all", new[] { "a", "b", "c" }).Output == "a b c (3)\n", "rest");
            CommandResult bad = r.Run("math.add", new[] { "1", "--times", "x" });
            Assert.True(bad.ExitCode == Exit.BadArgs && bad.Reason == Reasons.BadRequest, "a bad number");
            Assert.True(r.Run("math.add", Array.Empty<string>()).ExitCode == Exit.BadArgs, "missing");
            Assert.True(r.Run("math.add", new[] { "1", "--nope" }).ExitCode == Exit.BadArgs, "unknown option");
            Assert.True(r.Run("math.add", new[] { "1", "2", "3" }).ExitCode == Exit.BadArgs, "too many");
            Assert.True(r.Run("no.such", Array.Empty<string>()).ExitCode == Exit.NoCommand, "no command");
            CommandResult crash = r.Run("boom.now", Array.Empty<string>());
            Assert.True(crash.ExitCode == Exit.Crashed && crash.Error!.Contains("boom", StringComparison.Ordinal), "an exception is a crash");
            Assert.True(r.Run("help", new[] { "math.add" }).Output.StartsWith("math.add <a> [<b>] [--times <times>] [--loud]", StringComparison.Ordinal), "usage");
        });

        Program.Add("commands: descriptions round-trip; MCP arguments by name", () =>
        {
            CommandRegistry r = Registry();
            using var stream = new System.IO.MemoryStream();
            using (var w = new Utf8JsonWriter(stream))
            {
                r.WriteCatalog(w);
            }

            using JsonDocument doc = JsonDocument.Parse(stream.ToArray());
            CommandSpec? add = null;
            foreach (JsonElement e in doc.RootElement.EnumerateArray())
            {
                if (e.GetProperty("name").GetString() == "math.add")
                {
                    add = CommandRegistry.ReadSpec(e, _ => { }, null);
                }
            }

            Assert.True(add != null && add.Args.Length == 4 && add.Is(CommandFlags.ReadOnly) && add.Args[2].Kind == ArgKind.Int, "read back");
            using JsonDocument mcp = JsonDocument.Parse("{\"a\": 4, \"b\": \"5\", \"times\": 3, \"loud\": true}");
            string[] args = CommandRegistry.ArgsFromObject(add!, mcp.RootElement);
            Assert.True(string.Join(' ', args) == "4 5 --times 3 --loud", "args: " + string.Join(' ', args));
            Assert.True(r.Run("math.add", args).Output == "SUM 27\n", "runs");
            CommandResult round = CommandResult.Read(JsonDocument.Parse(r.Run("math.add", args).ToJson()).RootElement);
            Assert.True(round.Ok && round.Data!["sum"]!.GetValue<int>() == 27, "a result round-trips");
        });

        Program.Add("commands: batch — references, expect, stop, always", () =>
        {
            CommandRegistry r = Registry();
            using JsonDocument batch = JsonDocument.Parse("""
                { "onError": "stop", "batch": [
                  { "id": "one", "command": "math.add", "args": ["2", "3"] },
                  { "id": "two", "command": "math.add", "args": ["${one.sum}", "1"], "expect": { "data": { "sum": 6 }, "output": "sum 6" } },
                  { "id": "bad", "command": "math.add", "args": ["x"], "expect": { "exit": 4 } },
                  { "id": "ref", "command": "math.add", "args": ["${nope.sum}"] },
                  { "id": "skip", "command": "math.add", "args": ["1"] },
                  { "id": "end", "command": "say.all", "args": ["bye"], "always": true } ] }
                """);
            CommandResult res = Batch.Run(batch.RootElement, (c, a, ct) => r.Run(c, a, ct), CancellationToken.None);
            JsonElement items = JsonDocument.Parse(res.Data!["items"]!.ToJsonString()).RootElement;
            string Status(int i) => items[i].GetProperty("status").GetString()!;
            Assert.True(Status(0) == "ok" && Status(1) == "ok", "a reference and a check");
            Assert.True(Status(2) == "ok", "an expected crash is a success");
            Assert.True(Status(3) == "failed" && items[3].GetProperty("reason").GetString() == Reasons.BadReference, "a reference to nothing");
            Assert.True(Status(4) == "skipped" && Status(5) == "ok", "stopped; the always step ran");
            Assert.True(items.EnumerateArray().All(i => i.TryGetProperty("exitCode", out _)), "every item has an exit code (skipped ones too)");
            Assert.True(res.ExitCode == Exit.BadArgs && res.Reason == Reasons.BadReference, "the batch takes the first failure: " + res.ExitCode);
            using JsonDocument wrong = JsonDocument.Parse("""{ "batch": [ { "command": "math.add", "args": ["1"], "expect": { "data": { "sum": 2 } } } ] }""");
            CommandResult failed = Batch.Run(wrong.RootElement, (c, a, ct) => r.Run(c, a, ct), CancellationToken.None);
            Assert.True(failed.ExitCode == Exit.Failed && failed.Reason == Reasons.ExpectFailed, "expect-failed");
        });
    }
}
