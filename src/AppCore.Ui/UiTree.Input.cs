using System;
using System.Threading;

namespace NexusStudio.AppCore.Ui;

/// <summary>What an element does with the pointer and the keyboard by itself (controls set these; apps may too).</summary>
[Flags]
public enum UiInteract : byte
{
    None = 0,
    /// <summary>Press and release on it is a click: gets :active while pressed, sends <see cref="UiClick"/>.</summary>
    Clickable = 1,
    /// <summary>Takes keyboard focus on press (text inputs).</summary>
    Focusable = 2,
}

/// <summary>Caret and selection of the focused text input, drawn by the renderer.</summary>
public struct UiCaret
{
    /// <summary>Text element that shows the caret, -1 = none.</summary>
    public int Element;
    /// <summary>Caret and selection anchor as indices into the element's displayed text.</summary>
    public int Index, Anchor;
    public bool Visible;
    public Color4 Color, SelectionColor;
}

public sealed partial class UiTree
{
    private static int treeIds;

    /// <summary>Identifies the tree in UI events (several trees may share one event stream).</summary>
    public readonly int TreeId = Interlocked.Increment(ref treeIds);

    // ---- placement owned by code (not by styles or layout)
    /// <summary>Translation of the element and its subtree after layout, in layout units: drawn and hit-tested, not laid out.</summary>
    public float[] OffsetX = Array.Empty<float>();
    public float[] OffsetY = Array.Empty<float>();

    /// <summary>Size set by code (NaN = none): beats width/height from styles, like an inline style.</summary>
    public float[] FixedWidth = Array.Empty<float>();
    public float[] FixedHeight = Array.Empty<float>();
    /// <summary>Hidden by code: laid out, but neither drawn nor picked (recycled list rows).</summary>
    public bool[] Hidden = Array.Empty<bool>();
    /// <summary>
    /// Collapsed by code: display: none whatever the styles say, so the subtree is neither laid out, drawn nor
    /// picked, but keeps its elements and styles (screens that are not shown).
    /// </summary>
    public bool[] Collapsed = Array.Empty<bool>();

    // ---- input
    public UiInteract[] Interact = Array.Empty<UiInteract>();
    /// <summary>Disabled by code (the element itself); descendants get the :disabled state too.</summary>
    public bool[] DisabledSelf = Array.Empty<bool>();
    /// <summary>Control the element belongs to (its root or one of its parts), -1 = none.</summary>
    public int[] ControlOwner = Array.Empty<int>();

    // ---- editable text: a char buffer instead of a string (no allocation per change)
    public char[]?[] TextChars = Array.Empty<char[]?>();
    /// <summary>Characters used in <see cref="TextChars"/>; -1 = the element shows <see cref="Text"/>.</summary>
    public int[] TextLength = Array.Empty<int>();

    /// <summary>
    /// Pixel lengths of styles are rounded to whole device pixels before layout and text sizes are rounded up,
    /// as UI Toolkit does (on by default; layouts compared with Yoga turn it off).
    /// </summary>
    public bool PixelAlignLengths = true;

    /// <summary>Caret of the focused text input.</summary>
    public UiCaret Caret = new() { Element = -1 };

    // ---- safe area: insets of the screen that are covered (notch, rounded corners, system bars)
    /// <summary>Elements whose padding grows by the safe area insets (SafeLayer).</summary>
    public bool[] UseSafeArea = Array.Empty<bool>();
    /// <summary>Left, top, right, bottom in layout units.</summary>
    public readonly float[] SafeArea = new float[4];

    public ReadOnlySpan<char> TextOf(int i) => TextLength[i] >= 0 ? TextChars[i].AsSpan(0, TextLength[i]) : Text[i].AsSpan();

    public bool HasText(int i) => TextLength[i] >= 0 ? TextLength[i] > 0 : !string.IsNullOrEmpty(Text[i]);

    /// <summary>Sets the text from characters, kept in the element's own buffer (allocates only when the buffer grows).</summary>
    public void SetTextChars(int i, ReadOnlySpan<char> text)
    {
        char[]? buf = TextChars[i];
        if (TextLength[i] >= 0 && text.SequenceEqual(buf.AsSpan(0, TextLength[i])))
        {
            return;
        }

        if (buf == null || buf.Length < text.Length)
        {
            buf = TextChars[i] = new char[Math.Max(16, Math.Max(text.Length, (buf?.Length ?? 0) * 2))];
        }

        text.CopyTo(buf);
        TextLength[i] = text.Length;
        Text[i] = null;
        VisualDirty[i] = true;
        Changed = true;
        if (HasMeasure[i])
        {
            MarkDirty(i);
        }
    }

    /// <summary>Sets a size that styles do not override (NaN keeps the styled one).</summary>
    public void SetFixedSize(int i, float width, float height)
    {
        if (Same(FixedWidth[i], width) && Same(FixedHeight[i], height))
        {
            return;
        }

        FixedWidth[i] = width;
        FixedHeight[i] = height;
        MarkDirty(i);
    }

    private static bool Same(float a, float b) => a == b || (float.IsNaN(a) && float.IsNaN(b));

    public void SetHidden(int i, bool hidden)
    {
        if (Hidden[i] != hidden)
        {
            Hidden[i] = hidden;
            Changed = true;
        }
    }

    public void SetCollapsed(int i, bool collapsed)
    {
        if (Collapsed[i] != collapsed)
        {
            Collapsed[i] = collapsed;
            MarkStyleDirty(i, false);
            Changed = true;
        }
    }

    public void SetOffset(int i, float x, float y)
    {
        if (OffsetX[i] == x && OffsetY[i] == y)
        {
            return;
        }

        OffsetX[i] = x;
        OffsetY[i] = y;
        Changed = true;
    }

    /// <summary>Enables or disables the element: it and its descendants get :disabled and stop reacting to input.</summary>
    public void SetEnabled(int i, bool enabled)
    {
        if (DisabledSelf[i] == !enabled)
        {
            return;
        }

        DisabledSelf[i] = !enabled;
        PropagateDisabled(i, IsDisabledByAncestors(i));
    }

    /// <summary>True when the element or one of its ancestors is disabled.</summary>
    public bool IsDisabled(int i) => (Pseudo[i] & PseudoState.Disabled) != 0;

    private bool IsDisabledByAncestors(int i)
    {
        for (int p = Parent[i]; p >= 0; p = Parent[p])
        {
            if (DisabledSelf[p])
            {
                return true;
            }
        }

        return false;
    }

    private void PropagateDisabled(int i, bool inherited)
    {
        bool disabled = inherited || DisabledSelf[i];
        SetPseudoState(i, PseudoState.Disabled, disabled);
        for (int c = FirstChild[i]; c >= 0; c = NextSibling[c])
        {
            PropagateDisabled(c, disabled);
        }
    }

    /// <summary>Sets the safe area insets (layout units); SafeLayer elements are laid out again.</summary>
    public void SetSafeArea(float left, float top, float right, float bottom)
    {
        if (SafeArea[0] == left && SafeArea[1] == top && SafeArea[2] == right && SafeArea[3] == bottom)
        {
            return;
        }

        SafeArea[0] = left;
        SafeArea[1] = top;
        SafeArea[2] = right;
        SafeArea[3] = bottom;
        for (int i = 0; i < Count; i++)
        {
            if (Alive[i] && UseSafeArea[i])
            {
                MarkDirty(i);
            }
        }
    }

    private void InitInput(int i)
    {
        OffsetX[i] = OffsetY[i] = 0;
        FixedWidth[i] = FixedHeight[i] = float.NaN;
        Hidden[i] = false;
        Collapsed[i] = false;
        Interact[i] = UiInteract.None;
        DisabledSelf[i] = false;
        ControlOwner[i] = -1;
        TextLength[i] = -1;
        UseSafeArea[i] = false;
        Control[i] = UiControl.None;
        ControlSlot[i] = -1;
        RunsOn[i] = 0;
        Styled[i] = false;
        OwnText[i] = 0;
    }

    private void FreeInput(int i)
    {
        TextChars[i] = null;
        TextLength[i] = -1;
        if (Caret.Element == i)
        {
            Caret.Element = -1;
        }
    }

    /// <summary>A child moved under a parent: it takes the parent's disabled state.</summary>
    private void InheritDisabled(int child)
    {
        bool inherited = (Pseudo[Parent[child]] & PseudoState.Disabled) != 0;
        bool has = (Pseudo[child] & PseudoState.Disabled) != 0;
        if (inherited || (has && !DisabledSelf[child]))
        {
            PropagateDisabled(child, inherited);
        }
    }

    private void ResizeInput(int capacity)
    {
        Array.Resize(ref OffsetX, capacity);
        Array.Resize(ref OffsetY, capacity);
        Array.Resize(ref FixedWidth, capacity);
        Array.Resize(ref FixedHeight, capacity);
        Array.Resize(ref Hidden, capacity);
        Array.Resize(ref Collapsed, capacity);
        Array.Resize(ref Interact, capacity);
        Array.Resize(ref DisabledSelf, capacity);
        Array.Resize(ref ControlOwner, capacity);
        Array.Resize(ref TextChars, capacity);
        Array.Resize(ref TextLength, capacity);
        Array.Resize(ref UseSafeArea, capacity);
        Array.Resize(ref Control, capacity);
        Array.Resize(ref ControlSlot, capacity);
        ResizeTransitions(capacity);
    }
}
