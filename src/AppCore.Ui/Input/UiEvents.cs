namespace NexusStudio.AppCore.Ui;

// Typed UI events, read in batches through Events<T> (NexusStudio.AppCore). Each carries the tree and the element
// handle; a stale handle (the element was destroyed and its slot reused) is caught with UiTree.IsAlive.

/// <summary>A press and release on a clickable element (Button or anything marked <see cref="UiInteract.Clickable"/>).</summary>
public readonly struct UiClick
{
    public readonly int Tree;
    public readonly ElementId Element;
    /// <summary>The element under the pointer at release: the clicked element or one inside it.</summary>
    public readonly ElementId Target;
    /// <summary>Pointer position in layout units.</summary>
    public readonly float X, Y;

    public UiClick(UiTree t, int element, float x, float y)
        : this(t, element, element, x, y)
    {
    }

    public UiClick(UiTree t, int element, int target, float x, float y)
    {
        Tree = t.TreeId;
        Element = t.Id(element);
        Target = t.Id(target);
        X = x;
        Y = y;
    }

    public bool Is(UiTree t, int element) => Tree == t.TreeId && Element.Index == element && t.IsAlive(Element);
}

/// <summary>A value changed by the user (Toggle: 0 or 1, Slider: its value).</summary>
public readonly struct UiValueChanged
{
    public readonly int Tree;
    public readonly ElementId Element;
    public readonly float Value;

    public UiValueChanged(UiTree t, int element, float value)
    {
        Tree = t.TreeId;
        Element = t.Id(element);
        Value = value;
    }

    public bool Is(UiTree t, int element) => Tree == t.TreeId && Element.Index == element && t.IsAlive(Element);
}

/// <summary>The text of a text field changed; read it with <see cref="UiControls.GetTextFieldValue"/>.</summary>
public readonly struct UiTextChanged
{
    public readonly int Tree;
    public readonly ElementId Element;

    public UiTextChanged(UiTree t, int element)
    {
        Tree = t.TreeId;
        Element = t.Id(element);
    }

    public bool Is(UiTree t, int element) => Tree == t.TreeId && Element.Index == element && t.IsAlive(Element);
}

/// <summary>Enter in a text field.</summary>
public readonly struct UiSubmit
{
    public readonly int Tree;
    public readonly ElementId Element;

    public UiSubmit(UiTree t, int element)
    {
        Tree = t.TreeId;
        Element = t.Id(element);
    }

    public bool Is(UiTree t, int element) => Tree == t.TreeId && Element.Index == element && t.IsAlive(Element);
}

/// <summary>Keyboard focus moved: the control (field root) that got or lost it.</summary>
public readonly struct UiFocusChanged
{
    public readonly int Tree;
    public readonly ElementId Element;
    public readonly bool Focused;

    public UiFocusChanged(UiTree t, int element, bool focused)
    {
        Tree = t.TreeId;
        Element = t.Id(element);
        Focused = focused;
    }
}

/// <summary>The selected row of a list changed (Index -1 = none).</summary>
public readonly struct UiSelectionChanged
{
    public readonly int Tree;
    public readonly ElementId Element;
    public readonly int Index;

    public UiSelectionChanged(UiTree t, int list, int index)
    {
        Tree = t.TreeId;
        Element = t.Id(list);
        Index = index;
    }

    public bool Is(UiTree t, int list) => Tree == t.TreeId && Element.Index == list && t.IsAlive(Element);
}

/// <summary>A row of a list was tapped (also when it was already selected).</summary>
public readonly struct UiItemClicked
{
    public readonly int Tree;
    public readonly ElementId Element;
    public readonly int Index;

    public UiItemClicked(UiTree t, int list, int index)
    {
        Tree = t.TreeId;
        Element = t.Id(list);
        Index = index;
    }

    public bool Is(UiTree t, int list) => Tree == t.TreeId && Element.Index == list && t.IsAlive(Element);
}

public enum UiPointerKind : byte
{
    Down = 0,
    Up = 1,
    Move = 2,
    Wheel = 3,
}

/// <summary>
/// Raw pointer events with the element under the pointer, for custom elements (written only when read).
/// PointerId 0 is the pointer (the mouse, or the first finger acting as one, with Touch set); every finger of a touch
/// screen also comes on its own with PointerId 1 + its slot (two-finger gestures read these). A finger's Move and Up
/// name the element it went down on. Capturing is the reader's: it follows the ids it cares about.
/// </summary>
public readonly struct UiPointer
{
    public readonly int Tree;
    public readonly ElementId Target;
    public readonly UiPointerKind Kind;
    public readonly bool Touch;
    public readonly int Button;
    public readonly int PointerId;
    /// <summary>Layout units; for Wheel, Dx/Dy are the wheel amounts.</summary>
    public readonly float X, Y, Dx, Dy;

    public UiPointer(UiTree t, int target, UiPointerKind kind, bool touch, int button, float x, float y, float dx, float dy, int pointerId = 0)
    {
        Tree = t.TreeId;
        Target = target >= 0 ? t.Id(target) : ElementId.None;
        Kind = kind;
        Touch = touch;
        Button = button;
        PointerId = pointerId;
        X = x;
        Y = y;
        Dx = dx;
        Dy = dy;
    }
}
