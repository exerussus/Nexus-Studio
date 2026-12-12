using System;
using System.Collections.Generic;

namespace NexusStudio.AppCore.Ui;

/// <summary>Style properties the engine resolves. Longhands come first, then shorthands; custom properties (--x) are separate.</summary>
public enum StyleProp : byte
{
    // ---- layout
    Display,
    Position,
    FlexDirection,
    FlexWrap,
    JustifyContent,
    AlignItems,
    AlignSelf,
    AlignContent,
    Overflow,
    FlexGrow,
    FlexShrink,
    FlexBasis,
    Width,
    Height,
    MinWidth,
    MinHeight,
    MaxWidth,
    MaxHeight,
    MarginLeft,
    MarginTop,
    MarginRight,
    MarginBottom,
    PaddingLeft,
    PaddingTop,
    PaddingRight,
    PaddingBottom,
    BorderLeftWidth,
    BorderTopWidth,
    BorderRightWidth,
    BorderBottomWidth,
    Left,
    Top,
    Right,
    Bottom,

    // ---- box drawing
    BackgroundColor,
    BackgroundImage,
    BackgroundPositionX,
    BackgroundPositionY,
    BackgroundRepeat,
    BackgroundSize,
    BorderLeftColor,
    BorderTopColor,
    BorderRightColor,
    BorderBottomColor,
    BorderTopLeftRadius,
    BorderTopRightRadius,
    BorderBottomRightRadius,
    BorderBottomLeftRadius,
    Opacity,
    UnityBackgroundImageTintColor,
    UnitySliceLeft,
    UnitySliceTop,
    UnitySliceRight,
    UnitySliceBottom,
    UnitySliceScale,
    UnitySliceType,
    UnityOverflowClipBox,
    TextOverflow,
    UnityTextOverflowPosition,

    // ---- text (inherited)
    Color,
    FontSize,
    UnityFont,
    UnityFontDefinition,
    UnityFontStyle,
    UnityTextAlign,
    WhiteSpace,
    Visibility,
    LetterSpacing,
    WordSpacing,
    UnityParagraphSpacing,
    UnityTextOutlineColor,
    UnityTextOutlineWidth,
    TextShadow,

    // ---- transforms
    Translate,
    Scale,
    Rotate,
    TransformOrigin,

    // ---- transitions
    TransitionProperty,
    TransitionDuration,
    TransitionDelay,
    TransitionTimingFunction,

    LonghandCount,

    // ---- shorthands (expanded into longhands)
    Margin = LonghandCount,
    Padding,
    BorderWidth,
    BorderColor,
    BorderRadius,
    Flex,
    BackgroundPosition,
    UnityBackgroundScaleMode,
    UnityTextOutline,
    Transition,

    Count,

    /// <summary>A custom property (--name); the name is stored with the declaration.</summary>
    Custom = 254,
    None = 255,
}

/// <summary>How a longhand value is written and parsed.</summary>
public enum StyleValueType : byte
{
    Keyword,
    Length,
    /// <summary>Pixels only (border widths, outline width, spacing).</summary>
    Pixels,
    Number,
    Integer,
    Color,
    Resource,
    FontSize,
    BackgroundPositionX,
    BackgroundPositionY,
    BackgroundRepeat,
    BackgroundSize,
    TextShadow,
    Translate,
    Scale,
    Rotate,
    TransformOrigin,
    PropertyList,
    TimeList,
    EasingList,
    Shorthand,
}

public readonly struct StylePropInfo
{
    public readonly string Name;
    public readonly StyleValueType Type;
    public readonly bool Inherited;
    /// <summary>Changing it invalidates layout.</summary>
    public readonly bool Layout;
    /// <summary>Keyword list for <see cref="StyleValueType.Keyword"/>: index = enum value.</summary>
    public readonly string[]? Keywords;

    public StylePropInfo(string name, StyleValueType type, bool inherited = false, bool layout = false, string[]? keywords = null)
    {
        Name = name;
        Type = type;
        Inherited = inherited;
        Layout = layout;
        Keywords = keywords;
    }
}

public static class StyleProps
{
    private static readonly string[] AlignWords = { "auto", "flex-start", "center", "flex-end", "stretch", "space-between", "space-around" };

    public static readonly StylePropInfo[] Info = Build();

    private static readonly Dictionary<string, StyleProp> ByName = BuildNames();
    private static readonly Dictionary<string, StyleProp>.AlternateLookup<ReadOnlySpan<char>> ByNameSpan = ByName.GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>Properties of UI Toolkit that are recognised but not supported yet (reported once per declaration).</summary>
    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        "aspect-ratio", "cursor", "filter", "backdrop-filter", "box-shadow", "z-index", "gap", "row-gap", "column-gap",
        "grid-template-columns", "grid-template-rows", "grid-auto-rows", "grid-auto-flow", "grid-column", "grid-row",
        "grid-column-start", "grid-column-end", "grid-row-start", "grid-row-end", "justify-items", "justify-self",
        "-unity-material", "-unity-editor-text-rendering-mode", "-unity-text-generator", "-unity-text-auto-size",
        "-unity-curvature", "all", "animation", "animation-name", "animation-duration", "animation-delay",
        "animation-iteration-count", "animation-direction", "animation-play-state", "animation-timing-function",
        "transition-behavior",
    };

    private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> KnownSpan = Known.GetAlternateLookup<ReadOnlySpan<char>>();

    public static ref readonly StylePropInfo Get(StyleProp p) => ref Info[(int)p];

    public static bool IsShorthand(StyleProp p) => p >= StyleProp.LonghandCount && p < StyleProp.Count;

    public static bool TryFind(ReadOnlySpan<char> name, out StyleProp prop) => ByNameSpan.TryGetValue(name, out prop);

    /// <summary>A UI Toolkit property the engine does not implement yet.</summary>
    public static bool IsKnownUnsupported(ReadOnlySpan<char> name) => KnownSpan.Contains(name);

    public static string Name(StyleProp p) => p < StyleProp.Count ? Info[(int)p].Name : p.ToString();

    private static Dictionary<string, StyleProp> BuildNames()
    {
        var d = new Dictionary<string, StyleProp>(StringComparer.Ordinal);
        for (int i = 0; i < (int)StyleProp.Count; i++)
        {
            d[Info[i].Name] = (StyleProp)i;
        }

        return d;
    }

    private static StylePropInfo[] Build()
    {
        var a = new StylePropInfo[(int)StyleProp.Count];

        void L(StyleProp p, string name, StyleValueType t, bool layout = true, string[]? kw = null) => a[(int)p] = new StylePropInfo(name, t, false, layout, kw);
        void V(StyleProp p, string name, StyleValueType t, string[]? kw = null) => a[(int)p] = new StylePropInfo(name, t, false, false, kw);
        void I(StyleProp p, string name, StyleValueType t, bool layout = false, string[]? kw = null) => a[(int)p] = new StylePropInfo(name, t, true, layout, kw);

        L(StyleProp.Display, "display", StyleValueType.Keyword, kw: new[] { "flex", "none" });
        L(StyleProp.Position, "position", StyleValueType.Keyword, kw: new[] { "relative", "absolute" });
        L(StyleProp.FlexDirection, "flex-direction", StyleValueType.Keyword, kw: new[] { "column", "row", "column-reverse", "row-reverse" });
        L(StyleProp.FlexWrap, "flex-wrap", StyleValueType.Keyword, kw: new[] { "nowrap", "wrap", "wrap-reverse" });
        L(StyleProp.JustifyContent, "justify-content", StyleValueType.Keyword,
            kw: new[] { "flex-start", "center", "flex-end", "space-between", "space-around", "space-evenly" });
        L(StyleProp.AlignItems, "align-items", StyleValueType.Keyword, kw: AlignWords);
        L(StyleProp.AlignSelf, "align-self", StyleValueType.Keyword, kw: AlignWords);
        L(StyleProp.AlignContent, "align-content", StyleValueType.Keyword, kw: AlignWords);
        L(StyleProp.Overflow, "overflow", StyleValueType.Keyword, kw: new[] { "visible", "hidden" });
        L(StyleProp.FlexGrow, "flex-grow", StyleValueType.Number);
        L(StyleProp.FlexShrink, "flex-shrink", StyleValueType.Number);
        L(StyleProp.FlexBasis, "flex-basis", StyleValueType.Length);
        L(StyleProp.Width, "width", StyleValueType.Length);
        L(StyleProp.Height, "height", StyleValueType.Length);
        L(StyleProp.MinWidth, "min-width", StyleValueType.Length);
        L(StyleProp.MinHeight, "min-height", StyleValueType.Length);
        L(StyleProp.MaxWidth, "max-width", StyleValueType.Length);
        L(StyleProp.MaxHeight, "max-height", StyleValueType.Length);
        L(StyleProp.MarginLeft, "margin-left", StyleValueType.Length);
        L(StyleProp.MarginTop, "margin-top", StyleValueType.Length);
        L(StyleProp.MarginRight, "margin-right", StyleValueType.Length);
        L(StyleProp.MarginBottom, "margin-bottom", StyleValueType.Length);
        L(StyleProp.PaddingLeft, "padding-left", StyleValueType.Length);
        L(StyleProp.PaddingTop, "padding-top", StyleValueType.Length);
        L(StyleProp.PaddingRight, "padding-right", StyleValueType.Length);
        L(StyleProp.PaddingBottom, "padding-bottom", StyleValueType.Length);
        L(StyleProp.BorderLeftWidth, "border-left-width", StyleValueType.Pixels);
        L(StyleProp.BorderTopWidth, "border-top-width", StyleValueType.Pixels);
        L(StyleProp.BorderRightWidth, "border-right-width", StyleValueType.Pixels);
        L(StyleProp.BorderBottomWidth, "border-bottom-width", StyleValueType.Pixels);
        L(StyleProp.Left, "left", StyleValueType.Length);
        L(StyleProp.Top, "top", StyleValueType.Length);
        L(StyleProp.Right, "right", StyleValueType.Length);
        L(StyleProp.Bottom, "bottom", StyleValueType.Length);

        V(StyleProp.BackgroundColor, "background-color", StyleValueType.Color);
        V(StyleProp.BackgroundImage, "background-image", StyleValueType.Resource);
        V(StyleProp.BackgroundPositionX, "background-position-x", StyleValueType.BackgroundPositionX);
        V(StyleProp.BackgroundPositionY, "background-position-y", StyleValueType.BackgroundPositionY);
        V(StyleProp.BackgroundRepeat, "background-repeat", StyleValueType.BackgroundRepeat);
        V(StyleProp.BackgroundSize, "background-size", StyleValueType.BackgroundSize);
        V(StyleProp.BorderLeftColor, "border-left-color", StyleValueType.Color);
        V(StyleProp.BorderTopColor, "border-top-color", StyleValueType.Color);
        V(StyleProp.BorderRightColor, "border-right-color", StyleValueType.Color);
        V(StyleProp.BorderBottomColor, "border-bottom-color", StyleValueType.Color);
        V(StyleProp.BorderTopLeftRadius, "border-top-left-radius", StyleValueType.Length);
        V(StyleProp.BorderTopRightRadius, "border-top-right-radius", StyleValueType.Length);
        V(StyleProp.BorderBottomRightRadius, "border-bottom-right-radius", StyleValueType.Length);
        V(StyleProp.BorderBottomLeftRadius, "border-bottom-left-radius", StyleValueType.Length);
        V(StyleProp.Opacity, "opacity", StyleValueType.Number);
        V(StyleProp.UnityBackgroundImageTintColor, "-unity-background-image-tint-color", StyleValueType.Color);
        V(StyleProp.UnitySliceLeft, "-unity-slice-left", StyleValueType.Integer);
        V(StyleProp.UnitySliceTop, "-unity-slice-top", StyleValueType.Integer);
        V(StyleProp.UnitySliceRight, "-unity-slice-right", StyleValueType.Integer);
        V(StyleProp.UnitySliceBottom, "-unity-slice-bottom", StyleValueType.Integer);
        V(StyleProp.UnitySliceScale, "-unity-slice-scale", StyleValueType.Pixels);
        V(StyleProp.UnitySliceType, "-unity-slice-type", StyleValueType.Keyword, new[] { "sliced", "tiled" });
        V(StyleProp.UnityOverflowClipBox, "-unity-overflow-clip-box", StyleValueType.Keyword, new[] { "padding-box", "content-box" });
        V(StyleProp.TextOverflow, "text-overflow", StyleValueType.Keyword, new[] { "clip", "ellipsis" });
        V(StyleProp.UnityTextOverflowPosition, "-unity-text-overflow-position", StyleValueType.Keyword, new[] { "end", "start", "middle" });

        // Text metrics change the measured size of text leaves, hence layout = true.
        I(StyleProp.Color, "color", StyleValueType.Color);
        I(StyleProp.FontSize, "font-size", StyleValueType.FontSize, layout: true);
        I(StyleProp.UnityFont, "-unity-font", StyleValueType.Resource, layout: true);
        I(StyleProp.UnityFontDefinition, "-unity-font-definition", StyleValueType.Resource, layout: true);
        I(StyleProp.UnityFontStyle, "-unity-font-style", StyleValueType.Keyword, layout: true, kw: new[] { "normal", "italic", "bold", "bold-and-italic" });
        I(StyleProp.UnityTextAlign, "-unity-text-align", StyleValueType.Keyword, kw: new[]
        {
            "upper-left", "upper-center", "upper-right", "middle-left", "middle-center", "middle-right", "lower-left", "lower-center", "lower-right",
        });
        I(StyleProp.WhiteSpace, "white-space", StyleValueType.Keyword, layout: true, kw: new[] { "normal", "nowrap", "pre", "pre-wrap" });
        I(StyleProp.Visibility, "visibility", StyleValueType.Keyword, kw: new[] { "visible", "hidden" });
        I(StyleProp.LetterSpacing, "letter-spacing", StyleValueType.Pixels, layout: true);
        I(StyleProp.WordSpacing, "word-spacing", StyleValueType.Pixels, layout: true);
        I(StyleProp.UnityParagraphSpacing, "-unity-paragraph-spacing", StyleValueType.Pixels, layout: true);
        I(StyleProp.UnityTextOutlineColor, "-unity-text-outline-color", StyleValueType.Color);
        I(StyleProp.UnityTextOutlineWidth, "-unity-text-outline-width", StyleValueType.Pixels);
        I(StyleProp.TextShadow, "text-shadow", StyleValueType.TextShadow);

        V(StyleProp.Translate, "translate", StyleValueType.Translate);
        V(StyleProp.Scale, "scale", StyleValueType.Scale);
        V(StyleProp.Rotate, "rotate", StyleValueType.Rotate);
        V(StyleProp.TransformOrigin, "transform-origin", StyleValueType.TransformOrigin);

        V(StyleProp.TransitionProperty, "transition-property", StyleValueType.PropertyList);
        V(StyleProp.TransitionDuration, "transition-duration", StyleValueType.TimeList);
        V(StyleProp.TransitionDelay, "transition-delay", StyleValueType.TimeList);
        V(StyleProp.TransitionTimingFunction, "transition-timing-function", StyleValueType.EasingList);

        a[(int)StyleProp.Margin] = new StylePropInfo("margin", StyleValueType.Shorthand, layout: true);
        a[(int)StyleProp.Padding] = new StylePropInfo("padding", StyleValueType.Shorthand, layout: true);
        a[(int)StyleProp.BorderWidth] = new StylePropInfo("border-width", StyleValueType.Shorthand, layout: true);
        a[(int)StyleProp.BorderColor] = new StylePropInfo("border-color", StyleValueType.Shorthand);
        a[(int)StyleProp.BorderRadius] = new StylePropInfo("border-radius", StyleValueType.Shorthand);
        a[(int)StyleProp.Flex] = new StylePropInfo("flex", StyleValueType.Shorthand, layout: true);
        a[(int)StyleProp.BackgroundPosition] = new StylePropInfo("background-position", StyleValueType.Shorthand);
        a[(int)StyleProp.UnityBackgroundScaleMode] = new StylePropInfo("-unity-background-scale-mode", StyleValueType.Shorthand);
        a[(int)StyleProp.UnityTextOutline] = new StylePropInfo("-unity-text-outline", StyleValueType.Shorthand);
        a[(int)StyleProp.Transition] = new StylePropInfo("transition", StyleValueType.Shorthand);
        return a;
    }
}
