using System;

namespace NexusStudio.AppCore.Ui.Tests;

/// <summary>Event streams, the frame planner and the "something changed" signal of the tree.</summary>
internal static class LoopTests
{
    private struct Ping
    {
        public int Value;
    }

    private struct Unread
    {
        public int Value;
    }

    public static void Register()
    {
        Program.Add("events: readers get every event in order, each at its own pace", () =>
        {
            EventReader a = Events<Ping>.Subscribe();
            for (int i = 0; i < 5; i++)
            {
                Events<Ping>.Write(new Ping { Value = i });
            }

            EventReader b = Events<Ping>.Subscribe(); // joins later: sees only what comes after
            for (int i = 5; i < 300; i++)
            {
                Events<Ping>.Write(new Ping { Value = i }); // past the initial capacity: the ring grows, nothing is lost
            }

            int expect = 0;
            foreach (ref readonly Ping p in Events<Ping>.Read(a))
            {
                Assert.True(p.Value == expect++, "order for a");
            }

            Assert.True(expect == 300, "a got all 300, got " + expect);
            Assert.True(Events<Ping>.Read(a).Count == 0, "read twice: nothing new");
            Assert.True(Events<Ping>.Pending(b) == 295, "b has 295 waiting");
            int first = -1;
            foreach (ref readonly Ping p in Events<Ping>.Read(b))
            {
                first = first < 0 ? p.Value : first;
            }

            Assert.True(first == 5, "b starts where it subscribed");
            EventReader stale = a;
            Events<Ping>.Unsubscribe(ref a);
            Events<Ping>.Write(new Ping { Value = 1 });
            Assert.True(Events<Ping>.Read(stale).Count == 0, "a stale handle reads nothing");
            Events<Ping>.Unsubscribe(ref b);
        });

        Program.Add("events: nothing is stored without readers; posts from other threads arrive at flush", () =>
        {
            long before = Events<Unread>.Written;
            Events<Unread>.Write(new Unread { Value = 1 });
            Assert.True(Events<Unread>.Written == before, "dropped without readers");

            EventReader r = Events<Unread>.Subscribe();
            var t = new System.Threading.Thread(() =>
            {
                for (int i = 0; i < 100; i++)
                {
                    Events<Unread>.Post(new Unread { Value = i });
                }
            });
            t.Start();
            t.Join();
            Assert.True(EventPump.HasPending && Events<Unread>.Pending(r) == 0, "posted, not yet visible");
            EventPump.Flush();
            Assert.True(Events<Unread>.Pending(r) == 100, "visible after flush");
            Events<Unread>.Unsubscribe(ref r);
        });

        Program.Add("events: no allocations in steady state", () =>
        {
            EventReader r = Events<Ping>.Subscribe();
            for (int n = 0; n < 10; n++)
            {
                for (int i = 0; i < 200; i++)
                {
                    Events<Ping>.Write(new Ping { Value = i });
                }

                foreach (ref readonly Ping _ in Events<Ping>.Read(r))
                {
                }
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            long sum = 0;
            for (int n = 0; n < 1000; n++)
            {
                for (int i = 0; i < 200; i++)
                {
                    Events<Ping>.Write(new Ping { Value = i });
                }

                foreach (ref readonly Ping p in Events<Ping>.Read(r))
                {
                    sum += p.Value;
                }
            }

            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Events<Ping>.Unsubscribe(ref r);
            Assert.True(sum == 1000L * 199 * 200 / 2, "all events read");
            Assert.True(bytes == 0, $"events allocated {bytes} bytes");
        });

        Program.Add("loop: the planner sleeps when nothing happens and wakes for the right reasons", () =>
        {
            FramePolicy p = FramePolicy.Default; // on demand
            double inf = double.PositiveInfinity;
            Assert.True(FramePlanner.Timeout(p, false, FrameReason.None, false, 10, 0, inf, 9) == -1, "idle: sleep until an event");
            Assert.True(FramePlanner.Decide(p, FrameReason.None, false, 10, 0, inf, 9) == FrameReason.None, "idle: no frame");
            Assert.True(FramePlanner.Timeout(p, false, FrameReason.None, true, 10, 0, inf, 9) == 0, "UI changed: no sleep");
            Assert.True(FramePlanner.Decide(p, FrameReason.None, true, 10, 0, inf, 9) == FrameReason.Ui, "UI changed: draw");
            Assert.True(FramePlanner.Timeout(p, false, FrameReason.None, false, 10, 0, 10.25, 9) == 250, "timer: wake in 250 ms");
            Assert.True(FramePlanner.Decide(p, FrameReason.None, false, 10.25, 0, 10.25, 9) == FrameReason.Timer, "timer due: draw");
            Assert.True(FramePlanner.Decide(p, FrameReason.None, false, 10, 10.5, inf, 9.99) == FrameReason.Animation, "animation keeps drawing");

            p.MaxFps = 10;
            Assert.True(FramePlanner.Decide(p, FrameReason.None, true, 10.05, 0, inf, 10) == FrameReason.None, "cap: too early");
            Assert.True(FramePlanner.Timeout(p, false, FrameReason.None, true, 10.05, 0, inf, 10) == 50, "cap: wait for the slot");
            Assert.True(FramePlanner.Decide(p, FrameReason.Resize, false, 10.05, 0, inf, 10) == FrameReason.Resize, "a resize does not wait for the cap");

            p = FramePolicy.Default;
            p.Mode = FrameMode.Manual;
            Assert.True(FramePlanner.Decide(p, FrameReason.None, true, 10, 0, inf, 9) == FrameReason.None, "manual ignores UI changes");
            Assert.True(FramePlanner.Decide(p, FrameReason.Request, true, 10, 0, inf, 9) == FrameReason.Request, "manual draws on request");

            p.Mode = FrameMode.Limited;
            p.LimitedFps = 30;
            Assert.True(FramePlanner.Timeout(p, false, FrameReason.None, false, 10, 0, inf, 10) == 34, "30 fps: next frame in 33.3 ms");
            Assert.True(FramePlanner.Decide(p, FrameReason.None, false, 10.034, 0, inf, 10) == FrameReason.Continuous, "30 fps: draw on time");
            Assert.True(FramePlanner.Decide(p, FrameReason.None, false, 10.0320, 0, inf, 10) == FrameReason.Continuous, "a wait that woke 1.3 ms early still counts");
            Assert.True(FramePlanner.Timeout(FramePolicy.Default, false, FrameReason.None, false, 10, 0, 10.001, 9) == 0, "within the slack: no 1 ms wait");

            p = FramePolicy.Default;
            Assert.True(FramePlanner.Timeout(p, true, FrameReason.None, true, 10, 0, inf, 9) == -1, "background: sleep");
            p.Background = BackgroundMode.Tick;
            p.BackgroundHz = 2;
            Assert.True(FramePlanner.Timeout(p, true, FrameReason.None, false, 10, 0, inf, 9) == 500, "background tick: 2 Hz");
        });

        Program.Add("loop: a tick wakes the loop for an update but draws only if something changed", () =>
        {
            FramePolicy p = FramePolicy.Default;
            double inf = double.PositiveInfinity;
            Assert.True(FramePlanner.Timeout(p, false, FrameReason.None, false, 10, 0, inf, 10.25, 9) == 250, "tick: wake in 250 ms");
            Assert.True(FramePlanner.Timeout(p, false, FrameReason.None, false, 10, 0, 10.125, 10.25, 9) == 125, "the earlier of a timer and a tick wakes");
            // the loop gives Decide the timer only, never the tick: a due tick with nothing changed is no frame
            Assert.True(FramePlanner.Decide(p, FrameReason.None, false, 10.1, 0, inf, 9) == FrameReason.None, "tick, nothing changed: no frame");
            Assert.True(FramePlanner.Decide(p, FrameReason.None, true, 10.1, 0, inf, 9) == FrameReason.Ui, "tick that changed the tree: one frame");
            Assert.True(FramePlanner.Decide(p, FrameReason.None, false, 10.1, 10.2, inf, 10.09) == FrameReason.Animation, "tick during a motion: frames go on");
            Assert.True(FramePlanner.Timeout(p, true, FrameReason.None, false, 10, 0, inf, 10.25, 9) == -1, "background, sleeping: a tick does not wake");
            p.Background = BackgroundMode.Tick;
            p.BackgroundHz = 2;
            Assert.True(FramePlanner.Timeout(p, true, FrameReason.None, false, 10, 0, inf, 10.25, 9) == 500, "background ticking: at its own rate");
        });

        Program.Add("loop: fixed steps catch up by at most N and drop the rest", () =>
        {
            var f = new FixedStep(30, 4);
            Assert.True(double.IsPositiveInfinity(f.Next), "not started: no wake");
            Assert.True(f.Advance(1.0) == 1, "the first update gives one step at once");
            Assert.True(Math.Abs(f.Next - (1.0 + 1 / 30.0)) < 1e-9, "next step one step later");
            Assert.True(f.Advance(1.01) == 0, "too early: none");
            Assert.True(f.Advance(1.0 + 1 / 30.0 - 0.001) == 1, "within the slack: due");
            Assert.True(f.Advance(1.0 + 3 / 30.0 + 0.0001) == 2, "two steps late: two");
            Assert.True(f.Steps == 4 && f.Dropped == 0, "4 steps, none dropped");
            double behind = f.Next + 10 / 30.0; // 11 steps due
            Assert.True(f.Advance(behind) == 4, "far behind: at most 4");
            Assert.True(f.Dropped == 7, "the other 7 dropped, got " + f.Dropped);
            Assert.True(Math.Abs(f.Next - (behind + 1 / 30.0)) < 1e-9, "after a drop, the next step is one step from now");
            f.Reset();
            Assert.True(f.Advance(100) == 1, "after a reset: one step at once, time away not played out");
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                f.Advance(100 + i / 60.0);
            }

            Assert.True(GC.GetAllocatedBytesForCurrentThread() == before, "no allocations");
            Assert.True(f.Steps == 4 + 4 + 1 + 500 || f.Steps == 4 + 4 + 1 + 499, "60 updates a second over 30 Hz: half of them tick, got " + f.Steps);
            bool threw = false;
            try
            {
                _ = new FixedStep(0);
            }
            catch (ArgumentOutOfRangeException)
            {
                threw = true;
            }

            Assert.True(threw, "a rate of 0 is refused");
        });

        Program.Add("loop: the tree reports visible changes only", () =>
        {
            UiStyleSheet s = UssParser.Parse(".b:hover { background-color: red; } .c { width: 10px; }");
            var t = new UiTree();
            int root = t.Create();
            int a = t.Create(), b = t.Create();
            t.AppendChild(root, a);
            t.AppendChild(root, b);
            t.AddStyleSheet(root, s);
            t.AddClass(b, "b");
            UiStyle.Update(t, root);
            UiLayout.Run(t, root, 100, 100, 1);
            t.Changed = false;

            t.SetPseudoState(a, PseudoState.Hover, true); // nothing styles :hover on a
            UiStyle.Update(t, root);
            Assert.True(!t.Changed, "hover without a hover rule changes nothing");
            t.SetPseudoState(b, PseudoState.Hover, true);
            UiStyle.Update(t, root);
            Assert.True(t.Changed, "hover with a rule is a change");
            t.Changed = false;
            t.AddClass(a, "unused");
            UiStyle.Update(t, root);
            Assert.True(!t.Changed, "a class no rule uses changes nothing");
            t.AddClass(a, "c");
            UiStyle.Update(t, root);
            Assert.True(t.Changed, "a class that changes width is a change");
        });
    }
}
