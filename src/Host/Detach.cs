using System;
using System.Runtime.InteropServices;
using System.Text;

namespace NexusStudio.Host;

/// <summary>
/// Windows: starts a process outside the caller's job object (CREATE_BREAKAWAY_FROM_JOB), so a task runner that
/// waits for every process of its job (or stops them all) does not wait for, or stop, the host it started.
/// </summary>
internal static partial class Detach
{
    private const uint CreateBreakawayFromJob = 0x01000000, CreateNoWindow = 0x08000000, CreateNewProcessGroup = 0x200;

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int cb;
        public IntPtr lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcess(string? app, char[] commandLine, IntPtr processAttributes, IntPtr threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, IntPtr environment, string? currentDirectory, ref StartupInfo startup, out ProcessInformation info);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    /// <summary>The process id, or 0 when Windows refused (the job does not allow breaking away): the caller starts it the usual way.</summary>
    public static int Start(string exe, string[] args, string cwd)
    {
        if (!OperatingSystem.IsWindows())
        {
            return 0;
        }

        var line = new StringBuilder(Quote(exe));
        foreach (string a in args)
        {
            line.Append(' ').Append(Quote(a));
        }

        line.Append('\0');
        var si = new StartupInfo { cb = Marshal.SizeOf<StartupInfo>() };
        if (!CreateProcess(null, line.ToString().ToCharArray(), IntPtr.Zero, IntPtr.Zero, false, CreateBreakawayFromJob | CreateNoWindow | CreateNewProcessGroup, IntPtr.Zero, cwd, ref si, out ProcessInformation pi))
        {
            return 0;
        }

        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        return pi.dwProcessId;
    }

    /// <summary>Windows command-line quoting (CommandLineToArgvW rules).</summary>
    private static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
        {
            return a;
        }

        var b = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in a)
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }

            b.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
            slashes = 0;
            b.Append(c);
        }

        b.Append('\\', slashes * 2).Append('"');
        return b.ToString();
    }
}
