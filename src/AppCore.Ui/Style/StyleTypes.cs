using System;
using System.Runtime.CompilerServices;

namespace NexusStudio.AppCore.Ui;

/// <summary>Linear RGBA in 0..1 as written in the style (no colour-space conversion here).</summary>
public readonly struct Color4 : IEquatable<Color4>
{
    public readonly float R, G, B, A;

    public Color4(float r, float g, float b, float a)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }

    public static readonly Color4 Clear = new(0, 0, 0, 0);
    public static readonly Color4 Black = new(0, 0, 0, 1);
    public static readonly Color4 White = new(1, 1, 1, 1);

    public static Color4 FromBytes(int r, int g, int b, float a = 1f) => new(r / 255f, g / 255f, b / 255f, a);

    public bool Equals(Color4 o) => R.Equals(o.R) && G.Equals(o.G) && B.Equals(o.B) && A.Equals(o.A);

    public override bool Equals(object? obj) => obj is Color4 c && Equals(c);

    public override int GetHashCode() => HashCode.Combine(R, G, B, A);

    public static bool operator ==(Color4 a, Color4 b) => a.Equals(b);

    public static bool operator !=(Color4 a, Color4 b) => !a.Equals(b);

    public override string ToString() => $"rgba({R * 255:0.##}, {G * 255:0.##}, {B * 255:0.##}, {A:0.###})";
}

/// <summary>Element states that pseudo-classes test.</summary>
[Flags]
public enum PseudoState : ushort
{
    None = 0,
    Hover = 1 << 0,
    Active = 1 << 1,
    Focus = 1 << 2,
    Checked = 1 << 3,
    Disabled = 1 << 4,
}

/// <summary>Cascade tier of a sheet, compared before specificity: built-in &lt; theme &lt; regular.</summary>
public enum SheetTier : byte
{
    Builtin = 0,
    Theme = 1,
    Regular = 2,
}

public enum Visibility : byte
{
    Visible = 0,
    Hidden = 1,
}

public enum WhiteSpace : byte
{
    Normal = 0,
    NoWrap = 1,
    Pre = 2,
    PreWrap = 3,
}

public enum TextOverflow : byte
{
    Clip = 0,
    Ellipsis = 1,
}

public enum TextOverflowPosition : byte
{
    End = 0,
    Start = 1,
    Middle = 2,
}

public enum FontStyle : byte
{
    Normal = 0,
    Italic = 1,
    Bold = 2,
    BoldAndItalic = 3,
}

/// <summary>-unity-text-align: vertical part then horizontal part.</summary>
public enum TextAnchor : byte
{
    UpperLeft = 0,
    UpperCenter = 1,
    UpperRight = 2,
    MiddleLeft = 3,
    MiddleCenter = 4,
    MiddleRight = 5,
    LowerLeft = 6,
    LowerCenter = 7,
    LowerRight = 8,
}

public enum SliceType : byte
{
    Sliced = 0,
    Tiled = 1,
}

public enum OverflowClipBox : byte
{
    PaddingBox = 0,
    ContentBox = 1,
}

public enum Repeat : byte
{
    NoRepeat = 0,
    Repeat = 1,
    Space = 2,
    Round = 3,
}

public enum BackgroundPositionKeyword : byte
{
    Center = 0,
    Left = 1,
    Top = 2,
    Right = 3,
    Bottom = 4,
}

public enum BackgroundSizeType : byte
{
    Length = 0,
    Cover = 1,
    Contain = 2,
}

public enum Easing : byte
{
    Ease = 0,
    EaseIn,
    EaseOut,
    EaseInOut,
    Linear,
    EaseInSine,
    EaseOutSine,
    EaseInOutSine,
    EaseInCubic,
    EaseOutCubic,
    EaseInOutCubic,
    EaseInCirc,
    EaseOutCirc,
    EaseInOutCirc,
    EaseInElastic,
    EaseOutElastic,
    EaseInOutElastic,
    EaseInBack,
    EaseOutBack,
    EaseInOutBack,
    EaseInBounce,
    EaseOutBounce,
    EaseInOutBounce,
}

/// <summary>background-position-x or -y: an edge keyword plus an offset from it.</summary>
public readonly struct BackgroundPosition : IEquatable<BackgroundPosition>
{
    public readonly BackgroundPositionKeyword Keyword;
    public readonly Length Offset;

    public BackgroundPosition(BackgroundPositionKeyword keyword, Length offset)
    {
        Keyword = keyword;
        Offset = offset;
    }

    public static readonly BackgroundPosition Center = new(BackgroundPositionKeyword.Center, Length.Px(0));

    public bool Equals(BackgroundPosition o) => Keyword == o.Keyword && Offset.Value.Equals(o.Offset.Value) && Offset.Unit == o.Offset.Unit;

    public override bool Equals(object? obj) => obj is BackgroundPosition p && Equals(p);

    public override int GetHashCode() => HashCode.Combine(Keyword, Offset.Value, Offset.Unit);
}

public readonly struct BackgroundSize : IEquatable<BackgroundSize>
{
    public readonly BackgroundSizeType Type;
    public readonly Length X, Y;

    public BackgroundSize(BackgroundSizeType type, Length x, Length y)
    {
        Type = type;
        X = x;
        Y = y;
    }

    /// <summary>Initial value: stretch to fill.</summary>
    public static readonly BackgroundSize Fill = new(BackgroundSizeType.Length, Length.Percent(100), Length.Percent(100));

    public bool Equals(BackgroundSize o) => Type == o.Type && Same(X, o.X) && Same(Y, o.Y);

    public override bool Equals(object? obj) => obj is BackgroundSize s && Equals(s);

    public override int GetHashCode() => HashCode.Combine(Type, X.Value, Y.Value);

    internal static bool Same(Length a, Length b) => a.Unit == b.Unit && a.Value.Equals(b.Value);
}

/// <summary>Up to four values of a list property (transition-*), in source order.</summary>
[InlineArray(4)]
public struct Float4
{
    private float element;
}

[InlineArray(4)]
public struct Int4
{
    private int element;
}

[InlineArray(4)]
public struct Length4
{
    private Length element;
}

[InlineArray(4)]
public struct Color4x4
{
    private Color4 element;
}

public readonly struct TextShadow : IEquatable<TextShadow>
{
    public readonly float X, Y, Blur;
    public readonly Color4 Color;
    /// <summary>No colour was given: the text colour is used.</summary>
    public readonly bool CurrentColor;

    public TextShadow(float x, float y, float blur, Color4 color, bool currentColor)
    {
        X = x;
        Y = y;
        Blur = blur;
        Color = color;
        CurrentColor = currentColor;
    }

    public bool Equals(TextShadow o) => X.Equals(o.X) && Y.Equals(o.Y) && Blur.Equals(o.Blur) && Color == o.Color && CurrentColor == o.CurrentColor;

    public override bool Equals(object? obj) => obj is TextShadow s && Equals(s);

    public override int GetHashCode() => HashCode.Combine(X, Y, Blur, Color, CurrentColor);
}

/// <summary>Computed transition lists; shorter lists repeat to the length of the property list (CSS).</summary>
public struct TransitionSet : IEquatable<TransitionSet>
{
    public byte PropertyCount, DurationCount, DelayCount, EasingCount;
    /// <summary><see cref="StyleProp"/> values, or <see cref="StyleValues.TransitionAll"/> / <see cref="StyleValues.TransitionNone"/>.</summary>
    public Int4 Properties;
    public Float4 Durations;
    public Float4 Delays;
    public Int4 Easings;

    public static TransitionSet Initial
    {
        get
        {
            var t = new TransitionSet { PropertyCount = 1, DurationCount = 1, DelayCount = 1, EasingCount = 1 };
            t.Properties[0] = StyleValues.TransitionAll;
            return t;
        }
    }

    public bool Equals(TransitionSet o)
    {
        if (PropertyCount != o.PropertyCount || DurationCount != o.DurationCount || DelayCount != o.DelayCount || EasingCount != o.EasingCount)
        {
            return false;
        }

        for (int i = 0; i < 4; i++)
        {
            if (Properties[i] != o.Properties[i] || !Durations[i].Equals(o.Durations[i]) || !Delays[i].Equals(o.Delays[i]) || Easings[i] != o.Easings[i])
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => obj is TransitionSet s && Equals(s);

    public override int GetHashCode() => HashCode.Combine(PropertyCount, Properties[0], Durations[0]);
}
