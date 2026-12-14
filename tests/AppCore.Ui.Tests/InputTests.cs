using System;
using System.Text;

namespace NexusStudio.AppCore.Ui.Tests;

internal static class InputTests
{
    private sealed class Screen
    {
        public UiTree T = null!;
        public int Root;
        public float W, H;
        public UiInput Input = null!;
        public readonly TestPlatform Platform = new();

        public int Find(string name) => T.FindByName(Root, name);

        public void Frame()
        {
            UiControls.UpdateLists(T);
            UiStyle.Update(T, Root);
            UiLayout.Run(T, Root, W, H, 1);
            if (UiControls.AfterLayout(T))
            {
                UiControls.UpdateLists(T);
                UiStyle.Update(T, Root);
                UiLayout.Run(T, Root, W, H, 1);
                UiControls.AfterLayout(T);
            }

            Input.Update();
        }

        public void Tick(double seconds)
        {
            Input.Time += seconds;
            Frame();
        }

        public void Tap(float x, float y, bool touch = false)
        {
            Input.PointerDown(x, y, 1, touch);
            Input.PointerUp(x, y, 1, touch);
        }

        public void Type(string s) => Input.TextInput(Encoding.UTF8.GetBytes(s));
    }

    private sealed class TestPlatform : IUiPlatform
    {
        public bool Active;
        public int Stops;
        public string? Clipboard;

        public void SetTextInput(bool active, float x, float y, float width, float height)
        {
            Stops += Active && !active ? 1 : 0;
            Active = active;
        }

        public string? GetClipboard() => Clipboard;

        public void SetClipboard(ReadOnlySpan<char> text) => Clipboard = text.ToString();
    }

    private static Screen Make(string uss, string uxml, float w = 400, float h = 300)
    {
        var assets = new UiAssets(new MemoryAssetSource().Add("Assets/s.uss", uss).Add("Assets/s.uxml",
            "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><Style src=\"s.uss\" />" + uxml + "</ui:UXML>"));
        var s = new Screen { T = new UiTree { Fonts = new UiFontSet(RenderTests.TestFont()) }, W = w, H = h };
        s.Root = s.T.Create();
        s.T.SetSize(s.Root, Length.Px(w), Length.Px(h));
        s.T.AddStyleSheet(s.Root, UiTheme.Default);
        Uxml.CloneTree(s.T, s.Root, assets.LoadUxml("Assets/s.uxml")!, assets, UiElementRegistry.CreateDefault());
        s.Input = new UiInput(s.T, s.Root) { Platform = s.Platform, Time = 1 };
        s.Frame();
        return s;
    }

    private static float CX(UiTree t, int e) => t.AbsX[e] + t.LayoutW[e] / 2;

    private static float CY(UiTree t, int e) => t.AbsY[e] + t.LayoutH[e] / 2;

    public static void Register()
    {
        Program.Add("input: fingers come with their ids and the element they went down on", () =>
        {
            Screen s = Make(".a { width: 100px; height: 100px; } .b { width: 100px; height: 100px; }",
                "<ui:VisualElement name=\"a\" class=\"a\" /><ui:VisualElement name=\"b\" class=\"b\" />");
            UiTree t = s.T;
            int a = s.Find("a"), b = s.Find("b");
            EventReader pointers = Events<UiPointer>.Subscribe();
            try
            {
                s.Input.Finger(UiPointerKind.Down, 0, CX(t, a), CY(t, a));
                s.Input.Finger(UiPointerKind.Down, 1, CX(t, b), CY(t, b));
                s.Input.Finger(UiPointerKind.Move, 0, CX(t, b), CY(t, b));
                s.Input.Finger(UiPointerKind.Up, 1, 5, 5);
                int n = 0;
                foreach (ref readonly UiPointer p in Events<UiPointer>.Read(pointers))
                {
                    switch (n++)
                    {
                        case 0: Assert.True(p.PointerId == 1 && p.Kind == UiPointerKind.Down && p.Touch && p.Target == t.Id(a), "first finger on a"); break;
                        case 1: Assert.True(p.PointerId == 2 && p.Target == t.Id(b), "second finger on b"); break;
                        case 2: Assert.True(p.PointerId == 1 && p.Kind == UiPointerKind.Move && p.Target == t.Id(a), "a finger's move names where it went down"); break;
                        case 3: Assert.True(p.PointerId == 2 && p.Kind == UiPointerKind.Up && p.Target == t.Id(b), "up names it too"); break;
                    }
                }

                Assert.True(n == 4, "four finger events, got " + n);
                Assert.True((t.Pseudo[a] & PseudoState.Active) == 0, "fingers alone do not press anything: the pointer does");
            }
            finally
            {
                Events<UiPointer>.Unsubscribe(ref pointers);
            }
        });

        Program.Add("input: picking follows picking-mode, overflow, offsets and transforms", () =>
        {
            var t = new UiTree();
            int root = t.Create();
            t.SetSize(root, Length.Px(200), Length.Px(200));
            int box = t.Create();
            t.AppendChild(root, box);
            t.SetSize(box, Length.Px(100), Length.Px(100));
            t.Overflow[box] = Overflow.Hidden;
            int child = t.Create();
            t.AppendChild(box, child);
            t.SetSize(child, Length.Px(150), Length.Px(20));
            UiLayout.Run(t, root, 200, 200, 1);
            Assert.True(UiHit.Pick(t, root, 50, 10) == child, "child on top");
            Assert.True(UiHit.Pick(t, root, 120, 10) == root, "clipped part of the child is not hit: " + UiHit.Pick(t, root, 120, 10));
            Assert.True(UiHit.Pick(t, root, 50, 50) == box, "box below the child");
            t.Picking[box] = PickingMode.Ignore;
            Assert.True(UiHit.Pick(t, root, 50, 50) == root, "ignored box passes through");
            Assert.True(UiHit.Pick(t, root, 50, 10) == child, "children of an ignored box still pick");
            t.Picking[box] = PickingMode.Position;
            t.SetOffset(child, 0, 50);
            Assert.True(UiHit.Pick(t, root, 50, 10) == box && UiHit.Pick(t, root, 50, 60) == child, "offset moves the child");
            t.SetOffset(child, 0, 0);
            t.Rotate[box] = 90; // about the centre: the 150x20 child now stands upright on the right... clipped by the box
            Assert.True(UiHit.Pick(t, root, 90, 50) == child, "rotated child at its new place: " + UiHit.Pick(t, root, 90, 50));
            Assert.True(UiHit.Pick(t, root, 50, 10) == box, "old place of the child is the box");
            t.Rotate[box] = 0;
            t.Display[child] = Display.None;
            Assert.True(UiHit.Pick(t, root, 50, 10) == box, "display none is not picked");
        });

        Program.Add("input: hover on the chain, :active on the pressed button, click on release inside", () =>
        {
            Screen s = Make(".b:hover { color: red; } .b:active { color: blue; } .p:hover { color: green; }",
                "<ui:VisualElement name=\"p\" class=\"p\"><ui:Button name=\"b\" class=\"b\" text=\"Go\" style=\"width: 80px; height: 30px;\" /></ui:VisualElement>");
            UiTree t = s.T;
            int b = s.Find("b"), p = s.Find("p");
            EventReader clicks = Events<UiClick>.Subscribe();
            try
            {
                s.Input.PointerMove(CX(t, b), CY(t, b));
                Assert.True((t.Pseudo[b] & PseudoState.Hover) != 0 && (t.Pseudo[p] & PseudoState.Hover) != 0, "hover on button and parent");
                s.Input.PointerDown(CX(t, b), CY(t, b), 1, false);
                Assert.True((t.Pseudo[b] & PseudoState.Active) != 0 && (t.Pseudo[p] & PseudoState.Active) == 0, ":active only on the button");
                s.Input.PointerUp(CX(t, b), CY(t, b), 1, false);
                Assert.True((t.Pseudo[b] & PseudoState.Active) == 0, "active cleared");
                int n = 0;
                foreach (ref readonly UiClick c in Events<UiClick>.Read(clicks))
                {
                    Assert.True(c.Is(t, b), "click on the button");
                    n++;
                }

                Assert.True(n == 1, "one click, got " + n);
                // released outside: no click
                s.Input.PointerDown(CX(t, b), CY(t, b), 1, false);
                s.Input.PointerMove(300, 250);
                Assert.True((t.Pseudo[b] & PseudoState.Hover) == 0, "hover left");
                s.Input.PointerUp(300, 250, 1, false);
                Assert.True(Events<UiClick>.Read(clicks).Count == 0, "no click outside");
                // touch: hover goes away after the finger lifts
                s.Tap(CX(t, b), CY(t, b), touch: true);
                Assert.True((t.Pseudo[b] & PseudoState.Hover) == 0, "no sticky hover after touch");
                Assert.True(Events<UiClick>.Read(clicks).Count == 1, "tap clicks");
                // disabled: nothing
                t.SetEnabled(p, false);
                Assert.True(t.IsDisabled(b), "descendant disabled");
                s.Tap(CX(t, b), CY(t, b));
                Assert.True(Events<UiClick>.Read(clicks).Count == 0, "disabled button does not click");
                t.SetEnabled(p, true);
                Assert.True(!t.IsDisabled(b), "enabled again");
            }
            finally
            {
                Events<UiClick>.Unsubscribe(ref clicks);
            }
        });

        Program.Add("input: toggle and slider", () =>
        {
            Screen s = Make("", "<ui:Toggle name=\"tg\" label=\"Sound\" style=\"width: 300px;\" />" +
                                "<ui:Slider name=\"sl\" low-value=\"0\" high-value=\"100\" value=\"20\" style=\"width: 216px;\" />" +
                                "<ui:SliderInt name=\"si\" low-value=\"0\" high-value=\"4\" style=\"width: 216px;\" />");
            UiTree t = s.T;
            int tg = s.Find("tg"), sl = s.Find("sl"), si = s.Find("si");
            Assert.True(t.HasClass(tg, "unity-toggle") && t.HasClass(t.FirstChild[tg], "unity-base-field__label"), "toggle structure");
            EventReader values = Events<UiValueChanged>.Subscribe();
            try
            {
                s.Tap(CX(t, tg), CY(t, tg));
                Assert.True(UiControls.GetToggle(t, tg) && (t.Pseudo[tg] & PseudoState.Checked) != 0, "checked after a click");
                int input = t.Toggles[t.ControlSlot[tg]].Input;
                Assert.True((t.Pseudo[input] & PseudoState.Checked) != 0, ":checked on the input too");
                s.Tap(CX(t, tg), CY(t, tg));
                Assert.True(!UiControls.GetToggle(t, tg), "unchecked again");
                Assert.True(Events<UiValueChanged>.Read(values).Count == 2, "two changes");

                ref UiSliderState st = ref t.Sliders[t.ControlSlot[sl]];
                float dw = t.LayoutW[st.Dragger];
                Assert.Near(0.2f * (t.LayoutW[st.DragContainer] - dw), t.OffsetX[st.Dragger], "dragger placed for 20", 0.5f);
                float x0 = t.AbsX[st.DragContainer], w = t.LayoutW[st.DragContainer];
                float y = CY(t, st.DragContainer);
                s.Input.PointerDown(x0 + dw / 2 + (w - dw) * 0.5f, y, 1, false);
                Assert.Near(50, UiControls.GetSlider(t, sl), "jump to the pointer", 0.6f);
                s.Input.PointerMove(x0 + w + 40, y);
                Assert.Near(100, UiControls.GetSlider(t, sl), "drag past the end clamps");
                s.Input.PointerUp(x0 + w + 40, y, 1, false);
                s.Frame();
                Assert.Near(t.LayoutW[st.DragContainer] - dw, t.OffsetX[st.Dragger], "dragger at the end", 0.5f);

                ref UiSliderState si2 = ref t.Sliders[t.ControlSlot[si]];
                float xi = t.AbsX[si2.DragContainer], wi = t.LayoutW[si2.DragContainer];
                s.Tap(xi + dw / 2 + (wi - dw) * 0.6f, CY(t, si2.DragContainer));
                Assert.True(UiControls.GetSlider(t, si) == 2, "SliderInt rounds: " + UiControls.GetSlider(t, si));
            }
            finally
            {
                Events<UiValueChanged>.Unsubscribe(ref values);
            }
        });

        Program.Add("input: text field editing, selection, clipboard, password, max length, filters", () =>
        {
            Screen s = Make("", "<ui:TextField name=\"tf\" style=\"width: 200px;\" placeholder-text=\"Name\" />" +
                                "<ui:TextField name=\"pw\" password=\"true\" max-length=\"5\" style=\"width: 200px;\" />" +
                                "<ui:IntegerField name=\"num\" value=\"7\" style=\"width: 200px;\" />");
            UiTree t = s.T;
            int tf = s.Find("tf"), pw = s.Find("pw"), num = s.Find("num");
            ref UiTextFieldState f = ref t.TextFields[t.ControlSlot[tf]];
            Assert.True(t.TextOf(f.TextElement).SequenceEqual("Name") && t.HasClass(f.Input, UiControls.PlaceholderClass), "placeholder shown");
            EventReader changes = Events<UiTextChanged>.Subscribe();
            EventReader submits = Events<UiSubmit>.Subscribe();
            try
            {
                s.Tap(CX(t, f.Input), CY(t, f.Input));
                Assert.True(s.Input.Focused == f.Input && (t.Pseudo[f.Input] & PseudoState.Focus) != 0 && s.Platform.Active, "focused, IME on");
                s.Type("hello");
                Assert.True(UiControls.GetTextFieldValue(t, tf).SequenceEqual("hello") && !t.HasClass(f.Input, UiControls.PlaceholderClass), "typed");
                s.Input.KeyDown(UiKey.Backspace, 0);
                s.Input.KeyDown(UiKey.Left, 0);
                s.Input.KeyDown(UiKey.Left, 0);
                s.Type("X");
                Assert.True(UiControls.GetTextFieldValue(t, tf).SequenceEqual("heXll"), "insert in the middle: " + UiControls.GetTextFieldValue(t, tf).ToString());
                s.Input.KeyDown(UiKey.End, 0);
                s.Input.KeyDown(UiKey.Left, UiMods.Shift);
                s.Input.KeyDown(UiKey.Left, UiMods.Shift);
                Assert.True(t.Caret.Index == 3 && t.Caret.Anchor == 5, "shift selects");
                s.Input.KeyDown(UiKey.C, 0x40);
                Assert.True(s.Platform.Clipboard == "ll", "copied: " + s.Platform.Clipboard);
                s.Type("p");
                Assert.True(UiControls.GetTextFieldValue(t, tf).SequenceEqual("heXp"), "typing replaces the selection");
                s.Input.KeyDown(UiKey.A, 0x40);
                s.Input.KeyDown(UiKey.V, 0x40);
                Assert.True(UiControls.GetTextFieldValue(t, tf).SequenceEqual("ll"), "select all + paste");
                s.Input.KeyDown(UiKey.Return, 0);
                Assert.True(Events<UiSubmit>.Read(submits).Count == 1, "enter submits");
                Assert.True(s.Input.Focused == -1 && !s.Platform.Active, "enter closes the keyboard");
                s.Tap(CX(t, f.Input), CY(t, f.Input));
                Assert.True(Events<UiTextChanged>.Read(changes).Count >= 5, "changes reported");

                // caret drawn as a quad; selection too
                var list = new UiDrawList();
                var r = new UiRenderer();
                s.Frame();
                r.Build(t, s.Root, list);
                int plain = list.QuadCount;
                s.Input.KeyDown(UiKey.A, 0x40);
                s.Frame();
                r.Build(t, s.Root, list);
                Assert.True(list.QuadCount == plain, "selection replaces the caret: " + plain + " vs " + list.QuadCount);

                // password with max length
                ref UiTextFieldState p = ref t.TextFields[t.ControlSlot[pw]];
                int stops = s.Platform.Stops;
                s.Tap(CX(t, p.Input), CY(t, p.Input));
                Assert.True(s.Input.Focused == p.Input && (t.Pseudo[f.Input] & PseudoState.Focus) == 0, "focus moved");
                Assert.True(s.Platform.Stops == stops && s.Platform.Active, "the keyboard stays up from field to field");
                s.Type("secret!");
                Assert.True(UiControls.GetTextFieldValue(t, pw).SequenceEqual("secre"), "max length 5");
                Assert.True(t.TextOf(p.TextElement).SequenceEqual("*****"), "masked: " + t.TextOf(p.TextElement).ToString());
                s.Input.KeyDown(UiKey.A, 0x40);
                s.Input.KeyDown(UiKey.C, 0x40);
                Assert.True(s.Platform.Clipboard == "ll", "password is not copied");

                // integer field: digits only, minus first
                ref UiTextFieldState n = ref t.TextFields[t.ControlSlot[num]];
                s.Tap(CX(t, n.Input), CY(t, n.Input));
                s.Type("4a-2");
                Assert.True(UiControls.GetTextFieldValue(t, num).SequenceEqual("742"), "integer filter: " + UiControls.GetTextFieldValue(t, num).ToString());
                s.Input.KeyDown(UiKey.Home, 0);
                s.Type("-");
                Assert.True(UiControls.GetTextFieldValue(t, num).SequenceEqual("-742"), "minus at the start");

                // IME composition is shown at the caret, then committed
                s.Input.Composition(Encoding.UTF8.GetBytes("日本"), 2);
                Assert.True(t.TextOf(n.TextElement).SequenceEqual("-日本742"), "composition shown: " + t.TextOf(n.TextElement).ToString());
                Assert.True(UiControls.GetTextFieldValue(t, num).SequenceEqual("-742"), "not in the value yet");
                s.Input.Composition(ReadOnlySpan<byte>.Empty, 0);
                Assert.True(t.TextOf(n.TextElement).SequenceEqual("-742"), "composition cleared");

                // a click elsewhere blurs and stops text input
                s.Tap(390, 290);
                Assert.True(s.Input.Focused == -1 && !s.Platform.Active && t.Caret.Element == -1, "blurred");
            }
            finally
            {
                Events<UiTextChanged>.Unsubscribe(ref changes);
                Events<UiSubmit>.Unsubscribe(ref submits);
            }
        });

        Program.Add("input: caret blinks and keeps itself in view", () =>
        {
            Screen s = Make("", "<ui:TextField name=\"tf\" style=\"width: 80px;\" />");
            UiTree t = s.T;
            ref UiTextFieldState f = ref t.TextFields[t.ControlSlot[t.FindByName(s.Root, "tf")]];
            s.Tap(CX(t, f.Input), CY(t, f.Input));
            s.Type("abcdefghijklmnopqrstuvwxyz");
            s.Frame();
            Assert.True(t.Caret.Visible, "visible after typing");
            Assert.True(f.Scroll > 0 && t.OffsetX[f.TextElement] < 0, "text scrolled to the caret: " + f.Scroll);
            Assert.True(s.Input.NextWake > s.Input.Time && s.Input.NextWake <= s.Input.Time + 0.5, "blink scheduled");
            s.Tick(0.6);
            Assert.True(!t.Caret.Visible, "blinked off");
            s.Input.KeyDown(UiKey.Home, 0);
            s.Frame();
            Assert.True(f.Scroll < 0.01f, "back to the start: " + f.Scroll);
        });

        Program.Add("input: scroll view drags by touch past a threshold, cancels the press, flings and clamps", () =>
        {
            var items = new StringBuilder();
            for (int i = 0; i < 20; i++)
            {
                items.Append("<ui:Button name=\"i").Append(i).Append("\" text=\"Item\" style=\"height: 40px; margin: 0;\" />");
            }

            Screen s = Make("", "<ui:ScrollView name=\"sv\" style=\"height: 200px; width: 200px;\">" + items + "</ui:ScrollView>");
            UiTree t = s.T;
            int sv = s.Find("sv");
            ref UiScrollState st = ref t.ScrollViews[t.ControlSlot[sv]];
            Assert.Near(600, st.MaxY, "max scroll");
            EventReader clicks = Events<UiClick>.Subscribe();
            try
            {
                s.Input.PointerDown(100, 150, 1, true);
                int pressed = s.Input.Pressed;
                Assert.True(pressed >= 0, "item pressed");
                s.Input.Time += 0.016;
                s.Input.PointerMove(100, 145);
                Assert.True(st.Y == 0 && s.Input.Pressed == pressed, "below the threshold nothing moves");
                for (int k = 1; k <= 10; k++)
                {
                    s.Input.Time += 0.016;
                    s.Input.PointerMove(100, 145 - k * 10);
                }

                Assert.Near(105, st.Y, "content follows the finger", 0.01f);
                Assert.True(s.Input.Pressed == -1 && (t.Pseudo[pressed] & PseudoState.Active) == 0, "press cancelled by scrolling");
                Assert.Near(-st.Y, t.OffsetY[st.Content], "content offset", 0.02f);
                s.Input.PointerUp(100, 45, 1, true);
                Assert.True(Events<UiClick>.Read(clicks).Count == 0, "no click after a drag");
                Assert.True(st.Moving && st.VelocityY > 300, "fling: " + st.VelocityY);
                float before = st.Y;
                for (int k = 0; k < 300 && st.Moving; k++)
                {
                    s.Tick(0.016);
                }

                Assert.True(!st.Moving && st.Y > before && st.Y <= 600, "inertia carried on and stopped: " + st.Y);
                Assert.True(!s.Input.Animating, "nothing animates any more");

                // wheel: 18 per notch, clamped
                ScrollAt(s, sv, 0);
                s.Input.Wheel(100, 100, 0, -2);
                Assert.Near(36, st.Y, "wheel down");
                s.Input.Wheel(100, 100, 0, 5);
                Assert.Near(0, st.Y, "wheel up clamps");

                // an item off the viewport is not picked; one scrolled into it is
                ScrollAt(s, sv, 400);
                int under = UiHit.Pick(t, s.Root, 100, 20);
                Assert.True(under == s.Find("i10"), "picked through the scroll offset: " + under);
            }
            finally
            {
                Events<UiClick>.Unsubscribe(ref clicks);
            }
        });

        Program.Add("input: elastic scroll stretches past the end and springs back", () =>
        {
            Screen s = Make("", "<ui:ScrollView name=\"sv\" touch-scroll-type=\"Elastic\" style=\"height: 100px;\">" +
                                "<ui:VisualElement style=\"height: 300px;\" /></ui:ScrollView>");
            UiTree t = s.T;
            ref UiScrollState st = ref t.ScrollViews[t.ControlSlot[s.Find("sv")]];
            s.Input.PointerDown(50, 20, 1, true);
            for (int k = 1; k <= 8; k++)
            {
                s.Input.Time += 0.016;
                s.Input.PointerMove(50, 20 + k * 15);
            }

            Assert.True(st.Y < 0 && st.Y > -120, "stretched with resistance: " + st.Y);
            s.Input.Time += 0.2;
            s.Input.PointerUp(50, 140, 1, true);
            Assert.True(st.Moving, "springs back");
            for (int k = 0; k < 200 && st.Moving; k++)
            {
                s.Tick(0.016);
            }

            Assert.Near(0, st.Y, "back at the top", 0.01f);
        });

        Program.Add("input: safe layer is padded by the safe area", () =>
        {
            Screen s = Make("", "<SafeLayer xmlns=\"NexusStudio.AppCore.Ui\" name=\"safe\"><ui:VisualElement name=\"in\" style=\"flex-grow: 1;\" /></SafeLayer>" +
                                "<FullLayer xmlns=\"NexusStudio.AppCore.Ui\" name=\"full\" />");
            UiTree t = s.T;
            t.SetSafeArea(10, 30, 0, 20);
            s.Frame();
            int safe = s.Find("safe"), inner = s.Find("in"), full = s.Find("full");
            Assert.True(safe >= 0 && full >= 0, "layers built");
            Assert.Near(400, t.LayoutW[safe], "layer is full size");
            Assert.Near(10, t.AbsX[inner], "content inset left");
            Assert.Near(30, t.AbsY[inner], "content inset top");
            Assert.Near(250, t.LayoutH[inner], "content height");
            Assert.Near(300, t.LayoutH[full], "full layer");
            Assert.True(UiHit.Pick(t, s.Root, 5, 5) == s.Root, "layers do not take the pointer");
        });

        Program.Add("input: pointer, drag, scroll and typing allocate nothing", () =>
        {
            var items = new StringBuilder();
            for (int i = 0; i < 30; i++)
            {
                items.Append("<ui:Button class=\"it\" text=\"Item\" />");
            }

            Screen s = Make(".it { height: 30px; } .it:hover { color: red; } .it:active { color: blue; }",
                "<ui:Slider name=\"sl\" high-value=\"1\" style=\"width: 200px;\" /><ui:TextField name=\"tf\" style=\"width: 200px;\" />" +
                "<ui:ScrollView name=\"sv\" style=\"height: 150px;\">" + items + "</ui:ScrollView>", 400, 400);
            UiTree t = s.T;
            EventReader clicks = Events<UiClick>.Subscribe(), values = Events<UiValueChanged>.Subscribe(), texts = Events<UiTextChanged>.Subscribe();
            try
            {
                int drag = t.Sliders[t.ControlSlot[s.Find("sl")]].DragContainer;
                int field = t.TextFields[t.ControlSlot[s.Find("tf")]].Input;
                byte[] letter = Encoding.UTF8.GetBytes("a");
                var list = new UiDrawList();
                var r = new UiRenderer();
                void Round()
                {
                    for (int k = 0; k < 40; k++)
                    {
                        s.Input.PointerMove(20 + k * 5, 200 + k);
                    }

                    s.Input.PointerDown(CX(t, drag), CY(t, drag), 1, false);
                    for (int k = 0; k < 20; k++)
                    {
                        s.Input.PointerMove(t.AbsX[drag] + k * 10, CY(t, drag));
                    }

                    s.Input.PointerUp(10, CY(t, drag), 1, false);
                    s.Tap(CX(t, field), CY(t, field));
                    for (int k = 0; k < 10; k++)
                    {
                        s.Input.TextInput(letter);
                    }

                    s.Input.KeyDown(UiKey.A, 0x40);
                    s.Input.KeyDown(UiKey.Backspace, 0);
                    s.Input.PointerDown(100, 250, 1, true);
                    for (int k = 1; k < 30; k++)
                    {
                        s.Input.Time += 0.016;
                        s.Input.PointerMove(100, 250 - k * 6);
                    }

                    s.Input.PointerUp(100, 76, 1, true);
                    for (int k = 0; k < 40; k++)
                    {
                        s.Tick(0.016);
                        r.Build(t, s.Root, list);
                    }

                    s.Input.Wheel(100, 250, 0, 3);
                    Events<UiClick>.Read(clicks);
                    Events<UiValueChanged>.Read(values);
                    Events<UiTextChanged>.Read(texts);
                }

                Round();
                Round();
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 20; i++)
                {
                    Round();
                }

                long bytes = GC.GetAllocatedBytesForCurrentThread() - a0;
                Assert.True(bytes == 0, "allocated " + bytes + " bytes");
            }
            finally
            {
                Events<UiClick>.Unsubscribe(ref clicks);
                Events<UiValueChanged>.Unsubscribe(ref values);
                Events<UiTextChanged>.Unsubscribe(ref texts);
            }
        });
    }

    // ---- list view data: a static table, as an app keeps it
    private static readonly int[] Values = new int[10000];
    private static int binds;

    private static void MakeRow(UiTree t, int list, int row)
    {
        int label = t.Create();
        t.AddClass(label, "unity-text-element");
        t.AddClass(label, "unity-label");
        t.HasMeasure[label] = true;
        t.Measure ??= UiText.Measure;
        t.AppendChild(row, label);
    }

    private static void BindRow(UiTree t, int list, int row, int index)
    {
        Span<char> b = stackalloc char[24];
        "Row ".AsSpan().CopyTo(b);
        Values[index].TryFormat(b.Slice(4), out int n);
        t.SetTextChars(t.FirstChild[row], b.Slice(0, 4 + n));
        binds++;
    }

    public static void RegisterLists()
    {
        Program.Add("list view: a pool of rows covers the viewport, rows are recycled and rebound while scrolling", () =>
        {
            for (int i = 0; i < Values.Length; i++)
            {
                Values[i] = i;
            }

            Screen s = Make("", "<ui:ListView name=\"lv\" fixed-item-height=\"40\" show-alternating-row-backgrounds=\"ContentOnly\" style=\"height: 200px; width: 300px;\" />");
            UiTree t = s.T;
            int lv = s.Find("lv");
            int before = t.AliveCount;
            unsafe
            {
                UiControls.SetListItems(t, lv, Values.Length, &MakeRow, &BindRow);
            }

            s.Frame();
            ref UiListState st = ref t.Lists[t.ControlSlot[lv]];
            ref UiScrollState sv = ref t.ScrollViews[t.ControlSlot[st.Scroll]];
            Assert.True(st.PoolCount == 7, "200 / 40 + 2 rows: " + st.PoolCount);
            Assert.True(t.AliveCount - before == 14, "two elements per row, nothing else: " + (t.AliveCount - before));
            Assert.Near(10000 * 40 - 200, sv.MaxY, "content as tall as all rows", 1);
            Assert.True(t.TextOf(t.FirstChild[st.Pool[0]]).SequenceEqual("Row 0"), "first row bound");
            Assert.True(t.HasClass(st.Pool[1], "unity-collection-view__item--alternative-background"), "odd rows alternate");

            // one row down: one bind
            binds = 0;
            UiControls.ScrollTo(t, st.Scroll, 0, 40);
            s.Frame();
            Assert.True(binds == 1, "one row rebound, got " + binds);
            // far away: the rows show the right indices at the right places
            UiControls.ScrollToIndex(t, lv, 5000);
            s.Frame();
            int top = UiHit.Pick(t, s.Root, 150, 10);
            int row = top;
            while (row >= 0 && !t.HasClass(row, "unity-list-view__item"))
            {
                row = t.Parent[row];
            }

            Assert.True(row >= 0 && UiControls.IndexOfRow(t, lv, row) == 5000, "row 5000 at the top: " + (row >= 0 ? UiControls.IndexOfRow(t, lv, row) : -2));
            Assert.True(t.TextOf(t.FirstChild[row]).SequenceEqual("Row 5000"), "bound text");

            // tap selects; the selection follows the index, not the element
            EventReader sel = Events<UiSelectionChanged>.Subscribe();
            EventReader items = Events<UiItemClicked>.Subscribe();
            try
            {
                s.Tap(150, 50);
                Assert.True(UiControls.GetSelectedIndex(t, lv) == 5001, "selected 5001: " + UiControls.GetSelectedIndex(t, lv));
                Assert.True(Events<UiSelectionChanged>.Read(sel).Count == 1 && Events<UiItemClicked>.Read(items).Count == 1, "events");
                UiControls.ScrollToIndex(t, lv, 100);
                s.Frame();
                int selectedRows = 0;
                for (int k = 0; k < st.PoolCount; k++)
                {
                    selectedRows += t.HasClass(st.Pool[k], "unity-collection-view__item--selected") ? 1 : 0;
                }

                Assert.True(selectedRows == 0, "no recycled row keeps the selection");
                UiControls.ScrollToIndex(t, lv, 5000);
                s.Frame();
                selectedRows = 0;
                for (int k = 0; k < st.PoolCount; k++)
                {
                    selectedRows += t.HasClass(st.Pool[k], "unity-collection-view__item--selected") && st.Bound[k] == 5001 ? 1 : 0;
                }

                Assert.True(selectedRows == 1, "the selection is back with its row");
            }
            finally
            {
                Events<UiSelectionChanged>.Unsubscribe(ref sel);
                Events<UiItemClicked>.Unsubscribe(ref items);
            }

            // fewer rows than the pool: the rest are hidden
            UiControls.SetListCount(t, lv, 3);
            s.Frame();
            int visible = 0;
            for (int k = 0; k < st.PoolCount; k++)
            {
                visible += t.Hidden[st.Pool[k]] ? 0 : 1;
            }

            Assert.True(visible == 3 && sv.Y == 0, "3 rows shown, scroll back at the top: " + visible + ", " + sv.Y);

            // flinging through 10 000 rows allocates nothing
            UiControls.SetListCount(t, lv, Values.Length);
            s.Frame();
            var list = new UiDrawList();
            var r = new UiRenderer();
            void Fling()
            {
                s.Input.PointerDown(150, 180, 1, true);
                for (int k = 1; k < 20; k++)
                {
                    s.Input.Time += 0.016;
                    s.Input.PointerMove(150, 180 - k * 9);
                    s.Frame();
                }

                s.Input.PointerUp(150, 9, 1, true);
                for (int k = 0; k < 60; k++)
                {
                    s.Tick(0.016);
                    r.Build(t, s.Root, list);
                }
            }

            Fling();
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            binds = 0;
            for (int i = 0; i < 10; i++)
            {
                Fling();
            }

            long bytes = GC.GetAllocatedBytesForCurrentThread() - a0;
            Assert.True(bytes == 0, "allocated " + bytes);
            Assert.True(binds > 20 && sv.Y > 2000, "rows were recycled while flinging: " + binds + " binds, y " + sv.Y);
        });

        Program.Add("scroll view: rows outside the viewport are not drawn", () =>
        {
            var rows = new StringBuilder();
            for (int i = 0; i < 200; i++)
            {
                rows.Append("<ui:Label class=\"r\" text=\"Row\" />");
            }

            Screen s = Make(".r { height: 20px; background-color: red; }", "<ui:ScrollView style=\"height: 100px;\">" + rows + "</ui:ScrollView>");
            var list = new UiDrawList();
            var r = new UiRenderer();
            r.Build(s.T, s.Root, list);
            int culled = list.QuadCount;
            Assert.True(r.Culled >= 190, "rows culled: " + r.Culled);
            r.CullClipped = false;
            r.Build(s.T, s.Root, list);
            Assert.True(list.QuadCount > culled * 10, "without culling every row is drawn: " + list.QuadCount + " vs " + culled);
        });
    }

    private static void ScrollAt(Screen s, int sv, float y)
    {
        UiControls.ScrollTo(s.T, sv, 0, y);
        s.Frame();
    }
}
