using System;
using System.Numerics;

namespace NexusStudio.AppCore.Ui.Tests;

internal static class MotionTests
{
    private sealed class Probe : IUiMotionListener
    {
        public float X, Y;
        public int Ends, LastKey;

        public void OnMotion(int key, float x, float y)
        {
            X = x;
            Y = y;
            LastKey = key;
        }

        public void OnMotionEnd(int key) => Ends++;
    }

    private static (UiTree t, int root, int box) Make()
    {
        var assets = new UiAssets(new MemoryAssetSource()
            .Add("Assets/s.uss", ".b { width: 100px; height: 20px; translate: 5px 6px; opacity: 0.5; }")
            .Add("Assets/s.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><Style src=\"s.uss\" /><ui:VisualElement class=\"b\" /></ui:UXML>"));
        var t = new UiTree { Fonts = new UiFontSet(RenderTests.TestFont()) };
        int root = t.Create();
        Uxml.CloneTree(t, root, assets.LoadUxml("Assets/s.uxml")!, assets, UiElementRegistry.CreateDefault());
        UiStyle.Update(t, root);
        return (t, root, t.FirstChild[root]);
    }

    public static void Register()
    {
        Program.Add("motion: easing curves start at 0 and end at 1", () =>
        {
            foreach (UiEase e in Enum.GetValues<UiEase>())
            {
                Assert.Near(0, UiMotion.Evaluate(e, 0), e + " at 0", 1e-4f);
                Assert.Near(1, UiMotion.Evaluate(e, 1), e + " at 1", 1e-4f);
            }

            Assert.Near(0.75f, UiMotion.Evaluate(UiEase.OutQuad, 0.5f), "OutQuad at half", 1e-4f);
        });

        Program.Add("motion: pins override the style sheets until unpinned", () =>
        {
            (UiTree t, int root, int b) = Make();
            Assert.True(t.TranslateX[b].Value == 5 && Math.Abs(t.Opacity[b] - 0.5f) < 1e-6, "from the sheet");
            t.SetTranslate(b, 40, -3);
            t.SetOpacity(b, 1);
            t.MarkStyleDirty(b, false);
            UiStyle.Update(t, root);
            Assert.True(t.TranslateX[b].Value == 40 && t.TranslateY[b].Value == -3 && t.Opacity[b] == 1, "a restyle keeps pinned values");
            t.Unpin(b, UiPin.Translate);
            UiStyle.Update(t, root);
            Assert.True(t.TranslateX[b].Value == 5 && t.Opacity[b] == 1, "unpinned: back to the sheet; the rest stays pinned");
        });

        Program.Add("motion: a pinned background image wins over the sheets until unpinned", () =>
        {
            var assets = new UiAssets(new MemoryAssetSource()
                .Add("Assets/s.uss", ".b { width: 10px; height: 10px; background-image: url(\"a.png\"); }")
                .Add("Assets/s.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><Style src=\"s.uss\" /><ui:VisualElement class=\"b\" /></ui:UXML>"));
            var t = new UiTree { Fonts = new UiFontSet(RenderTests.TestFont()) };
            int root = t.Create();
            Uxml.CloneTree(t, root, assets.LoadUxml("Assets/s.uxml")!, assets, UiElementRegistry.CreateDefault());
            UiStyle.Update(t, root);
            int b = t.FirstChild[root];
            int sheet = t.BackgroundImage[b];
            Assert.True(sheet != 0, "from the sheet");
            t.SetBackgroundImage(b, "Assets/Art/b.png");
            UiStyle.Update(t, root);
            Assert.True(UiNames.Get(t.BackgroundImage[b]) == "Assets/Art/b.png", "pinned");
            t.MarkStyleDirty(b, false);
            UiStyle.Update(t, root);
            Assert.True(UiNames.Get(t.BackgroundImage[b]) == "Assets/Art/b.png", "a restyle keeps it");
            t.SetBackgroundImage(b, null);
            UiStyle.Update(t, root);
            Assert.True(t.BackgroundImage[b] == 0, "null pins no image");
            t.Unpin(b, UiPin.BackgroundImage);
            UiStyle.Update(t, root);
            Assert.True(t.BackgroundImage[b] == sheet, "unpinned: back to the sheet");
        });

        Program.Add("motion: tweens onto an element, delay, ease, end", () =>
        {
            UiMotion.CancelAll();
            (UiTree t, int root, int b) = Make();
            UiMotion.Update(0);
            var probe = new Probe();
            UiMotionHandle h = UiMotion.Create(new Vector2(0, 0), new Vector2(100, 50), 1f).WithDelay(0.5f).WithOnComplete(probe).BindToTranslate(t, b);
            Assert.True(h.IsActive && UiMotion.Running == 1, "running");
            UiMotion.Update(0.25);
            Assert.True(t.TranslateX[b].Value == 5, "waiting for its delay: untouched");
            UiMotion.Update(1.0);
            Assert.Near(50, t.TranslateX[b].Value, "half way, linear", 1e-3f);
            Assert.Near(25, t.TranslateY[b].Value, "y half way", 1e-3f);
            UiMotion.Update(2.0);
            Assert.True(t.TranslateX[b].Value == 100 && !h.IsActive && probe.Ends == 1 && UiMotion.Running == 0, "ended at its end value, reported once");
            h.Cancel(); // an ended handle: nothing happens
            UiMotion.Create(1f, 0f, 1f).WithEase(UiEase.OutQuad).BindToOpacity(t, b);
            UiMotion.Update(2.5);
            Assert.Near(0.25f, t.Opacity[b], "OutQuad at half: 0.75 of the way", 1e-3f);
            UiMotion.CancelAll();
        });

        Program.Add("motion: listeners, clocks, loops, cancel, complete", () =>
        {
            UiMotion.CancelAll();
            UiMotion.Update(0);
            var probe = new Probe();
            int clock = UiMotion.NewClock();
            UiMotion.SetClockSpeed(clock, 2);
            UiMotionHandle fast = UiMotion.Create(0f, 10f, 1f).WithClock(clock).Bind(probe, 7);
            UiMotion.Update(0.25);
            Assert.True(Math.Abs(probe.X - 5) < 1e-3 && probe.LastKey == 7, "a clock at double speed: half way after a quarter second");
            UiMotion.SetClockPaused(clock, true);
            UiMotion.Update(1.0);
            Assert.True(Math.Abs(probe.X - 5) < 1e-3 && fast.IsActive, "a paused clock holds");
            fast.Complete();
            Assert.True(probe.X == 10 && !fast.IsActive, "complete jumps to the end");

            var yoyo = new Probe();
            UiMotionHandle loop = UiMotion.Create(0f, 1f, 1f).WithLoops(-1, UiLoop.Yoyo).Bind(yoyo);
            UiMotion.Update(1.0 + 1.25);
            Assert.Near(0.75f, yoyo.X, "yoyo: on the way back", 1e-3f);
            loop.Cancel();
            Assert.True(!loop.IsActive && UiMotion.Running == 0, "cancelled");

            var punch = new Probe();
            UiMotion.Punch(Vector2.One, new Vector2(0.5f, 0.5f), 0.4f).Bind(punch);
            UiMotion.Update(2.25 + 0.05);
            Assert.True(Math.Abs(punch.X - 1) > 0.01f, "punch moves");
            UiMotion.Update(3.0);
            Assert.True(punch.X == 1 && UiMotion.Running == 0, "punch ends where it started");
        });

        Program.Add("motion: an element gone ends its motions", () =>
        {
            UiMotion.CancelAll();
            (UiTree t, int root, int b) = Make();
            UiMotion.Update(0);
            UiMotion.Create(0f, 1f, 1f).BindToScale(t, b);
            t.Destroy(b);
            UiMotion.Update(0.5);
            Assert.True(UiMotion.Running == 0, "released");
        });

        Program.Add("motion: no allocations once warm", () =>
        {
            UiMotion.CancelAll();
            (UiTree t, int root, int b) = Make();
            var probe = new Probe();
            double now = 0;
            UiMotion.Update(now);
            for (int round = 0; round < 2; round++)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 200; i++)
                {
                    UiMotion.Create(new Vector2(0, 0), new Vector2(10, 10), 0.1f).WithEase(UiEase.InOutSine).BindToTranslate(t, b);
                    UiMotion.Create(0f, 1f, 0.05f).WithOnComplete(probe).Bind(probe);
                    UiMotion.Shake(Vector2.Zero, new Vector2(6, 2), 0.2f).BindToTranslate(t, b);
                    now += 1 / 60.0;
                    UiMotion.Update(now);
                }

                long bytes = GC.GetAllocatedBytesForCurrentThread() - a0;
                if (round == 1)
                {
                    Assert.True(bytes == 0, "allocated " + bytes + " bytes");
                }
            }

            UiMotion.CancelAll();
        });
    }
}
