using System;

namespace NexusStudio.AppCore;

/// <summary>When frames are drawn.</summary>
public enum FrameMode : byte
{
    /// <summary>Only when something changed: UI, a request, a running animation, a timer. Sleeps otherwise.</summary>
    OnDemand = 0,
    /// <summary>Every iteration, paced by vsync and <see cref="FramePolicy.MaxFps"/>: games.</summary>
    Continuous = 1,
    /// <summary>Continuously at <see cref="FramePolicy.LimitedFps"/>.</summary>
    Limited = 2,
    /// <summary>Only when the app calls <see cref="AppFrame.Request"/> (and when the window needs it).</summary>
    Manual = 3,
}

/// <summary>What the app does while it is in the background.</summary>
public enum BackgroundMode : byte
{
    /// <summary>Sleeps until it comes back: no updates, no frames.</summary>
    Sleep = 0,
    /// <summary>Calls OnUpdate at <see cref="FramePolicy.BackgroundHz"/>, draws nothing. On Android needs RunWhilePaused.</summary>
    Tick = 1,
}

/// <summary>Why a frame was drawn (several can be set).</summary>
[Flags]
public enum FrameReason : ushort
{
    None = 0,
    First = 1 << 0,
    Continuous = 1 << 1,
    Ui = 1 << 2,
    Request = 1 << 3,
    Animation = 1 << 4,
    Timer = 1 << 5,
    Resize = 1 << 6,
    Exposed = 1 << 7,
    Resume = 1 << 8,
}

/// <summary>The frame and lifecycle policy; change it at any time through <see cref="AppFrame.Policy"/>.</summary>
public struct FramePolicy
{
    public FrameMode Mode;
    /// <summary>Rate of <see cref="FrameMode.Limited"/>.</summary>
    public float LimitedFps;
    /// <summary>Upper bound for every mode; 0 = only vsync.</summary>
    public float MaxFps;
    public BackgroundMode Background;
    public float BackgroundHz;
    public bool Vsync;

    public static FramePolicy Default => new()
    {
        Mode = FrameMode.OnDemand,
        LimitedFps = 30,
        MaxFps = 0,
        Background = BackgroundMode.Sleep,
        BackgroundHz = 1,
        Vsync = true,
    };

    /// <summary>Reasons that always draw, whatever the mode: the window content was lost or changed size.</summary>
    public const FrameReason Mandatory = FrameReason.First | FrameReason.Resize | FrameReason.Exposed | FrameReason.Resume;

    /// <summary>Minimum time between frames for the current mode, seconds (0 = none).</summary>
    public readonly double FrameInterval
    {
        get
        {
            float fps = Mode == FrameMode.Limited ? LimitedFps : MaxFps;
            if (Mode == FrameMode.Limited && MaxFps > 0)
            {
                fps = Math.Min(fps, MaxFps);
            }

            return fps > 0 ? 1.0 / fps : 0;
        }
    }
}

/// <summary>
/// Pure decisions of the loop: how long to sleep and whether to draw. Kept apart from the native calls so
/// every case is testable.
/// </summary>
public static class FramePlanner
{
    /// <summary>
    /// How early a timer or a paced frame may fire, seconds. System waits wake a little early (timer
    /// granularity); without slack the loop would spin on 1 ms waits until the exact moment.
    /// </summary>
    public const double Slack = 0.002;

    /// <summary>Milliseconds to wait for events (-1 = until one comes, 0 = do not sleep).</summary>
    public static int Timeout(in FramePolicy p, bool suspended, FrameReason pending, bool uiChanged, double now, double animateUntil, double wakeAt,
        double lastFrame) => Timeout(p, suspended, pending, uiChanged, now, animateUntil, wakeAt, double.PositiveInfinity, lastFrame);

    /// <summary>
    /// Milliseconds to wait for events (-1 = until one comes, 0 = do not sleep). <paramref name="wakeAt"/> is a timer
    /// that draws (<see cref="AppFrame.WakeAt"/>), <paramref name="tickAt"/> one that only updates (<see cref="AppFrame.TickAt"/>):
    /// both end the wait, only the first is a reason to draw (<see cref="Decide"/> is not given the tick).
    /// </summary>
    public static int Timeout(in FramePolicy p, bool suspended, FrameReason pending, bool uiChanged, double now, double animateUntil, double wakeAt,
        double tickAt, double lastFrame)
    {
        double due;
        if (suspended)
        {
            // in the background the app's ticks do not wake it: it sleeps, or updates at BackgroundHz (BackgroundMode.Tick)
            due = p.Background == BackgroundMode.Tick && p.BackgroundHz > 0 ? now + 1.0 / p.BackgroundHz : double.PositiveInfinity;
            return ToMs(Math.Min(due, wakeAt), now);
        }

        wakeAt = Math.Min(wakeAt, tickAt);

        double next = lastFrame + p.FrameInterval;
        bool wantFrame = p.Mode switch
        {
            FrameMode.Continuous or FrameMode.Limited => true,
            FrameMode.Manual => (pending & (FrameReason.Request | FramePolicy.Mandatory)) != 0,
            _ => pending != 0 || uiChanged || now < animateUntil,
        };

        due = wantFrame ? Math.Max(now, (pending & FramePolicy.Mandatory) != 0 ? now : next) : double.PositiveInfinity;
        return ToMs(Math.Min(due, wakeAt), now);
    }

    /// <summary>Reasons to draw now; None means skip this iteration (nothing changed, or the rate cap says wait).</summary>
    public static FrameReason Decide(in FramePolicy p, FrameReason pending, bool uiChanged, double now, double animateUntil, double wakeAt, double lastFrame)
    {
        FrameReason r = pending;
        if (now >= wakeAt - Slack)
        {
            r |= FrameReason.Timer;
        }

        switch (p.Mode)
        {
            case FrameMode.Continuous:
            case FrameMode.Limited:
                r |= FrameReason.Continuous;
                break;
            case FrameMode.Manual:
                r &= FrameReason.Request | FramePolicy.Mandatory;
                break;
        }

        if (p.Mode != FrameMode.Manual)
        {
            if (uiChanged)
            {
                r |= FrameReason.Ui;
            }

            if (now < animateUntil)
            {
                r |= FrameReason.Animation;
            }
        }

        if (r == FrameReason.None)
        {
            return FrameReason.None;
        }

        // the rate cap holds everything back except what the window needs right now
        if ((r & FramePolicy.Mandatory) == 0 && now < lastFrame + p.FrameInterval - Slack)
        {
            return FrameReason.None;
        }

        return r;
    }

    private static int ToMs(double due, double now)
    {
        if (double.IsPositiveInfinity(due))
        {
            return -1;
        }

        if (due - now <= Slack)
        {
            return 0;
        }

        double ms = Math.Ceiling((due - now) * 1000.0);
        return ms > int.MaxValue ? int.MaxValue : (int)ms;
    }
}
