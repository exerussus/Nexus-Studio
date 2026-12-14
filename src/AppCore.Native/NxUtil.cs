using System;
using System.Text;

namespace NexusStudio.AppCore.Native;

/// <summary>Helpers for strings crossing the boundary. They allocate: use outside the frame loop.</summary>
public static unsafe class NxUtil
{
    /// <summary>Zero-terminated UTF-8.</summary>
    public static byte[] Utf8(string s)
    {
        byte[] b = new byte[Encoding.UTF8.GetByteCount(s) + 1];
        Encoding.UTF8.GetBytes(s, b);
        return b;
    }

    /// <summary>
    /// Running on Android. <see cref="OperatingSystem.IsAndroid"/> is false in a NativeAOT build for linux-bionic, so the
    /// runtime identifier the app was built for decides.
    /// </summary>
    public static bool IsAndroid { get; } = OperatingSystem.IsAndroid()
        || System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier.StartsWith("linux-bionic", StringComparison.Ordinal)
        || System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier.StartsWith("android", StringComparison.Ordinal);

    /// <summary>Also gets every line logged (dev tools: the game bridge keeps the last ones). Main thread.</summary>
    public static Action<string>? Listener;

    public static void Log(string message)
    {
        Listener?.Invoke(message);
        fixed (byte* p = Utf8(message))
        {
            Nx.Log(p);
        }
    }

    /// <summary>A file shipped with the app (next to the executable or an APK asset); null when missing.</summary>
    public static byte[]? LoadFile(string path)
    {
        nuint size = 0;
        void* data;
        fixed (byte* p = Utf8(path))
        {
            data = Nx.LoadFile(p, &size);
        }

        if (data == null)
        {
            return null;
        }

        byte[] result = new ReadOnlySpan<byte>(data, checked((int)size)).ToArray();
        Nx.Free(data);
        return result;
    }

    /// <summary>
    /// The folder the app may write its own data to (settings, saves), with a trailing separator: %APPDATA%\org\app\
    /// on Windows, the app's internal files folder on Android. Null when the platform gives none. Needs nx_init.
    /// </summary>
    public static string? DataDir(string org, string app)
    {
        byte* buffer = stackalloc byte[1024];
        int n;
        fixed (byte* o = Utf8(org))
        fixed (byte* a = Utf8(app))
        {
            n = Nx.DataDir(o, a, buffer, 1024);
        }

        return n > 0 ? System.Text.Encoding.UTF8.GetString(buffer, n) : null;
    }

    /// <summary>Decodes the zero-terminated UTF-8 of an event into chars; no allocation.</summary>
    public static int EventText(ref NxEvent e, Span<char> dst)
    {
        fixed (byte* t = e.Text)
        {
            var bytes = new ReadOnlySpan<byte>(t, 32);
            int len = bytes.IndexOf((byte)0);
            if (len < 0)
            {
                len = 32;
            }

            return Encoding.UTF8.GetChars(bytes[..len], dst);
        }
    }
}
