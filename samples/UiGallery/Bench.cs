using System;
using System.Globalization;
using NexusStudio.AppCore;
using NexusStudio.AppCore.Native;

namespace NexusStudio.UiGallery;

/// <summary>
/// Scripted measurement in preview mode (--bench in preview.rsp): after 3 s of warm-up, three 10-second phases —
/// fps60 (continuous at the display rate), ondemand1 (one frame per second, as a timer would ask) and idle (on demand,
/// nothing changes). Each phase logs one line "NXBENCH ...": frames per second, the UI stages and submit per frame,
/// process CPU and bytes allocated. The stats overlay stays off so it does not wake the loop.
/// </summary>
internal static class Bench
{
    private const double Warmup = 3, PhaseSeconds = 10;
    private static readonly string[] Phases = { "fps60", "ondemand1", "idle" };

    private static int phase = -1;
    private static double phaseStart, nextTick, cpu0;
    private static long frames, alloc0;
    private static double styleUs, layoutUs, buildUs, submitUs;
    private static bool counting;

    public static void Update(double now)
    {
        if (phase >= Phases.Length)
        {
            return;
        }

        if (phase < 0)
        {
            if (now < Warmup)
            {
                AppFrame.WakeAt(Warmup);
                return;
            }

            Begin(0, now);
        }

        if (now - phaseStart >= PhaseSeconds)
        {
            End(now);
            if (phase + 1 >= Phases.Length)
            {
                phase = Phases.Length;
                AppFrame.Policy.Mode = FrameMode.OnDemand;
                NxUtil.Log("NXBENCH done");
                return;
            }

            Begin(phase + 1, now);
        }

        while (Phases[phase] == "ondemand1" && now >= nextTick - 0.002)
        {
            nextTick += 1; // a timer frame each second (AppFrame.WakeAt draws one)
        }

        double end = phaseStart + PhaseSeconds;
        AppFrame.WakeAt(Phases[phase] == "ondemand1" ? Math.Min(nextTick, end) : end);
    }

    /// <summary>Called at the start of a frame: the stage timings of the previous frame are complete by then.</summary>
    public static void Frame()
    {
        if (phase < 0 || phase >= Phases.Length)
        {
            return;
        }

        if (counting)
        {
            ref readonly FrameStats s = ref AppFrame.Stats;
            styleUs += s.StyleUs;
            layoutUs += s.LayoutUs;
            buildUs += s.BuildUs;
            submitUs += s.SubmitUs;
        }

        counting = true;
        frames++;
    }

    private static void Begin(int p, double now)
    {
        phase = p;
        AppFrame.Policy.Mode = Phases[p] == "fps60" ? FrameMode.Continuous : FrameMode.OnDemand;
        phaseStart = now;
        nextTick = now + 1;
        frames = 0;
        counting = false;
        styleUs = layoutUs = buildUs = submitUs = 0;
        cpu0 = Environment.CpuUsage.TotalTime.TotalMilliseconds;
        alloc0 = GC.GetAllocatedBytesForCurrentThread();
        AppFrame.Request();
    }

    private static void End(double now)
    {
        // counters first: formatting the line rents pooled buffers, which allocates the first time
        long alloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
        double cpuMs = Environment.CpuUsage.TotalTime.TotalMilliseconds - cpu0;
        double seconds = now - phaseStart;
        double n = Math.Max(1, frames - 1);
        NxUtil.Log(string.Create(CultureInfo.InvariantCulture,
            $"NXBENCH phase={Phases[phase]} seconds={seconds:0.###} render_fps={frames / seconds:0.###} style_us={styleUs / n:0.#} " +
            $"layout_us={layoutUs / n:0.#} draw_us={buildUs / n:0.#} submit_us={submitUs / n:0.#} cpu_pct={cpuMs / 10.0 / seconds:0.###} " +
            $"alloc_bytes={alloc}"));
    }
}
