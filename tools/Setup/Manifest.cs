using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace NexusStudio.Setup;

internal sealed class ToolSpec(JsonObject raw)
{
    public JsonObject Raw { get; } = raw;
    public string Id { get; } = Req(raw, "id");
    public string Title { get; } = Req(raw, "title");
    public string Kind { get; } = Req(raw, "kind");
    public string[] For { get; } = Strings(raw["for"]);
    public string[] Needs { get; } = Strings(raw["needs"]);
    public string? License => Str("license");
    public string? Hint => Str("hint");
    public int SizeMb => Raw["sizeMb"]?.GetValue<int>() ?? 0;

    public string? Str(string key) => Raw[key] is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    public int Int(string key, int fallback) => Raw[key] is JsonValue v && v.TryGetValue(out int n) ? n : fallback;

    internal static string[] Strings(JsonNode? node) =>
        node is JsonArray a ? a.Select(x => x?.GetValue<string>() ?? "").Where(x => x.Length > 0).ToArray() : Array.Empty<string>();

    private static string Req(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue(out string? s) && s.Length > 0
            ? s
            : throw new SetupException(ExitCodes.Failed, $"toolchain.json: a tool has no '{key}'.");
}

internal sealed class Manifest
{
    public string DotnetChannel { get; private init; } = "11.0";
    public string[] DefaultPlatforms { get; private init; } = Array.Empty<string>();
    public List<ToolSpec> Tools { get; } = new();

    public ToolSpec? Find(string id) => Tools.FirstOrDefault(t => t.Id == id);

    public string[] AllPlatforms => Tools.SelectMany(t => t.For).Distinct().ToArray();

    /// <summary>The project's toolchain.json, or the copy built into the exe.</summary>
    public static Manifest Load()
    {
        if (Layout.Repo != null)
        {
            return Parse(File.ReadAllText(Path.Combine(Layout.Repo, "toolchain.json")));
        }

        using Stream s = typeof(Manifest).Assembly.GetManifestResourceStream("toolchain.json")
            ?? throw new SetupException(ExitCodes.Failed, "The built-in toolchain list is missing.");
        using var r = new StreamReader(s);
        return Parse(r.ReadToEnd());
    }

    private static Manifest Parse(string text)
    {
        JsonObject root = JsonNode.Parse(text) as JsonObject
            ?? throw new SetupException(ExitCodes.Failed, "toolchain.json is not a JSON object.");
        var m = new Manifest
        {
            DotnetChannel = root["dotnet"]?["channel"]?.GetValue<string>() ?? "11.0",
            DefaultPlatforms = ToolSpec.Strings(root["defaultPlatforms"]),
        };
        if (root["tools"] is JsonArray tools)
        {
            foreach (JsonNode? t in tools)
            {
                if (t is JsonObject o)
                {
                    m.Tools.Add(new ToolSpec(o));
                }
            }
        }

        return m;
    }

    /// <summary>Tools for the platforms plus everything they need, in manifest order.</summary>
    public List<ToolSpec> Select(IReadOnlyCollection<string> platforms)
    {
        string[] all = AllPlatforms;
        foreach (string p in platforms)
        {
            if (p != "all" && !all.Contains(p))
            {
                throw new SetupException(ExitCodes.BadArgs, $"Unknown platform '{p}'. Known: {string.Join(", ", all)}, all.");
            }
        }

        bool everything = platforms.Contains("all");
        var wanted = new HashSet<string>();
        var stack = new Stack<ToolSpec>(Tools.Where(t => everything || t.For.Any(platforms.Contains)));
        while (stack.Count > 0)
        {
            ToolSpec t = stack.Pop();
            if (!wanted.Add(t.Id))
            {
                continue;
            }

            foreach (string need in t.Needs)
            {
                stack.Push(Find(need) ?? throw new SetupException(ExitCodes.Failed, $"toolchain.json: '{t.Id}' needs unknown tool '{need}'."));
            }
        }

        return Tools.Where(t => wanted.Contains(t.Id)).ToList();
    }
}
