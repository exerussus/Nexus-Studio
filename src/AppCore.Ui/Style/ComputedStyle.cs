namespace NexusStudio.AppCore.Ui;

/// <summary>
/// The style of one element while the cascade runs: starts from initial values (and the parent's for
/// inherited properties), declarations are applied in cascade order, then it is stored into the tree,
/// which reports what kind of change happened.
/// </summary>
internal struct ComputedStyle
{
    // layout
    public Display Display;
    public Position Position;
    public FlexDirection Direction;
    public Wrap Wrap;
    public Justify Justify;
    public Align AlignItems, AlignSelf, AlignContent;
    public Overflow Overflow;
    public float Grow, Shrink;
    public Length Basis, Width, Height, MinWidth, MinHeight, MaxWidth, MaxHeight;
    public Length4 Margin, Padding, Inset;
    public Float4 Border;

    // box drawing
    public Color4 BackgroundColor;
    public int BackgroundImage;
    public BackgroundPosition BackgroundPositionX, BackgroundPositionY;
    public Repeat RepeatX, RepeatY;
    public BackgroundSize BackgroundSize;
    public Color4 BackgroundTint;
    public Color4x4 BorderColor;
    public Length4 Radius;
    public float Opacity;
    public Int4 Slice;
    public float SliceScale;
    public SliceType SliceType;
    public OverflowClipBox ClipBox;
    public TextOverflow TextOverflow;
    public TextOverflowPosition TextOverflowPosition;

    // text (inherited)
    public Color4 Color;
    public float FontSize;
    public int Font, FontDefinition;
    public FontStyle FontStyle;
    public TextAnchor TextAlign;
    public WhiteSpace WhiteSpace;
    public Visibility Visibility;
    public float LetterSpacing, WordSpacing, ParagraphSpacing;
    public Color4 OutlineColor;
    public float OutlineWidth;
    public TextShadow Shadow;

    // transforms, transitions
    public Length TranslateX, TranslateY;
    public float ScaleX, ScaleY, Rotate;
    public Length OriginX, OriginY;
    public TransitionSet Transitions;

    /// <summary>Font size of the parent (for % font sizes).</summary>
    public float ParentFontSize;
    /// <summary>Inherited animatable properties declared for this element (bits of UiTransitions.Own*).</summary>
    public byte OwnText;

    public void Init(UiTree t, int parent)
    {
        this = default;
        Display = Display.Flex;
        Position = Position.Relative;
        Direction = FlexDirection.Column;
        Wrap = Wrap.NoWrap;
        Justify = Justify.FlexStart;
        AlignItems = Align.Stretch;
        AlignSelf = Align.Auto;
        AlignContent = Align.FlexStart;
        Overflow = Overflow.Visible;
        Grow = 0;
        Shrink = 1;
        Basis = Width = Height = MinWidth = MinHeight = MaxWidth = MaxHeight = Length.Auto;
        for (int e = 0; e < 4; e++)
        {
            Margin[e] = Length.Px(0);
            Padding[e] = Length.Px(0);
            Inset[e] = Length.Auto;
            Border[e] = 0;
            BorderColor[e] = Color4.Clear;
            Radius[e] = Length.Px(0);
            Slice[e] = 0;
        }

        BackgroundColor = Color4.Clear;
        BackgroundImage = 0;
        BackgroundPositionX = BackgroundPositionY = BackgroundPosition.Center;
        RepeatX = RepeatY = Repeat.NoRepeat;
        BackgroundSize = BackgroundSize.Fill;
        BackgroundTint = Color4.White;
        Opacity = 1;
        SliceScale = 1;
        SliceType = SliceType.Sliced;
        ClipBox = OverflowClipBox.PaddingBox;
        TextOverflow = TextOverflow.Clip;
        TextOverflowPosition = TextOverflowPosition.End;
        TranslateX = TranslateY = Length.Px(0);
        ScaleX = ScaleY = 1;
        Rotate = 0;
        OriginX = OriginY = Length.Percent(50);
        Transitions = TransitionSet.Initial;

        if (parent >= 0)
        {
            Color = t.Color[parent];
            FontSize = t.FontSize[parent];
            Font = t.Font[parent];
            FontDefinition = t.FontDefinition[parent];
            FontStyle = t.FontStyle[parent];
            TextAlign = t.TextAlign[parent];
            WhiteSpace = t.WhiteSpace[parent];
            Visibility = t.Visibility[parent];
            LetterSpacing = t.LetterSpacing[parent];
            WordSpacing = t.WordSpacing[parent];
            ParagraphSpacing = t.ParagraphSpacing[parent];
            OutlineColor = t.OutlineColor[parent];
            OutlineWidth = t.OutlineWidth[parent];
            Shadow = t.TextShadow[parent];
            ParentFontSize = FontSize;
        }
        else
        {
            InitialText();
            ParentFontSize = FontSize;
        }
    }

    private void InitialText()
    {
        Color = Color4.Black;
        FontSize = 14;
        Font = FontDefinition = 0;
        FontStyle = FontStyle.Normal;
        TextAlign = TextAnchor.UpperLeft;
        WhiteSpace = WhiteSpace.Normal;
        Visibility = Visibility.Visible;
        LetterSpacing = WordSpacing = ParagraphSpacing = 0;
        OutlineColor = Color4.Clear;
        OutlineWidth = 0;
        Shadow = default;
    }

    public void Apply(StyleProp p, in StyleValue v)
    {
        if (v.Initial)
        {
            ApplyInitial(p);
            return;
        }

        switch (p)
        {
            case StyleProp.Display: Display = (Display)v.I; break;
            case StyleProp.Position: Position = (Position)v.I; break;
            case StyleProp.FlexDirection: Direction = (FlexDirection)v.I; break;
            case StyleProp.FlexWrap: Wrap = (Wrap)v.I; break;
            case StyleProp.JustifyContent: Justify = (Justify)v.I; break;
            case StyleProp.AlignItems: AlignItems = (Align)v.I; break;
            case StyleProp.AlignSelf: AlignSelf = (Align)v.I; break;
            case StyleProp.AlignContent: AlignContent = (Align)v.I; break;
            case StyleProp.Overflow: Overflow = (Overflow)v.I; break;
            case StyleProp.FlexGrow: Grow = v.X; break;
            case StyleProp.FlexShrink: Shrink = v.X; break;
            case StyleProp.FlexBasis: Basis = v.LengthX; break;
            case StyleProp.Width: Width = v.LengthX; break;
            case StyleProp.Height: Height = v.LengthX; break;
            case StyleProp.MinWidth: MinWidth = v.LengthX; break;
            case StyleProp.MinHeight: MinHeight = v.LengthX; break;
            case StyleProp.MaxWidth: MaxWidth = v.LengthX; break;
            case StyleProp.MaxHeight: MaxHeight = v.LengthX; break;
            case StyleProp.MarginLeft: Margin[Edge.Left] = v.LengthX; break;
            case StyleProp.MarginTop: Margin[Edge.Top] = v.LengthX; break;
            case StyleProp.MarginRight: Margin[Edge.Right] = v.LengthX; break;
            case StyleProp.MarginBottom: Margin[Edge.Bottom] = v.LengthX; break;
            case StyleProp.PaddingLeft: Padding[Edge.Left] = v.LengthX; break;
            case StyleProp.PaddingTop: Padding[Edge.Top] = v.LengthX; break;
            case StyleProp.PaddingRight: Padding[Edge.Right] = v.LengthX; break;
            case StyleProp.PaddingBottom: Padding[Edge.Bottom] = v.LengthX; break;
            case StyleProp.BorderLeftWidth: Border[Edge.Left] = v.X; break;
            case StyleProp.BorderTopWidth: Border[Edge.Top] = v.X; break;
            case StyleProp.BorderRightWidth: Border[Edge.Right] = v.X; break;
            case StyleProp.BorderBottomWidth: Border[Edge.Bottom] = v.X; break;
            case StyleProp.Left: Inset[Edge.Left] = v.LengthX; break;
            case StyleProp.Top: Inset[Edge.Top] = v.LengthX; break;
            case StyleProp.Right: Inset[Edge.Right] = v.LengthX; break;
            case StyleProp.Bottom: Inset[Edge.Bottom] = v.LengthX; break;

            case StyleProp.BackgroundColor: BackgroundColor = v.Color; break;
            case StyleProp.BackgroundImage: BackgroundImage = v.I; break;
            case StyleProp.BackgroundPositionX: BackgroundPositionX = new BackgroundPosition((BackgroundPositionKeyword)v.I, v.LengthX); break;
            case StyleProp.BackgroundPositionY: BackgroundPositionY = new BackgroundPosition((BackgroundPositionKeyword)v.I, v.LengthX); break;
            case StyleProp.BackgroundRepeat:
                RepeatX = (Repeat)v.I;
                RepeatY = (Repeat)v.J;
                break;
            case StyleProp.BackgroundSize: BackgroundSize = new BackgroundSize((BackgroundSizeType)v.I, v.LengthX, v.LengthY); break;
            case StyleProp.BorderLeftColor: BorderColor[Edge.Left] = v.Color; break;
            case StyleProp.BorderTopColor: BorderColor[Edge.Top] = v.Color; break;
            case StyleProp.BorderRightColor: BorderColor[Edge.Right] = v.Color; break;
            case StyleProp.BorderBottomColor: BorderColor[Edge.Bottom] = v.Color; break;
            case StyleProp.BorderTopLeftRadius: Radius[0] = NoAuto(v.LengthX); break;
            case StyleProp.BorderTopRightRadius: Radius[1] = NoAuto(v.LengthX); break;
            case StyleProp.BorderBottomRightRadius: Radius[2] = NoAuto(v.LengthX); break;
            case StyleProp.BorderBottomLeftRadius: Radius[3] = NoAuto(v.LengthX); break;
            case StyleProp.Opacity: Opacity = v.X; break;
            case StyleProp.UnityBackgroundImageTintColor: BackgroundTint = v.Color; break;
            case StyleProp.UnitySliceLeft: Slice[Edge.Left] = v.I; break;
            case StyleProp.UnitySliceTop: Slice[Edge.Top] = v.I; break;
            case StyleProp.UnitySliceRight: Slice[Edge.Right] = v.I; break;
            case StyleProp.UnitySliceBottom: Slice[Edge.Bottom] = v.I; break;
            case StyleProp.UnitySliceScale: SliceScale = v.X; break;
            case StyleProp.UnitySliceType: SliceType = (SliceType)v.I; break;
            case StyleProp.UnityOverflowClipBox: ClipBox = (OverflowClipBox)v.I; break;
            case StyleProp.TextOverflow: TextOverflow = (TextOverflow)v.I; break;
            case StyleProp.UnityTextOverflowPosition: TextOverflowPosition = (TextOverflowPosition)v.I; break;

            case StyleProp.Color: Color = v.Color; OwnText |= UiTransitions.OwnColor; break;
            case StyleProp.FontSize: FontSize = v.UX == Unit.Percent ? ParentFontSize * v.X / 100f : v.X; OwnText |= UiTransitions.OwnFontSize; break;
            case StyleProp.UnityFont: Font = v.I; break;
            case StyleProp.UnityFontDefinition: FontDefinition = v.I; break;
            case StyleProp.UnityFontStyle: FontStyle = (FontStyle)v.I; break;
            case StyleProp.UnityTextAlign: TextAlign = (TextAnchor)v.I; break;
            case StyleProp.WhiteSpace: WhiteSpace = (WhiteSpace)v.I; break;
            case StyleProp.Visibility: Visibility = (Visibility)v.I; break;
            case StyleProp.LetterSpacing: LetterSpacing = v.X; OwnText |= UiTransitions.OwnLetter; break;
            case StyleProp.WordSpacing: WordSpacing = v.X; OwnText |= UiTransitions.OwnWord; break;
            case StyleProp.UnityParagraphSpacing: ParagraphSpacing = v.X; OwnText |= UiTransitions.OwnParagraph; break;
            case StyleProp.UnityTextOutlineColor: OutlineColor = v.Color; OwnText |= UiTransitions.OwnOutlineColor; break;
            case StyleProp.UnityTextOutlineWidth: OutlineWidth = v.X; OwnText |= UiTransitions.OwnOutlineWidth; break;
            case StyleProp.TextShadow: Shadow = new TextShadow(v.X, v.Y, v.Z, v.Color, v.J == 1); break;

            case StyleProp.Translate:
                TranslateX = v.LengthX;
                TranslateY = v.LengthY;
                break;
            case StyleProp.Scale:
                ScaleX = v.X;
                ScaleY = v.Y;
                break;
            case StyleProp.Rotate: Rotate = v.X; break;
            case StyleProp.TransformOrigin:
                OriginX = v.LengthX;
                OriginY = v.LengthY;
                break;

            case StyleProp.TransitionProperty:
                Transitions.PropertyCount = v.Count;
                Transitions.Properties = v.Ids;
                break;
            case StyleProp.TransitionDuration:
                Transitions.DurationCount = v.Count;
                Transitions.Durations = v.Times;
                break;
            case StyleProp.TransitionDelay:
                Transitions.DelayCount = v.Count;
                Transitions.Delays = v.Times;
                break;
            case StyleProp.TransitionTimingFunction:
                Transitions.EasingCount = v.Count;
                Transitions.Easings = v.Ids;
                break;
        }
    }

    private static Length NoAuto(Length l) => l.Unit == Unit.Auto ? Length.Px(0) : l;

    private void ApplyInitial(StyleProp p)
    {
        StyleValue v = default;
        switch (p)
        {
            case StyleProp.Display:
            case StyleProp.Position:
            case StyleProp.FlexWrap:
            case StyleProp.JustifyContent:
            case StyleProp.Overflow:
            case StyleProp.FlexGrow:
            case StyleProp.UnitySliceType:
            case StyleProp.UnityOverflowClipBox:
            case StyleProp.TextOverflow:
            case StyleProp.UnityTextOverflowPosition:
            case StyleProp.UnityFont:
            case StyleProp.UnityFontDefinition:
            case StyleProp.UnityFontStyle:
            case StyleProp.UnityTextAlign:
            case StyleProp.WhiteSpace:
            case StyleProp.Visibility:
            case StyleProp.LetterSpacing:
            case StyleProp.WordSpacing:
            case StyleProp.UnityParagraphSpacing:
            case StyleProp.UnityTextOutlineWidth:
            case StyleProp.BackgroundImage:
            case StyleProp.Rotate:
            case StyleProp.BorderLeftWidth:
            case StyleProp.BorderTopWidth:
            case StyleProp.BorderRightWidth:
            case StyleProp.BorderBottomWidth:
            case StyleProp.UnitySliceLeft:
            case StyleProp.UnitySliceTop:
            case StyleProp.UnitySliceRight:
            case StyleProp.UnitySliceBottom:
                break; // zero / first keyword
            case StyleProp.FlexDirection: v.I = (int)FlexDirection.Column; break;
            case StyleProp.AlignItems: v.I = (int)Align.Stretch; break;
            case StyleProp.AlignSelf: v.I = (int)Align.Auto; break;
            case StyleProp.AlignContent: v.I = (int)Align.FlexStart; break;
            case StyleProp.FlexShrink:
            case StyleProp.Opacity:
            case StyleProp.UnitySliceScale:
                v.X = 1;
                break;
            case StyleProp.FlexBasis:
            case StyleProp.Width:
            case StyleProp.Height:
            case StyleProp.MinWidth:
            case StyleProp.MinHeight:
            case StyleProp.MaxWidth:
            case StyleProp.MaxHeight:
            case StyleProp.Left:
            case StyleProp.Top:
            case StyleProp.Right:
            case StyleProp.Bottom:
                v.UX = Unit.Auto;
                break;
            case StyleProp.MarginLeft:
            case StyleProp.MarginTop:
            case StyleProp.MarginRight:
            case StyleProp.MarginBottom:
            case StyleProp.PaddingLeft:
            case StyleProp.PaddingTop:
            case StyleProp.PaddingRight:
            case StyleProp.PaddingBottom:
            case StyleProp.BorderTopLeftRadius:
            case StyleProp.BorderTopRightRadius:
            case StyleProp.BorderBottomRightRadius:
            case StyleProp.BorderBottomLeftRadius:
                v.UX = Unit.Px;
                break;
            case StyleProp.BackgroundColor:
            case StyleProp.BorderLeftColor:
            case StyleProp.BorderTopColor:
            case StyleProp.BorderRightColor:
            case StyleProp.BorderBottomColor:
            case StyleProp.UnityTextOutlineColor:
                v.Color = Color4.Clear;
                break;
            case StyleProp.UnityBackgroundImageTintColor:
                v.Color = Color4.White;
                break;
            case StyleProp.Color:
                v.Color = Color4.Black;
                break;
            case StyleProp.FontSize:
                v.X = 14;
                v.UX = Unit.Px;
                break;
            case StyleProp.BackgroundPositionX:
            case StyleProp.BackgroundPositionY:
                v.I = (int)BackgroundPositionKeyword.Center;
                v.UX = Unit.Px;
                break;
            case StyleProp.BackgroundRepeat:
                v.I = (int)Repeat.NoRepeat;
                v.J = (byte)Repeat.NoRepeat;
                break;
            case StyleProp.BackgroundSize:
                v.I = (int)BackgroundSizeType.Length;
                v.X = v.Y = 100;
                v.UX = v.UY = Unit.Percent;
                break;
            case StyleProp.TextShadow:
                Shadow = default;
                return;
            case StyleProp.Translate:
                v.UX = v.UY = Unit.Px;
                break;
            case StyleProp.Scale:
                v.X = v.Y = 1;
                break;
            case StyleProp.TransformOrigin:
                v.X = v.Y = 50;
                v.UX = v.UY = Unit.Percent;
                break;
            case StyleProp.TransitionProperty:
                v.Count = 1;
                v.Ids[0] = StyleValues.TransitionAll;
                break;
            case StyleProp.TransitionDuration:
            case StyleProp.TransitionDelay:
            case StyleProp.TransitionTimingFunction:
                v.Count = 1;
                break;
        }

        Apply(p, v);
    }

    /// <summary>What changed when the style was stored.</summary>
    [System.Flags]
    public enum Change : byte
    {
        None = 0,
        Layout = 1,
        Visual = 2,
        Inherited = 4,
    }

    public Change Store(UiTree t, int i)
    {
        Change c = Change.None;
        t.OwnText[i] = OwnText;
        if (t.Display[i] != Display || t.Position[i] != Position || t.Direction[i] != Direction || t.Wrap[i] != Wrap || t.Justify[i] != Justify ||
            t.AlignItems[i] != AlignItems || t.AlignSelf[i] != AlignSelf || t.AlignContent[i] != AlignContent || t.Overflow[i] != Overflow ||
            !t.Grow[i].Equals(Grow) || !t.Shrink[i].Equals(Shrink) || !Same(t.Basis[i], Basis) || !Same(t.Width[i], Width) ||
            !Same(t.Height[i], Height) || !Same(t.MinWidth[i], MinWidth) || !Same(t.MinHeight[i], MinHeight) ||
            !Same(t.MaxWidth[i], MaxWidth) || !Same(t.MaxHeight[i], MaxHeight) || !SameEdges(t, i))
        {
            t.Display[i] = Display;
            t.Position[i] = Position;
            t.Direction[i] = Direction;
            t.Wrap[i] = Wrap;
            t.Justify[i] = Justify;
            t.AlignItems[i] = AlignItems;
            t.AlignSelf[i] = AlignSelf;
            t.AlignContent[i] = AlignContent;
            t.Overflow[i] = Overflow;
            t.Grow[i] = Grow;
            t.Shrink[i] = Shrink;
            t.Basis[i] = Basis;
            t.Width[i] = Width;
            t.Height[i] = Height;
            t.MinWidth[i] = MinWidth;
            t.MinHeight[i] = MinHeight;
            t.MaxWidth[i] = MaxWidth;
            t.MaxHeight[i] = MaxHeight;
            for (int e = 0; e < 4; e++)
            {
                t.Margin[i * 4 + e] = Margin[e];
                t.Padding[i * 4 + e] = Padding[e];
                t.Inset[i * 4 + e] = Inset[e];
                t.Border[i * 4 + e] = Border[e];
            }

            c |= Change.Layout | Change.Visual;
        }

        bool visual = t.BackgroundColor[i] != BackgroundColor || t.BackgroundImage[i] != BackgroundImage ||
                      !t.BackgroundPositionX[i].Equals(BackgroundPositionX) || !t.BackgroundPositionY[i].Equals(BackgroundPositionY) ||
                      t.BackgroundRepeatX[i] != RepeatX || t.BackgroundRepeatY[i] != RepeatY || !t.BackgroundSize[i].Equals(BackgroundSize) ||
                      t.BackgroundTint[i] != BackgroundTint || !t.Opacity[i].Equals(Opacity) || !t.SliceScale[i].Equals(SliceScale) ||
                      t.SliceType[i] != SliceType || t.OverflowClipBox[i] != ClipBox || t.TextOverflow[i] != TextOverflow ||
                      t.TextOverflowPosition[i] != TextOverflowPosition || !Same(t.TranslateX[i], TranslateX) || !Same(t.TranslateY[i], TranslateY) ||
                      !t.ScaleX[i].Equals(ScaleX) || !t.ScaleY[i].Equals(ScaleY) || !t.Rotate[i].Equals(Rotate) || !Same(t.OriginX[i], OriginX) ||
                      !Same(t.OriginY[i], OriginY) || !t.Transitions[i].Equals(Transitions);
        for (int e = 0; e < 4 && !visual; e++)
        {
            visual = t.BorderColor[i * 4 + e] != BorderColor[e] || !Same(t.BorderRadius[i * 4 + e], Radius[e]) || t.Slice[i * 4 + e] != Slice[e];
        }

        if (visual)
        {
            t.BackgroundColor[i] = BackgroundColor;
            t.BackgroundImage[i] = BackgroundImage;
            t.BackgroundPositionX[i] = BackgroundPositionX;
            t.BackgroundPositionY[i] = BackgroundPositionY;
            t.BackgroundRepeatX[i] = RepeatX;
            t.BackgroundRepeatY[i] = RepeatY;
            t.BackgroundSize[i] = BackgroundSize;
            t.BackgroundTint[i] = BackgroundTint;
            t.Opacity[i] = Opacity;
            t.SliceScale[i] = SliceScale;
            t.SliceType[i] = SliceType;
            t.OverflowClipBox[i] = ClipBox;
            t.TextOverflow[i] = TextOverflow;
            t.TextOverflowPosition[i] = TextOverflowPosition;
            t.TranslateX[i] = TranslateX;
            t.TranslateY[i] = TranslateY;
            t.ScaleX[i] = ScaleX;
            t.ScaleY[i] = ScaleY;
            t.Rotate[i] = Rotate;
            t.OriginX[i] = OriginX;
            t.OriginY[i] = OriginY;
            t.Transitions[i] = Transitions;
            for (int e = 0; e < 4; e++)
            {
                t.BorderColor[i * 4 + e] = BorderColor[e];
                t.BorderRadius[i * 4 + e] = Radius[e];
                t.Slice[i * 4 + e] = Slice[e];
            }

            c |= Change.Visual;
        }

        bool textLayout = !t.FontSize[i].Equals(FontSize) || t.Font[i] != Font || t.FontDefinition[i] != FontDefinition || t.FontStyle[i] != FontStyle ||
                          t.WhiteSpace[i] != WhiteSpace || !t.LetterSpacing[i].Equals(LetterSpacing) || !t.WordSpacing[i].Equals(WordSpacing) ||
                          !t.ParagraphSpacing[i].Equals(ParagraphSpacing);
        bool textVisual = t.Color[i] != Color || t.TextAlign[i] != TextAlign || t.Visibility[i] != Visibility || t.OutlineColor[i] != OutlineColor ||
                          !t.OutlineWidth[i].Equals(OutlineWidth) || !t.TextShadow[i].Equals(Shadow);
        if (textLayout || textVisual)
        {
            t.Color[i] = Color;
            t.FontSize[i] = FontSize;
            t.Font[i] = Font;
            t.FontDefinition[i] = FontDefinition;
            t.FontStyle[i] = FontStyle;
            t.TextAlign[i] = TextAlign;
            t.WhiteSpace[i] = WhiteSpace;
            t.Visibility[i] = Visibility;
            t.LetterSpacing[i] = LetterSpacing;
            t.WordSpacing[i] = WordSpacing;
            t.ParagraphSpacing[i] = ParagraphSpacing;
            t.OutlineColor[i] = OutlineColor;
            t.OutlineWidth[i] = OutlineWidth;
            t.TextShadow[i] = Shadow;
            c |= Change.Inherited | Change.Visual;
            if (textLayout && t.HasMeasure[i])
            {
                c |= Change.Layout;
            }
        }

        return c;
    }

    private static bool Same(Length a, Length b) => a.Unit == b.Unit && a.Value.Equals(b.Value);

    private bool SameEdges(UiTree t, int i)
    {
        for (int e = 0; e < 4; e++)
        {
            if (!Same(t.Margin[i * 4 + e], Margin[e]) || !Same(t.Padding[i * 4 + e], Padding[e]) || !Same(t.Inset[i * 4 + e], Inset[e]) ||
                !t.Border[i * 4 + e].Equals(Border[e]))
            {
                return false;
            }
        }

        return true;
    }
}
