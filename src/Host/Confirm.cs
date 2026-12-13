using System;
using System.Runtime.InteropServices;

namespace NexusStudio.Host;

/// <summary>
/// Asks the human at the machine to allow a dangerous call (a command marked Confirm), whoever sent it. Windows: a
/// message box on top; elsewhere there is no one to ask unless NEXUS_CONFIRM=yes allows everything (CI by choice).
/// </summary>
internal static partial class Confirm
{
    public static bool Ask(string title, string text)
    {
        if (Environment.GetEnvironmentVariable("NEXUS_CONFIRM") == "yes")
        {
            return true;
        }

        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        const uint YesNo = 0x4, Question = 0x20, TopMost = 0x40000, SetForeground = 0x10000, SystemModal = 0x1000;
        return MessageBoxW(IntPtr.Zero, text, "Nexus — " + title, YesNo | Question | TopMost | SetForeground | SystemModal) == 6;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(IntPtr hwnd, string text, string caption, uint type);
}
