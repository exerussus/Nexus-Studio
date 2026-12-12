using System;
using System.Text;

namespace NexusStudio.AppCore.Ui.Tests;

internal static class TransitionTests
{
    private static (UiTree t, int root) Make(string uss, string uxml)
    {
        var assets = new UiAssets(new MemoryAssetSource().Add("Assets/s.uss", uss).Add("Assets/s.uxml",
            "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><Style src=\"s.uss\" />" + uxml + "</ui:UXML>"));
        var t = new UiTree { Fonts = new UiFontSet(RenderTests.TestFont()), Time = 10 };
        int root = t.Create();
        Uxml.CloneTree(t, root, assets.LoadUxml("Assets/s.uxml")!, assets, UiElementRegistry.CreateDefault());
        Step(t, root, 0);
        return (t, root);
    }

    private static void Step(UiTree t, int root, double seconds)
    {
        t.Time += seconds;
        UiStyle.Update(t, root);
        UiTransitions.Update(t);
        UiLayout.Run(t, root, 400, 300, 1);
    }

    private static void Hover(UiTree t, int e, bool on) => t.SetPseudoState(e, PseudoState.Hover, on);

    private const string Box = ".b { width: 100px; height: 20px; background-color: rgb(255, 0, 0); transition-property: background-color; " +
                               "transition-duration: 1s; transition-timing-function: linear; } .b:hover { background-color: rgb(0, 0, 255); }";

    public static void Register()
    {
        Program.Add("transitions: easing functions start at 0 and end at 1", () =>
        {
            for (int k = 0; k < 23; k++)
            {
                Assert.Near(0, UiTransitions.Ease(k, 0), "easing " + k + " at 0", 1e-4f);
                Assert.Near(1, UiTransitions.Ease(k, 1), "easing " + k + " at 1", 1e-4f);
            }

            Assert.Near(0.5f, UiTransitions.Ease(4, 0.5f), "linear");
            Assert.Near(0.875f, UiTransitions.Ease(9, 0.5f), "ease-out-cubic", 1e-4f);
            Assert.Near(0.8024f, UiTransitions.Ease(0, 0.5f), "ease (CSS cubic-bezier)", 0.002f);
            Assert.Near(0.5f, UiTransitions.Ease(3, 0.5f), "ease-in-out is symmetric", 0.002f);
            Assert.True(UiTransitions.Ease(18, 0.6f) > 1, "ease-out-back overshoots");
        });

        Program.Add("transitions: a hover colour moves over the duration, then stops", () =>
        {
            (UiTree t, int root) = Make(Box, "<ui:VisualElement name=\"b\" class=\"b\" />");
            int b = t.FindByName(root, "b");
            Assert.True(t.BackgroundColor[b].R == 1, "red at start, no transition on the first style");
            Hover(t, b, true);
            Step(t, root, 0);
            Assert.True(t.BackgroundColor[b].R == 1 && t.RunningTransitions == 1, "still red when the transition starts");
            Step(t, root, 0.5);
            Assert.Near(0.5f, t.BackgroundColor[b].R, "half way red");
            Assert.Near(0.5f, t.BackgroundColor[b].B, "half way blue");
            Step(t, root, 0.6);
            Assert.True(t.BackgroundColor[b].B == 1 && t.BackgroundColor[b].R == 0, "blue at the end");
            Assert.True(t.RunningTransitions == 0, "done");
            t.Changed = false;
            Step(t, root, 1);
            Assert.True(!t.Changed, "nothing changes after the end");
        });

        Program.Add("transitions: going back mid-way is shortened (reversing rule)", () =>
        {
            (UiTree t, int root) = Make(Box, "<ui:VisualElement name=\"b\" class=\"b\" />");
            int b = t.FindByName(root, "b");
            Hover(t, b, true);
            Step(t, root, 0);
            Step(t, root, 0.25);
            Assert.Near(0.75f, t.BackgroundColor[b].R, "a quarter of the way");
            Hover(t, b, false);
            Step(t, root, 0);
            Assert.Near(0.75f, t.BackgroundColor[b].R, "back from where it was");
            Step(t, root, 0.125);
            Assert.Near(0.875f, t.BackgroundColor[b].R, "half of the shortened way (0.25 s)", 0.01f);
            Step(t, root, 0.13);
            Assert.True(t.BackgroundColor[b].R == 1 && t.RunningTransitions == 0, "back at red after 0.25 s");
        });

        Program.Add("transitions: delay, shorthand, display none, several properties", () =>
        {
            (UiTree t, int root) = Make(".b { width: 100px; opacity: 1; scale: 1 1; transition: opacity 1s linear 0.5s, scale 0.5s linear; } " +
                                        ".b:hover { opacity: 0; scale: 2 2; } .h { display: none; }", "<ui:VisualElement name=\"b\" class=\"b\" />");
            int b = t.FindByName(root, "b");
            Hover(t, b, true);
            Step(t, root, 0);
            Assert.True(t.RunningTransitions == 2, "two transitions: " + t.RunningTransitions);
            Step(t, root, 0.25);
            Assert.Near(1, t.Opacity[b], "opacity waits for its delay");
            Assert.Near(1.5f, t.ScaleX[b], "scale moves at once");
            Step(t, root, 0.75);
            Assert.Near(0.5f, t.Opacity[b], "opacity half way after delay");
            Assert.Near(2, t.ScaleX[b], "scale done");
            // hidden: the new value applies at once and the running transition is cancelled
            t.AddClass(b, "h");
            Hover(t, b, false);
            Step(t, root, 0);
            Assert.True(t.RunningTransitions == 0 && t.Opacity[b] == 1, "display none jumps: " + t.RunningTransitions);
        });

        Program.Add("transitions: width animates through layout; inherited colour flows to children", () =>
        {
            (UiTree t, int root) = Make(".p { width: 100px; height: 30px; color: rgb(0, 0, 0); transition: width 1s linear, color 1s linear; } " +
                                        ".p:hover { width: 200px; color: rgb(255, 255, 255); }",
                "<ui:VisualElement name=\"p\" class=\"p\"><ui:Label name=\"l\" text=\"x\" /></ui:VisualElement>");
            int p = t.FindByName(root, "p"), l = t.FindByName(root, "l");
            Hover(t, p, true);
            Step(t, root, 0);
            Step(t, root, 0.5);
            Assert.Near(150, t.LayoutW[p], "laid out half way");
            Assert.Near(0.5f, t.Color[p].R, "own colour half way");
            Assert.Near(0.5f, t.Color[l].R, "the child follows the inherited colour");
            Step(t, root, 0.6);
            Assert.Near(200, t.LayoutW[p], "full width");
            Assert.Near(1, t.Color[l].R, "child at the end colour");
        });

        Program.Add("transitions: hovering animated buttons allocates nothing", () =>
        {
            var sb = new StringBuilder();
            for (int i = 0; i < 20; i++)
            {
                sb.Append("<ui:Button class=\"btn\" text=\"B\" />");
            }

            (UiTree t, int root) = Make(".btn { width: 60px; height: 20px; background-color: rgb(40, 40, 40); scale: 1 1; " +
                                        "transition: background-color 0.15s ease-out-cubic, scale 0.1s; } " +
                                        ".btn:hover { background-color: rgb(80, 80, 80); scale: 1.05 1.05; }", sb.ToString());
            void Round()
            {
                for (int c = t.FirstChild[root], k = 0; c >= 0; c = t.NextSibling[c], k++)
                {
                    Hover(t, c, true);
                    Step(t, root, 0.016);
                    Hover(t, c, false);
                    Step(t, root, 0.016);
                }

                for (int k = 0; k < 20; k++)
                {
                    Step(t, root, 0.016);
                }
            }

            Round();
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 5; i++)
            {
                Round();
            }

            long bytes = GC.GetAllocatedBytesForCurrentThread() - a0;
            Assert.True(bytes == 0, "allocated " + bytes);
            Assert.True(t.RunningTransitions == 0, "all finished");
        });
    }
}
