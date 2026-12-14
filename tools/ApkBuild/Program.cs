using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace NexusStudio.ApkBuild;

/// <summary>
/// Builds a signed APK from a manifest, Java sources, native libraries and assets with the
/// Android SDK tools directly (javac, d8, aapt2, zipalign, apksigner) — no Gradle.
///
/// nexus-apk --manifest AndroidManifest.xml --java DIR [--java DIR] --lib FILE[=NAME.so] [--lib ...]
///           [--asset FILE=PATH/IN/APK] [--assets LIST.txt] --out app.apk [--min-sdk 24] [--target-sdk 36]
///           [--version-code 1] [--version-name 0.1] [--abi arm64-v8a]
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (ApkException e)
        {
            Console.Error.WriteLine("nexus-apk: " + e.Message);
            return 1;
        }
    }

    private static void AddAsset(List<(string File, string Path)> assets, string a)
    {
        int eq = a.LastIndexOf('=');
        if (eq <= 0)
        {
            throw new ApkException("--asset takes FILE=PATH/IN/APK");
        }

        assets.Add((a[..eq], a[(eq + 1)..].Replace('\\', '/')));
    }

    private static int Run(string[] args)
    {
        var java = new List<string>();
        var libs = new List<string>();
        var assets = new List<(string File, string Path)>();
        string? manifest = null, output = null;
        int minSdk = 24, targetSdk = 36, versionCode = 1;
        string versionName = "0.1", abi = "arm64-v8a";
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ApkException($"{args[i]} needs a value");
            switch (args[i])
            {
                case "--manifest": manifest = Next(); break;
                case "--java": java.Add(Next()); break;
                case "--lib": libs.Add(Next()); break;
                case "--asset":
                    AddAsset(assets, Next());
                    break;
                case "--assets":
                    // a list file, one FILE=PATH/IN/APK per line: an app with many files does not fit a command line
                    // (cmd.exe stops at 8191 characters)
                    foreach (string line in File.ReadAllLines(Next()))
                    {
                        if (line.Trim().Length > 0)
                        {
                            AddAsset(assets, line.Trim());
                        }
                    }

                    break;
                case "--out": output = Next(); break;
                case "--min-sdk": minSdk = int.Parse(Next()); break;
                case "--target-sdk": targetSdk = int.Parse(Next()); break;
                case "--version-code": versionCode = int.Parse(Next()); break;
                case "--version-name": versionName = Next(); break;
                case "--abi": abi = Next(); break;
                default: throw new ApkException("unknown argument " + args[i]);
            }
        }

        if (manifest == null || output == null)
        {
            throw new ApkException("--manifest and --out are required");
        }

        var sw = Stopwatch.StartNew();
        var env = Toolchain.Load();
        string sdk = env.Sdk;
        string buildTools = Newest(Path.Combine(sdk, "build-tools"), d => File.Exists(Path.Combine(d, Exe("aapt2"))))
            ?? throw new ApkException("no build-tools in the Android SDK; run setup with the Android platform");
        string platform = Newest(Path.Combine(sdk, "platforms"), d => File.Exists(Path.Combine(d, "android.jar")))
            ?? throw new ApkException("no platforms in the Android SDK; run setup with the Android platform");
        string androidJar = Path.Combine(platform, "android.jar");

        output = Path.GetFullPath(output);
        string work = Path.Combine(Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output) + ".build");
        if (Directory.Exists(work))
        {
            Directory.Delete(work, true);
        }

        Directory.CreateDirectory(work);

        // 1. Java -> class files
        string classes = Path.Combine(work, "classes");
        Directory.CreateDirectory(classes);
        string[] sources = java.SelectMany(d => Directory.GetFiles(d, "*.java", SearchOption.AllDirectories)).ToArray();
        if (sources.Length > 0)
        {
            string list = Path.Combine(work, "sources.txt");
            File.WriteAllLines(list, sources.Select(s => "\"" + s.Replace('\\', '/') + "\""));
            Tool(env, Path.Combine(env.Java, "bin", Exe("javac")), "-encoding", "UTF-8", "--release", "11", "-nowarn", "-Xlint:none",
                "-classpath", androidJar, "-d", classes, "@" + list);

            // 2. class files -> classes.dex
            string jar = Path.Combine(work, "classes.jar");
            ZipFile.CreateFromDirectory(classes, jar);
            string dex = Path.Combine(work, "dex");
            Directory.CreateDirectory(dex);
            Tool(env, Path.Combine(buildTools, Bat("d8")), "--release", "--min-api", minSdk.ToString(), "--lib", androidJar, "--output", dex, jar);
        }

        // 3. manifest -> base APK
        string unaligned = Path.Combine(work, "unaligned.apk");
        Tool(env, Path.Combine(buildTools, Exe("aapt2")), "link", "-o", unaligned, "-I", androidJar, "--manifest", manifest,
            "--min-sdk-version", minSdk.ToString(), "--target-sdk-version", targetSdk.ToString(),
            "--version-code", versionCode.ToString(), "--version-name", versionName);

        // 4. code, native libraries, assets
        using (ZipArchive z = ZipFile.Open(unaligned, ZipArchiveMode.Update))
        {
            string dexFile = Path.Combine(work, "dex", "classes.dex");
            if (File.Exists(dexFile))
            {
                z.CreateEntryFromFile(dexFile, "classes.dex", CompressionLevel.SmallestSize);
            }

            foreach (string lib in libs)
            {
                // FILE or FILE=NAME.so: the app's library is published as lib<name>.so and goes in as libmain.so
                int eq = lib.LastIndexOf('=');
                bool renamed = eq > 0 && lib.EndsWith(".so", StringComparison.Ordinal) && lib.IndexOfAny(['/', '\\'], eq) < 0;
                string file = renamed ? lib[..eq] : lib, name = renamed ? lib[(eq + 1)..] : Path.GetFileName(lib);
                z.CreateEntryFromFile(file, $"lib/{abi}/{name}", CompressionLevel.SmallestSize);
            }

            foreach ((string file, string path) in assets)
            {
                z.CreateEntryFromFile(file, "assets/" + path.TrimStart('/'), CompressionLevel.SmallestSize);
            }
        }

        // 5. align, 6. sign with the local debug key
        string aligned = Path.Combine(work, "aligned.apk");
        Tool(env, Path.Combine(buildTools, Exe("zipalign")), "-P", "16", "-f", "4", unaligned, aligned);
        string keystore = DebugKeystore(env);
        Tool(env, Path.Combine(buildTools, Bat("apksigner")), "sign", "--ks", keystore, "--ks-pass", "pass:android",
            "--key-pass", "pass:android", "--ks-key-alias", "androiddebugkey", "--out", output, aligned);

        Report(output, sw.Elapsed.TotalSeconds);
        return 0;
    }

    private static void Report(string apk, double seconds)
    {
        long size = new FileInfo(apk).Length;
        Console.WriteLine($"apk: {apk}");
        Console.WriteLine($"apk.bytes={size} ({size / 1048576.0:F2} MB), built in {seconds:F1} s");
        using ZipArchive z = ZipFile.OpenRead(apk);
        foreach (var g in z.Entries.GroupBy(e => Group(e.FullName)).OrderByDescending(g => g.Sum(e => e.CompressedLength)))
        {
            Console.WriteLine($"  {g.Key,-28} {g.Sum(e => e.CompressedLength) / 1024.0,9:F1} KB packed  {g.Sum(e => e.Length) / 1024.0,9:F1} KB unpacked");
        }
    }

    private static string Group(string name) =>
        name.StartsWith("lib/", StringComparison.Ordinal) ? name : name.StartsWith("assets/", StringComparison.Ordinal) ? "assets/" :
        name.StartsWith("META-INF/", StringComparison.Ordinal) ? "META-INF/ (signature)" : name;

    private static string DebugKeystore(Toolchain env)
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexusStudio");
        string ks = Path.Combine(dir, "debug.keystore");
        if (!File.Exists(ks))
        {
            Directory.CreateDirectory(dir);
            Tool(env, Path.Combine(env.Java, "bin", Exe("keytool")), "-genkeypair", "-keystore", ks, "-storepass", "android",
                "-keypass", "android", "-alias", "androiddebugkey", "-keyalg", "RSA", "-keysize", "2048", "-validity", "10000",
                "-dname", "CN=Android Debug,O=Android,C=US");
        }

        return ks;
    }

    private static void Tool(Toolchain env, string file, params string[] args)
    {
        if (!File.Exists(file))
        {
            throw new ApkException("not found: " + file);
        }

        var psi = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (string a in args)
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["JAVA_HOME"] = env.Java;
        psi.Environment["PATH"] = Path.Combine(env.Java, "bin") + Path.PathSeparator + (Environment.GetEnvironmentVariable("PATH") ?? "");
        using Process p = Process.Start(psi) ?? throw new ApkException("cannot start " + file);
        p.WaitForExit();
        if (p.ExitCode != 0)
        {
            throw new ApkException($"{Path.GetFileName(file)} failed with exit code {p.ExitCode}");
        }
    }

    private static string? Newest(string root, Func<string, bool> ok) =>
        !Directory.Exists(root) ? null : Directory.GetDirectories(root).Where(ok)
            .OrderByDescending(d => Version.TryParse(new string(Path.GetFileName(d).Where(c => char.IsDigit(c) || c == '.').ToArray()).Trim('.'), out Version? v) ? v : new Version(0, 0))
            .FirstOrDefault();

    private static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    private static string Bat(string name) => OperatingSystem.IsWindows() ? name + ".bat" : name;
}

/// <summary>Android SDK and JDK: from the environment, else from .nexus/toolchain.env.json of the repository.</summary>
internal sealed record Toolchain(string Sdk, string Java)
{
    public static Toolchain Load()
    {
        string? sdk = Environment.GetEnvironmentVariable("ANDROID_HOME");
        string? java = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (sdk == null || java == null)
        {
            for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir != null; dir = dir.Parent)
            {
                string f = Path.Combine(dir.FullName, ".nexus", "toolchain.env.json");
                if (!File.Exists(f))
                {
                    continue;
                }

                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(f));
                JsonElement e = doc.RootElement.GetProperty("env");
                sdk ??= e.TryGetProperty("ANDROID_HOME", out JsonElement s) ? s.GetString() : null;
                java ??= e.TryGetProperty("JAVA_HOME", out JsonElement j) ? j.GetString() : null;
                break;
            }
        }

        return new Toolchain(
            sdk ?? throw new ApkException("Android SDK not found: run setup with the Android platform"),
            java ?? throw new ApkException("JDK not found: run setup with the Android platform"));
    }
}

internal sealed class ApkException(string message) : Exception(message);
