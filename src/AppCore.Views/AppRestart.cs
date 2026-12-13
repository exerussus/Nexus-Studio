using System.Threading;

namespace NexusStudio.AppCore.Views;

public enum RestartReason : byte
{
    /// <summary>The user asked (a "restart" button, a changed setting).</summary>
    User = 0,
    /// <summary>After a failure (the critical screen's "reboot").</summary>
    Critical = 1,
    /// <summary>New content or a new version arrived.</summary>
    Update = 2,
    /// <summary>The server asked (a session ended elsewhere, maintenance).</summary>
    Server = 3,
    Custom = 4,
}

/// <summary>A restart that happened: why, and how many there were since the process started.</summary>
public readonly struct RestartInfo
{
    public readonly RestartReason Reason;
    public readonly int Count;
    public readonly string? Message;

    public RestartInfo(RestartReason reason, int count, string? message)
    {
        Reason = reason;
        Count = count;
        Message = message;
    }
}

/// <summary>
/// Restarting an app in the same process: back to the very beginning (boot, login) without starting a new process.
/// Anyone may <see cref="Request"/> it, from any thread; requests before it happens merge (the first reason wins).
/// The app takes it at the top of an update (<see cref="TryTake"/>), tears down everything it built, in reverse
/// order (its systems, the views, the tree, the surface; <c>AppFrame.ResetTimers</c>), and builds again. Only
/// <see cref="AppCarryOver{T}"/> and <see cref="Last"/> survive. A teardown that forgets something shows in a leak
/// check: event readers (<c>EventReaders.Total</c>), textures and surfaces come back to the counts of a fresh start.
/// </summary>
public static class AppRestart
{
    private static int requested;
    private static RestartReason reason;
    private static string? message;
    private static int count;

    /// <summary>A restart is waiting to be taken.</summary>
    public static bool IsRequested => Volatile.Read(ref requested) != 0;

    /// <summary>The last restart taken; Count 0 = none since the process started.</summary>
    public static RestartInfo Last { get; private set; }

    /// <summary>The waker of the app loop (set by the app: <c>AppFrame.WakeFromAnyThread</c>), so a request from another thread is seen at once.</summary>
    public static System.Action? Wake;

    public static void Request(RestartReason why, string? text = null)
    {
        if (Interlocked.CompareExchange(ref requested, 1, 0) == 0)
        {
            reason = why;
            message = text;
        }

        Wake?.Invoke();
    }

    /// <summary>Takes a waiting request; the app restarts when this returns true.</summary>
    public static bool TryTake(out RestartInfo info)
    {
        if (Volatile.Read(ref requested) == 0)
        {
            info = default;
            return false;
        }

        info = new RestartInfo(reason, ++count, message);
        Last = info;
        message = null;
        Volatile.Write(ref requested, 0);
        return true;
    }
}

/// <summary>
/// One value of the app's choosing carried over a restart (a server address, the login to fill in again): set before
/// the teardown, taken after; it is gone once taken or after the next restart.
/// </summary>
public static class AppCarryOver<T> where T : unmanaged
{
    private static T value;
    private static int setAt = -1;

    public static void Set(in T v)
    {
        value = v;
        setAt = AppRestart.Last.Count;
    }

    /// <summary>The value set before the last restart; false when there is none (or it was taken).</summary>
    public static bool TryTake(out T v)
    {
        v = value;
        bool ok = setAt >= 0 && setAt == AppRestart.Last.Count - 1;
        setAt = -1;
        value = default;
        return ok;
    }
}
