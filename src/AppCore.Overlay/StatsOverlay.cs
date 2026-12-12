using System;
using System.Globalization;
using NexusStudio.AppCore.Ui;

namespace NexusStudio.AppCore.Overlay;

/// <summary>
/// A panel in the corner with what the loop is doing: mode, frames and wake-ups per second, time asleep, CPU,
/// allocations, stage timings and why the last frame was drawn. Text is formatted into a char buffer: drawing
/// it allocates nothing. In passive mode it changes nothing about when frames are drawn; <see cref="Live"/>
/// wakes the loop once a second so the numbers stay fresh on a screen that is otherwise asleep.
/// </summary>
public static class StatsOverlay
{
    private static readonly char[] Line = new char[160];
    private static int len;

    public static bool Enabled;
    /// <summary>Redraw once a second to refresh the numbers (costs one frame per second).</summary>
    public static bool Live = true;
    /// <summary>Text size in layout units.</summary>
    public static float TextSize = 12;

    public static void Toggle() => Enabled = !Enabled;

    /// <summary>Appends the panel to the frame (top-left corner, framebuffer pixels).</summary>
    public static void Draw(ref FrameContext frame, UiFont font, float scale)
    {
        if (!Enabled)
        {
            return;
        }

        if (Live)
        {
            AppFrame.WakeAt(frame.Time.Now + 1.0);
        }

        ref readonly FrameStats s = ref AppFrame.Stats;
        ref readonly FramePolicy p = ref AppFrame.Policy;
        float size = TextSize * scale;
        float lh = font.LineHeight * size;
        float pad = 6 * scale;
        float x = pad * 2, y = pad * 2;
        const int lines = 4;
        UiRenderer.DrawRect(frame.List, pad, pad, 330 * scale, lines * lh + pad * 2, 0xD0101418u, 6 * scale);
        uint white = 0xFFF0F0F0u, dim = 0xFFA8B0BCu;
        float baseline = y + font.Ascent * size;

        Begin();
        Append(p.Mode switch
        {
            FrameMode.Continuous => "Continuous",
            FrameMode.Limited => "Limited",
            FrameMode.Manual => "Manual",
            _ => "OnDemand",
        });
        if (p.Mode == FrameMode.Limited)
        {
            Append(" ");
            Append(p.LimitedFps, "0");
        }

        Append("   ");
        Append(s.Fps, "0.0");
        Append(" fps   wakes ");
        Append(s.WakesPerSecond, "0");
        Append("/s   sleep ");
        Append(s.SleepPercent, "0");
        Append("%");
        UiRenderer.DrawText(frame.List, font, Line.AsSpan(0, len), x, baseline, size, white);

        Begin();
        Append("CPU ");
        Append(s.CpuPercent, "0.0");
        Append("%   alloc ");
        Append(s.AllocBytesPerSecond, "0");
        Append(" B/s   vsync ");
        Append(p.Vsync ? "on" : "off");
        UiRenderer.DrawText(frame.List, font, Line.AsSpan(0, len), x, baseline + lh, size, white);

        Begin();
        Append("style ");
        Append(s.StyleUs, "0");
        Append(" us   layout ");
        Append(s.LayoutUs, "0");
        Append(" us   draw ");
        Append(s.BuildUs, "0");
        Append(" us   submit ");
        Append(s.SubmitUs, "0");
        Append(" us");
        UiRenderer.DrawText(frame.List, font, Line.AsSpan(0, len), x, baseline + 2 * lh, size, dim);

        Begin();
        Append("why:");
        AppendReasons(s.LastReasons);
        Append("   quads ");
        Append(s.Quads, "0");
        Append("   batches ");
        Append(s.Batches, "0");
        UiRenderer.DrawText(frame.List, font, Line.AsSpan(0, len), x, baseline + 3 * lh, size, dim);
    }

    private static void AppendReasons(FrameReason r)
    {
        if (r == FrameReason.None)
        {
            Append(" -");
            return;
        }

        if ((r & FrameReason.First) != 0) Append(" first");
        if ((r & FrameReason.Continuous) != 0) Append(" continuous");
        if ((r & FrameReason.Ui) != 0) Append(" ui");
        if ((r & FrameReason.Request) != 0) Append(" request");
        if ((r & FrameReason.Animation) != 0) Append(" animation");
        if ((r & FrameReason.Timer) != 0) Append(" timer");
        if ((r & FrameReason.Resize) != 0) Append(" resize");
        if ((r & FrameReason.Exposed) != 0) Append(" exposed");
        if ((r & FrameReason.Resume) != 0) Append(" resume");
    }

    private static void Begin() => len = 0;

    private static void Append(ReadOnlySpan<char> s)
    {
        int n = Math.Min(s.Length, Line.Length - len);
        s[..n].CopyTo(Line.AsSpan(len));
        len += n;
    }

    private static void Append(float v, string format)
    {
        if (v.TryFormat(Line.AsSpan(len), out int w, format, CultureInfo.InvariantCulture))
        {
            len += w;
        }
    }

    private static void Append(long v, string format)
    {
        if (v.TryFormat(Line.AsSpan(len), out int w, format, CultureInfo.InvariantCulture))
        {
            len += w;
        }
    }
}
