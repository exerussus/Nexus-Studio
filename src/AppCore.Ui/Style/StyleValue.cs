using System;

namespace NexusStudio.AppCore.Ui;

public enum UssTokenKind : byte
{
    Ident,
    Number,
    Dimension,
    Percent,
    Color,
    /// <summary>url(...): <see cref="UssToken.Name"/> is the interned path.</summary>
    Url,
    /// <summary>resource(...): <see cref="UssToken.Name"/> is the interned path.</summary>
    Resource,
    String,
    Comma,
    Slash,
    /// <summary>var(--name[, fallback]): the fallback tokens follow; <see cref="UssToken.Fallback"/> is their count (-1 = no fallback).</summary>
    Var,
}

public enum DimUnit : byte
{
    None,
    Px,
    S,
    Ms,
    Deg,
    Rad,
    Grad,
    Turn,
    Unknown,
}

/// <summary>A value token; functions that produce a single value (rgb, url) are already folded.</summary>
public struct UssToken
{
    public UssTokenKind Kind;
    public DimUnit Unit;
    /// <summary>Interned identifier, path or custom property name.</summary>
    public int Name;
    public float Number;
    public int Fallback;
    public Color4 Color;

    public override string ToString() => Kind switch
    {
        UssTokenKind.Ident => UiNames.Get(Name),
        UssTokenKind.Number => Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
        UssTokenKind.Dimension => Number.ToString(System.Globalization.CultureInfo.InvariantCulture) + Unit.ToString().ToLowerInvariant(),
        UssTokenKind.Percent => Number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%",
        UssTokenKind.Color => Color.ToString(),
        UssTokenKind.Url => "url(\"" + UiNames.Get(Name) + "\")",
        UssTokenKind.Resource => "resource(\"" + UiNames.Get(Name) + "\")",
        UssTokenKind.String => "\"" + UiNames.Get(Name) + "\"",
        UssTokenKind.Comma => ",",
        UssTokenKind.Slash => "/",
        UssTokenKind.Var => "var(" + UiNames.Get(Name) + ")",
        _ => "?",
    };
}

/// <summary>
/// A parsed longhand value. Which fields are used depends on the property's <see cref="StyleValueType"/>:
/// lengths and numbers in X/Y/Z (with units UX/UY), keywords, integers and resources in I (and J),
/// colours in Color, lists in Count with Times / Ids.
/// </summary>
public struct StyleValue
{
    /// <summary>The value is the keyword <c>initial</c>.</summary>
    public bool Initial;
    public float X, Y, Z;
    public Unit UX, UY;
    public int I;
    public byte J;
    public Color4 Color;
    public byte Count;
    public Float4 Times;
    public Int4 Ids;

    public Length LengthX => new(X, UX);

    public Length LengthY => new(Y, UY);

    public static StyleValue InitialValue => new() { Initial = true };
}

/// <summary>A longhand and its value; the output of shorthand expansion.</summary>
public struct StyleDecl
{
    public StyleProp Prop;
    public StyleValue Value;

    public StyleDecl(StyleProp prop, in StyleValue value)
    {
        Prop = prop;
        Value = value;
    }
}

/// <summary>Interned ids of the keywords the value parser looks for.</summary>
internal static class Words
{
    public static readonly int Auto = UiNames.Intern("auto");
    public static readonly int None = UiNames.Intern("none");
    public static readonly int Initial = UiNames.Intern("initial");
    public static readonly int All = UiNames.Intern("all");
    public static readonly int Cover = UiNames.Intern("cover");
    public static readonly int Contain = UiNames.Intern("contain");
    public static readonly int Left = UiNames.Intern("left");
    public static readonly int Right = UiNames.Intern("right");
    public static readonly int Top = UiNames.Intern("top");
    public static readonly int Bottom = UiNames.Intern("bottom");
    public static readonly int Center = UiNames.Intern("center");
    public static readonly int RepeatX = UiNames.Intern("repeat-x");
    public static readonly int RepeatY = UiNames.Intern("repeat-y");
    public static readonly int NoRepeat = UiNames.Intern("no-repeat");
    public static readonly int Repeat = UiNames.Intern("repeat");
    public static readonly int Space = UiNames.Intern("space");
    public static readonly int Round = UiNames.Intern("round");
    public static readonly int StretchToFill = UiNames.Intern("stretch-to-fill");
    public static readonly int ScaleAndCrop = UiNames.Intern("scale-and-crop");
    public static readonly int ScaleToFit = UiNames.Intern("scale-to-fit");

    /// <summary>Keyword ids per property, index = enum value.</summary>
    public static readonly int[]?[] Keywords = BuildKeywords();

    public static readonly int[] Easings = Intern(new[]
    {
        "ease", "ease-in", "ease-out", "ease-in-out", "linear", "ease-in-sine", "ease-out-sine", "ease-in-out-sine",
        "ease-in-cubic", "ease-out-cubic", "ease-in-out-cubic", "ease-in-circ", "ease-out-circ", "ease-in-out-circ",
        "ease-in-elastic", "ease-out-elastic", "ease-in-out-elastic", "ease-in-back", "ease-out-back", "ease-in-out-back",
        "ease-in-bounce", "ease-out-bounce", "ease-in-out-bounce",
    });

    private static int[]?[] BuildKeywords()
    {
        var r = new int[]?[(int)StyleProp.Count];
        for (int p = 0; p < r.Length; p++)
        {
            string[]? kw = StyleProps.Info[p].Keywords;
            if (kw != null)
            {
                r[p] = Intern(kw);
            }
        }

        return r;
    }

    private static int[] Intern(string[] words)
    {
        var ids = new int[words.Length];
        for (int i = 0; i < words.Length; i++)
        {
            ids[i] = UiNames.Intern(words[i]);
        }

        return ids;
    }

    public static int IndexOf(int[] ids, int id)
    {
        for (int i = 0; i < ids.Length; i++)
        {
            if (ids[i] == id)
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>Turns value tokens into typed values; shared by the sheet compiler and by var() substitution at resolve time.</summary>
public static class StyleValues
{
    public const int TransitionAll = -1;
    public const int TransitionNone = -2;
    public const int MaxListEntries = 4;

    /// <summary>Most longhands a shorthand expands into.</summary>
    public const int MaxExpansion = 4;

    public static bool IsInitial(ReadOnlySpan<UssToken> t) => t.Length == 1 && t[0].Kind == UssTokenKind.Ident && t[0].Name == Words.Initial;

    /// <summary>Parses a longhand. On failure returns false and an error for diagnostics.</summary>
    public static bool ParseLonghand(StyleProp p, ReadOnlySpan<UssToken> t, out StyleValue v, out string? error)
    {
        v = default;
        error = null;
        if (t.Length == 0)
        {
            error = "empty value";
            return false;
        }

        if (IsInitial(t))
        {
            v.Initial = true;
            return true;
        }

        ref readonly StylePropInfo info = ref StyleProps.Get(p);
        switch (info.Type)
        {
            case StyleValueType.Keyword:
            {
                int[] kw = Words.Keywords[(int)p]!;
                if (t.Length == 1 && t[0].Kind == UssTokenKind.Ident)
                {
                    int k = Words.IndexOf(kw, t[0].Name);
                    if (k >= 0)
                    {
                        v.I = k;
                        return true;
                    }
                }

                error = "expected one of: " + string.Join(", ", info.Keywords!);
                return false;
            }

            case StyleValueType.Length:
                if (t.Length == 1 && ReadLength(t[0], AllowsNone(p), out v.X, out v.UX))
                {
                    return true;
                }

                error = "expected a length (px, %, auto)";
                return false;

            case StyleValueType.FontSize:
                if (t.Length == 1 && ReadLength(t[0], false, out v.X, out v.UX) && v.UX != Unit.Auto)
                {
                    return true;
                }

                error = "expected a font size (px or %)";
                return false;

            case StyleValueType.Pixels:
                if (t.Length == 1 && ReadPixels(t[0], out v.X))
                {
                    return true;
                }

                error = "expected a size in px";
                return false;

            case StyleValueType.Number:
                if (t.Length == 1 && t[0].Kind == UssTokenKind.Number)
                {
                    v.X = t[0].Number;
                    return true;
                }

                error = "expected a number";
                return false;

            case StyleValueType.Integer:
                if (t.Length == 1 && t[0].Kind == UssTokenKind.Number && t[0].Number == MathF.Floor(t[0].Number))
                {
                    v.I = (int)t[0].Number;
                    return true;
                }

                if (t.Length == 1 && t[0].Kind == UssTokenKind.Dimension && t[0].Unit == DimUnit.Px)
                {
                    v.I = (int)t[0].Number;
                    return true;
                }

                error = "expected an integer";
                return false;

            case StyleValueType.Color:
                if (t.Length == 1 && ReadColor(t[0], out v.Color))
                {
                    return true;
                }

                error = "expected a colour";
                return false;

            case StyleValueType.Resource:
                if (t.Length == 1)
                {
                    if (t[0].Kind == UssTokenKind.Ident && t[0].Name == Words.None)
                    {
                        v.I = 0;
                        return true;
                    }

                    if (t[0].Kind is UssTokenKind.Url or UssTokenKind.Resource or UssTokenKind.String)
                    {
                        v.I = t[0].Name;
                        v.J = (byte)(t[0].Kind == UssTokenKind.Resource ? 1 : 0);
                        return true;
                    }
                }

                error = "expected url(...), resource(...) or none";
                return false;

            case StyleValueType.BackgroundPositionX:
            case StyleValueType.BackgroundPositionY:
                if (ParseBackgroundPositionAxis(t, info.Type == StyleValueType.BackgroundPositionX, ref v))
                {
                    return true;
                }

                error = "expected a background position";
                return false;

            case StyleValueType.BackgroundRepeat:
                if (ParseRepeat(t, ref v))
                {
                    return true;
                }

                error = "expected repeat, no-repeat, space, round, repeat-x or repeat-y";
                return false;

            case StyleValueType.BackgroundSize:
                if (ParseBackgroundSize(t, ref v))
                {
                    return true;
                }

                error = "expected cover, contain or one or two lengths";
                return false;

            case StyleValueType.TextShadow:
                if (ParseTextShadow(t, ref v))
                {
                    return true;
                }

                error = "expected <x> <y> [<blur>] [<colour>]";
                return false;

            case StyleValueType.Translate:
                if (t.Length == 1 && IsWord(t[0], Words.None))
                {
                    v.UX = v.UY = Unit.Px;
                    return true;
                }

                if (t.Length is >= 1 and <= 3 && ReadLength(t[0], false, out v.X, out v.UX) && v.UX != Unit.Auto)
                {
                    v.Y = 0;
                    v.UY = Unit.Px;
                    if (t.Length >= 2 && (!ReadLength(t[1], false, out v.Y, out v.UY) || v.UY == Unit.Auto))
                    {
                        break;
                    }

                    if (t.Length == 3 && !ReadPixels(t[2], out v.Z))
                    {
                        break;
                    }

                    return true;
                }

                error = "expected translate <x> [<y> [<z>]] or none";
                return false;

            case StyleValueType.Scale:
                if (t.Length == 1 && IsWord(t[0], Words.None))
                {
                    v.X = v.Y = 1;
                    return true;
                }

                if (t.Length is >= 1 and <= 3 && ReadScale(t[0], out v.X))
                {
                    v.Y = v.X;
                    if (t.Length >= 2 && !ReadScale(t[1], out v.Y))
                    {
                        break;
                    }

                    return true;
                }

                error = "expected scale <x> [<y>] or none";
                return false;

            case StyleValueType.Rotate:
                if (t.Length == 1 && IsWord(t[0], Words.None))
                {
                    v.X = 0;
                    return true;
                }

                if (t.Length == 1 && ReadAngle(t[0], out v.X))
                {
                    return true;
                }

                error = "expected an angle (deg, rad, grad, turn) or none";
                return false;

            case StyleValueType.TransformOrigin:
                if (ParseTransformOrigin(t, ref v))
                {
                    return true;
                }

                error = "expected transform-origin <x> [<y>]";
                return false;

            case StyleValueType.PropertyList:
                return ParsePropertyList(t, ref v, out error);

            case StyleValueType.TimeList:
                return ParseList(t, ref v, ReadTimeEntry, "expected times (s or ms)", out error);

            case StyleValueType.EasingList:
                return ParseList(t, ref v, ReadEasingEntry, "expected timing functions", out error);
        }

        error ??= "invalid value";
        return false;
    }

    /// <summary>Expands a shorthand into longhands. Returns the number written to <paramref name="output"/>, or -1 with an error.</summary>
    public static int Expand(StyleProp p, ReadOnlySpan<UssToken> t, Span<StyleDecl> output, out string? error)
    {
        error = null;
        if (t.Length == 0)
        {
            error = "empty value";
            return -1;
        }

        bool initial = IsInitial(t);
        switch (p)
        {
            case StyleProp.Margin:
                return Box(t, output, StyleProp.MarginTop, StyleProp.MarginRight, StyleProp.MarginBottom, StyleProp.MarginLeft, initial, out error);
            case StyleProp.Padding:
                return Box(t, output, StyleProp.PaddingTop, StyleProp.PaddingRight, StyleProp.PaddingBottom, StyleProp.PaddingLeft, initial, out error);
            case StyleProp.BorderWidth:
                return Box(t, output, StyleProp.BorderTopWidth, StyleProp.BorderRightWidth, StyleProp.BorderBottomWidth, StyleProp.BorderLeftWidth, initial, out error);
            case StyleProp.BorderColor:
                return Box(t, output, StyleProp.BorderTopColor, StyleProp.BorderRightColor, StyleProp.BorderBottomColor, StyleProp.BorderLeftColor, initial, out error);
            case StyleProp.BorderRadius:
                return Box(t, output, StyleProp.BorderTopLeftRadius, StyleProp.BorderTopRightRadius, StyleProp.BorderBottomRightRadius,
                    StyleProp.BorderBottomLeftRadius, initial, out error);
            case StyleProp.Flex:
                return ExpandFlex(t, output, initial, out error);
            case StyleProp.BackgroundPosition:
                return ExpandBackgroundPosition(t, output, initial, out error);
            case StyleProp.UnityBackgroundScaleMode:
                return ExpandScaleMode(t, output, initial, out error);
            case StyleProp.UnityTextOutline:
                return ExpandTextOutline(t, output, initial, out error);
            case StyleProp.Transition:
                return ExpandTransition(t, output, initial, out error);
        }

        error = "not a shorthand";
        return -1;
    }

    // ---------------------------------------------------------------- shorthands

    private static int Box(ReadOnlySpan<UssToken> t, Span<StyleDecl> o, StyleProp top, StyleProp right, StyleProp bottom, StyleProp left, bool initial,
        out string? error)
    {
        error = null;
        if (initial)
        {
            o[0] = new StyleDecl(top, StyleValue.InitialValue);
            o[1] = new StyleDecl(right, StyleValue.InitialValue);
            o[2] = new StyleDecl(bottom, StyleValue.InitialValue);
            o[3] = new StyleDecl(left, StyleValue.InitialValue);
            return 4;
        }

        if (t.Length > 4)
        {
            error = "at most four values";
            return -1;
        }

        Span<StyleValue> v = stackalloc StyleValue[4];
        for (int i = 0; i < t.Length; i++)
        {
            if (!ParseLonghand(top, t.Slice(i, 1), out v[i], out error) || v[i].Initial)
            {
                error ??= "initial must stand alone";
                return -1;
            }
        }

        // CSS order: top right bottom left; missing values copy the opposite side.
        StyleValue vt = v[0];
        StyleValue vr = t.Length > 1 ? v[1] : vt;
        StyleValue vb = t.Length > 2 ? v[2] : vt;
        StyleValue vl = t.Length > 3 ? v[3] : vr;
        o[0] = new StyleDecl(top, vt);
        o[1] = new StyleDecl(right, vr);
        o[2] = new StyleDecl(bottom, vb);
        o[3] = new StyleDecl(left, vl);
        return 4;
    }

    /// <summary>flex: none | auto | [grow [shrink]] || basis (UI Toolkit rules: a bare number gives basis 0%).</summary>
    private static int ExpandFlex(ReadOnlySpan<UssToken> t, Span<StyleDecl> o, bool initial, out string? error)
    {
        error = null;
        StyleValue grow = default, shrink = default, basis = default;
        if (initial)
        {
            grow = shrink = basis = StyleValue.InitialValue;
        }
        else if (t.Length == 1 && IsWord(t[0], Words.None))
        {
            grow.X = 0;
            shrink.X = 0;
            basis.UX = Unit.Auto;
        }
        else if (t.Length == 1 && IsWord(t[0], Words.Auto))
        {
            grow.X = 1;
            shrink.X = 1;
            basis.UX = Unit.Auto;
        }
        else if (t.Length <= 3)
        {
            grow.X = 0;
            shrink.X = 1;
            basis.X = 0;
            basis.UX = Unit.Percent;
            bool growFound = false, basisFound = false;
            for (int i = 0; i < t.Length; i++)
            {
                UssToken k = t[i];
                if (k.Kind == UssTokenKind.Number)
                {
                    if (!growFound)
                    {
                        growFound = true;
                        grow.X = k.Number;
                    }
                    else
                    {
                        shrink.X = k.Number;
                    }
                }
                else if (k.Kind is UssTokenKind.Dimension or UssTokenKind.Percent or UssTokenKind.Ident)
                {
                    if (basisFound || (growFound && i != t.Length - 1) || !ReadLength(k, false, out basis.X, out basis.UX))
                    {
                        error = "expected flex: none | auto | <grow> [<shrink>] [<basis>]";
                        return -1;
                    }

                    basisFound = true;
                }
                else
                {
                    error = "expected flex: none | auto | <grow> [<shrink>] [<basis>]";
                    return -1;
                }
            }
        }
        else
        {
            error = "at most three values";
            return -1;
        }

        o[0] = new StyleDecl(StyleProp.FlexGrow, grow);
        o[1] = new StyleDecl(StyleProp.FlexShrink, shrink);
        o[2] = new StyleDecl(StyleProp.FlexBasis, basis);
        return 3;
    }

    private static int ExpandBackgroundPosition(ReadOnlySpan<UssToken> t, Span<StyleDecl> o, bool initial, out string? error)
    {
        error = null;
        StyleValue x = default, y = default;
        if (initial)
        {
            x = y = StyleValue.InitialValue;
        }
        else if (t.Length == 1)
        {
            int k = PositionKeyword(t[0]);
            if (k >= 0)
            {
                // One keyword: it names its axis; the other axis is centred.
                x.I = k is (int)BackgroundPositionKeyword.Left or (int)BackgroundPositionKeyword.Right ? k : (int)BackgroundPositionKeyword.Center;
                y.I = k is (int)BackgroundPositionKeyword.Top or (int)BackgroundPositionKeyword.Bottom ? k : (int)BackgroundPositionKeyword.Center;
                x.UX = y.UX = Unit.Px;
            }
            else if (ReadLength(t[0], false, out x.X, out x.UX) && x.UX != Unit.Auto)
            {
                x.I = (int)BackgroundPositionKeyword.Left;
                y.I = (int)BackgroundPositionKeyword.Center;
                y.UX = Unit.Px;
            }
            else
            {
                error = "expected a background position";
                return -1;
            }
        }
        else if (t.Length == 2)
        {
            int k1 = PositionKeyword(t[0]), k2 = PositionKeyword(t[1]);
            if (k1 < 0 && k2 < 0)
            {
                if (!ReadLength(t[0], false, out x.X, out x.UX) || !ReadLength(t[1], false, out y.X, out y.UX) || x.UX == Unit.Auto || y.UX == Unit.Auto)
                {
                    error = "expected a background position";
                    return -1;
                }

                x.I = (int)BackgroundPositionKeyword.Left;
                y.I = (int)BackgroundPositionKeyword.Top;
            }
            else if (k1 >= 0 && k2 >= 0)
            {
                // Two keywords in either order (top left == left top).
                if (k2 is (int)BackgroundPositionKeyword.Left or (int)BackgroundPositionKeyword.Right ||
                    k1 is (int)BackgroundPositionKeyword.Top or (int)BackgroundPositionKeyword.Bottom)
                {
                    (k1, k2) = (k2, k1);
                }

                x.I = k1;
                y.I = k2;
                x.UX = y.UX = Unit.Px;
            }
            else
            {
                // keyword + length: CSS reads "left 10px" only in the 3–4 value form; for two values the keyword is an axis value.
                if (k1 >= 0)
                {
                    x.I = k1;
                    x.UX = Unit.Px;
                    if (!ReadLength(t[1], false, out y.X, out y.UX) || y.UX == Unit.Auto)
                    {
                        error = "expected a background position";
                        return -1;
                    }

                    y.I = (int)BackgroundPositionKeyword.Top;
                }
                else
                {
                    if (!ReadLength(t[0], false, out x.X, out x.UX) || x.UX == Unit.Auto)
                    {
                        error = "expected a background position";
                        return -1;
                    }

                    x.I = (int)BackgroundPositionKeyword.Left;
                    y.I = k2;
                    y.UX = Unit.Px;
                }
            }
        }
        else if (t.Length is 3 or 4)
        {
            // keyword offset? keyword offset?
            int i = 0;
            bool haveX = false, haveY = false;
            while (i < t.Length)
            {
                int k = PositionKeyword(t[i]);
                if (k < 0)
                {
                    error = "expected a background position";
                    return -1;
                }

                StyleValue axis = default;
                axis.I = k;
                axis.UX = Unit.Px;
                i++;
                if (i < t.Length && PositionKeyword(t[i]) < 0)
                {
                    if (!ReadLength(t[i], false, out axis.X, out axis.UX) || axis.UX == Unit.Auto)
                    {
                        error = "expected a background position";
                        return -1;
                    }

                    i++;
                }

                bool isY = k is (int)BackgroundPositionKeyword.Top or (int)BackgroundPositionKeyword.Bottom || (k == (int)BackgroundPositionKeyword.Center && haveX);
                if (isY && !haveY)
                {
                    y = axis;
                    haveY = true;
                }
                else if (!haveX)
                {
                    x = axis;
                    haveX = true;
                }
                else
                {
                    error = "expected a background position";
                    return -1;
                }
            }

            if (!haveX)
            {
                x.I = (int)BackgroundPositionKeyword.Center;
                x.UX = Unit.Px;
            }

            if (!haveY)
            {
                y.I = (int)BackgroundPositionKeyword.Center;
                y.UX = Unit.Px;
            }
        }
        else
        {
            error = "at most four values";
            return -1;
        }

        o[0] = new StyleDecl(StyleProp.BackgroundPositionX, x);
        o[1] = new StyleDecl(StyleProp.BackgroundPositionY, y);
        return 2;
    }

    /// <summary>-unity-background-scale-mode sets the background-* longhands (as UI Toolkit 6 does).</summary>
    private static int ExpandScaleMode(ReadOnlySpan<UssToken> t, Span<StyleDecl> o, bool initial, out string? error)
    {
        error = null;
        StyleValue pos = default, repeat = default, size = default;
        if (initial)
        {
            pos = repeat = size = StyleValue.InitialValue;
        }
        else if (t.Length == 1 && t[0].Kind == UssTokenKind.Ident)
        {
            pos.I = (int)BackgroundPositionKeyword.Center;
            pos.UX = Unit.Px;
            repeat.I = (int)Repeat.NoRepeat;
            repeat.J = (byte)Repeat.NoRepeat;
            int w = t[0].Name;
            if (w == Words.ScaleAndCrop)
            {
                size.I = (int)BackgroundSizeType.Cover;
            }
            else if (w == Words.ScaleToFit)
            {
                size.I = (int)BackgroundSizeType.Contain;
            }
            else if (w == Words.StretchToFill)
            {
                size.I = (int)BackgroundSizeType.Length;
                size.X = size.Y = 100;
                size.UX = size.UY = Unit.Percent;
            }
            else
            {
                error = "expected stretch-to-fill, scale-and-crop or scale-to-fit";
                return -1;
            }
        }
        else
        {
            error = "expected stretch-to-fill, scale-and-crop or scale-to-fit";
            return -1;
        }

        o[0] = new StyleDecl(StyleProp.BackgroundPositionX, pos);
        o[1] = new StyleDecl(StyleProp.BackgroundPositionY, pos);
        o[2] = new StyleDecl(StyleProp.BackgroundRepeat, repeat);
        o[3] = new StyleDecl(StyleProp.BackgroundSize, size);
        return 4;
    }

    private static int ExpandTextOutline(ReadOnlySpan<UssToken> t, Span<StyleDecl> o, bool initial, out string? error)
    {
        error = null;
        StyleValue width = default, color = default;
        if (initial)
        {
            width = color = StyleValue.InitialValue;
        }
        else
        {
            color.Color = Color4.Clear;
            bool haveW = false, haveC = false;
            foreach (UssToken k in t)
            {
                if (!haveW && ReadPixels(k, out width.X))
                {
                    haveW = true;
                }
                else if (!haveC && ReadColor(k, out color.Color))
                {
                    haveC = true;
                }
                else
                {
                    error = "expected -unity-text-outline: <width> <colour>";
                    return -1;
                }
            }
        }

        o[0] = new StyleDecl(StyleProp.UnityTextOutlineWidth, width);
        o[1] = new StyleDecl(StyleProp.UnityTextOutlineColor, color);
        return 2;
    }

    /// <summary>transition: [property] [duration] [timing] [delay], ... (up to four entries).</summary>
    private static int ExpandTransition(ReadOnlySpan<UssToken> t, Span<StyleDecl> o, bool initial, out string? error)
    {
        error = null;
        StyleValue props = default, durations = default, delays = default, easings = default;
        if (initial)
        {
            props = durations = delays = easings = StyleValue.InitialValue;
        }
        else
        {
            int n = 0;
            int start = 0;
            for (int i = 0; i <= t.Length; i++)
            {
                if (i < t.Length && t[i].Kind != UssTokenKind.Comma)
                {
                    continue;
                }

                if (n == MaxListEntries)
                {
                    error = "at most " + MaxListEntries + " transitions per element";
                    return -1;
                }

                ReadOnlySpan<UssToken> part = t.Slice(start, i - start);
                int prop = TransitionAll, easing = 0;
                float duration = 0, delay = 0;
                bool haveProp = false, haveDuration = false, haveDelay = false, haveEasing = false;
                foreach (UssToken k in part)
                {
                    if (k.Kind == UssTokenKind.Ident && !haveEasing && Words.IndexOf(Words.Easings, k.Name) is var e and >= 0)
                    {
                        easing = e;
                        haveEasing = true;
                    }
                    else if (k.Kind == UssTokenKind.Ident && !haveProp && ReadTransitionProperty(k, out prop))
                    {
                        haveProp = true;
                    }
                    else if (!haveDuration && ReadTime(k, out duration))
                    {
                        haveDuration = true;
                    }
                    else if (!haveDelay && ReadTime(k, out delay))
                    {
                        haveDelay = true;
                    }
                    else
                    {
                        error = "expected transition: <property> <duration> <timing> <delay>";
                        return -1;
                    }
                }

                if (part.Length == 0)
                {
                    error = "empty transition entry";
                    return -1;
                }

                props.Ids[n] = prop;
                durations.Times[n] = duration;
                delays.Times[n] = delay;
                easings.Ids[n] = easing;
                n++;
                start = i + 1;
            }

            props.Count = durations.Count = delays.Count = easings.Count = (byte)n;
        }

        o[0] = new StyleDecl(StyleProp.TransitionProperty, props);
        o[1] = new StyleDecl(StyleProp.TransitionDuration, durations);
        o[2] = new StyleDecl(StyleProp.TransitionDelay, delays);
        o[3] = new StyleDecl(StyleProp.TransitionTimingFunction, easings);
        return 4;
    }

    // ---------------------------------------------------------------- longhand helpers

    private static bool AllowsNone(StyleProp p) => p is StyleProp.MaxWidth or StyleProp.MaxHeight;

    private static bool IsWord(in UssToken t, int word) => t.Kind == UssTokenKind.Ident && t.Name == word;

    /// <summary>A length: px (or a bare number), %, auto, and none for max sizes (none and auto both mean "no value").</summary>
    internal static bool ReadLength(in UssToken t, bool allowNone, out float value, out Unit unit)
    {
        value = 0;
        unit = Unit.Px;
        switch (t.Kind)
        {
            case UssTokenKind.Number:
                value = t.Number;
                return true;
            case UssTokenKind.Dimension when t.Unit == DimUnit.Px:
                value = t.Number;
                return true;
            case UssTokenKind.Percent:
                value = t.Number;
                unit = Unit.Percent;
                return true;
            case UssTokenKind.Ident when t.Name == Words.Auto || (allowNone && t.Name == Words.None):
                unit = Unit.Auto;
                return true;
        }

        return false;
    }

    internal static bool ReadPixels(in UssToken t, out float value)
    {
        value = 0;
        if (t.Kind == UssTokenKind.Number || (t.Kind == UssTokenKind.Dimension && t.Unit == DimUnit.Px))
        {
            value = t.Number;
            return true;
        }

        return false;
    }

    internal static bool ReadColor(in UssToken t, out Color4 color)
    {
        if (t.Kind == UssTokenKind.Color)
        {
            color = t.Color;
            return true;
        }

        if (t.Kind == UssTokenKind.Ident)
        {
            return NamedColors.TryGet(UiNames.Get(t.Name), out color);
        }

        color = default;
        return false;
    }

    private static bool ReadScale(in UssToken t, out float value)
    {
        value = 0;
        if (t.Kind == UssTokenKind.Number)
        {
            value = t.Number;
            return true;
        }

        if (t.Kind == UssTokenKind.Percent)
        {
            value = t.Number / 100f;
            return true;
        }

        return false;
    }

    /// <summary>An angle in degrees.</summary>
    private static bool ReadAngle(in UssToken t, out float degrees)
    {
        degrees = 0;
        if (t.Kind == UssTokenKind.Number && t.Number == 0)
        {
            return true;
        }

        if (t.Kind != UssTokenKind.Dimension)
        {
            return false;
        }

        switch (t.Unit)
        {
            case DimUnit.Deg:
                degrees = t.Number;
                return true;
            case DimUnit.Rad:
                degrees = t.Number * (180f / MathF.PI);
                return true;
            case DimUnit.Grad:
                degrees = t.Number * 0.9f;
                return true;
            case DimUnit.Turn:
                degrees = t.Number * 360f;
                return true;
        }

        return false;
    }

    /// <summary>A time in seconds.</summary>
    private static bool ReadTime(in UssToken t, out float seconds)
    {
        seconds = 0;
        if (t.Kind == UssTokenKind.Number && t.Number == 0)
        {
            return true;
        }

        if (t.Kind == UssTokenKind.Dimension && t.Unit == DimUnit.S)
        {
            seconds = t.Number;
            return true;
        }

        if (t.Kind == UssTokenKind.Dimension && t.Unit == DimUnit.Ms)
        {
            seconds = t.Number / 1000f;
            return true;
        }

        return false;
    }

    private static int PositionKeyword(in UssToken t)
    {
        if (t.Kind != UssTokenKind.Ident)
        {
            return -1;
        }

        if (t.Name == Words.Center)
        {
            return (int)BackgroundPositionKeyword.Center;
        }

        if (t.Name == Words.Left)
        {
            return (int)BackgroundPositionKeyword.Left;
        }

        if (t.Name == Words.Top)
        {
            return (int)BackgroundPositionKeyword.Top;
        }

        if (t.Name == Words.Right)
        {
            return (int)BackgroundPositionKeyword.Right;
        }

        if (t.Name == Words.Bottom)
        {
            return (int)BackgroundPositionKeyword.Bottom;
        }

        return -1;
    }

    private static bool ParseBackgroundPositionAxis(ReadOnlySpan<UssToken> t, bool xAxis, ref StyleValue v)
    {
        v.UX = Unit.Px;
        if (t.Length == 1)
        {
            int k = PositionKeyword(t[0]);
            if (k >= 0)
            {
                bool ok = k == (int)BackgroundPositionKeyword.Center ||
                          (xAxis ? k is (int)BackgroundPositionKeyword.Left or (int)BackgroundPositionKeyword.Right
                              : k is (int)BackgroundPositionKeyword.Top or (int)BackgroundPositionKeyword.Bottom);
                v.I = k;
                return ok;
            }

            v.I = (int)(xAxis ? BackgroundPositionKeyword.Left : BackgroundPositionKeyword.Top);
            return ReadLength(t[0], false, out v.X, out v.UX) && v.UX != Unit.Auto;
        }

        if (t.Length == 2)
        {
            int k = PositionKeyword(t[0]);
            if (k < 0 || k == (int)BackgroundPositionKeyword.Center)
            {
                return false;
            }

            v.I = k;
            return ReadLength(t[1], false, out v.X, out v.UX) && v.UX != Unit.Auto;
        }

        return false;
    }

    private static Repeat? RepeatWord(in UssToken t)
    {
        if (t.Kind != UssTokenKind.Ident)
        {
            return null;
        }

        if (t.Name == Words.Repeat)
        {
            return Repeat.Repeat;
        }

        if (t.Name == Words.NoRepeat)
        {
            return Repeat.NoRepeat;
        }

        if (t.Name == Words.Space)
        {
            return Repeat.Space;
        }

        if (t.Name == Words.Round)
        {
            return Repeat.Round;
        }

        return null;
    }

    private static bool ParseRepeat(ReadOnlySpan<UssToken> t, ref StyleValue v)
    {
        if (t.Length == 1 && IsWord(t[0], Words.RepeatX))
        {
            v.I = (int)Repeat.Repeat;
            v.J = (byte)Repeat.NoRepeat;
            return true;
        }

        if (t.Length == 1 && IsWord(t[0], Words.RepeatY))
        {
            v.I = (int)Repeat.NoRepeat;
            v.J = (byte)Repeat.Repeat;
            return true;
        }

        if (t.Length is 1 or 2 && RepeatWord(t[0]) is { } x)
        {
            Repeat y = x;
            if (t.Length == 2)
            {
                if (RepeatWord(t[1]) is not { } yy)
                {
                    return false;
                }

                y = yy;
            }

            v.I = (int)x;
            v.J = (byte)y;
            return true;
        }

        return false;
    }

    private static bool ParseBackgroundSize(ReadOnlySpan<UssToken> t, ref StyleValue v)
    {
        if (t.Length == 1 && IsWord(t[0], Words.Cover))
        {
            v.I = (int)BackgroundSizeType.Cover;
            return true;
        }

        if (t.Length == 1 && IsWord(t[0], Words.Contain))
        {
            v.I = (int)BackgroundSizeType.Contain;
            return true;
        }

        if (t.Length is 1 or 2 && ReadLength(t[0], false, out v.X, out v.UX))
        {
            v.I = (int)BackgroundSizeType.Length;
            v.UY = Unit.Auto;
            return t.Length == 1 || ReadLength(t[1], false, out v.Y, out v.UY);
        }

        return false;
    }

    private static bool ParseTextShadow(ReadOnlySpan<UssToken> t, ref StyleValue v)
    {
        if (t.Length == 1 && IsWord(t[0], Words.None))
        {
            v.Color = Color4.Clear;
            return true;
        }

        int lengths = 0;
        bool haveColor = false;
        Span<float> l = stackalloc float[3];
        for (int i = 0; i < t.Length; i++)
        {
            if (ReadPixels(t[i], out float px) && lengths < 3)
            {
                l[lengths++] = px;
            }
            else if (!haveColor && ReadColor(t[i], out v.Color) && (lengths == 0 || i == t.Length - 1))
            {
                haveColor = true;
            }
            else
            {
                return false;
            }
        }

        if (lengths < 2)
        {
            return false;
        }

        v.X = l[0];
        v.Y = l[1];
        v.Z = lengths == 3 ? l[2] : 0;
        if (!haveColor)
        {
            // No colour means the text colour; resolved by the cascade.
            v.J = 1;
        }

        return true;
    }

    private static bool OriginComponent(in UssToken t, out float value, out Unit unit, out int axis)
    {
        axis = 0;
        int k = PositionKeyword(t);
        if (k >= 0)
        {
            unit = Unit.Percent;
            value = k switch
            {
                (int)BackgroundPositionKeyword.Left or (int)BackgroundPositionKeyword.Top => 0,
                (int)BackgroundPositionKeyword.Right or (int)BackgroundPositionKeyword.Bottom => 100,
                _ => 50,
            };
            axis = k switch
            {
                (int)BackgroundPositionKeyword.Left or (int)BackgroundPositionKeyword.Right => 1,
                (int)BackgroundPositionKeyword.Top or (int)BackgroundPositionKeyword.Bottom => 2,
                _ => 0,
            };
            return true;
        }

        return ReadLength(t, false, out value, out unit) && unit != Unit.Auto;
    }

    private static bool ParseTransformOrigin(ReadOnlySpan<UssToken> t, ref StyleValue v)
    {
        if (t.Length is < 1 or > 3)
        {
            return false;
        }

        if (!OriginComponent(t[0], out float a, out Unit ua, out int axisA))
        {
            return false;
        }

        float b = 50;
        Unit ub = Unit.Percent;
        int axisB = 0;
        if (t.Length >= 2 && !OriginComponent(t[1], out b, out ub, out axisB))
        {
            return false;
        }

        if (t.Length == 3 && !ReadPixels(t[2], out v.Z))
        {
            return false;
        }

        // A vertical keyword first (or a horizontal one second) swaps the pair: "bottom left" == "left bottom".
        if (axisA == 2 || axisB == 1)
        {
            if (t.Length == 1)
            {
                v.X = 50;
                v.UX = Unit.Percent;
                v.Y = a;
                v.UY = ua;
                return true;
            }

            (a, b) = (b, a);
            (ua, ub) = (ub, ua);
        }

        v.X = a;
        v.UX = ua;
        v.Y = b;
        v.UY = ub;
        return true;
    }

    private static bool ReadTransitionProperty(in UssToken t, out int prop)
    {
        prop = TransitionAll;
        if (t.Kind != UssTokenKind.Ident)
        {
            return false;
        }

        if (t.Name == Words.All)
        {
            prop = TransitionAll;
            return true;
        }

        if (t.Name == Words.None)
        {
            prop = TransitionNone;
            return true;
        }

        if (StyleProps.TryFind(UiNames.Get(t.Name), out StyleProp p))
        {
            prop = (int)p;
            return true;
        }

        return false;
    }

    private static bool ParsePropertyList(ReadOnlySpan<UssToken> t, ref StyleValue v, out string? error)
    {
        error = null;
        int n = 0;
        bool expectValue = true;
        foreach (UssToken k in t)
        {
            if (expectValue)
            {
                if (!ReadTransitionProperty(k, out int prop))
                {
                    error = "unknown property in transition-property: " + k;
                    return false;
                }

                if (n == MaxListEntries)
                {
                    error = "at most " + MaxListEntries + " transitions per element";
                    return false;
                }

                v.Ids[n++] = prop;
                expectValue = false;
            }
            else if (k.Kind == UssTokenKind.Comma)
            {
                expectValue = true;
            }
            else
            {
                error = "expected a comma-separated list of properties";
                return false;
            }
        }

        if (expectValue)
        {
            error = "expected a comma-separated list of properties";
            return false;
        }

        v.Count = (byte)n;
        return true;
    }

    private delegate bool EntryReader(in UssToken t, ref StyleValue v, int index);

    private static bool ReadTimeEntry(in UssToken t, ref StyleValue v, int index)
    {
        if (!ReadTime(t, out float s))
        {
            return false;
        }

        v.Times[index] = s;
        return true;
    }

    private static bool ReadEasingEntry(in UssToken t, ref StyleValue v, int index)
    {
        int e = t.Kind == UssTokenKind.Ident ? Words.IndexOf(Words.Easings, t.Name) : -1;
        if (e < 0)
        {
            return false;
        }

        v.Ids[index] = e;
        return true;
    }

    private static bool ParseList(ReadOnlySpan<UssToken> t, ref StyleValue v, EntryReader read, string message, out string? error)
    {
        error = null;
        int n = 0;
        bool expectValue = true;
        foreach (UssToken k in t)
        {
            if (expectValue)
            {
                if (n == MaxListEntries)
                {
                    error = "at most " + MaxListEntries + " transitions per element";
                    return false;
                }

                if (!read(k, ref v, n))
                {
                    error = message;
                    return false;
                }

                n++;
                expectValue = false;
            }
            else if (k.Kind == UssTokenKind.Comma)
            {
                expectValue = true;
            }
            else
            {
                error = message;
                return false;
            }
        }

        if (expectValue)
        {
            error = message;
            return false;
        }

        v.Count = (byte)n;
        return true;
    }
}
