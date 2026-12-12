using System;

namespace NexusStudio.AppCore.Ui;

public enum MeasureMode : byte
{
    /// <summary>No constraint: report the natural size.</summary>
    Undefined = 0,
    /// <summary>The size is given.</summary>
    Exactly = 1,
    /// <summary>Up to the given size.</summary>
    AtMost = 2,
}

/// <summary>Content size of a leaf (text, image) for the given constraints, in pixels, without padding and border.</summary>
public delegate void MeasureFunc(UiTree tree, int element, float width, MeasureMode widthMode, float height, MeasureMode heightMode,
    out float measuredWidth, out float measuredHeight);

/// <summary>
/// The element tree as tables: one array per property, an element is an index. Hierarchy is an
/// intrusive linked list (parent, first/last child, siblings). Arrays grow by doubling, which is the
/// only allocation here; give the expected size up front to keep frames allocation-free.
/// Style arrays are written by the style system (or directly) followed by <see cref="MarkDirty"/>.
/// </summary>
public sealed partial class UiTree
{
    public int Capacity { get; private set; }
    public int Count { get; private set; }
    public int AliveCount { get; private set; }

    // ---- identity and hierarchy
    public int[] Generation = Array.Empty<int>();
    public bool[] Alive = Array.Empty<bool>();
    public int[] Parent = Array.Empty<int>();
    public int[] FirstChild = Array.Empty<int>();
    public int[] LastChild = Array.Empty<int>();
    public int[] NextSibling = Array.Empty<int>();
    public int[] PrevSibling = Array.Empty<int>();
    private int[] free = Array.Empty<int>();
    private int freeCount;

    // ---- layout style (UI Toolkit defaults)
    public Display[] Display = Array.Empty<Display>();
    public Position[] Position = Array.Empty<Position>();
    public FlexDirection[] Direction = Array.Empty<FlexDirection>();
    public Wrap[] Wrap = Array.Empty<Wrap>();
    public Justify[] Justify = Array.Empty<Justify>();
    public Align[] AlignItems = Array.Empty<Align>();
    public Align[] AlignSelf = Array.Empty<Align>();
    public Align[] AlignContent = Array.Empty<Align>();
    public Overflow[] Overflow = Array.Empty<Overflow>();
    public float[] Grow = Array.Empty<float>();
    public float[] Shrink = Array.Empty<float>();
    public Length[] Basis = Array.Empty<Length>();
    public Length[] Width = Array.Empty<Length>();
    public Length[] Height = Array.Empty<Length>();
    public Length[] MinWidth = Array.Empty<Length>();
    public Length[] MinHeight = Array.Empty<Length>();
    public Length[] MaxWidth = Array.Empty<Length>();
    public Length[] MaxHeight = Array.Empty<Length>();
    /// <summary>Four per element, indexed element * 4 + <see cref="Edge"/>.</summary>
    public Length[] Margin = Array.Empty<Length>();
    public Length[] Padding = Array.Empty<Length>();
    public float[] Border = Array.Empty<float>();
    public Length[] Inset = Array.Empty<Length>();

    // ---- content measurement
    public bool[] HasMeasure = Array.Empty<bool>();
    public MeasureFunc? Measure;

    // ---- layout result: border box relative to the parent's border box, and absolute
    public float[] LayoutX = Array.Empty<float>();
    public float[] LayoutY = Array.Empty<float>();
    public float[] LayoutW = Array.Empty<float>();
    public float[] LayoutH = Array.Empty<float>();
    public float[] AbsX = Array.Empty<float>();
    public float[] AbsY = Array.Empty<float>();
    /// <summary>Absolute border box snapped to device pixels (what is drawn).</summary>
    public float[] RectX = Array.Empty<float>();
    public float[] RectY = Array.Empty<float>();
    public float[] RectW = Array.Empty<float>();
    public float[] RectH = Array.Empty<float>();

    // ---- layout bookkeeping (see UiLayout)
    public bool[] Dirty = Array.Empty<bool>();
    internal LayoutCache[] Cache = Array.Empty<LayoutCache>();
    internal CacheEntry[] Measurements = Array.Empty<CacheEntry>();
    internal int LayoutGeneration;
    public const int MeasurementsPerElement = 8;
    internal NodeLayout[] Node = Array.Empty<NodeLayout>();

    public UiTree(int capacity = 256)
    {
        EnsureCapacity(Math.Max(capacity, 4));
    }

    public ElementId Id(int index) => new(index, Generation[index]);

    public bool IsAlive(ElementId id) => id.Index >= 0 && id.Index < Count && Alive[id.Index] && Generation[id.Index] == id.Generation;

    /// <summary>A new detached element with default style.</summary>
    public int Create()
    {
        int i;
        if (freeCount > 0)
        {
            i = free[--freeCount];
        }
        else
        {
            if (Count == Capacity)
            {
                EnsureCapacity(Capacity * 2);
            }

            i = Count++;
        }

        Alive[i] = true;
        Generation[i]++;
        Parent[i] = FirstChild[i] = LastChild[i] = NextSibling[i] = PrevSibling[i] = -1;
        ResetStyle(i);
        InitStyleIdentity(i);
        InitContent(i);
        InitInput(i);
        AliveCount++;
        return i;
    }

    public void ResetStyle(int i)
    {
        Display[i] = Ui.Display.Flex;
        Position[i] = Ui.Position.Relative;
        Direction[i] = FlexDirection.Column;
        Wrap[i] = Ui.Wrap.NoWrap;
        Justify[i] = Ui.Justify.FlexStart;
        AlignItems[i] = Align.Stretch;
        AlignSelf[i] = Align.Auto;
        AlignContent[i] = Align.FlexStart;
        Overflow[i] = Ui.Overflow.Visible;
        Grow[i] = 0;
        Shrink[i] = 1;
        Basis[i] = Width[i] = Height[i] = MinWidth[i] = MinHeight[i] = MaxWidth[i] = MaxHeight[i] = Length.Auto;
        for (int e = 0; e < 4; e++)
        {
            Margin[i * 4 + e] = Length.Px(0);
            Padding[i * 4 + e] = Length.Px(0);
            Border[i * 4 + e] = 0;
            Inset[i * 4 + e] = Length.Auto;
        }

        HasMeasure[i] = false;
        LayoutX[i] = LayoutY[i] = LayoutW[i] = LayoutH[i] = AbsX[i] = AbsY[i] = 0;
        Dirty[i] = true;
        Cache[i] = default;
        Cache[i].Layout.AvailW = Cache[i].Layout.AvailH = -1;
        Node[i] = default;
        Node[i].ComputedBasis = float.NaN;
        ResetComputedStyle(i);
    }

    /// <summary>Destroys the element and its whole subtree.</summary>
    public void Destroy(int i)
    {
        if (!Alive[i])
        {
            return;
        }

        Detach(i);
        DestroySubtree(i);
    }

    private void DestroySubtree(int i)
    {
        for (int c = FirstChild[i]; c >= 0;)
        {
            int next = NextSibling[c];
            DestroySubtree(c);
            c = next;
        }

        Alive[i] = false;
        FreeStyleIdentity(i);
        FreeInput(i);
        Text[i] = null;
        Parent[i] = FirstChild[i] = LastChild[i] = NextSibling[i] = PrevSibling[i] = -1;
        if (freeCount == free.Length)
        {
            Array.Resize(ref free, Math.Max(16, free.Length * 2));
        }

        free[freeCount++] = i;
        AliveCount--;
    }

    public void AppendChild(int parent, int child) => InsertBefore(parent, child, -1);

    /// <summary>Inserts child before the sibling (-1 = at the end); a child elsewhere is moved.</summary>
    public void InsertBefore(int parent, int child, int before)
    {
        if (child == parent)
        {
            throw new InvalidOperationException("An element cannot be its own child.");
        }

        Detach(child);
        Parent[child] = parent;
        if (before < 0)
        {
            PrevSibling[child] = LastChild[parent];
            NextSibling[child] = -1;
            if (LastChild[parent] >= 0)
            {
                NextSibling[LastChild[parent]] = child;
            }
            else
            {
                FirstChild[parent] = child;
            }

            LastChild[parent] = child;
        }
        else
        {
            if (Parent[before] != parent)
            {
                throw new InvalidOperationException("The sibling is not a child of this parent.");
            }

            PrevSibling[child] = PrevSibling[before];
            NextSibling[child] = before;
            if (PrevSibling[before] >= 0)
            {
                NextSibling[PrevSibling[before]] = child;
            }
            else
            {
                FirstChild[parent] = child;
            }

            PrevSibling[before] = child;
        }

        MarkDirty(parent);
        // New ancestors: new inherited values, sheets and selector context.
        MarkStyleDirty(child, true);
        InheritDisabled(child);
    }

    /// <summary>Takes the element out of its parent (it stays alive).</summary>
    public void Detach(int i)
    {
        int p = Parent[i];
        if (p < 0)
        {
            return;
        }

        if (PrevSibling[i] >= 0)
        {
            NextSibling[PrevSibling[i]] = NextSibling[i];
        }
        else
        {
            FirstChild[p] = NextSibling[i];
        }

        if (NextSibling[i] >= 0)
        {
            PrevSibling[NextSibling[i]] = PrevSibling[i];
        }
        else
        {
            LastChild[p] = PrevSibling[i];
        }

        Parent[i] = NextSibling[i] = PrevSibling[i] = -1;
        MarkDirty(p);
    }

    public int ChildCount(int i)
    {
        int n = 0;
        for (int c = FirstChild[i]; c >= 0; c = NextSibling[c])
        {
            n++;
        }

        return n;
    }

    /// <summary>Layout of this element and its ancestors must be recomputed.</summary>
    public void MarkDirty(int i)
    {
        Changed = true;
        while (i >= 0)
        {
            Dirty[i] = true;
            Node[i].ComputedBasis = float.NaN;
            i = Parent[i];
        }
    }

    // ---- convenience setters for code and tests (the style system writes the arrays directly)

    public void SetMargin(int i, float left, float top, float right, float bottom)
    {
        Margin[i * 4] = Length.Px(left);
        Margin[i * 4 + 1] = Length.Px(top);
        Margin[i * 4 + 2] = Length.Px(right);
        Margin[i * 4 + 3] = Length.Px(bottom);
        MarkDirty(i);
    }

    public void SetPadding(int i, float left, float top, float right, float bottom)
    {
        Padding[i * 4] = Length.Px(left);
        Padding[i * 4 + 1] = Length.Px(top);
        Padding[i * 4 + 2] = Length.Px(right);
        Padding[i * 4 + 3] = Length.Px(bottom);
        MarkDirty(i);
    }

    public void SetBorder(int i, float left, float top, float right, float bottom)
    {
        Border[i * 4] = left;
        Border[i * 4 + 1] = top;
        Border[i * 4 + 2] = right;
        Border[i * 4 + 3] = bottom;
        MarkDirty(i);
    }

    public void SetSize(int i, Length width, Length height)
    {
        Width[i] = width;
        Height[i] = height;
        MarkDirty(i);
    }

    private void EnsureCapacity(int capacity)
    {
        Array.Resize(ref Generation, capacity);
        Array.Resize(ref Alive, capacity);
        Array.Resize(ref Parent, capacity);
        Array.Resize(ref FirstChild, capacity);
        Array.Resize(ref LastChild, capacity);
        Array.Resize(ref NextSibling, capacity);
        Array.Resize(ref PrevSibling, capacity);
        Array.Resize(ref Display, capacity);
        Array.Resize(ref Position, capacity);
        Array.Resize(ref Direction, capacity);
        Array.Resize(ref Wrap, capacity);
        Array.Resize(ref Justify, capacity);
        Array.Resize(ref AlignItems, capacity);
        Array.Resize(ref AlignSelf, capacity);
        Array.Resize(ref AlignContent, capacity);
        Array.Resize(ref Overflow, capacity);
        Array.Resize(ref Grow, capacity);
        Array.Resize(ref Shrink, capacity);
        Array.Resize(ref Basis, capacity);
        Array.Resize(ref Width, capacity);
        Array.Resize(ref Height, capacity);
        Array.Resize(ref MinWidth, capacity);
        Array.Resize(ref MinHeight, capacity);
        Array.Resize(ref MaxWidth, capacity);
        Array.Resize(ref MaxHeight, capacity);
        Array.Resize(ref Margin, capacity * 4);
        Array.Resize(ref Padding, capacity * 4);
        Array.Resize(ref Border, capacity * 4);
        Array.Resize(ref Inset, capacity * 4);
        Array.Resize(ref HasMeasure, capacity);
        Array.Resize(ref LayoutX, capacity);
        Array.Resize(ref LayoutY, capacity);
        Array.Resize(ref LayoutW, capacity);
        Array.Resize(ref LayoutH, capacity);
        Array.Resize(ref AbsX, capacity);
        Array.Resize(ref AbsY, capacity);
        Array.Resize(ref RectX, capacity);
        Array.Resize(ref RectY, capacity);
        Array.Resize(ref RectW, capacity);
        Array.Resize(ref RectH, capacity);
        Array.Resize(ref Dirty, capacity);
        Array.Resize(ref Cache, capacity);
        Array.Resize(ref Measurements, capacity * MeasurementsPerElement);
        Array.Resize(ref Node, capacity);
        ResizeStyle(capacity);
        ResizeContent(capacity);
        ResizeInput(capacity);
        Capacity = capacity;
    }
}

/// <summary>One cached layout result: constraints (available sizes include margins) and the measured border box.</summary>
internal struct CacheEntry
{
    public float AvailW, AvailH;
    public MeasureMode WMode, HMode;
    public float W, H;
}

/// <summary>Yoga's per-node cache: the last full layout and a ring of eight measurements, valid within a pass or until dirty.</summary>
internal struct LayoutCache
{
    public int Generation;
    public int NextMeasurement;
    public int MeasurementCount;
    public CacheEntry Layout;
}

/// <summary>Working values of the layout algorithm for one element.</summary>
internal struct NodeLayout
{
    public float MeasuredW, MeasuredH;
    /// <summary>Flex basis computed by the parent; kept until the element is dirty (as Yoga does).</summary>
    public float ComputedBasis;
    public int Line;
    /// <summary>Position from the parent's flex-start edges along its main and cross axes.</summary>
    public float PosMain, PosCross;
}
