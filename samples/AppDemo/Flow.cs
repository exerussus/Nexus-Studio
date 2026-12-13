using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using NexusStudio.AppCore;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Ui;
using NexusStudio.AppCore.Views;

namespace NexusStudio.AppDemo;

/// <summary>
/// A scripted walk through the screens that measures each step: flow.txt in the app's folder (or APK assets), or the
/// file NX_FLOW names. One step per line, run one after another:
/// <code>
/// wait 2                    pause, seconds
/// page world [screen]       switch the page (under the loading screen with "screen")
/// popup settings            open a popup
/// back                      «back», as a layout button does (closes an error screen first)
/// error some text           the error screen with this message
/// restart                   restart the app in the same process (the step ends when the boot is over)
/// repeat 3                  run the steps above this line again, 3 times in all
/// shot file.bmp             save the next frame (desktop)
/// dump                      log the elements of the views on screen with their boxes
/// quit                      close the app
/// </code>
/// Each step logs one line "NXAPP ...": how long the longest update took (where views are built and switched;
/// the step's own call counts too: a popup is built in it),
/// the frames drawn, the UI stage times of the last frame, and the bytes allocated during the step. A step waits
/// for the loading screen to go down (and the boot to end) before the next one starts.
/// </summary>
internal sealed class Flow
{
    private readonly List<string[]> steps = new();
    private int next, round = 1, rounds = 1, repeatAt = -1;
    private double resumeAt;
    private string current = "";
    private long alloc0, frames0;
    private double updateMaxUs, stepStart;
    private bool measuring;

    /// <summary>Where to save the next frame (null-terminated UTF-8), set by a "shot" step.</summary>
    public byte[]? Shot;

    public static Flow? Load(string dir)
    {
        string? text = Environment.GetEnvironmentVariable("NX_FLOW") is { } path ? System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : null
            : AppFiles.ReadText(dir, "flow.txt");
        if (text == null)
        {
            return null;
        }

        var flow = new Flow();
        foreach (string line in text.Split('\n'))
        {
            string l = line.Trim();
            if (l.Length > 0 && l[0] != '#')
            {
                flow.steps.Add(l.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            }
        }

        return flow.steps.Count > 0 ? flow : null;
    }

    /// <summary>The step in progress and the state of the views, for a log line.</summary>
    public string Where(AppViews views) => "step " + next + "/" + steps.Count + " \"" + current + "\" measuring " + measuring
        + ", changing page " + views.IsChangingPage + ", loading " + views.IsLoadingVisible + ", tree changed " + views.Tree.Changed;

    public void TrackUpdate(double us)
    {
        if (measuring)
        {
            updateMaxUs = Math.Max(updateMaxUs, us);
        }
    }

    /// <summary>Runs the next step when the previous one is over; returns when to wake for it.</summary>
    /// <param name="busy">The app is booting or restarting: a step waits for it to end.</param>
    public double Update(double now, AppViews views, bool busy)
    {
        busy |= views.IsChangingPage;
        if (measuring && !busy && now >= resumeAt)
        {
            End(now);
        }

        if (measuring || busy || now < resumeAt || next >= steps.Count)
        {
            if (measuring || busy)
            {
                return busy ? double.PositiveInfinity : resumeAt;
            }

            return next >= steps.Count ? double.PositiveInfinity : resumeAt; // done: nothing to wake for
        }

        string[] s = steps[next++];
        switch (s[0])
        {
            case "wait":
                resumeAt = now + double.Parse(s[1], CultureInfo.InvariantCulture);
                return resumeAt;
            case "repeat":
                if (repeatAt < 0)
                {
                    rounds = int.Parse(s[1], CultureInfo.InvariantCulture);
                    repeatAt = next - 1;
                }

                if (round < rounds)
                {
                    round++;
                    next = 0;
                }

                return now;
            case "quit":
                AppLoop.Quit();
                return now;
            case "dump":
                Dump(views, views.Root, 0);
                return now;
            case "shot":
                Shot = NxUtil.Utf8(s[1]);
                AppFrame.Request();
                return now;
        }

        Begin(now, string.Join(' ', s));
        long t0 = Stopwatch.GetTimestamp(); // a popup is built right in the call: timed like an update
        switch (s[0])
        {
            case "page" when views.TryFindPage(s[1], out PageId page):
                views.SwitchToPage(page, withScreen: s.Length > 2 && s[2] == "screen");
                break;
            case "popup" when views.TryFindPopup(s[1], out PopupId popup):
                views.OpenPopup(popup);
                break;
            case "back":
                views.Back();
                break;
            case "restart":
                AppRestart.Request(RestartReason.User);
                break;
            case "error":
                views.ShowError(s.Length > 1 ? string.Join(' ', s, 1, s.Length - 1) : "An error");
                break;
            default:
                NxUtil.Log("appdemo: flow: unknown step: " + current);
                break;
        }

        TrackUpdate(Microseconds(Stopwatch.GetTimestamp() - t0));

        // the next step starts after the screen is down and one more frame
        resumeAt = now + 0.25;
        return now;
    }

    private static void Dump(AppViews views, int e, int depth)
    {
        if (e < 0)
        {
            return;
        }

        UiTree t = views.Tree;
        NxUtil.Log("appdemo: dump " + new string(' ', depth * 2) + UiNames.Get(t.TypeName[e]) + (t.ElementName[e] != 0 ? "#" + UiNames.Get(t.ElementName[e]) : "")
            + " " + t.RectX[e].ToString("F0", CultureInfo.InvariantCulture) + "," + t.RectY[e].ToString("F0", CultureInfo.InvariantCulture)
            + " " + t.RectW[e].ToString("F0", CultureInfo.InvariantCulture) + "x" + t.RectH[e].ToString("F0", CultureInfo.InvariantCulture)
            + (t.Collapsed[e] ? " collapsed" : ""));
        if (depth < 8)
        {
            for (int c = t.FirstChild[e]; c >= 0; c = t.NextSibling[c])
            {
                Dump(views, c, depth + 1);
            }
        }
    }

    private void Begin(double now, string step)
    {
        current = step;
        stepStart = now;
        updateMaxUs = 0;
        frames0 = AppFrame.Stats.Frames;
        alloc0 = GC.GetAllocatedBytesForCurrentThread();
        measuring = true;
    }

    private void End(double now)
    {
        measuring = false;
        long alloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
        ref readonly FrameStats f = ref AppFrame.Stats;
        NxUtil.Log(string.Create(CultureInfo.InvariantCulture,
            $"NXAPP round={round} step=\"{current}\" update_max_us={updateMaxUs:0} frames={f.Frames - frames0} style_us={f.StyleUs:0.#} " +
            $"layout_us={f.LayoutUs:0.#} draw_us={f.BuildUs:0.#} seconds={now - stepStart:0.###} alloc_bytes={alloc}"));
    }

    public static double Microseconds(long ticks) => ticks * 1e6 / Stopwatch.Frequency;
}
