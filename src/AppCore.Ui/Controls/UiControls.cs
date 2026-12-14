using System;
using System.Globalization;

namespace NexusStudio.AppCore.Ui;

/// <summary>Built-in control an element is the root of.</summary>
public enum UiControl : byte
{
    None = 0,
    Button = 1,
    Toggle = 2,
    Slider = 3,
    TextField = 4,
    ScrollView = 5,
    ListView = 6,
}

public enum UiScrollMode : byte
{
    Vertical = 0,
    Horizontal = 1,
    VerticalAndHorizontal = 2,
}

public enum UiScrollerVisibility : byte
{
    Auto = 0,
    AlwaysVisible = 1,
    Hidden = 2,
}

/// <summary>What touch dragging does at the ends of the content (UI Toolkit's TouchScrollBehavior).</summary>
public enum UiTouchScroll : byte
{
    Clamped = 0,
    Elastic = 1,
    Unrestricted = 2,
}

/// <summary>What a text field accepts.</summary>
public enum UiTextKind : byte
{
    Text = 0,
    Integer = 1,
    Float = 2,
}

public struct UiToggleState
{
    public int Root, Input, Checkmark;
    public bool Value;
}

public struct UiSliderState
{
    public int Root, Input, DragContainer, Tracker, Dragger;
    public float Value, Low, High;
    public bool Vertical, Inverted, Integer;
}

public unsafe struct UiTextFieldState
{
    public int Root, Input, TextElement;
    /// <summary>The value (what the user typed); the text element shows it, its mask or the placeholder.</summary>
    public char[] Value;
    public int Length;
    /// <summary>0 = unlimited.</summary>
    public int MaxLength;
    public UiTextKind Kind;
    public bool Password, ReadOnly, HidePlaceholderOnFocus;
    public char Mask;
    public string? Placeholder;
    /// <summary>Synchronous filter: false rejects a typed character (code point). Null = everything allowed for the kind.</summary>
    public delegate* managed<int, bool> Filter;
    /// <summary>IME composition shown at the caret before it is committed.</summary>
    public char[] Composition;
    public int CompositionLength;
    /// <summary>Horizontal scroll of the text inside the input, layout units.</summary>
    public float Scroll;
}

public struct UiScrollState
{
    public int Root, Viewport, Content;
    /// <summary>Scroller elements (they take room while shown, as in UI Toolkit).</summary>
    public int VScroller, HScroller;
    public UiScrollMode Mode;
    public UiScrollerVisibility Vertical, Horizontal;
    public UiTouchScroll Touch;
    public float Elasticity, Deceleration, WheelSize;
    /// <summary>Scroll offset (content moved up/left by it), layout units.</summary>
    public float X, Y;
    /// <summary>Largest offsets from the last layout.</summary>
    public float MaxX, MaxY;
    public float VelocityX, VelocityY, SpringX, SpringY;
    /// <summary>Inertia or spring-back in progress.</summary>
    public bool Moving;
}

public sealed partial class UiTree
{
    public UiControl[] Control = Array.Empty<UiControl>();
    /// <summary>Index of the control's state in its table (Toggles, Sliders...), -1 = none.</summary>
    public int[] ControlSlot = Array.Empty<int>();

    public UiToggleState[] Toggles = new UiToggleState[4];
    public int ToggleCount;
    public UiSliderState[] Sliders = new UiSliderState[4];
    public int SliderCount;
    public UiTextFieldState[] TextFields = new UiTextFieldState[4];
    public int TextFieldCount;
    public UiScrollState[] ScrollViews = new UiScrollState[4];
    public int ScrollViewCount;

    internal int AddSlot<T>(ref T[] table, ref int count)
    {
        if (count == table.Length)
        {
            Array.Resize(ref table, table.Length * 2);
        }

        return count++;
    }
}

/// <summary>
/// Built-in controls as data: each control is an element subtree with UI Toolkit's structure and classes plus a
/// row in a state table of the tree. Behaviour lives in <see cref="UiInput"/>; placement after layout (dragger,
/// scroll offset, text scroll) in <see cref="AfterLayout"/>.
/// </summary>
public static partial class UiControls
{
    private static readonly int VisualElementType = UiNames.Intern("VisualElement");
    private static readonly int LabelType = UiNames.Intern("Label");
    private static readonly int TextElementType = UiNames.Intern("TextElement");

    // ------------------------------------------------------------------ building blocks

    private static int Part(UiTree t, int owner, int parent, string? name, PickingMode picking, params string[] classes)
    {
        int e = t.Create();
        t.TypeName[e] = VisualElementType;
        if (name != null)
        {
            t.ElementName[e] = UiNames.Intern(name);
        }

        foreach (string c in classes)
        {
            t.AddClass(e, c);
        }

        t.Picking[e] = picking;
        t.ControlOwner[e] = owner;
        t.AppendChild(parent, e);
        return e;
    }

    private static int TextPart(UiTree t, int owner, int parent, string text, int type, params string[] classes)
    {
        int e = Part(t, owner, parent, null, PickingMode.Position, classes);
        t.TypeName[e] = type;
        t.Text[e] = text;
        t.HasMeasure[e] = true;
        t.Measure ??= UiText.Measure;
        return e;
    }

    private static int FieldRoot(UiTree t, UiControl control, string? label, string labelClass, params string[] classes)
    {
        int root = t.Create();
        t.AddClass(root, "unity-base-field");
        foreach (string c in classes)
        {
            t.AddClass(root, c);
        }

        t.Control[root] = control;
        t.ControlOwner[root] = root;
        if (label != null)
        {
            TextPart(t, root, root, label, LabelType, "unity-text-element", "unity-label", "unity-base-field__label", labelClass);
        }
        else
        {
            t.AddClass(root, "unity-base-field--no-label");
        }

        return root;
    }

    /// <summary>
    /// Sets the label of a field (toggle, slider, text field), as setting <c>label</c> in UI Toolkit: the label element is
    /// made when the field had none (UXML without a label attribute), and null or "" takes it away.
    /// </summary>
    public static void SetFieldLabel(UiTree t, int root, string? text)
    {
        int labelClass = UiNames.Intern("unity-base-field__label");
        int label = -1;
        for (int c = t.FirstChild[root]; c >= 0; c = t.NextSibling[c])
        {
            if (t.HasClass(c, labelClass))
            {
                label = c;
                break;
            }
        }

        if (string.IsNullOrEmpty(text))
        {
            if (label >= 0)
            {
                t.Destroy(label);
                t.AddClass(root, "unity-base-field--no-label");
            }

            return;
        }

        if (label < 0)
        {
            string own = t.Control[root] switch
            {
                UiControl.Toggle => "unity-toggle__label",
                UiControl.Slider => t.HasClass(root, "unity-slider-int") ? "unity-slider-int__label" : "unity-slider__label",
                _ => t.HasClass(root, "unity-integer-field") ? "unity-integer-field__label" : t.HasClass(root, "unity-float-field") ? "unity-float-field__label" : "unity-text-field__label",
            };
            label = TextPart(t, root, root, text, LabelType, "unity-text-element", "unity-label", "unity-base-field__label", own);
            if (t.Control[root] == UiControl.TextField)
            {
                t.AddClass(label, "unity-base-text-field__label");
            }
            else if (t.Control[root] == UiControl.Slider)
            {
                t.AddClass(label, "unity-base-slider__label");
            }

            t.InsertBefore(root, label, t.FirstChild[root]);
            t.RemoveClass(root, "unity-base-field--no-label");
            return;
        }

        t.SetText(label, text);
    }

    // ------------------------------------------------------------------ button

    /// <summary>A Button: a text element that is clickable.</summary>
    public static int CreateButton(UiTree t, string text)
    {
        int e = t.Create();
        t.AddClass(e, "unity-text-element");
        t.AddClass(e, "unity-button");
        MakeButton(t, e, text);
        return e;
    }

    internal static void MakeButton(UiTree t, int e, string text)
    {
        t.Text[e] = text;
        t.HasMeasure[e] = true;
        t.Measure ??= UiText.Measure;
        t.Interact[e] |= UiInteract.Clickable;
        t.Control[e] = UiControl.Button;
        t.ControlOwner[e] = e;
    }

    // ------------------------------------------------------------------ toggle

    public static int CreateToggle(UiTree t, string? label, string? text, bool value)
    {
        int root = FieldRoot(t, UiControl.Toggle, label, "unity-toggle__label", "unity-toggle");
        t.Interact[root] |= UiInteract.Clickable;
        int input = Part(t, root, root, null, PickingMode.Position, "unity-base-field__input", "unity-toggle__input");
        int check = Part(t, root, input, null, PickingMode.Ignore, "unity-toggle__checkmark");
        if (!string.IsNullOrEmpty(text))
        {
            TextPart(t, root, input, text, LabelType, "unity-text-element", "unity-label", "unity-toggle__text");
        }

        int slot = t.AddSlot(ref t.Toggles, ref t.ToggleCount);
        t.Toggles[slot] = new UiToggleState { Root = root, Input = input, Checkmark = check };
        t.ControlSlot[root] = slot;
        SetToggle(t, root, value, false);
        return root;
    }

    public static bool GetToggle(UiTree t, int root) => t.Toggles[t.ControlSlot[root]].Value;

    /// <summary>Sets the value; with <paramref name="notify"/> a <see cref="UiValueChanged"/> is sent if it changed.</summary>
    public static void SetToggle(UiTree t, int root, bool value, bool notify = true)
    {
        ref UiToggleState s = ref t.Toggles[t.ControlSlot[root]];
        bool changed = s.Value != value;
        s.Value = value;
        t.SetPseudoState(root, PseudoState.Checked, value);
        t.SetPseudoState(s.Input, PseudoState.Checked, value);
        if (changed && notify)
        {
            Events<UiValueChanged>.Write(new UiValueChanged(t, root, value ? 1 : 0));
        }
    }

    // ------------------------------------------------------------------ slider

    public static int CreateSlider(UiTree t, string? label, float low, float high, float value, bool vertical = false, bool integer = false,
        bool inverted = false)
    {
        int root = FieldRoot(t, UiControl.Slider, label, integer ? "unity-slider-int__label" : "unity-slider__label", "unity-base-slider",
            integer ? "unity-slider-int" : "unity-slider", vertical ? "unity-base-slider--vertical" : "unity-base-slider--horizontal");
        if (label != null)
        {
            t.AddClass(t.FirstChild[root], "unity-base-slider__label");
        }

        int input = Part(t, root, root, null, PickingMode.Ignore, "unity-base-field__input", "unity-base-slider__input",
            integer ? "unity-slider-int__input" : "unity-slider__input");
        int drag = Part(t, root, input, "unity-drag-container", PickingMode.Position, "unity-base-slider__drag-container");
        int tracker = Part(t, root, drag, "unity-tracker", PickingMode.Position, "unity-base-slider__tracker");
        Part(t, root, drag, "unity-dragger-border", PickingMode.Position, "unity-base-slider__dragger-border");
        int dragger = Part(t, root, drag, "unity-dragger", PickingMode.Position, "unity-base-slider__dragger");

        int slot = t.AddSlot(ref t.Sliders, ref t.SliderCount);
        t.Sliders[slot] = new UiSliderState
        {
            Root = root, Input = input, DragContainer = drag, Tracker = tracker, Dragger = dragger,
            Low = low, High = high, Vertical = vertical, Integer = integer, Inverted = inverted,
        };
        t.ControlSlot[root] = slot;
        SetSlider(t, root, value, false);
        return root;
    }

    public static float GetSlider(UiTree t, int root) => t.Sliders[t.ControlSlot[root]].Value;

    public static void SetSlider(UiTree t, int root, float value, bool notify = true)
    {
        ref UiSliderState s = ref t.Sliders[t.ControlSlot[root]];
        float lo = Math.Min(s.Low, s.High), hi = Math.Max(s.Low, s.High);
        value = Math.Clamp(value, lo, hi);
        if (s.Integer)
        {
            value = MathF.Round(value);
        }

        if (value == s.Value)
        {
            return;
        }

        s.Value = value;
        t.Changed = true;
        PlaceDragger(t, ref s);
        if (notify)
        {
            Events<UiValueChanged>.Write(new UiValueChanged(t, root, value));
        }
    }

    /// <summary>Position along the track, 0..1, as drawn (inversion and the vertical axis applied).</summary>
    internal static float SliderRatio(in UiSliderState s)
    {
        float range = s.High - s.Low;
        float r = range == 0 ? 0 : Math.Clamp((s.Value - s.Low) / range, 0, 1);
        return s.Inverted ? 1 - r : r;
    }

    private static void PlaceDragger(UiTree t, ref UiSliderState s)
    {
        float r = SliderRatio(s);
        float x = 0, y = 0;
        if (s.Vertical)
        {
            y = r * Math.Max(0, t.LayoutH[s.DragContainer] - t.LayoutH[s.Dragger]);
        }
        else
        {
            x = r * Math.Max(0, t.LayoutW[s.DragContainer] - t.LayoutW[s.Dragger]);
        }

        t.SetOffset(s.Dragger, x, y);
        int border = t.PrevSibling[s.Dragger]; // the dragger border follows the dragger, as in UI Toolkit
        if (border >= 0)
        {
            t.SetOffset(border, x, y);
        }
    }

    // ------------------------------------------------------------------ text field

    public static int CreateTextField(UiTree t, string? label, string? value, UiTextKind kind = UiTextKind.Text)
    {
        string field = kind switch { UiTextKind.Integer => "unity-integer-field", UiTextKind.Float => "unity-float-field", _ => "unity-text-field" };
        int root = FieldRoot(t, UiControl.TextField, label, field + "__label", "unity-base-text-field", field);
        if (label != null)
        {
            t.AddClass(t.FirstChild[root], "unity-base-text-field__label");
        }

        int input = Part(t, root, root, "unity-text-input", PickingMode.Position, "unity-base-field__input", "unity-base-text-field__input",
            field + "__input", "unity-base-text-field__input--single-line");
        t.Interact[input] |= UiInteract.Focusable;
        int text = TextPart(t, root, input, string.Empty, TextElementType, "unity-text-element", "unity-text-element--inner-input-field-component");
        t.Picking[text] = PickingMode.Ignore;

        int slot = t.AddSlot(ref t.TextFields, ref t.TextFieldCount);
        t.TextFields[slot] = new UiTextFieldState
        {
            Root = root, Input = input, TextElement = text, Kind = kind, Mask = '*', HidePlaceholderOnFocus = false,
            Value = new char[16], Composition = new char[16],
        };
        t.ControlSlot[root] = slot;
        SetTextFieldValue(t, root, value ?? (kind == UiTextKind.Text ? string.Empty : "0"), false);
        return root;
    }

    public static ReadOnlySpan<char> GetTextFieldValue(UiTree t, int root)
    {
        ref UiTextFieldState s = ref t.TextFields[t.ControlSlot[root]];
        return s.Value.AsSpan(0, s.Length);
    }

    public static void SetTextFieldValue(UiTree t, int root, ReadOnlySpan<char> value, bool notify = true)
    {
        int slot = t.ControlSlot[root];
        ref UiTextFieldState s = ref t.TextFields[slot];
        if (s.MaxLength > 0 && value.Length > s.MaxLength)
        {
            value = value.Slice(0, s.MaxLength);
        }

        if (value.SequenceEqual(s.Value.AsSpan(0, s.Length)))
        {
            RefreshText(t, slot);
            return;
        }

        EnsureValue(ref s, value.Length);
        value.CopyTo(s.Value);
        s.Length = value.Length;
        RefreshText(t, slot);
        if (t.Caret.Element == s.TextElement)
        {
            t.Caret.Index = t.Caret.Anchor = Math.Min(t.Caret.Index, s.Length);
        }

        if (notify)
        {
            Events<UiTextChanged>.Write(new UiTextChanged(t, root));
        }
    }

    public static void SetTextFieldOptions(UiTree t, int root, int maxLength, bool password, char mask, bool readOnly, string? placeholder,
        bool hidePlaceholderOnFocus)
    {
        int slot = t.ControlSlot[root];
        ref UiTextFieldState s = ref t.TextFields[slot];
        s.MaxLength = Math.Max(0, maxLength);
        s.Password = password;
        s.Mask = mask == '\0' ? '*' : mask;
        s.ReadOnly = readOnly;
        s.Placeholder = string.IsNullOrEmpty(placeholder) ? null : placeholder;
        s.HidePlaceholderOnFocus = hidePlaceholderOnFocus;
        if (s.MaxLength > 0 && s.Length > s.MaxLength)
        {
            s.Length = s.MaxLength;
        }

        RefreshText(t, slot);
    }

    /// <summary>A synchronous filter for typed characters; called for each code point, false rejects it.</summary>
    public static unsafe void SetTextFieldFilter(UiTree t, int root, delegate* managed<int, bool> filter) =>
        t.TextFields[t.ControlSlot[root]].Filter = filter;

    internal static void EnsureValue(ref UiTextFieldState s, int length)
    {
        if (s.Value.Length < length)
        {
            Array.Resize(ref s.Value, Math.Max(length, s.Value.Length * 2));
        }
    }

    /// <summary>True when the field shows its placeholder instead of the value.</summary>
    internal static bool ShowsPlaceholder(UiTree t, in UiTextFieldState s) =>
        s.Length == 0 && s.CompositionLength == 0 && s.Placeholder != null && !(s.HidePlaceholderOnFocus && t.Caret.Element == s.TextElement);

    /// <summary>Writes what the text element shows: value (or its mask) with the IME composition at the caret, or the placeholder.</summary>
    internal static void RefreshText(UiTree t, int slot)
    {
        ref UiTextFieldState s = ref t.TextFields[slot];
        bool placeholder = ShowsPlaceholder(t, s);
        t.EnableClass(s.Input, PlaceholderClass, placeholder);
        if (placeholder)
        {
            t.SetTextChars(s.TextElement, s.Placeholder);
            return;
        }

        int total = s.Length + s.CompositionLength;
        Span<char> shown = total <= 512 ? stackalloc char[total] : new char[total];
        int caret = t.Caret.Element == s.TextElement ? Math.Min(t.Caret.Index, s.Length) : s.Length;
        if (s.CompositionLength == 0)
        {
            s.Value.AsSpan(0, s.Length).CopyTo(shown);
        }
        else
        {
            s.Value.AsSpan(0, caret).CopyTo(shown);
            s.Composition.AsSpan(0, s.CompositionLength).CopyTo(shown.Slice(caret));
            s.Value.AsSpan(caret, s.Length - caret).CopyTo(shown.Slice(caret + s.CompositionLength));
        }

        if (s.Password)
        {
            shown.Slice(0, total).Fill(s.Mask);
        }

        t.SetTextChars(s.TextElement, shown.Slice(0, total));
    }

    /// <summary>On the input while it shows the placeholder.</summary>
    public static readonly int PlaceholderClass = UiNames.Intern("unity-base-text-field__input--placeholder");

    // ------------------------------------------------------------------ scroll view

    public static int CreateScrollView(UiTree t, UiScrollMode mode, out int content)
    {
        int root = t.Create();
        t.Control[root] = UiControl.ScrollView;
        t.ControlOwner[root] = root;
        string variant = mode switch { UiScrollMode.Horizontal => "--horizontal", UiScrollMode.VerticalAndHorizontal => "--vertical-horizontal", _ => "--vertical" };
        t.AddClass(root, "unity-scroll-view");
        t.AddClass(root, "unity-scroll-view--scroll");
        t.AddClass(root, "unity-scroll-view" + variant);
        int both = Part(t, root, root, "unity-content-and-vertical-scroll-container", PickingMode.Position,
            "unity-scroll-view__content-and-vertical-scroll-container");
        int viewport = Part(t, root, both, "unity-content-viewport", PickingMode.Ignore, "unity-scroll-view__content-viewport",
            "unity-scroll-view__content-viewport" + variant);
        content = Part(t, root, viewport, "unity-content-container", PickingMode.Position, "unity-scroll-view__content-container",
            "unity-scroll-view__content-container" + variant);
        t.ControlOwner[content] = -1; // what the app puts inside is not part of the control
        int vs = Part(t, root, both, null, PickingMode.Position, "unity-scroller", "unity-scroller--vertical", "unity-scroll-view__vertical-scroller");
        int hs = Part(t, root, root, null, PickingMode.Position, "unity-scroller", "unity-scroller--horizontal", "unity-scroll-view__horizontal-scroller");
        ShowScroller(t, vs, false);
        ShowScroller(t, hs, false);

        int slot = t.AddSlot(ref t.ScrollViews, ref t.ScrollViewCount);
        t.ScrollViews[slot] = new UiScrollState
        {
            Root = root, Viewport = viewport, Content = content, Mode = mode, VScroller = vs, HScroller = hs,
            Elasticity = 0.1f, Deceleration = 0.135f, WheelSize = 18, Touch = UiTouchScroll.Clamped,
            Vertical = UiScrollerVisibility.Auto, Horizontal = UiScrollerVisibility.Auto,
        };
        t.ControlSlot[root] = slot;
        return root;
    }

    public static bool ScrollsX(in UiScrollState s) => s.Mode != UiScrollMode.Vertical;

    public static bool ScrollsY(in UiScrollState s) => s.Mode != UiScrollMode.Horizontal;

    /// <summary>Scrolls to an offset (clamped to the content).</summary>
    public static void ScrollTo(UiTree t, int root, float x, float y)
    {
        ref UiScrollState s = ref t.ScrollViews[t.ControlSlot[root]];
        s.X = ScrollsX(s) ? Math.Clamp(x, 0, s.MaxX) : 0;
        s.Y = ScrollsY(s) ? Math.Clamp(y, 0, s.MaxY) : 0;
        s.VelocityX = s.VelocityY = 0;
        s.Moving = false;
        ApplyScroll(t, ref s);
    }

    /// <summary>Shown scrollers are laid out with their styled size; hidden ones take no room.</summary>
    private static bool ShowScroller(UiTree t, int scroller, bool show)
    {
        if (t.Hidden[scroller] == !show)
        {
            return false;
        }

        t.SetHidden(scroller, !show);
        t.SetFixedSize(scroller, show ? float.NaN : 0, show ? float.NaN : 0);
        return true;
    }

    internal static void ApplyScroll(UiTree t, ref UiScrollState s) => t.SetOffset(s.Content, -MathF.Round(s.X * 64) / 64, -MathF.Round(s.Y * 64) / 64);

    // ------------------------------------------------------------------ after layout

    /// <summary>
    /// Places what depends on laid-out sizes: slider draggers, scroll limits and offsets, the text scroll that keeps
    /// the caret visible. Call after <see cref="UiLayout.Run"/> and before drawing. Loops over controls only.
    /// Returns true when a list view needs more rows for its viewport: then run <see cref="UpdateLists"/>, styles,
    /// layout and this again (happens on the first layout and when a list grows).
    /// </summary>
    public static bool AfterLayout(UiTree t)
    {
        bool changed = t.Changed;
        bool relayout = false;
        for (int i = 0; i < t.SliderCount; i++)
        {
            ref UiSliderState s = ref t.Sliders[i];
            if (t.Alive[s.Root])
            {
                PlaceDragger(t, ref s);
            }
        }

        for (int i = 0; i < t.ScrollViewCount; i++)
        {
            ref UiScrollState s = ref t.ScrollViews[i];
            if (!t.Alive[s.Root])
            {
                continue;
            }

            int v = s.Viewport, c = s.Content;
            s.MaxX = ScrollsX(s) ? Math.Max(0, t.LayoutW[c] + Margins(t, c, true) - InnerW(t, v)) : 0;
            s.MaxY = ScrollsY(s) ? Math.Max(0, t.LayoutH[c] + Margins(t, c, false) - InnerH(t, v)) : 0;
            // scrollers as UI Toolkit shows them: always, never, or while the content does not fit
            bool showV = ScrollsY(s) && (s.Vertical == UiScrollerVisibility.AlwaysVisible || (s.Vertical == UiScrollerVisibility.Auto && s.MaxY > 0.5f));
            bool showH = ScrollsX(s) && (s.Horizontal == UiScrollerVisibility.AlwaysVisible || (s.Horizontal == UiScrollerVisibility.Auto && s.MaxX > 0.5f));
            relayout |= ShowScroller(t, s.VScroller, showV);
            relayout |= ShowScroller(t, s.HScroller, showH);
            if (!s.Moving && s.Touch != UiTouchScroll.Unrestricted)
            {
                s.X = Math.Clamp(s.X, 0, s.MaxX);
                s.Y = Math.Clamp(s.Y, 0, s.MaxY);
            }

            ApplyScroll(t, ref s);
        }

        int caretOwner = t.Caret.Element >= 0 ? t.ControlOwner[t.Caret.Element] : -1;
        for (int i = 0; i < t.TextFieldCount; i++)
        {
            ref UiTextFieldState s = ref t.TextFields[i];
            if (!t.Alive[s.Root])
            {
                continue;
            }

            float room = InnerW(t, s.Input);
            float width = t.LayoutW[s.TextElement];
            if (s.Root == caretOwner && t.Fonts != null)
            {
                float x = UiTextGeometry.CaretX(t, s.TextElement, t.Caret.Index);
                if (x - s.Scroll > room - 1)
                {
                    s.Scroll = x - room + 1;
                }
                else if (x - s.Scroll < 0)
                {
                    UiTextGeometry.ContentBox(t, s.TextElement, out float cx, out _, out _, out _);
                    s.Scroll = Math.Max(0, x - cx); // the text start stays where its padding puts it
                }
            }

            s.Scroll = Math.Clamp(s.Scroll, 0, Math.Max(0, UiTextGeometry.ContentWidth(t, s.TextElement) - room + 1));
            if (width > 0)
            {
                t.SetOffset(s.TextElement, -s.Scroll, 0);
            }
        }

        // placement after layout is part of the frame being drawn, not a new change
        t.Changed = changed || relayout;
        return relayout || ListsNeedRows(t);
    }

    private static float Margins(UiTree t, int e, bool horizontal)
    {
        float pw = t.Parent[e] >= 0 ? t.LayoutW[t.Parent[e]] : 0;
        static float R(Length l, float w)
        {
            float v = l.Resolve(w);
            return float.IsNaN(v) ? 0 : v;
        }

        return horizontal ? R(t.Margin[e * 4 + Edge.Left], pw) + R(t.Margin[e * 4 + Edge.Right], pw)
            : R(t.Margin[e * 4 + Edge.Top], pw) + R(t.Margin[e * 4 + Edge.Bottom], pw);
    }

    internal static float InnerW(UiTree t, int e) => t.LayoutW[e] - Inset(t, e, Edge.Left) - Inset(t, e, Edge.Right);

    internal static float InnerH(UiTree t, int e) => t.LayoutH[e] - Inset(t, e, Edge.Top) - Inset(t, e, Edge.Bottom);

    internal static float Inset(UiTree t, int e, int edge)
    {
        float pw = t.Parent[e] >= 0 ? t.LayoutW[t.Parent[e]] : t.LayoutW[e];
        float p = UiLayout.Resolve(t.Padding[e * 4 + edge], pw);
        return UiLayout.Snap(t.Border[e * 4 + edge]) + (float.IsNaN(p) ? 0 : p);
    }

    // ------------------------------------------------------------------ UXML

    private static readonly int LabelKey = UiNames.Intern("label");
    private static readonly int TextKey = UiNames.Intern("text");
    private static readonly int ValueKey = UiNames.Intern("value");
    private static readonly int LowKey = UiNames.Intern("low-value");
    private static readonly int HighKey = UiNames.Intern("high-value");
    private static readonly int DirectionKey = UiNames.Intern("direction");
    private static readonly int InvertedKey = UiNames.Intern("inverted");
    private static readonly int MaxLengthKey = UiNames.Intern("max-length");
    private static readonly int PasswordKey = UiNames.Intern("password");
    private static readonly int MaskKey = UiNames.Intern("mask-character");
    private static readonly int ReadOnlyKey = UiNames.Intern("readonly");
    private static readonly int ReadOnlyKey2 = UiNames.Intern("is-read-only");
    private static readonly int PlaceholderKey = UiNames.Intern("placeholder-text");
    private static readonly int HidePlaceholderKey = UiNames.Intern("hide-placeholder-on-focus");
    private static readonly int ModeKey = UiNames.Intern("mode");
    private static readonly int VScrollerKey = UiNames.Intern("vertical-scroller-visibility");
    private static readonly int HScrollerKey = UiNames.Intern("horizontal-scroller-visibility");
    private static readonly int TouchKey = UiNames.Intern("touch-scroll-type");
    private static readonly int ElasticityKey = UiNames.Intern("elasticity");
    private static readonly int DecelerationKey = UiNames.Intern("scroll-deceleration-rate");
    private static readonly int WheelKey = UiNames.Intern("mouse-wheel-scroll-size");

    private static float Float(string? s, float fallback) =>
        s != null && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

    private static bool Bool(string? s) => string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);

    private static string? Label(in UxmlElementInfo info)
    {
        string? l = info.Get(LabelKey);
        return string.IsNullOrEmpty(l) ? null : l;
    }

    internal static UiElementFactory ButtonFactory() => (UiTree t, in UxmlElementInfo info, out int element, out int content) =>
    {
        element = content = CreateButton(t, info.Get(TextKey) ?? string.Empty);
    };

    internal static UiElementFactory ToggleFactory() => (UiTree t, in UxmlElementInfo info, out int element, out int content) =>
    {
        element = content = CreateToggle(t, Label(info), info.Get(TextKey), Bool(info.Get(ValueKey)));
    };

    internal static UiElementFactory SliderFactory(bool integer) => (UiTree t, in UxmlElementInfo info, out int element, out int content) =>
    {
        float low = Float(info.Get(LowKey), 0), high = Float(info.Get(HighKey), integer ? 10 : 10);
        element = content = CreateSlider(t, Label(info), low, high, Float(info.Get(ValueKey), low),
            string.Equals(info.Get(DirectionKey), "Vertical", StringComparison.OrdinalIgnoreCase), integer, Bool(info.Get(InvertedKey)));
    };

    internal static UiElementFactory TextFieldFactory(UiTextKind kind) => (UiTree t, in UxmlElementInfo info, out int element, out int content) =>
    {
        element = content = CreateTextField(t, Label(info), info.Get(ValueKey) ?? info.Get(TextKey), kind);
        string? mask = info.Get(MaskKey);
        SetTextFieldOptions(t, element, (int)Float(info.Get(MaxLengthKey), 0), Bool(info.Get(PasswordKey)), string.IsNullOrEmpty(mask) ? '*' : mask[0],
            Bool(info.Get(ReadOnlyKey)) || Bool(info.Get(ReadOnlyKey2)), info.Get(PlaceholderKey), Bool(info.Get(HidePlaceholderKey)));
    };

    internal static UiElementFactory ScrollViewFactory() => (UiTree t, in UxmlElementInfo info, out int element, out int content) =>
    {
        UiScrollMode mode = info.Get(ModeKey) switch
        {
            "Horizontal" => UiScrollMode.Horizontal,
            "VerticalAndHorizontal" => UiScrollMode.VerticalAndHorizontal,
            _ => UiScrollMode.Vertical,
        };
        element = CreateScrollView(t, mode, out content);
        ref UiScrollState s = ref t.ScrollViews[t.ControlSlot[element]];
        s.Vertical = Visibility(info.Get(VScrollerKey));
        s.Horizontal = Visibility(info.Get(HScrollerKey));
        s.Touch = info.Get(TouchKey) switch { "Elastic" => UiTouchScroll.Elastic, "Unrestricted" => UiTouchScroll.Unrestricted, _ => UiTouchScroll.Clamped };
        s.Elasticity = Float(info.Get(ElasticityKey), 0.1f);
        s.Deceleration = Float(info.Get(DecelerationKey), 0.135f);
        s.WheelSize = Float(info.Get(WheelKey), 18);
    };

    private static UiScrollerVisibility Visibility(string? s) => s switch
    {
        "Hidden" => UiScrollerVisibility.Hidden,
        "AlwaysVisible" => UiScrollerVisibility.AlwaysVisible,
        _ => UiScrollerVisibility.Auto,
    };
}
