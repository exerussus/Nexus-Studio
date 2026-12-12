using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace NexusStudio.Setup;

internal enum State
{
    Ok,
    Missing,
    Manual,
}

internal readonly record struct Status(State State, string Detail);

/// <summary>Check and install for every tool kind of toolchain.json.</summary>
internal static class Steps
{
    private static Manifest? manifest;

    public static void Bind(Manifest m) => manifest = m;

    public static Status Check(ToolSpec t) => t.Kind switch
    {
        "dotnet" => CheckDotnet(),
        "msvc" => CheckMsvc(t),
        "workload" => CheckWorkload(t),
        "adoptium" => CheckJdk(t),
        "android-deps" => CheckAndroidDeps(),
        "sdkmanager" => CheckSdkPackage(t),
        "url" => CheckUrl(t),
        _ => throw new SetupException(ExitCodes.Failed, $"toolchain.json: unknown kind '{t.Kind}' of '{t.Id}'."),
    };

    public static Task Install(ToolSpec t) => t.Kind switch
    {
        "dotnet" => DotnetSetup.Install(manifest?.DotnetChannel ?? "11.0"),
        "workload" => Task.Run(() => InstallWorkload(t)),
        "adoptium" => InstallJdk(t),
        "android-deps" => Task.Run(InstallAndroidDeps),
        "sdkmanager" => Task.Run(() => InstallSdkPackage(t)),
        "url" => InstallUrl(t),
        _ => throw new SetupException(ExitCodes.Failed, $"'{t.Id}' cannot be installed automatically."),
    };

    // ---------- .NET ----------

    private static Status CheckDotnet()
    {
        string channel = manifest?.DotnetChannel ?? "11.0";
        if (!File.Exists(Layout.Dotnet))
        {
            return new Status(State.Missing, "not found in " + Layout.DotnetRoot);
        }

        (int code, string output) = Proc.Capture(Layout.Dotnet, new[] { "--list-sdks" });
        string? sdk = Lines(output).Select(l => l.Split(' ')[0]).LastOrDefault(v => v.StartsWith(channel + ".", StringComparison.Ordinal));
        return code == 0 && sdk != null
            ? new Status(State.Ok, $"{sdk} ({Layout.DotnetRoot})")
            : new Status(State.Missing, $"no {channel} SDK in {Layout.DotnetRoot}");
    }

    private static Status CheckWorkload(ToolSpec t)
    {
        string id = t.Str("workload") ?? t.Id;
        if (!File.Exists(Layout.Dotnet))
        {
            return new Status(State.Missing, ".NET SDK first");
        }

        (int code, string output) = Proc.Capture(Layout.Dotnet, new[] { "workload", "list" });
        string? line = Lines(output).FirstOrDefault(l => l.TrimStart().StartsWith(id + " ", StringComparison.Ordinal));
        return code == 0 && line != null
            ? new Status(State.Ok, string.Join(' ', line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(1)))
            : new Status(State.Missing, "not installed");
    }

    private static void InstallWorkload(ToolSpec t)
    {
        string id = t.Str("workload") ?? t.Id;
        Must(Proc.Run(Layout.Dotnet, new[] { "workload", "install", id }), $"dotnet workload install {id}");
    }

    // ---------- MSVC (needs administrator rights, so only checked) ----------

    private static Status CheckMsvc(ToolSpec t)
    {
        if (!Layout.IsWindows)
        {
            return new Status(State.Ok, "not needed on " + Layout.OsName);
        }

        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string vswhere = Path.Combine(pf86, "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (!File.Exists(vswhere))
        {
            return new Status(State.Manual, t.Hint ?? "Visual Studio Build Tools with C++ are needed");
        }

        (int code, string output) = Proc.Capture(vswhere, new[]
        {
            "-latest", "-products", "*", "-requires", "Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-property", "installationPath",
        });
        string? path = Lines(output).FirstOrDefault();
        return code == 0 && !string.IsNullOrWhiteSpace(path)
            ? new Status(State.Ok, path.Trim())
            : new Status(State.Manual, t.Hint ?? "Visual Studio Build Tools with C++ are needed");
    }

    // ---------- JDK (Eclipse Temurin via the Adoptium API) ----------

    public static string? JavaHome()
    {
        ToolSpec? jdk = manifest?.Tools.FirstOrDefault(t => t.Kind == "adoptium");
        return jdk == null ? null : JavaHome(jdk);
    }

    private static string JdkDir(ToolSpec t) => Layout.UnderRoot(t.Str("dir") ?? "jdk");

    private static string JavaHome(ToolSpec t) =>
        OperatingSystem.IsMacOS() ? Path.Combine(JdkDir(t), "Contents", "Home") : JdkDir(t);

    private static Status CheckJdk(ToolSpec t)
    {
        string home = JavaHome(t);
        if (!File.Exists(Path.Combine(home, "bin", Layout.Exe("java"))))
        {
            return new Status(State.Missing, "not found in " + JdkDir(t));
        }

        string release = Path.Combine(home, "release");
        string version = File.Exists(release)
            ? Lines(File.ReadAllText(release)).Where(l => l.StartsWith("JAVA_VERSION=", StringComparison.Ordinal)).Select(l => l[13..].Trim('"')).FirstOrDefault() ?? "?"
            : "?";
        return new Status(State.Ok, $"{version} ({home})");
    }

    private static async Task InstallJdk(ToolSpec t)
    {
        int feature = t.Int("feature", 21);
        string os = Layout.OsName switch { "windows" => "windows", "osx" => "mac", _ => "linux" };
        string arch = Layout.Arch == "arm64" ? "aarch64" : "x64";
        string api = $"https://api.adoptium.net/v3/assets/latest/{feature}/hotspot?architecture={arch}&image_type=jdk&os={os}&vendor=eclipse";
        Out.Line($"  asking api.adoptium.net for the latest JDK {feature} ({os}-{arch})");
        JsonArray list = JsonNode.Parse(await Net.GetString(api).ConfigureAwait(false)) as JsonArray
            ?? throw new SetupException(ExitCodes.Failed, "Adoptium API returned something unexpected.");
        JsonNode pkg = list.FirstOrDefault()?["binary"]?["package"]
            ?? throw new SetupException(ExitCodes.Failed, $"Adoptium has no JDK {feature} for {os}-{arch}.");
        string link = pkg["link"]?.GetValue<string>() ?? throw new SetupException(ExitCodes.Failed, "Adoptium: no download link.");
        string name = pkg["name"]?.GetValue<string>() ?? Path.GetFileName(new Uri(link).AbsolutePath);
        string sha = pkg["checksum"]?.GetValue<string>() ?? throw new SetupException(ExitCodes.Failed, "Adoptium: no checksum, refusing to download.");
        long size = pkg["size"]?.GetValue<long>() ?? 0;
        string archive = await Net.Download(link, name, size, sha).ConfigureAwait(false);
        Net.Extract(archive, JdkDir(t));
    }

    // ---------- Android SDK through the .NET android workload ----------

    private static string? SdkManager()
    {
        string root = Path.Combine(Layout.AndroidSdk, "cmdline-tools");
        if (!Directory.Exists(root))
        {
            return null;
        }

        IEnumerable<string> dirs = Directory.GetDirectories(root)
            .OrderByDescending(d => Path.GetFileName(d) == "latest")
            .ThenByDescending(d => Path.GetFileName(d), StringComparer.Ordinal);
        return dirs.Select(d => Path.Combine(d, "bin", Layout.Script("sdkmanager"))).FirstOrDefault(File.Exists);
    }

    private static Status CheckAndroidDeps()
    {
        string sdk = Layout.AndroidSdk;
        var missing = new List<string>();
        if (!File.Exists(Path.Combine(sdk, "platform-tools", Layout.Exe("adb"))))
        {
            missing.Add("platform-tools");
        }

        if (!HasChild(Path.Combine(sdk, "platforms")))
        {
            missing.Add("platform");
        }

        if (!HasChild(Path.Combine(sdk, "build-tools")))
        {
            missing.Add("build-tools");
        }

        if (SdkManager() == null)
        {
            missing.Add("cmdline-tools");
        }

        if (missing.Count > 0)
        {
            return new Status(State.Missing, "missing: " + string.Join(", ", missing));
        }

        string platforms = string.Join(", ", Directory.GetDirectories(Path.Combine(sdk, "platforms")).Select(Path.GetFileName));
        return new Status(State.Ok, $"{platforms} ({sdk})");
    }

    private static void InstallAndroidDeps()
    {
        ToolSpec spec = manifest?.Tools.First(t => t.Kind == "android-deps") ?? throw new SetupException(ExitCodes.Failed, "no android-deps");
        string tfm = spec.Str("tfm") ?? "net11.0-android";
        string java = JavaHome() ?? throw new SetupException(ExitCodes.Failed, "JDK is not configured in toolchain.json.");
        string probe = Path.Combine(Layout.Cache, "android-deps");
        Directory.CreateDirectory(probe);
        File.WriteAllText(Path.Combine(probe, "Probe.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n" +
            $"    <TargetFramework>{tfm}</TargetFramework>\n    <OutputType>Exe</OutputType>\n" +
            "  </PropertyGroup>\n</Project>\n");
        Directory.CreateDirectory(Layout.AndroidSdk);
        Out.Line("  the android workload installs the SDK packages it was built against");
        Must(Proc.Run(Layout.Dotnet, new[]
        {
            "build", "Probe.csproj", "-t:InstallAndroidDependencies", "-f", tfm, "--nologo",
            "-p:AndroidSdkDirectory=" + Layout.AndroidSdk,
            "-p:JavaSdkDirectory=" + java,
            "-p:AcceptAndroidSDKLicenses=True",
        }, probe), "InstallAndroidDependencies");
    }

    // ---------- extra SDK packages (NDK, CMake) through sdkmanager ----------

    private static Status CheckSdkPackage(ToolSpec t)
    {
        string rel = t.Str("path") ?? throw new SetupException(ExitCodes.Failed, $"toolchain.json: '{t.Id}' has no 'path'.");
        string dir = Layout.UnderSdk(rel);
        return File.Exists(Path.Combine(dir, "source.properties")) || File.Exists(Path.Combine(dir, "package.xml"))
            ? new Status(State.Ok, dir)
            : new Status(State.Missing, "not found in " + dir);
    }

    private static void InstallSdkPackage(ToolSpec t)
    {
        string package = t.Str("package") ?? throw new SetupException(ExitCodes.Failed, $"toolchain.json: '{t.Id}' has no 'package'.");
        string tool = SdkManager() ?? throw new SetupException(ExitCodes.Failed, "sdkmanager not found; install the Android SDK first.");
        // лицензии человек уже принял в начале установки; sdkmanager спрашивает их снова — отвечаем за него
        string yes = string.Concat(Enumerable.Repeat("y" + Environment.NewLine, 32));
        Must(Proc.Run(tool, new[] { "--sdk_root=" + Layout.AndroidSdk, package }, Layout.AndroidSdk, yes), "sdkmanager " + package);
    }

    // ---------- pinned downloads (CMake, Ninja, sokol-shdc) ----------

    /// <summary>The asset of this host: url, sha256, optional exe override.</summary>
    private static JsonObject? Asset(ToolSpec t) => t.Raw["assets"]?[Layout.Host] as JsonObject;

    /// <summary>Full path of the tool's program on this host, or null if the tool has no build for it.</summary>
    public static string? UrlExe(ToolSpec t)
    {
        if (Asset(t) is not { } asset)
        {
            return null;
        }

        string rel = asset["exe"]?.GetValue<string>() ?? t.Str("exe") ?? t.Id;
        string path = Path.Combine(Layout.UnderRoot(t.Str("dir") ?? t.Id), rel.Replace('/', Path.DirectorySeparatorChar));
        return Layout.IsWindows && !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? path + ".exe" : path;
    }

    private static Status CheckUrl(ToolSpec t)
    {
        string? exe = UrlExe(t);
        if (exe == null && t.Raw["optional"]?.GetValue<bool>() == true)
        {
            return new Status(State.Ok, "optional, no build for " + Layout.Host);
        }

        if (exe == null)
        {
            return new Status(State.Manual, $"no build of {t.Title} for {Layout.Host}; install it yourself and put it on PATH");
        }

        return File.Exists(exe) ? new Status(State.Ok, exe) : new Status(State.Missing, "not found: " + exe);
    }

    private static async Task InstallUrl(ToolSpec t)
    {
        JsonObject asset = Asset(t) ?? throw new SetupException(ExitCodes.Failed, $"No build of {t.Title} for {Layout.Host}.");
        string url = asset["url"]?.GetValue<string>() ?? throw new SetupException(ExitCodes.Failed, $"toolchain.json: '{t.Id}' has no url for {Layout.Host}.");
        string sha = asset["sha256"]?.GetValue<string>() ?? throw new SetupException(ExitCodes.Failed, $"toolchain.json: '{t.Id}' has no sha256 for {Layout.Host}.");
        string name = Path.GetFileName(new Uri(url).AbsolutePath);
        // одинаковые имена файлов разных инструментов (ninja-win.zip) не должны путаться в кэше
        string cached = await Net.Download(url, t.Id + "-" + sha[..12] + "-" + name, 0, sha).ConfigureAwait(false);
        string dir = Layout.UnderRoot(t.Str("dir") ?? t.Id);
        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase))
        {
            Net.Extract(cached, dir);
            return;
        }

        string exe = UrlExe(t) ?? throw new SetupException(ExitCodes.Failed, "No program path for " + t.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.Copy(cached, exe, true);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    // ---------- helpers ----------

    private static bool HasChild(string dir) => Directory.Exists(dir) && Directory.EnumerateDirectories(dir).Any();

    private static IEnumerable<string> Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void Must(int code, string what)
    {
        if (code != 0)
        {
            throw new SetupException(ExitCodes.Failed, $"{what} failed with exit code {code}. Run setup again after fixing the cause above.");
        }
    }
}
