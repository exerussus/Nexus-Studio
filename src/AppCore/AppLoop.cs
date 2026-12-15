using System;
using System.Diagnostics;
using System.Numerics;
using NexusStudio.AppCore.Native;
using NexusStudio.AppCore.Ui;

namespace NexusStudio.AppCore;

/// <summary>Time of the current iteration.</summary>
public readonly struct AppTime
{
    /// <summary>Seconds since start.</summary>
    public readonly double Now;
    /// <summary>Seconds since the previous update.</summary>
    public readonly double Delta;
    public readonly long Iteration;
    public readonly long Frame;

    public AppTime(double now, double delta, long iteration, long frame)
    {
        Now = now;
        Delta = delta;
        Iteration = iteration;
        Frame = frame;
    }
}

/// <summary>
/// An app driven by <see cref="AppLoop"/>. Implemented by a struct, the loop calls it through a generic
/// constraint: no virtual calls, no allocations.
/// </summary>
public interface IApp
{
    /// <summary>Every native event, after the loop has handled what concerns it (resize, lifecycle).</summary>
    void OnEvent(ref NxEvent e);

    /// <summary>Once per wake-up, before the loop decides whether to draw.</summary>
    void OnUpdate(in AppTime time);

    /// <summary>A frame will be drawn: add UI (<see cref="FrameContext.Draw"/>) and anything else.</summary>
    void OnFrame(ref FrameContext frame);

    void OnSuspend();

    void OnResume();
}

/// <summary>What a frame draws; filled by <see cref="IApp.OnFrame"/>.</summary>
public ref struct FrameContext
{
    public readonly UiDrawList List;
    public readonly FrameReason Reasons;
    public readonly AppTime Time;
    public Vector4 Clear;

    internal FrameContext(UiDrawList list, FrameReason reasons, in AppTime time, Vector4 clear)
    {
        List = list;
        Reasons = reasons;
        Time = time;
        Clear = clear;
    }

    /// <summary>Lays out (if needed) and appends a UI surface to the frame.</summary>
    public readonly void Draw(UiSurface surface) => surface.Draw(List);
}

/// <summary>Counters of the loop: what it does and why. Per-second values are updated once a second.</summary>
public struct FrameStats
{
    public long Iterations;
    public long Frames;
    public long Events;
    /// <summary>Wake-ups that brought no event (timers, frame pacing).</summary>
    public long EmptyWakes;
    public FrameReason LastReasons;
    /// <summary>Last drawn frame, microseconds.</summary>
    public float StyleUs, LayoutUs, BuildUs, SubmitUs;
    public int Quads, Batches;
    // per second
    public float Fps;
    public float WakesPerSecond;
    /// <summary>Share of wall time spent asleep in nx_wait, percent.</summary>
    public float SleepPercent;
    /// <summary>Process CPU time over wall time, percent (all threads; 100 = one core).</summary>
    public float CpuPercent;
    public long AllocBytesPerSecond;
    /// <summary>Updates that ended without a frame (a tick or a timer that changed nothing), in total and per second.</summary>
    public long UpdatesWithoutFrame;
    public float UpdatesWithoutFramePerSecond;
    /// <summary>Frames of the last second by reason (a frame with several reasons counts in each): what keeps the app drawing.</summary>
    public FrameReasonCounts ReasonsPerSecond;
}

/// <summary>Frames counted by reason (<see cref="FrameStats.ReasonsPerSecond"/>).</summary>
public struct FrameReasonCounts
{
    /// <summary>The UI tree changed (text, styles, pins, layout).</summary>
    public int Ui;
    /// <summary>A motion, a transition or <see cref="AppFrame.Animate"/> was running.</summary>
    public int Animation;
    /// <summary>A timer of <see cref="AppFrame.WakeAt"/> was due.</summary>
    public int Timer;
    /// <summary><see cref="AppFrame.Request"/>.</summary>
    public int Request;
    /// <summary>The frame mode draws all the time (Continuous, Limited).</summary>
    public int Continuous;
    /// <summary>The window needed it: the first frame, a resize, exposed content, a resume.</summary>
    public int Window;

    internal void Add(FrameReason r)
    {
        if ((r & FrameReason.Ui) != 0) Ui++;
        if ((r & FrameReason.Animation) != 0) Animation++;
        if ((r & FrameReason.Timer) != 0) Timer++;
        if ((r & FrameReason.Request) != 0) Request++;
        if ((r & FrameReason.Continuous) != 0) Continuous++;
        if ((r & FramePolicy.Mandatory) != 0) Window++;
    }
}

/// <summary>Frame policy and requests: what decides when frames are drawn.</summary>
public static class AppFrame
{
    public static FramePolicy Policy = FramePolicy.Default;

    internal static FrameReason Pending = FrameReason.First;
    internal static double AnimateUntil;
    internal static double WakeTime = double.PositiveInfinity;
    internal static double TickTime = double.PositiveInfinity;
    internal static FrameStats StatsData;

    /// <summary>Asks for a frame (OnDemand and Manual modes).</summary>
    public static void Request() => Pending |= FrameReason.Request;

    /// <summary>Keeps drawing for the given time (transitions, scroll inertia); later calls extend it.</summary>
    public static void Animate(double seconds) => AnimateUntil = Math.Max(AnimateUntil, Now + seconds);

    /// <summary>Wakes the loop at a time (seconds since start) and draws a frame then; the earliest call wins.</summary>
    public static void WakeAt(double time) => WakeTime = Math.Min(WakeTime, time);

    /// <summary>
    /// Wakes the loop at a time for an update only: a frame is drawn then only if something changed (the UI tree, a
    /// running motion, <see cref="Request"/>). For game logic, timers and polling; the earliest call wins.
    /// </summary>
    public static void TickAt(double time) => TickTime = Math.Min(TickTime, time);

    /// <summary>Forgets timers and animations asked for so far (an app restarting); the next frame is drawn at once.</summary>
    public static void ResetTimers()
    {
        WakeTime = double.PositiveInfinity;
        TickTime = double.PositiveInfinity;
        AnimateUntil = 0;
        Pending |= FrameReason.Request;
    }

    /// <summary>Wakes the loop from any thread (a download finished, a message arrived).</summary>
    public static void WakeFromAnyThread() => Nx.Wake();

    public static double Now => Nx.Time();

    public static ref readonly FrameStats Stats => ref StatsData;
}

public struct AppConfig
{
    public string Title;
    public int Width, Height;
    public FramePolicy Policy;
    /// <summary>Android: keep the thread running while paused (needed for <see cref="BackgroundMode.Tick"/>).</summary>
    public bool RunWhilePaused;
    public Vector4 Clear;

    public static AppConfig Default(string title) => new()
    {
        Title = title,
        Width = 1280,
        Height = 800,
        Policy = FramePolicy.Default,
        Clear = new Vector4(0, 0, 0, 1),
    };
}

/// <summary>
/// The event loop: sleeps in nx_wait until something happens, runs the app, draws only when the policy
/// says so, and counts everything it does. Allocation-free.
/// </summary>
public static unsafe class AppLoop
{
    private static readonly NxEvent[] Events = new NxEvent[128];
    private static readonly UiDrawList List = new();
    private static UiSurface[] surfaces = new UiSurface[4];
    private static int surfaceCount;
    private static bool running;
    private static bool appliedVsync = true;

    public static NxInfo Info;
    public static bool Suspended { get; private set; }

    public static void AddSurface(UiSurface s)
    {
        if (surfaceCount == surfaces.Length)
        {
            Array.Resize(ref surfaces, surfaces.Length * 2);
        }

        surfaces[surfaceCount++] = s;
        s.SetViewport(Info.Width, Info.Height, DisplayScale);
    }

    /// <summary>Takes a surface out of the loop (an app restarting builds a new one).</summary>
    public static void RemoveSurface(UiSurface s)
    {
        int i = Array.IndexOf(surfaces, s, 0, surfaceCount);
        if (i < 0)
        {
            return;
        }

        surfaceCount--;
        Array.Copy(surfaces, i + 1, surfaces, i, surfaceCount - i);
        surfaces[surfaceCount] = null!;
        AppFrame.Pending |= FrameReason.Request;
    }

    public static int SurfaceCount => surfaceCount;

    /// <summary>Framebuffer pixels per layout unit the display asks for.</summary>
    public static float DisplayScale => Info.UiScale > 0 ? Info.UiScale : 1;

    public static void Quit() => running = false;

    /// <summary>Opens the window. Call before creating textures and surfaces.</summary>
    public static int Init(in AppConfig config)
    {
        AppFrame.Policy = config.Policy;
        byte[] title = NxUtil.Utf8(config.Title ?? "Nexus Studio");
        fixed (byte* t = title)
        {
            var desc = new NxDesc
            {
                Title = t,
                Width = config.Width,
                Height = config.Height,
                Vsync = config.Policy.Vsync ? 1 : 0,
                Flags = config.RunWhilePaused ? NxInit.RunWhilePaused : 0,
            };
            int rc = Nx.Init(&desc);
            if (rc != 0)
            {
                return rc;
            }
        }

        appliedVsync = config.Policy.Vsync;
        RefreshInfo();
        return 0;
    }

    private static void RefreshInfo()
    {
        fixed (NxInfo* p = &Info)
        {
            Nx.GetInfo(p);
        }

        for (int i = 0; i < surfaceCount; i++)
        {
            surfaces[i].SetViewport(Info.Width, Info.Height, DisplayScale);
        }
    }

    /// <summary>Runs until <see cref="Quit"/> or the window closes, then shuts the native core down.</summary>
    public static void Run<TApp>(ref TApp app, Vector4 clear) where TApp : IApp
    {
        running = true;
        double lastFrame = -1e9, lastUpdate = Nx.Time();
        long iteration = 0;
        double secondStart = lastUpdate, sleptInSecond = 0;
        long framesAtSecond = 0, iterationsAtSecond = 0, idleAtSecond = 0;
        var reasonsInSecond = new FrameReasonCounts();
        TimeSpan cpuAtSecond = Environment.CpuUsage.TotalTime;
        long allocAtSecond = GC.GetAllocatedBytesForCurrentThread();
        ref FrameStats st = ref AppFrame.StatsData;

        while (running)
        {
            ref FramePolicy p = ref AppFrame.Policy;
            if (p.Vsync != appliedVsync)
            {
                Nx.SetVsync(p.Vsync ? 1 : 0);
                appliedVsync = p.Vsync;
            }

            double now = Nx.Time();
            bool uiChanged = UiChanged();
            int timeout = FramePlanner.Timeout(p, Suspended, AppFrame.Pending, uiChanged, now, AppFrame.AnimateUntil, AppFrame.WakeTime,
                AppFrame.TickTime, lastFrame);
            long w0 = Stopwatch.GetTimestamp();
            int n;
            fixed (NxEvent* ev = Events)
            {
                n = Nx.Wait(ev, Events.Length, timeout);
            }

            sleptInSecond += Stopwatch.GetElapsedTime(w0).TotalSeconds;
            EventPump.Flush();
            st.Iterations++;
            st.Events += n;
            if (n == 0)
            {
                st.EmptyWakes++;
            }
            iteration++;
            double eventsTime = Nx.Time();
            for (int i = 0; i < surfaceCount; i++)
            {
                surfaces[i].Input.Time = eventsTime;
            }

            for (int i = 0; i < n; i++)
            {
                ref NxEvent e = ref Events[i];
                switch (e.Type)
                {
                    case NxEventType.Quit:
                        running = false;
                        break;
                    case NxEventType.Resize:
                        RefreshInfo();
                        AppFrame.Pending |= FrameReason.Resize;
                        break;
                    case NxEventType.Exposed:
                        AppFrame.Pending |= FrameReason.Exposed;
                        break;
                    case NxEventType.Suspend:
                        Suspended = true;
                        app.OnSuspend();
                        break;
                    case NxEventType.Resume:
                        Suspended = false;
                        AppFrame.Pending |= FrameReason.Resume;
                        app.OnResume();
                        break;
                }

                for (int k = 0; k < surfaceCount; k++)
                {
                    if (surfaces[k].InputEnabled)
                    {
                        surfaces[k].Route(ref e);
                    }
                }

                app.OnEvent(ref e);
            }

            now = Nx.Time();
            // a due timer is taken before the updates, so wake-ups asked for now (caret blink, app timers) are kept
            bool timerDue = !Suspended && now >= AppFrame.WakeTime - FramePlanner.Slack;
            if (timerDue)
            {
                AppFrame.WakeTime = double.PositiveInfinity;
            }

            // a due tick only runs the updates below; whether a frame follows is up to what they changed
            if (now >= AppFrame.TickTime - FramePlanner.Slack)
            {
                AppFrame.TickTime = double.PositiveInfinity;
            }

            for (int i = 0; i < surfaceCount; i++)
            {
                surfaces[i].UpdateInput(now);
            }

            var time = new AppTime(now, now - lastUpdate, iteration, st.Frames);
            lastUpdate = now;
            app.OnUpdate(time);

            // motions advance after the app's update (it may start some) and before styles and drawing; a suspended
            // app's motions wait (time spent in the background does not play them out)
            if (Suspended)
            {
                UiMotion.Hold(now);
            }
            else if (UiMotion.Update(now))
            {
                AppFrame.Animate(0.05);
            }

            if (!Suspended)
            {
                long s0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < surfaceCount; i++)
                {
                    surfaces[i].UpdateStyles();
                }

                float styleUs = (float)Stopwatch.GetElapsedTime(s0).TotalMicroseconds;
                uiChanged = UiChanged();
                // only a timer due when this iteration began draws now; one asked for during the updates (even for
                // now) is the next iteration's: it means "update again", which a frame alone would not do
                FrameReason reasons = FramePlanner.Decide(p, AppFrame.Pending, uiChanged, now, AppFrame.AnimateUntil,
                    timerDue ? now : double.PositiveInfinity, lastFrame);
                if (reasons != FrameReason.None)
                {
                    // consumed before drawing: the frame may ask for new ones (a timer, a request)
                    AppFrame.Pending = FrameReason.None;
                    DrawFrame(ref app, reasons, time, clear, styleUs, ref st);
                    reasonsInSecond.Add(reasons);
                    lastFrame = now;
                }
                else
                {
                    st.UpdatesWithoutFrame++;
                    if (timerDue)
                    {
                        AppFrame.WakeAt(now); // held back by the rate cap: the timer stays due
                    }
                }
            }

            double elapsed = now - secondStart;
            if (elapsed >= 1.0)
            {
                TimeSpan cpu = Environment.CpuUsage.TotalTime;
                long alloc = GC.GetAllocatedBytesForCurrentThread();
                st.Fps = (float)((st.Frames - framesAtSecond) / elapsed);
                st.WakesPerSecond = (float)((st.Iterations - iterationsAtSecond) / elapsed);
                st.SleepPercent = (float)Math.Clamp(sleptInSecond / elapsed * 100, 0, 100);
                st.CpuPercent = (float)((cpu - cpuAtSecond).TotalSeconds / elapsed * 100);
                st.AllocBytesPerSecond = (long)((alloc - allocAtSecond) / elapsed);
                st.UpdatesWithoutFramePerSecond = (float)((st.UpdatesWithoutFrame - idleAtSecond) / elapsed);
                st.ReasonsPerSecond = reasonsInSecond;
                reasonsInSecond = default;
                idleAtSecond = st.UpdatesWithoutFrame;
                framesAtSecond = st.Frames;
                iterationsAtSecond = st.Iterations;
                cpuAtSecond = cpu;
                allocAtSecond = alloc;
                sleptInSecond = 0;
                secondStart = now;
            }
        }

        Nx.Shutdown();
    }

    private static bool UiChanged()
    {
        for (int i = 0; i < surfaceCount; i++)
        {
            if (surfaces[i].Changed)
            {
                return true;
            }
        }

        return false;
    }

    private static void DrawFrame<TApp>(ref TApp app, FrameReason reasons, in AppTime time, Vector4 clear, float styleUs, ref FrameStats st) where TApp : IApp
    {
        List.Clear();
        for (int i = 0; i < surfaceCount; i++)
        {
            surfaces[i].ResetTimings();
        }

        var frame = new FrameContext(List, reasons, time, clear);
        app.OnFrame(ref frame);
        float layoutUs = 0, buildUs = 0;
        for (int i = 0; i < surfaceCount; i++)
        {
            layoutUs += surfaces[i].LayoutUs;
            buildUs += surfaces[i].BuildUs;
            surfaces[i].Tree.Changed = false;
        }

        long t0 = Stopwatch.GetTimestamp();
        fixed (UiQuad* q = List.Quads)
        fixed (UiBatch* b = List.Batches)
        {
            var fd = new NxFrameDesc
            {
                Clear = frame.Clear,
                Quads = (NxUiQuad*)q,
                QuadCount = List.QuadCount,
                Batches = (NxUiBatch*)b,
                BatchCount = List.BatchCount,
            };
            Nx.Frame(&fd);
        }

        st.SubmitUs = (float)Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
        st.StyleUs = styleUs;
        st.LayoutUs = layoutUs;
        st.BuildUs = buildUs;
        st.Quads = List.QuadCount;
        st.Batches = List.BatchCount;
        st.LastReasons = reasons;
        st.Frames++;
    }
}

/// <summary>
/// A UI tree drawn into the window: keeps its root sized to the viewport (safe area included), routes native
/// input to its <see cref="UiInput"/> and times its stages.
/// </summary>
public sealed class UiSurface
{
    public UiTree Tree { get; }
    public int Root { get; }
    public UiRenderer Renderer { get; } = new();
    public UiInput Input { get; }
    /// <summary>The loop passes pointer, key and text events to <see cref="Input"/>.</summary>
    public bool InputEnabled { get; set; } = true;
    /// <summary>Framebuffer pixels per layout unit; follows the display unless set.</summary>
    public float Scale { get; private set; } = 1;
    public float? ScaleOverride { get; set; }
    /// <summary>
    /// Layout units across the window (0 = off): the scale follows the window width, as a UI Toolkit panel with
    /// "scale with screen size" and match 0 (width) does. <see cref="ScaleOverride"/> wins over it.
    /// </summary>
    public float ReferenceWidth { get; set; }

    internal float LayoutUs, BuildUs;
    private int width, height;

    public UiSurface(UiTree tree, int root)
    {
        Tree = tree;
        Root = root;
        Input = new UiInput(tree, root) { Platform = new NxUiPlatform(this) };
    }

    public bool Changed => Tree.Changed;

    internal void SetViewport(int w, int h, float displayScale)
    {
        width = w;
        height = h;
        Scale = ScaleOverride ?? (ReferenceWidth > 0 ? w / ReferenceWidth : displayScale);
        float lw = w / Scale, lh = h / Scale;
        if (Tree.Width[Root].Unit != Unit.Px || Tree.Width[Root].Value != lw || Tree.Height[Root].Value != lh)
        {
            Tree.SetSize(Root, Length.Px(lw), Length.Px(lh));
        }

        ref NxInfo info = ref AppLoop.Info;
        Tree.SetSafeArea(info.SafeLeft / Scale, info.SafeTop / Scale, info.SafeRight / Scale, info.SafeBottom / Scale);
    }

    /// <summary>Passes a native event to the UI input (framebuffer pixels to layout units).</summary>
    public unsafe void Route(ref NxEvent e)
    {
        float x = e.X / Scale, y = e.Y / Scale;
        bool touch = (e.Mods & NxPointer.Touch) != 0;
        switch (e.Type)
        {
            case NxEventType.MouseMove:
                Input.PointerMove(x, y);
                break;
            case NxEventType.MouseDown:
                Input.PointerDown(x, y, e.Button, touch);
                break;
            case NxEventType.MouseUp:
                Input.PointerUp(x, y, e.Button, touch);
                break;
            case NxEventType.MouseWheel:
                Input.Wheel(x, y, e.WheelX, e.WheelY);
                break;
            case NxEventType.FingerDown:
                Input.Finger(UiPointerKind.Down, e.Button, x, y);
                break;
            case NxEventType.FingerMove:
                Input.Finger(UiPointerKind.Move, e.Button, x, y);
                break;
            case NxEventType.FingerUp:
                Input.Finger(UiPointerKind.Up, e.Button, x, y);
                break;
            case NxEventType.MouseLeave:
            case NxEventType.FocusLost:
                Input.PointerLeave();
                break;
            case NxEventType.KeyDown:
                Input.KeyDown(e.Key, e.Mods);
                break;
            case NxEventType.KeyUp:
                Input.KeyUp(e.Key, e.Mods);
                break;
            case NxEventType.TextInput:
            case NxEventType.TextEditing:
                fixed (byte* p = e.Text)
                {
                    var text = new ReadOnlySpan<byte>(p, 32);
                    int len = text.IndexOf((byte)0);
                    text = text.Slice(0, len < 0 ? 32 : len);
                    if (e.Type == NxEventType.TextInput)
                    {
                        Input.TextInput(text);
                    }
                    else
                    {
                        Input.Composition(text, e.EditStart);
                    }
                }

                break;
        }
    }

    internal void UpdateInput(double now)
    {
        Input.Time = now;
        Tree.Time = now;
        Input.Update();
        if (Input.Animating)
        {
            AppFrame.Animate(0.05);
        }

        if (!double.IsPositiveInfinity(Input.NextWake))
        {
            AppFrame.WakeAt(Input.NextWake);
        }
    }

    internal void UpdateStyles()
    {
        UiControls.UpdateLists(Tree);
        UiStyle.Update(Tree, Root);
        if (UiTransitions.Update(Tree))
        {
            AppFrame.Animate(0.05); // keep drawing while transitions run; idle again when they end
        }
    }

    internal void ResetTimings() => LayoutUs = BuildUs = 0;

    internal void Draw(UiDrawList list)
    {
        long t0 = Stopwatch.GetTimestamp();
        UiLayout.Run(Tree, Root, width / Scale, height / Scale, Scale);
        if (UiControls.AfterLayout(Tree))
        {
            // a list view got a viewport bigger than its rows: add rows and lay out again in this frame
            UpdateStyles();
            UiLayout.Run(Tree, Root, width / Scale, height / Scale, Scale);
            UiControls.AfterLayout(Tree);
        }
        long t1 = Stopwatch.GetTimestamp();
        Renderer.Scale = Scale;
        Renderer.Build(Tree, Root, list, false);
        LayoutUs += (float)Stopwatch.GetElapsedTime(t0, t1).TotalMicroseconds;
        BuildUs += (float)Stopwatch.GetElapsedTime(t1).TotalMicroseconds;
    }
}

/// <summary>Text input and clipboard of the native core for a surface (layout units to pixels).</summary>
internal sealed unsafe class NxUiPlatform : IUiPlatform
{
    private readonly UiSurface surface;
    private bool active;
    private float lastX = float.NaN, lastY, lastW, lastH;

    public NxUiPlatform(UiSurface surface) => this.surface = surface;

    public void SetTextInput(bool on, float x, float y, float width, float height)
    {
        float s = surface.Scale;
        if (!on)
        {
            if (active)
            {
                Nx.TextInput(0, 0, 0, 0, 0);
                active = false;
                lastX = float.NaN;
            }

            return;
        }

        if (active && x == lastX && y == lastY && width == lastW && height == lastH)
        {
            return;
        }

        active = true;
        lastX = x;
        lastY = y;
        lastW = width;
        lastH = height;
        Nx.TextInput(1, x * s, y * s, width * s, height * s);
    }

    public void SetCursor(UiCursor mode) => Nx.Cursor((int)mode);

    public string? GetClipboard()
    {
        int n = Nx.ClipboardGet(null, 0);
        if (n <= 0)
        {
            return null;
        }

        byte[] buf = new byte[n + 1];
        fixed (byte* p = buf)
        {
            n = Math.Min(n, Nx.ClipboardGet(p, buf.Length));
        }

        return System.Text.Encoding.UTF8.GetString(buf, 0, n);
    }

    public void SetClipboard(ReadOnlySpan<char> text)
    {
        byte[] buf = new byte[System.Text.Encoding.UTF8.GetByteCount(text) + 1];
        System.Text.Encoding.UTF8.GetBytes(text, buf);
        fixed (byte* p = buf)
        {
            Nx.ClipboardSet(p);
        }
    }
}
