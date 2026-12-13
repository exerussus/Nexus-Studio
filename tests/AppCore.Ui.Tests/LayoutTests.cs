using System;

namespace NexusStudio.AppCore.Ui.Tests;

/// <summary>Hand-written layout cases with known answers, plus the allocation check.</summary>
internal static class LayoutTests
{
    public static void Register()
    {
        Program.Add("layout: column stacks children", () =>
        {
            var t = new UiTree();
            int root = t.Create();
            int a = Child(t, root, Length.Auto, Length.Px(20));
            int b = Child(t, root, Length.Px(70), Length.Px(30));
            UiLayout.Run(t, root, 200, 100, 0);
            Assert.Near(0, t.AbsY[a], "a.y");
            Assert.Near(200, t.LayoutW[a], "a stretched to the width");
            Assert.Near(20, t.AbsY[b], "b.y");
            Assert.Near(30, t.LayoutH[b], "b.h");
        });

        Program.Add("layout: a subtree hidden and shown again is laid out afresh", () =>
        {
            var t = new UiTree { Measure = TextLike };
            int root = t.Create();
            int page = Child(t, root, Length.Auto, Length.Auto);
            t.Grow[page] = 1;
            int panel = Child(t, page, Length.Auto, Length.Px(40));
            int inner = Child(t, panel, Length.Px(30), Length.Px(10));
            int bar = Child(t, page, Length.Auto, Length.Auto);
            t.Direction[bar] = FlexDirection.Row;
            int text = t.Create(); // a label in a row, measured by its text
            t.AppendChild(bar, text);
            t.HasMeasure[text] = true;
            UiLayout.Run(t, root, 200, 100, 0);
            Assert.Near(200, t.LayoutW[panel], "panel width before");
            Assert.Near(200, t.LayoutW[text], "text width before");

            t.Display[page] = Display.None;
            t.MarkDirty(page);
            UiLayout.Run(t, root, 200, 100, 0);
            Assert.Near(0, t.LayoutW[panel], "hidden: zero");

            t.Display[page] = Display.Flex;
            t.MarkDirty(page);
            UiLayout.Run(t, root, 200, 100, 0);
            Assert.Near(200, t.LayoutW[panel], "shown again: the panel has its width (not a cached zero)");
            Assert.Near(30, t.LayoutW[inner], "and so has its child");
            Assert.Near(200, t.LayoutW[text], "the text is measured again, not taken as a zero from the hidden pass");
        });

        Program.Add("layout: row grows and centers", () =>
        {
            var t = new UiTree();
            int root = t.Create();
            t.Direction[root] = FlexDirection.Row;
            t.AlignItems[root] = Align.Center;
            int a = Child(t, root, Length.Px(50), Length.Px(20));
            int b = Child(t, root, Length.Auto, Length.Px(40));
            t.Grow[b] = 1;
            UiLayout.Run(t, root, 300, 100, 0);
            Assert.Near(250, t.LayoutW[b], "b takes the rest");
            Assert.Near(50, t.AbsX[b], "b.x");
            Assert.Near(40, t.AbsY[a], "a centered vertically");
        });

        Program.Add("layout: padding, border and percent max-width (login panel)", () =>
        {
            var t = new UiTree();
            int root = t.Create();
            t.Justify[root] = Justify.Center;
            t.AlignItems[root] = Align.Center;
            int panel = t.Create();
            t.AppendChild(root, panel);
            t.Width[panel] = Length.Px(388);
            t.MaxWidth[panel] = Length.Percent(90);
            t.SetPadding(panel, 20, 20, 20, 20);
            int field = Child(t, panel, Length.Auto, Length.Px(40));
            UiLayout.Run(t, root, 360, 800, 0);
            Assert.Near(324, t.LayoutW[panel], "panel limited to 90%");
            Assert.Near(80, t.LayoutH[panel], "panel height = content + padding");
            Assert.Near(18, t.AbsX[panel], "panel centered");
            Assert.Near(284, t.LayoutW[field], "field fills the inner width");
        });

        Program.Add("layout: absolute child with insets", () =>
        {
            var t = new UiTree();
            int root = t.Create();
            t.SetBorder(root, 2, 2, 2, 2);
            int abs = Child(t, root, Length.Auto, Length.Px(10));
            t.Position[abs] = Position.Absolute;
            t.Inset[abs * 4 + Edge.Left] = Length.Px(5);
            t.Inset[abs * 4 + Edge.Right] = Length.Px(5);
            t.Inset[abs * 4 + Edge.Bottom] = Length.Px(0);
            UiLayout.Run(t, root, 100, 50, 0);
            Assert.Near(86, t.LayoutW[abs], "width from left and right");
            Assert.Near(7, t.AbsX[abs], "x = border + left");
            Assert.Near(38, t.AbsY[abs], "y from bottom");
        });

        Program.Add("layout: measured leaf wraps to the available width", () =>
        {
            var t = new UiTree();
            t.Measure = TextLike;
            int root = t.Create();
            t.AlignItems[root] = Align.FlexStart;
            int text = t.Create();
            t.AppendChild(root, text);
            t.HasMeasure[text] = true;
            UiLayout.Run(t, root, 100, 200, 0);
            Assert.Near(100, t.LayoutW[text], "text limited by the container");
            Assert.Near(30, t.LayoutH[text], "three lines");
        });

        Program.Add("layout: pixel snapping", () =>
        {
            var t = new UiTree();
            int root = t.Create();
            t.Direction[root] = FlexDirection.Row;
            int a = Child(t, root, Length.Auto, Length.Px(10));
            int b = Child(t, root, Length.Auto, Length.Px(10));
            int c = Child(t, root, Length.Auto, Length.Px(10));
            t.Grow[a] = t.Grow[b] = t.Grow[c] = 1;
            UiLayout.Run(t, root, 100, 10, 1);
            Assert.Near(100, t.RectW[a] + t.RectW[b] + t.RectW[c], "no gaps after snapping", 0.001f);
            Assert.Near(t.RectX[a] + t.RectW[a], t.RectX[b], "edges meet", 0.001f);
        });

        Program.Add("layout: speed (report)", () =>
        {
            var t = new UiTree(4096);
            t.Measure = TextLike;
            int root = t.Create();
            for (int i = 0; i < 200; i++)
            {
                int row = t.Create();
                t.AppendChild(root, row);
                t.Direction[row] = FlexDirection.Row;
                t.SetPadding(row, 4, 4, 4, 4);
                for (int k = 0; k < 4; k++)
                {
                    int leaf = Child(t, row, Length.Auto, Length.Auto);
                    t.HasMeasure[leaf] = true;
                    t.Grow[leaf] = 1;
                }
            }

            UiLayout.Run(t, root, 1080, 20000, 1);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            const int runs = 100;
            for (int n = 0; n < runs; n++)
            {
                t.MarkDirty(root);
                for (int c = t.FirstChild[root]; c >= 0; c = t.NextSibling[c])
                {
                    t.MarkDirty(t.FirstChild[c]);
                }

                UiLayout.Run(t, root, 1080 - (n & 1), 20000, 1);
            }

            double us = sw.Elapsed.TotalMilliseconds * 1000 / runs;
            Console.WriteLine($"  full relayout of {t.AliveCount} elements: {us:F0} us");
        });

        Program.Add("layout: no allocations on relayout", () =>
        {
            var t = new UiTree(512);
            t.Measure = TextLike;
            int root = t.Create();
            for (int i = 0; i < 40; i++)
            {
                int row = t.Create();
                t.AppendChild(root, row);
                t.Direction[row] = FlexDirection.Row;
                t.Wrap[row] = Wrap.Wrap;
                for (int k = 0; k < 5; k++)
                {
                    int leaf = Child(t, row, Length.Px(30 + k), Length.Auto);
                    t.HasMeasure[leaf] = true;
                    t.Grow[leaf] = 1;
                }
            }

            UiLayout.Run(t, root, 320, 2000, 1);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int n = 0; n < 50; n++)
            {
                t.MarkDirty(t.FirstChild[t.FirstChild[root]]);
                UiLayout.Run(t, root, 320 + n, 2000, 1);
            }

            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(bytes == 0, $"layout allocated {bytes} bytes");
        });
    }

    private static int Child(UiTree t, int parent, Length w, Length h)
    {
        int c = t.Create();
        t.AppendChild(parent, c);
        t.Width[c] = w;
        t.Height[c] = h;
        return c;
    }

    /// <summary>A fake text: 250 px wide in one line, wraps into 10 px lines.</summary>
    private static void TextLike(UiTree t, int e, float w, MeasureMode wm, float h, MeasureMode hm, out float mw, out float mh)
    {
        const float natural = 250;
        float width = wm == MeasureMode.Undefined ? natural : Math.Min(natural, w);
        int lines = width <= 0 ? 1 : (int)Math.Ceiling(natural / width);
        mw = width;
        mh = lines * 10;
    }
}
