using System;

namespace NexusStudio.AppCore;

/// <summary>
/// Steps of a fixed length over a loop that wakes at its own pace (Unity's FixedUpdate): game logic, simulation, a
/// network client. <see cref="Advance"/> says how many steps are due by now; an app that fell far behind (a long
/// frame, a debugger) catches up by at most <see cref="MaxCatchUp"/> steps, and the rest is dropped rather than
/// played in a burst. No allocations; pure arithmetic, so every case is testable.
/// </summary>
public struct FixedStep
{
    /// <summary>Length of a step, seconds.</summary>
    public readonly double Step;
    /// <summary>Most steps one <see cref="Advance"/> gives.</summary>
    public readonly int MaxCatchUp;
    /// <summary>Steps given since the start.</summary>
    public long Steps;
    /// <summary>Steps dropped because the app was too far behind.</summary>
    public long Dropped;

    private double next;
    private bool started;

    public FixedStep(double hz, int maxCatchUp = 4)
    {
        if (!(hz > 0) || double.IsInfinity(hz))
        {
            throw new ArgumentOutOfRangeException(nameof(hz), "a positive rate is needed");
        }

        Step = 1.0 / hz;
        MaxCatchUp = Math.Max(1, maxCatchUp);
        Steps = Dropped = 0;
        next = 0;
        started = false;
    }

    /// <summary>The time of the next step (+∞ before the first <see cref="Advance"/>): wake the loop then.</summary>
    public readonly double Next => started ? next : double.PositiveInfinity;

    public readonly bool IsSet => Step > 0;

    /// <summary>Starts over: the next <see cref="Advance"/> gives one step at once (after a pause or the background, time away is not played out).</summary>
    public void Reset() => started = false;

    /// <summary>Steps due by <paramref name="now"/> (seconds); the first call gives one step at once.</summary>
    public int Advance(double now)
    {
        if (!started)
        {
            started = true;
            next = now;
        }

        int n = 0;
        while (n < MaxCatchUp && now >= next - FramePlanner.Slack)
        {
            n++;
            next += Step;
        }

        if (now >= next - FramePlanner.Slack)
        {
            // still behind: drop the backlog, the next step is one step from now
            Dropped += (long)Math.Floor((now - next + FramePlanner.Slack) / Step) + 1;
            next = now + Step;
        }

        Steps += n;
        return n;
    }
}
