namespace NexusStudio.AppCore.Ui;

public enum Unit : byte
{
    Auto = 0,
    Px = 1,
    Percent = 2,
}

/// <summary>A length from a style: auto, pixels or percent of the containing box.</summary>
public readonly struct Length
{
    public readonly float Value;
    public readonly Unit Unit;

    public Length(float value, Unit unit)
    {
        Value = value;
        Unit = unit;
    }

    public static readonly Length Auto = default;

    public static Length Px(float v) => new(v, Unit.Px);

    public static Length Percent(float v) => new(v, Unit.Percent);

    public bool IsAuto => Unit == Unit.Auto;

    /// <summary>Resolved against a reference size; NaN when auto or when a percent has no definite reference.</summary>
    public float Resolve(float reference) => Unit switch
    {
        Unit.Px => Value,
        Unit.Percent => float.IsNaN(reference) ? float.NaN : Value * reference / 100f,
        _ => float.NaN,
    };

    public override string ToString() => Unit switch { Unit.Px => Value + "px", Unit.Percent => Value + "%", _ => "auto" };
}

public enum Display : byte
{
    Flex = 0,
    None = 1,
}

public enum Position : byte
{
    Relative = 0,
    Absolute = 1,
}

public enum FlexDirection : byte
{
    Column = 0,
    Row = 1,
    ColumnReverse = 2,
    RowReverse = 3,
}

public enum Wrap : byte
{
    NoWrap = 0,
    Wrap = 1,
    WrapReverse = 2,
}

public enum Justify : byte
{
    FlexStart = 0,
    Center = 1,
    FlexEnd = 2,
    SpaceBetween = 3,
    SpaceAround = 4,
    SpaceEvenly = 5,
}

/// <summary>align-items / align-self / align-content. Auto is only meaningful for align-self.</summary>
public enum Align : byte
{
    Auto = 0,
    FlexStart = 1,
    Center = 2,
    FlexEnd = 3,
    Stretch = 4,
    SpaceBetween = 5,
    SpaceAround = 6,
}

public enum Overflow : byte
{
    Visible = 0,
    Hidden = 1,
}

/// <summary>Edges in CSS order where an array of four is used.</summary>
public static class Edge
{
    public const int Left = 0;
    public const int Top = 1;
    public const int Right = 2;
    public const int Bottom = 3;
}

/// <summary>Handle of an element: index into the tree tables plus a generation that catches stale handles.</summary>
public readonly struct ElementId : System.IEquatable<ElementId>
{
    public readonly int Index;
    public readonly int Generation;

    public ElementId(int index, int generation)
    {
        Index = index;
        Generation = generation;
    }

    public static readonly ElementId None = new(-1, 0);

    public bool IsNone => Index < 0;

    public bool Equals(ElementId other) => Index == other.Index && Generation == other.Generation;

    public override bool Equals(object? obj) => obj is ElementId e && Equals(e);

    public override int GetHashCode() => (Index * 397) ^ Generation;

    public static bool operator ==(ElementId a, ElementId b) => a.Equals(b);

    public static bool operator !=(ElementId a, ElementId b) => !a.Equals(b);

    public override string ToString() => IsNone ? "none" : $"#{Index}.{Generation}";
}
