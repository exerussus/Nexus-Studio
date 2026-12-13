using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace NexusStudio.Host;

/// <summary>Runs a program to its end with output captured, a time limit and cancellation (the whole process tree is stopped).</summary>
internal static class ProcessRunner
{
    public sealed class Result
    {
        public int Code;
        public string Output = "";
        public byte[] Stdout = Array.Empty<byte>();
        public bool TimedOut, Cancelled, NotStarted;
        public string? StartError;
    }

    public static Result Run(Project project, string program, IEnumerable<string> args, string? cwd, IDictionary<string, string>? env, double timeoutSeconds,
        CancellationToken cancel, bool binaryStdout = false, Action<string>? onLine = null)
    {
        var psi = new ProcessStartInfo(project.FindProgram(program))
        {
            WorkingDirectory = cwd ?? project.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string a in args)
        {
            psi.ArgumentList.Add(a);
        }

        foreach (KeyValuePair<string, string> kv in project.Env)
        {
            psi.Environment[kv.Key] = kv.Value;
        }

        if (project.ToolPaths.Count > 0)
        {
            psi.Environment["PATH"] = string.Join(Path.PathSeparator, project.ToolPaths) + Path.PathSeparator + (Environment.GetEnvironmentVariable("PATH") ?? "");
        }

        if (env != null)
        {
            foreach (KeyValuePair<string, string> kv in env)
            {
                psi.Environment[kv.Key] = kv.Value;
            }
        }

        var r = new Result();
        var text = new StringBuilder();
        var stdout = new MemoryStream();
        Process p;
        try
        {
            p = Process.Start(psi)!;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            r.NotStarted = true;
            r.StartError = program + ": " + e.Message;
            r.Code = -1;
            return r;
        }

        using (p)
        {
            Thread outThread = new(() =>
            {
                if (binaryStdout)
                {
                    p.StandardOutput.BaseStream.CopyTo(stdout);
                    return;
                }

                string? line;
                while ((line = p.StandardOutput.ReadLine()) != null)
                {
                    lock (text)
                    {
                        text.Append(line).Append('\n');
                    }

                    onLine?.Invoke(line);
                }
            }) { IsBackground = true };
            Thread errThread = new(() =>
            {
                string? line;
                while ((line = p.StandardError.ReadLine()) != null)
                {
                    lock (text)
                    {
                        text.Append(line).Append('\n');
                    }
                }
            }) { IsBackground = true };
            outThread.Start();
            errThread.Start();
            var watch = Stopwatch.StartNew();
            while (!p.WaitForExit(100))
            {
                if (cancel.IsCancellationRequested || (timeoutSeconds > 0 && watch.Elapsed.TotalSeconds > timeoutSeconds))
                {
                    r.Cancelled = cancel.IsCancellationRequested;
                    r.TimedOut = !r.Cancelled;
                    try
                    {
                        p.Kill(entireProcessTree: true);
                    }
                    catch (InvalidOperationException)
                    {
                    }

                    p.WaitForExit(5000);
                    break;
                }
            }

            outThread.Join(2000);
            errThread.Join(2000);
            r.Code = p.HasExited ? p.ExitCode : -1;
        }

        lock (text)
        {
            r.Output = text.ToString();
        }

        r.Stdout = stdout.ToArray();
        return r;
    }

    /// <summary>Starts a program and leaves it running (a game, the host itself).</summary>
    public static Process? StartDetached(Project project, string program, IEnumerable<string> args, string? cwd, IDictionary<string, string>? env)
    {
        var psi = new ProcessStartInfo(project.FindProgram(program))
        {
            WorkingDirectory = cwd ?? project.Root,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string a in args)
        {
            psi.ArgumentList.Add(a);
        }

        foreach (KeyValuePair<string, string> kv in project.Env)
        {
            psi.Environment[kv.Key] = kv.Value;
        }

        if (env != null)
        {
            foreach (KeyValuePair<string, string> kv in env)
            {
                psi.Environment[kv.Key] = kv.Value;
            }
        }

        try
        {
            return Process.Start(psi);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }
}
