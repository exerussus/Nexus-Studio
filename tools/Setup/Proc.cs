using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace NexusStudio.Setup;

/// <summary>Runs child programs without a shell, with the toolchain environment.</summary>
internal static class Proc
{
    public static Dictionary<string, string> ToolEnv()
    {
        var env = new Dictionary<string, string>
        {
            ["DOTNET_ROOT"] = Layout.DotnetRoot,
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1",
            ["DOTNET_MULTILEVEL_LOOKUP"] = "0",
        };
        var path = new List<string> { Layout.DotnetRoot };
        if (Steps.JavaHome() is { } java && Directory.Exists(java))
        {
            env["JAVA_HOME"] = java;
            path.Add(Path.Combine(java, "bin"));
        }

        if (Directory.Exists(Layout.AndroidSdk))
        {
            env["ANDROID_HOME"] = Layout.AndroidSdk;
            env["ANDROID_SDK_ROOT"] = Layout.AndroidSdk;
        }

        path.Add(Environment.GetEnvironmentVariable("PATH") ?? "");
        env["PATH"] = string.Join(Path.PathSeparator, path);
        return env;
    }

    /// <summary>Output goes straight to the console. Optional text is fed to stdin.</summary>
    public static int Run(string file, IEnumerable<string> args, string? cwd = null, string? stdin = null)
    {
        ProcessStartInfo psi = Start(file, args, cwd);
        psi.RedirectStandardInput = stdin != null;
        using Process p = Process.Start(psi) ?? throw new SetupException(ExitCodes.Failed, $"Cannot start {file}.");
        if (stdin != null)
        {
            try
            {
                p.StandardInput.Write(stdin);
                p.StandardInput.Close();
            }
            catch (IOException)
            {
                // программа не читает stdin — это нормально
            }
        }

        p.WaitForExit();
        return p.ExitCode;
    }

    public static (int Code, string Output) Capture(string file, IEnumerable<string> args, string? cwd = null)
    {
        ProcessStartInfo psi = Start(file, args, cwd);
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        var sb = new StringBuilder();
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) { lock (sb) { sb.AppendLine(e.Data); } } };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) { lock (sb) { sb.AppendLine(e.Data); } } };
        try
        {
            p.Start();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (-1, "");
        }

        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        p.WaitForExit();
        return (p.ExitCode, sb.ToString());
    }

    private static ProcessStartInfo Start(string file, IEnumerable<string> args, string? cwd)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = cwd ?? Layout.Repo ?? Environment.CurrentDirectory };
        foreach (string a in args)
        {
            psi.ArgumentList.Add(a);
        }

        foreach (KeyValuePair<string, string> kv in ToolEnv())
        {
            psi.Environment[kv.Key] = kv.Value;
        }

        return psi;
    }
}
