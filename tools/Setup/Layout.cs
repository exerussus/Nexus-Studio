using System;
using System.IO;
using System.Runtime.InteropServices;

namespace NexusStudio.Setup;

/// <summary>Where things live: the repository, the per-user toolchain root and the download cache.</summary>
internal static class Layout
{
    /// <summary>The project the tool runs for; null when the exe runs outside a repository.</summary>
    public static string? Repo { get; } = FindRepo();
    public static string Root { get; private set; } = "";
    public static string Cache { get; private set; } = "";
    public static string DotnetRoot { get; private set; } = "";
    public static string Dotnet { get; private set; } = "";
    public static string AndroidSdk { get; private set; } = "";
    public static string? EnvDir => Repo == null ? null : Path.Combine(Repo, ".nexus");

    public static bool IsWindows => OperatingSystem.IsWindows();

    public static string OsName => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : "linux";

    public static string Arch => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    public static string Host => OsName + "-" + Arch;

    public static void Init(Manifest manifest)
    {
        Root = Environment.GetEnvironmentVariable("NEXUS_TOOLCHAINS") is { Length: > 0 } r ? r : DefaultRoot();
        Cache = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Root)) ?? Root, "cache");
        DotnetRoot = Environment.GetEnvironmentVariable("NEXUS_DOTNET_ROOT") is { Length: > 0 } d
            ? d
            : Path.Combine(Root, "dotnet", manifest.DotnetChannel);
        Dotnet = Path.Combine(DotnetRoot, Exe("dotnet"));
        AndroidSdk = Path.Combine(Root, "android-sdk");
    }

    /// <summary>A path from toolchain.json ('jdk/21') under the toolchain root, with native separators.</summary>
    public static string UnderRoot(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>A path from toolchain.json under the Android SDK, with native separators.</summary>
    public static string UnderSdk(string relative) => Path.Combine(AndroidSdk, relative.Replace('/', Path.DirectorySeparatorChar));

    public static string Exe(string name) => IsWindows ? name + ".exe" : name;

    public static string Script(string name) => IsWindows ? name + ".bat" : name;

    private static string DefaultRoot()
    {
        if (IsWindows)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusStudio", "toolchains");
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(home, "Library", "Application Support", "NexusStudio", "toolchains");
        }

        string data = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } x ? x : Path.Combine(home, ".local", "share");
        return Path.Combine(data, "NexusStudio", "toolchains");
    }

    private static string? FindRepo()
    {
        if (Environment.GetEnvironmentVariable("NEXUS_REPO") is { Length: > 0 } env && File.Exists(Path.Combine(env, "toolchain.json")))
        {
            return env;
        }

        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (DirectoryInfo? dir = new(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "toolchain.json")))
                {
                    return dir.FullName;
                }
            }
        }

        return null;
    }
}
