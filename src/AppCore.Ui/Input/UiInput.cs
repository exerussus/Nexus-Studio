using System;
using System.Text;

namespace NexusStudio.AppCore.Ui;

/// <summary>Key codes the UI reacts to (SDL key codes, as the native core passes them).</summary>
public static class UiKey
{
    public const int Backspace = 0x08;
    public const int Tab = 0x09;
    public const int Return = 0x0D;
    public const int Escape = 0x1B;
    public const int Delete = 0x7F;
    public const int A = 'a', C = 'c', V = 'v', X = 'x';
    public const int Right = 0x4000004F;
    public const int Left = 0x40000050;
    public const int Down = 0x40000051;
    public const int Up = 0x40000052;
    public const int Home = 0x4000004A;
    public const int End = 0x4000004D;
    public const int KeypadEnter = 0x40000058;
}

/// <summary>Modifier bits (SDL_Keymod).</summary>
public static class UiMods
{
    public const uint Shift = 0x0003;
    public const uint Ctrl = 0x00C0;
    public const uint Alt = 0x0300;
    public const uint Gui = 0x0C00;
}

/// <summary>What the UI needs from the platform: the on-screen keyboard / IME and the clipboard. Called rarely.</summary>
public interface IUiPlatform
{
    /// <summary>Starts (or moves) text input with the caret box in root-space layout units, or stops it.</summary>
    void SetTextInput(bool active, float x, float y, float width, float height);

    string? GetClipboard();

    void SetClipboard(ReadOnlySpan<char> text);

    /// <summary>The mouse pointer: visible, hidden, or locked (hidden, kept in the window, relative motion).</summary>
    void SetCursor(UiCursor mode)
    {
    }
}

public enum UiCursor : byte
{
    Visible = 0,
    Hidden = 1,
    Locked = 2,
}

/// <summary>
/// Input of one tree: picks what is under the pointer, keeps :hover, :active, :focus and :checked, runs the
/// built-in controls (buttons, toggles, sliders, text fields, scroll views with inertia) and sends typed events
/// (<see cref="UiClick"/>, <see cref="UiValueChanged"/>, <see cref="UiTextChanged"/>...). Coordinates are layout
/// units of the root space. No allocations on pointer moves, drags or typing.
/// </summary>
public sealed class UiInput
{
    private const float ScrollThreshold = 10;
    private const float ScrollStopSpeed = 10;
    private const double CaretPeriod = 0.5;

    private readonly UiTree t;
    private readonly int root;

    /// <summary>Seconds; the host sets it before passing events and calling <see cref="Update"/>.</summary>
    public double Time;
    public IUiPlatform? Platform;
    /// <summary>Mouse drags scroll scroll views too (UI Toolkit scrolls them by touch only).</summary>
    public bool DragScrollWithMouse;
    public bool CaretBlink = true;
    /// <summary>Enter in a single-line field submits and drops the focus (the on-screen keyboard closes).</summary>
    public bool BlurOnSubmit = true;

    /// <summary>Leaf under the pointer, the pressed clickable, the focused text input (or -1).</summary>
    public int Hovered { get; private set; } = -1;
    public int Pressed { get; private set; } = -1;
    public int Focused { get; private set; } = -1;
    public float PointerX { get; private set; }
    public float PointerY { get; private set; }
    /// <summary>Something moves on its own (inertia, spring-back): keep drawing.</summary>
    public bool Animating { get; private set; }
    /// <summary>When the next frame is due for a timed change (caret blink), +inf = none.</summary>
    public double NextWake { get; private set; } = double.PositiveInfinity;

    private bool down, touch;
    private int dragSlider = -1, selecting = -1, pendingFocus = -1;
    private int scrollCandidate = -1;
    private bool scrolling, touchStopped;
    private float startX, startY, startScrollX, startScrollY;
    private double sampleTime;
    private float sampleX, sampleY;
    private double lastMove;
    private double lastUpdate = double.NaN;
    // text field state of the focused input (indices into the value)
    private int focusSlot = -1, caret, anchor;
    private double blinkStart;
    private bool imeDirty;

    public UiInput(UiTree tree, int root)
    {
        t = tree;
        this.root = root;
    }

    public UiTree Tree => t;

    // ------------------------------------------------------------------ pointer

    public void PointerMove(float x, float y)
    {
        PointerX = x;
        PointerY = y;
        if (Events<UiPointer>.HasReaders)
        {
            Events<UiPointer>.Write(new UiPointer(t, UiHit.Pick(t, root, x, y), UiPointerKind.Move, touch, 0, x, y, 0, 0));
        }

        if (dragSlider >= 0)
        {
            SliderFromPointer(dragSlider, x, y);
            return;
        }

        if (selecting >= 0)
        {
            int text = t.TextFields[selecting].TextElement;
            UiHit.ToLocal(t, text, x, y, out float lx, out float ly);
            caret = ValueIndex(selecting, UiTextGeometry.IndexAt(t, text, lx, ly));
            CaretMoved();
            return;
        }

        if (down && scrollCandidate >= 0 && (touch || DragScrollWithMouse) && DragScroll(x, y))
        {
            return;
        }

        if (!touch || down)
        {
            SetHover(UiHit.Pick(t, root, x, y));
        }
    }

    /// <summary>A button or a finger went down. <paramref name="button"/>: 1 = primary.</summary>
    public void PointerDown(float x, float y, int button, bool isTouch)
    {
        PointerX = x;
        PointerY = y;
        touch = isTouch;
        int hit = UiHit.Pick(t, root, x, y);
        if (Events<UiPointer>.HasReaders)
        {
            Events<UiPointer>.Write(new UiPointer(t, hit, UiPointerKind.Down, isTouch, button, x, y, 0, 0));
        }

        SetHover(hit);
        if (button != 1)
        {
            return;
        }

        down = true;
        int clickable = -1, focusable = -1, control = -1, scroll = -1;
        for (int a = hit; a >= 0; a = t.Parent[a])
        {
            if (clickable < 0 && (t.Interact[a] & UiInteract.Clickable) != 0)
            {
                clickable = a;
            }

            if (focusable < 0 && (t.Interact[a] & UiInteract.Focusable) != 0)
            {
                focusable = a;
            }

            if (control < 0 && t.ControlOwner[a] >= 0)
            {
                control = t.ControlOwner[a];
            }

            if (scroll < 0 && t.Control[a] == UiControl.ScrollView)
            {
                scroll = a;
            }
        }

        // a touch on a moving list stops it, and the next move scrolls without the threshold
        scrollCandidate = scroll >= 0 ? t.ControlSlot[scroll] : -1;
        touchStopped = false;
        if (scrollCandidate >= 0)
        {
            ref UiScrollState s = ref t.ScrollViews[scrollCandidate];
            touchStopped = s.Moving && isTouch;
            s.Moving = false;
            s.VelocityX = s.VelocityY = 0;
            startX = x;
            startY = y;
            startScrollX = s.X;
            startScrollY = s.Y;
            sampleTime = Time;
            sampleX = s.X;
            sampleY = s.Y;
        }

        if (control >= 0 && t.Control[control] == UiControl.Slider && !t.IsDisabled(control))
        {
            int slot = t.ControlSlot[control];
            if (UiHit.IsWithin(t, hit, t.Sliders[slot].DragContainer))
            {
                dragSlider = slot;
                scrollCandidate = -1;
                t.SetPseudoState(control, PseudoState.Active, true);
                SliderFromPointer(slot, x, y);
                return;
            }
        }

        if (focusable >= 0 && !t.IsDisabled(focusable))
        {
            if (isTouch)
            {
                pendingFocus = focusable; // on release, unless the touch turns into a scroll
            }
            else
            {
                Focus(focusable);
                if (focusSlot >= 0)
                {
                    selecting = focusSlot;
                    PlaceCaretAt(x, y, (UiMods.Shift & heldMods) != 0);
                }
            }
        }
        else if (Focused >= 0)
        {
            Blur();
        }

        if (clickable >= 0 && !t.IsDisabled(clickable))
        {
            Pressed = clickable;
            t.SetPseudoState(clickable, PseudoState.Active, true);
        }
    }

    public void PointerUp(float x, float y, int button, bool isTouch)
    {
        PointerX = x;
        PointerY = y;
        if (Events<UiPointer>.HasReaders)
        {
            Events<UiPointer>.Write(new UiPointer(t, UiHit.Pick(t, root, x, y), UiPointerKind.Up, isTouch, button, x, y, 0, 0));
        }

        if (button != 1)
        {
            return;
        }

        down = false;
        if (dragSlider >= 0)
        {
            t.SetPseudoState(t.Sliders[dragSlider].Root, PseudoState.Active, false);
            dragSlider = -1;
        }
        else if (scrolling)
        {
            ReleaseScroll();
        }
        else
        {
            if (pendingFocus >= 0)
            {
                int f = pendingFocus;
                Focus(f);
                if (focusSlot >= 0)
                {
                    PlaceCaretAt(x, y, false);
                }
            }

            if (Pressed >= 0)
            {
                int hit = UiHit.Pick(t, root, x, y);
                if (hit >= 0 && UiHit.IsWithin(t, hit, Pressed))
                {
                    Click(Pressed, hit, x, y);
                }
            }
        }

        if (Pressed >= 0)
        {
            t.SetPseudoState(Pressed, PseudoState.Active, false);
            Pressed = -1;
        }

        selecting = -1;
        pendingFocus = -1;
        scrollCandidate = -1;
        if (isTouch)
        {
            SetHover(-1);
        }
    }

    private readonly int[] fingerTarget = { -1, -1, -1, -1, -1, -1, -1, -1, -1, -1 };

    /// <summary>
    /// One finger of a touch screen (<paramref name="slot"/> 0..9): only reported as <see cref="UiPointer"/> with
    /// PointerId 1 + slot — the UI itself follows the pointer, which the first finger also moves.
    /// </summary>
    public void Finger(UiPointerKind kind, int slot, float x, float y)
    {
        if ((uint)slot >= (uint)fingerTarget.Length)
        {
            return;
        }

        if (kind == UiPointerKind.Down)
        {
            fingerTarget[slot] = UiHit.Pick(t, root, x, y);
        }

        if (Events<UiPointer>.HasReaders)
        {
            int target = fingerTarget[slot];
            Events<UiPointer>.Write(new UiPointer(t, target >= 0 && t.Alive[target] ? target : -1, kind, true, 0, x, y, 0, 0, 1 + slot));
        }

        if (kind == UiPointerKind.Up)
        {
            fingerTarget[slot] = -1;
        }
    }

    /// <summary>The pointer left the window: hover goes away.</summary>
    public void PointerLeave()
    {
        if (!down)
        {
            SetHover(-1);
        }
    }

    /// <summary>Mouse wheel at (x, y): positive dy = away from the user (scrolls up).</summary>
    public void Wheel(float x, float y, float dx, float dy)
    {
        int hit = UiHit.Pick(t, root, x, y);
        if (Events<UiPointer>.HasReaders)
        {
            Events<UiPointer>.Write(new UiPointer(t, hit, UiPointerKind.Wheel, false, 0, x, y, dx, dy));
        }

        for (int a = hit; a >= 0; a = t.Parent[a])
        {
            if (t.Control[a] != UiControl.ScrollView)
            {
                continue;
            }

            ref UiScrollState s = ref t.ScrollViews[t.ControlSlot[a]];
            float sx = dx, sy = dy;
            if (s.Mode == UiScrollMode.Horizontal && sx == 0)
            {
                sx = -sy; // a plain wheel scrolls a horizontal list
                sy = 0;
            }

            bool canY = UiControls.ScrollsY(s) && sy != 0 && (sy > 0 ? s.Y > 0 : s.Y < s.MaxY);
            bool canX = UiControls.ScrollsX(s) && sx != 0 && (sx < 0 ? s.X > 0 : s.X < s.MaxX);
            if (!canX && !canY)
            {
                continue; // the outer list takes what this one cannot
            }

            s.Moving = false;
            s.VelocityX = s.VelocityY = 0;
            if (canY)
            {
                s.Y = Math.Clamp(s.Y - sy * s.WheelSize, 0, s.MaxY);
            }

            if (canX)
            {
                s.X = Math.Clamp(s.X + sx * s.WheelSize, 0, s.MaxX);
            }

            UiControls.ApplyScroll(t, ref s);
            return;
        }
    }

    private void Click(int element, int target, float x, float y)
    {
        if (t.Control[element] == UiControl.Toggle)
        {
            UiControls.SetToggle(t, element, !UiControls.GetToggle(t, element));
            return;
        }

        int owner = t.ControlOwner[element];
        if (owner >= 0 && owner != element && t.Control[owner] == UiControl.ListView)
        {
            UiControls.ClickRow(t, owner, element);
            return;
        }

        Events<UiClick>.Write(new UiClick(t, element, target, x, y));
    }

    private void SetHover(int leaf)
    {
        if (leaf == Hovered)
        {
            return;
        }

        if ((t.PseudoUsed & PseudoState.Hover) != 0)
        {
            for (int a = Hovered; a >= 0; a = t.Parent[a])
            {
                if (leaf < 0 || !UiHit.IsWithin(t, leaf, a))
                {
                    t.SetPseudoState(a, PseudoState.Hover, false);
                }
            }

            for (int a = leaf; a >= 0; a = t.Parent[a])
            {
                t.SetPseudoState(a, PseudoState.Hover, true);
            }
        }

        Hovered = leaf;
    }

    // ------------------------------------------------------------------ slider

    private void SliderFromPointer(int slot, float x, float y)
    {
        ref UiSliderState s = ref t.Sliders[slot];
        UiHit.ToLocal(t, s.DragContainer, x, y, out float lx, out float ly);
        float r = s.Vertical
            ? (ly - t.LayoutH[s.Dragger] * 0.5f) / Math.Max(1, t.LayoutH[s.DragContainer] - t.LayoutH[s.Dragger])
            : (lx - t.LayoutW[s.Dragger] * 0.5f) / Math.Max(1, t.LayoutW[s.DragContainer] - t.LayoutW[s.Dragger]);
        r = Math.Clamp(r, 0, 1);
        if (s.Inverted)
        {
            r = 1 - r;
        }

        UiControls.SetSlider(t, s.Root, s.Low + r * (s.High - s.Low));
    }

    // ------------------------------------------------------------------ scroll views

    private bool DragScroll(float x, float y)
    {
        ref UiScrollState s = ref t.ScrollViews[scrollCandidate];
        float dx = UiControls.ScrollsX(s) ? x - startX : 0;
        float dy = UiControls.ScrollsY(s) ? y - startY : 0;
        if (!scrolling)
        {
            if (!touchStopped && dx * dx + dy * dy < ScrollThreshold * ScrollThreshold)
            {
                return false;
            }

            // from here on the finger moves the list: the press and the pending focus are off
            scrolling = true;
            pendingFocus = -1;
            if (Pressed >= 0)
            {
                t.SetPseudoState(Pressed, PseudoState.Active, false);
                Pressed = -1;
            }

            SetHover(-1);
            t.AddClass(s.Root, ScrollingClass);
        }

        float vw = UiControls.InnerW(t, s.Viewport), vh = UiControls.InnerH(t, s.Viewport);
        s.X = Drag(startScrollX - dx, s.MaxX, vw, s.Touch);
        s.Y = Drag(startScrollY - dy, s.MaxY, vh, s.Touch);
        UiControls.ApplyScroll(t, ref s);
        double dt = Time - sampleTime;
        if (dt > 0.001)
        {
            float vx = (float)((s.X - sampleX) / dt), vy = (float)((s.Y - sampleY) / dt);
            float k = (float)Math.Min(1, dt * 10);
            s.VelocityX += (vx - s.VelocityX) * k;
            s.VelocityY += (vy - s.VelocityY) * k;
            sampleTime = Time;
            sampleX = s.X;
            sampleY = s.Y;
        }

        lastMove = Time;
        return true;
    }

    private static readonly int ScrollingClass = UiNames.Intern("unity-scroll-view--scrolling");

    /// <summary>Offset for a drag to <paramref name="raw"/>: clamped, or with rubber-band resistance past the ends.</summary>
    private static float Drag(float raw, float max, float size, UiTouchScroll mode)
    {
        switch (mode)
        {
            case UiTouchScroll.Clamped:
                return Math.Clamp(raw, 0, max);
            case UiTouchScroll.Unrestricted:
                return raw;
        }

        float limit = Math.Max(1, size);
        if (raw < 0)
        {
            return -Band(-raw, limit);
        }

        return raw > max ? max + Band(raw - max, limit) : raw;
    }

    private static float Band(float over, float limit) => (1 - 1 / (over * 0.55f / limit + 1)) * limit;

    private void ReleaseScroll()
    {
        ref UiScrollState s = ref t.ScrollViews[scrollCandidate];
        scrolling = false;
        t.RemoveClass(s.Root, ScrollingClass);
        if (Time - lastMove > 0.1 || s.Deceleration <= 0)
        {
            s.VelocityX = s.VelocityY = 0; // the finger rested before lifting
        }

        s.SpringX = s.SpringY = 0;
        s.Moving = s.VelocityX != 0 || s.VelocityY != 0 || OutOfBounds(s);
        lastUpdate = Time;
    }

    private static bool OutOfBounds(in UiScrollState s) => s.Touch == UiTouchScroll.Elastic && (s.X < 0 || s.X > s.MaxX || s.Y < 0 || s.Y > s.MaxY);

    private void StepScroll(ref UiScrollState s, float dt)
    {
        StepAxis(ref s.X, ref s.VelocityX, ref s.SpringX, s.MaxX, s, dt);
        StepAxis(ref s.Y, ref s.VelocityY, ref s.SpringY, s.MaxY, s, dt);
        s.Moving = s.VelocityX != 0 || s.VelocityY != 0 || OutOfBounds(s);
        UiControls.ApplyScroll(t, ref s);
    }

    private static void StepAxis(ref float pos, ref float velocity, ref float spring, float max, in UiScrollState s, float dt)
    {
        bool elastic = s.Touch == UiTouchScroll.Elastic;
        if (elastic && (pos < 0 || pos > max))
        {
            // spring back to the end it went past (critically damped)
            velocity = 0;
            float target = pos < 0 ? 0 : max;
            pos = SmoothDamp(pos, target, ref spring, Math.Max(0.01f, s.Elasticity), dt);
            if (MathF.Abs(pos - target) < 0.1f)
            {
                pos = target;
                spring = 0;
            }

            return;
        }

        if (velocity == 0)
        {
            return;
        }

        // v(t) = v0 * r^t: exact integral over the step
        float r = Math.Clamp(s.Deceleration, 1e-4f, 0.9999f);
        float decay = MathF.Pow(r, dt);
        pos += velocity * (decay - 1) / MathF.Log(r);
        velocity *= decay;
        if (MathF.Abs(velocity) < ScrollStopSpeed)
        {
            velocity = 0;
        }

        if (s.Touch == UiTouchScroll.Clamped || (!elastic && s.Touch != UiTouchScroll.Unrestricted))
        {
            if (pos < 0 || pos > max)
            {
                pos = Math.Clamp(pos, 0, max);
                velocity = 0;
            }
        }
        else if (elastic && (pos < 0 || pos > max))
        {
            velocity = 0; // the spring takes over next step
            spring = 0;
        }
    }

    private static float SmoothDamp(float current, float target, ref float velocity, float smoothTime, float dt)
    {
        float omega = 2f / smoothTime;
        float x = omega * dt;
        float exp = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
        float change = current - target;
        float temp = (velocity + omega * change) * dt;
        velocity = (velocity - omega * temp) * exp;
        return target + (change + temp) * exp;
    }

    // ------------------------------------------------------------------ update

    /// <summary>Advances inertia and spring-back, the caret blink and the IME box. Call once per wake, after events.</summary>
    public void Update()
    {
        float dt = double.IsNaN(lastUpdate) ? 0 : (float)Math.Clamp(Time - lastUpdate, 0, 0.1);
        lastUpdate = Time;
        bool animating = false;
        for (int i = 0; i < t.ScrollViewCount; i++)
        {
            ref UiScrollState s = ref t.ScrollViews[i];
            if (!s.Moving || (scrolling && i == scrollCandidate))
            {
                continue;
            }

            if (dt > 0)
            {
                StepScroll(ref s, dt);
            }

            animating |= s.Moving;
        }

        Animating = animating;
        NextWake = double.PositiveInfinity;
        if (focusSlot >= 0)
        {
            bool visible = true;
            if (CaretBlink && caret == anchor)
            {
                double phase = (Time - blinkStart) / CaretPeriod;
                visible = ((long)Math.Floor(phase) & 1) == 0;
                NextWake = blinkStart + (Math.Floor(phase) + 1) * CaretPeriod;
            }

            if (t.Caret.Visible != visible)
            {
                t.Caret.Visible = visible;
                t.Changed = true;
            }

            if (imeDirty)
            {
                imeDirty = false;
                UpdateIme();
            }
        }
    }

    // ------------------------------------------------------------------ focus and text

    /// <summary>Gives keyboard focus to a focusable element (a text input).</summary>
    public void Focus(int element)
    {
        if (element == Focused)
        {
            return;
        }

        int owner = t.ControlOwner[element];
        int slot = owner >= 0 && t.Control[owner] == UiControl.TextField ? t.ControlSlot[owner] : -1;
        // from one text field to another the keyboard stays up: stopping and restarting it makes it blink
        Blur(slot >= 0);
        Focused = element;
        t.SetPseudoState(element, PseudoState.Focus, true);
        focusSlot = slot;
        if (focusSlot >= 0)
        {
            ref UiTextFieldState s = ref t.TextFields[focusSlot];
            t.Caret.Element = s.TextElement;
            caret = anchor = s.Length;
            t.Caret.Color = UiStyle.TryGetColor(t, s.Input, CursorColorName, out Color4 cc) ? cc : t.Color[s.TextElement];
            t.Caret.SelectionColor = UiStyle.TryGetColor(t, s.Input, SelectionColorName, out Color4 sc) ? sc : new Color4(0.24f, 0.5f, 0.87f, 0.55f);
            UiControls.RefreshText(t, focusSlot);
            CaretMoved();
            Platform?.SetTextInput(true, 0, 0, 0, 0);
            imeDirty = true;
        }

        Events<UiFocusChanged>.Write(new UiFocusChanged(t, owner >= 0 ? owner : element, true));
    }

    private static readonly int CursorColorName = UiNames.Intern("--unity-cursor-color");
    private static readonly int SelectionColorName = UiNames.Intern("--unity-selection-color");

    public void Blur() => Blur(false);

    private void Blur(bool keepTextInput)
    {
        if (Focused < 0)
        {
            return;
        }

        int was = Focused;
        t.SetPseudoState(was, PseudoState.Focus, false);
        Focused = -1;
        if (focusSlot >= 0)
        {
            int slot = focusSlot;
            ref UiTextFieldState s = ref t.TextFields[slot];
            s.CompositionLength = 0;
            focusSlot = -1;
            t.Caret.Element = -1;
            t.Changed = true;
            UiControls.RefreshText(t, slot);
            if (!keepTextInput)
            {
                Platform?.SetTextInput(false, 0, 0, 0, 0);
            }
        }

        int owner = t.ControlOwner[was];
        Events<UiFocusChanged>.Write(new UiFocusChanged(t, owner >= 0 ? owner : was, false));
    }

    private uint heldMods;

    /// <summary>The last key went to a focused text field (apps skip their shortcuts then).</summary>
    public bool KeyConsumed { get; private set; }

    public void KeyDown(int key, uint mods)
    {
        heldMods = mods;
        KeyConsumed = focusSlot >= 0;
        if (focusSlot < 0)
        {
            return;
        }

        bool shift = (mods & UiMods.Shift) != 0, ctrl = (mods & (UiMods.Ctrl | UiMods.Gui)) != 0;
        ref UiTextFieldState s = ref t.TextFields[focusSlot];
        switch (key)
        {
            case UiKey.Left:
                Move(caret == anchor || shift ? Step(s, caret, -1) : Math.Min(caret, anchor), shift);
                break;
            case UiKey.Right:
                Move(caret == anchor || shift ? Step(s, caret, 1) : Math.Max(caret, anchor), shift);
                break;
            case UiKey.Home:
            case UiKey.Up:
                Move(0, shift);
                break;
            case UiKey.End:
            case UiKey.Down:
                Move(s.Length, shift);
                break;
            case UiKey.Backspace:
                if (caret == anchor)
                {
                    anchor = Step(s, caret, -1);
                }

                Replace(ReadOnlySpan<char>.Empty);
                break;
            case UiKey.Delete:
                if (caret == anchor)
                {
                    anchor = Step(s, caret, 1);
                }

                Replace(ReadOnlySpan<char>.Empty);
                break;
            case UiKey.Return:
            case UiKey.KeypadEnter:
                Events<UiSubmit>.Write(new UiSubmit(t, s.Root));
                if (BlurOnSubmit)
                {
                    Blur();
                }

                break;
            case UiKey.Escape:
                Blur();
                break;
            case UiKey.Tab:
                FocusNext(shift ? -1 : 1);
                break;
            case UiKey.A when ctrl:
                anchor = 0;
                caret = s.Length;
                CaretMoved();
                break;
            case UiKey.C when ctrl:
            case UiKey.X when ctrl:
                if (caret != anchor && !s.Password)
                {
                    int a = Math.Min(caret, anchor), b = Math.Max(caret, anchor);
                    Platform?.SetClipboard(s.Value.AsSpan(a, b - a));
                    if (key == UiKey.X)
                    {
                        Replace(ReadOnlySpan<char>.Empty);
                    }
                }

                break;
            case UiKey.V when ctrl:
                string? clip = Platform?.GetClipboard();
                if (!string.IsNullOrEmpty(clip))
                {
                    InsertFiltered(clip);
                }

                break;
        }
    }

    public void KeyUp(int key, uint mods) => heldMods = mods;

    /// <summary>Committed text from the keyboard or IME (UTF-8).</summary>
    public void TextInput(ReadOnlySpan<byte> utf8)
    {
        if (focusSlot < 0)
        {
            return;
        }

        Span<char> chars = stackalloc char[64];
        int n = Encoding.UTF8.GetChars(utf8.Slice(0, Math.Min(utf8.Length, 48)), chars);
        t.TextFields[focusSlot].CompositionLength = 0;
        InsertFiltered(chars.Slice(0, n));
    }

    /// <summary>IME composition (UTF-8) shown at the caret until committed; empty clears it.</summary>
    public void Composition(ReadOnlySpan<byte> utf8, int cursor)
    {
        if (focusSlot < 0)
        {
            return;
        }

        ref UiTextFieldState s = ref t.TextFields[focusSlot];
        if (s.ReadOnly)
        {
            return;
        }

        int count = Encoding.UTF8.GetCharCount(utf8);
        if (s.Composition.Length < count)
        {
            Array.Resize(ref s.Composition, Math.Max(count, s.Composition.Length * 2));
        }

        s.CompositionLength = Encoding.UTF8.GetChars(utf8, s.Composition);
        compositionCursor = Math.Clamp(cursor < 0 ? s.CompositionLength : cursor, 0, s.CompositionLength);
        if (caret != anchor)
        {
            Replace(ReadOnlySpan<char>.Empty);
        }

        UiControls.RefreshText(t, focusSlot);
        CaretMoved();
    }

    private int compositionCursor;

    private void InsertFiltered(ReadOnlySpan<char> text)
    {
        ref UiTextFieldState s = ref t.TextFields[focusSlot];
        Span<char> ok = text.Length <= 256 ? stackalloc char[text.Length] : new char[text.Length];
        int n = 0;
        int at = Math.Min(caret, anchor);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            int cp = c;
            int len = 1;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                cp = char.ConvertToUtf32(c, text[i + 1]);
                len = 2;
            }

            if (Accept(s, cp, at + n))
            {
                ok[n++] = c;
                if (len == 2)
                {
                    ok[n++] = text[i + 1];
                }
            }

            i += len - 1;
        }

        if (n > 0 || caret != anchor)
        {
            Replace(ok.Slice(0, n));
        }
    }

    private static unsafe bool Accept(in UiTextFieldState s, int cp, int position)
    {
        if (cp is '\n' or '\r' or '\t' || cp < 32)
        {
            return false;
        }

        bool kind = s.Kind switch
        {
            UiTextKind.Integer => cp is >= '0' and <= '9' || (cp == '-' && position == 0),
            UiTextKind.Float => cp is >= '0' and <= '9' or '.' or ',' or 'e' or 'E' or '+' || (cp == '-'),
            _ => true,
        };
        return kind && (s.Filter == null || s.Filter(cp));
    }

    /// <summary>Replaces the selection with <paramref name="text"/> (max-length respected) and sends <see cref="UiTextChanged"/>.</summary>
    private void Replace(ReadOnlySpan<char> text)
    {
        ref UiTextFieldState s = ref t.TextFields[focusSlot];
        if (s.ReadOnly)
        {
            return;
        }

        int a = Math.Min(caret, anchor), b = Math.Max(caret, anchor);
        int kept = s.Length - (b - a);
        if (s.MaxLength > 0 && kept + text.Length > s.MaxLength)
        {
            text = text.Slice(0, Math.Max(0, s.MaxLength - kept));
        }

        if (a == b && text.Length == 0)
        {
            return;
        }

        UiControls.EnsureValue(ref s, kept + text.Length);
        s.Value.AsSpan(b, s.Length - b).CopyTo(s.Value.AsSpan(a + text.Length));
        text.CopyTo(s.Value.AsSpan(a));
        s.Length = kept + text.Length;
        caret = anchor = a + text.Length;
        SyncCaret();
        UiControls.RefreshText(t, focusSlot);
        CaretMoved();
        Events<UiTextChanged>.Write(new UiTextChanged(t, s.Root));
    }

    private void Move(int to, bool extend)
    {
        caret = to;
        if (!extend)
        {
            anchor = to;
        }

        CaretMoved();
    }

    private static int Step(in UiTextFieldState s, int from, int direction)
    {
        int i = Math.Clamp(from + direction, 0, s.Length);
        // keep surrogate pairs together
        if (i > 0 && i < s.Length && char.IsLowSurrogate(s.Value[i]) && char.IsHighSurrogate(s.Value[i - 1]))
        {
            i += direction;
        }

        return Math.Clamp(i, 0, s.Length);
    }

    private void PlaceCaretAt(float x, float y, bool extend)
    {
        int text = t.TextFields[focusSlot].TextElement;
        UiHit.ToLocal(t, text, x, y, out float lx, out float ly);
        caret = ValueIndex(focusSlot, UiTextGeometry.IndexAt(t, text, lx, ly));
        if (!extend)
        {
            anchor = caret;
        }

        CaretMoved();
    }

    /// <summary>Displayed index to value index (the placeholder maps to 0).</summary>
    private int ValueIndex(int slot, int shown)
    {
        ref UiTextFieldState s = ref t.TextFields[slot];
        return UiControls.ShowsPlaceholder(t, s) ? 0 : Math.Clamp(shown, 0, s.Length);
    }

    private void CaretMoved()
    {
        SyncCaret();
        blinkStart = Time;
        t.Caret.Visible = true;
        t.Changed = true;
        imeDirty = true;
    }

    /// <summary>Value indices to what the renderer draws (composition shown at the caret).</summary>
    private void SyncCaret()
    {
        ref UiTextFieldState s = ref t.TextFields[focusSlot];
        caret = Math.Clamp(caret, 0, s.Length);
        anchor = Math.Clamp(anchor, 0, s.Length);
        if (UiControls.ShowsPlaceholder(t, s))
        {
            t.Caret.Index = t.Caret.Anchor = 0;
            return;
        }

        if (s.CompositionLength > 0)
        {
            t.Caret.Index = t.Caret.Anchor = caret + compositionCursor;
            return;
        }

        t.Caret.Index = caret;
        t.Caret.Anchor = anchor;
    }

    private void UpdateIme()
    {
        if (Platform == null || focusSlot < 0)
        {
            return;
        }

        int text = t.TextFields[focusSlot].TextElement;
        int input = t.TextFields[focusSlot].Input;
        UiTextGeometry.CaretRect(t, text, t.Caret.Index, out float cx, out float cy, out float ch);
        UiAffine m = UiHit.ToRoot(t, text);
        UiAffine mi = UiHit.ToRoot(t, input);
        // the box spans the input (keyboards keep it visible), the caret gives the left edge for candidate windows
        float x = m.X(cx, cy), top = mi.Y(0, 0);
        Platform.SetTextInput(true, x, top, Math.Max(1, mi.X(t.LayoutW[input], 0) - x), Math.Max(ch, t.LayoutH[input]));
    }

    private void FocusNext(int direction)
    {
        int first = -1, prev = -1, next = -1;
        bool passed = false;
        Walk(root, ref first, ref prev, ref next, ref passed);
        int target = direction > 0 ? (next >= 0 ? next : first) : (prev >= 0 ? prev : -1);
        if (target >= 0 && target != Focused)
        {
            Focus(target);
        }
    }

    private void Walk(int e, ref int first, ref int prev, ref int next, ref bool passed)
    {
        if (t.Display[e] == Display.None)
        {
            return;
        }

        if ((t.Interact[e] & UiInteract.Focusable) != 0 && !t.IsDisabled(e))
        {
            if (first < 0)
            {
                first = e;
            }

            if (e == Focused)
            {
                passed = true;
            }
            else if (!passed)
            {
                prev = e;
            }
            else if (next < 0)
            {
                next = e;
            }
        }

        for (int c = t.FirstChild[e]; c >= 0; c = t.NextSibling[c])
        {
            Walk(c, ref first, ref prev, ref next, ref passed);
        }
    }
}
