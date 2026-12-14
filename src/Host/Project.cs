using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace NexusStudio.Host;

/// <summary>
/// The project a host serves: its folder (where nexus.tasks.json is), the host's own folder <c>.nexus/</c> (instance
/// file, efc channel, artifacts; git-ignored) and the toolchain the setup installed (<c>.nexus/toolchain.env.json</c>).
/// A project outside the engine names the engine in <c>.nexus/engine.json</c> (<c>{"root": "…"}</c>, written by
/// <c>project.start</c>): its toolchain is the engine's, and its tasks get NEXUS_STUDIO_ROOT.
/// </summary>
internal sealed class Project
{
    public const string TasksFile = "nexus.tasks.json";

    public Project(string root)
    {
        Root = Path.GetFullPath(root);
        Dir = Path.Combine(Root, ".nexus");
        Artifacts = Path.Combine(Dir, "artifacts");
        EngineRoot = FindEngine();
        (Env, ToolPaths) = LoadToolchain();
        if (EngineRoot != null)
        {
            Env["NEXUS_STUDIO_ROOT"] = EngineRoot + Path.DirectorySeparatorChar;
        }
    }

    /// <summary>The engine's folder (where sdk/NexusStudio.props is): the project itself, or the one engine.json names.</summary>
    public string? EngineRoot { get; }

    public static bool IsEngine(string dir) => File.Exists(Path.Combine(dir, "sdk", "NexusStudio.props"));

    private string? FindEngine()
    {
        if (IsEngine(Root))
        {
            return Root;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "engine.json")));
            if (doc.RootElement.TryGetProperty("root", out JsonElement r) && r.GetString() is { } root && IsEngine(root))
            {
                return Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        return Environment.GetEnvironmentVariable("NEXUS_STUDIO_ROOT") is { Length: > 0 } envRoot && IsEngine(envRoot)
            ? Path.GetFullPath(envRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : null;
    }

    public string Root { get; }

    /// <summary><c>.nexus/</c>: what the host writes.</summary>
    public string Dir { get; }

    public string Artifacts { get; }

    public string InstanceFile => Path.Combine(Dir, "host.json");

    public string Name => Path.GetFileName(Root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

    /// <summary>Environment of the project's tools (DOTNET_ROOT, ANDROID_HOME...).</summary>
    public Dictionary<string, string> Env { get; }

    /// <summary>Folders of the project's tools, searched before PATH.</summary>
    public List<string> ToolPaths { get; }

    /// <summary>The project of a folder: the nearest one up with nexus.tasks.json or .nexus/.</summary>
    public static Project? Find(string from)
    {
        for (string? d = Path.GetFullPath(from); d != null; d = Path.GetDirectoryName(d))
        {
            if (File.Exists(Path.Combine(d, TasksFile)) || Directory.Exists(Path.Combine(d, ".nexus")))
            {
                return new Project(d);
            }
        }

        return null;
    }

    private (Dictionary<string, string>, List<string>) LoadToolchain()
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>();
        string file = Path.Combine(Dir, "toolchain.env.json");
        if (!File.Exists(file) && EngineRoot != null)
        {
            // a project outside the engine builds with the engine's toolchain
            file = Path.Combine(EngineRoot, ".nexus", "toolchain.env.json");
        }

        if (!File.Exists(file))
        {
            return (env, paths);
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.TryGetProperty("env", out JsonElement e) && e.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty p in e.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.String)
                    {
                        env[p.Name] = p.Value.GetString()!;
                    }
                }
            }

            if (doc.RootElement.TryGetProperty("path", out JsonElement a) && a.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement x in a.EnumerateArray())
                {
                    if (x.GetString() is { } dir && Directory.Exists(dir))
                    {
                        paths.Add(dir);
                    }
                }
            }
        }
        catch (JsonException)
        {
        }

        return (env, paths);
    }

    /// <summary>A program by name: the project's tool folders first, then as given (PATH).</summary>
    public string FindProgram(string program)
    {
        if (program.Contains('/') || program.Contains('\\'))
        {
            return Path.IsPathRooted(program) ? program : Path.GetFullPath(Path.Combine(Root, program));
        }

        string[] exts = OperatingSystem.IsWindows() ? new[] { ".exe", ".cmd", ".bat", "" } : new[] { "" };
        foreach (string d in ToolPaths)
        {
            foreach (string e in exts)
            {
                string f = Path.Combine(d, program + e);
                if (File.Exists(f))
                {
                    return f;
                }
            }
        }

        return program;
    }

    /// <summary>adb: from the toolchain's Android SDK, ANDROID_HOME, or the usual place, else from PATH.</summary>
    public string Adb()
    {
        var sdks = new List<string>();
        if (Env.TryGetValue("ANDROID_HOME", out string? h))
        {
            sdks.Add(h);
        }

        if (Environment.GetEnvironmentVariable("ANDROID_HOME") is { } eh)
        {
            sdks.Add(eh);
        }

        sdks.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk"));
        foreach (string sdk in sdks)
        {
            string adb = Path.Combine(sdk, "platform-tools", OperatingSystem.IsWindows() ? "adb.exe" : "adb");
            if (File.Exists(adb))
            {
                return adb;
            }
        }

        return FindProgram("adb");
    }

    /// <summary>A path the caller gave, inside the project (no escaping it with .. or an absolute path elsewhere).</summary>
    public bool TryInside(string relative, out string full)
    {
        full = Path.GetFullPath(Path.Combine(Root, relative));
        StringComparison cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string root = Root.EndsWith(Path.DirectorySeparatorChar) ? Root : Root + Path.DirectorySeparatorChar;
        return full.StartsWith(root, cmp) || string.Equals(full.TrimEnd(Path.DirectorySeparatorChar), Root.TrimEnd(Path.DirectorySeparatorChar), cmp);
    }

    /// <summary>Path relative to the project, with forward slashes (what clients map to their own paths).</summary>
    public string Relative(string full) => Path.GetRelativePath(Root, full).Replace('\\', '/');
}
