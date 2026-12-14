using System;
using System.Collections.Generic;

namespace NexusStudio.AppCore.Ui;

/// <summary>Style-dirty bits of an element (see <see cref="UiStyle"/>).</summary>
[Flags]
public enum StyleDirty : byte
{
    None = 0,
    /// <summary>The element's rules must be matched again.</summary>
    Match = 1,
    /// <summary>The element and everything under it must be matched again.</summary>
    Subtree = 2,
    /// <summary>Some descendant is dirty: the update walks down here.</summary>
    Descendants = 4,
}

/// <summary>One custom property visible to an element: where its tokens live.</summary>
internal struct VarEntry
{
    public int Name;
    public int Sheet;
    public int TokenStart, TokenCount;
}

public sealed partial class UiTree
{
    // ---- identity used by selectors
    /// <summary>Type selector name (VisualElement, Label, Button...), interned.</summary>
    public int[] TypeName = Array.Empty<int>();
    /// <summary>#name, interned.</summary>
    public int[] ElementName = Array.Empty<int>();
    public PseudoState[] Pseudo = Array.Empty<PseudoState>();
    internal int[] ClassStart = Array.Empty<int>(), ClassCount = Array.Empty<int>(), ClassCap = Array.Empty<int>();
    internal readonly RangePool<int> ClassPool = new();
    internal int[] SheetStart = Array.Empty<int>(), SheetCount = Array.Empty<int>(), SheetCap = Array.Empty<int>();
    internal readonly RangePool<int> SheetPool = new(16);
    /// <summary>Inline style sheet (registry id) or -1.</summary>
    internal int[] InlineSheet = Array.Empty<int>();

    /// <summary>Style set by code (<see cref="SetStyle"/>), above the inline style: UI Toolkit's element.style.</summary>
    internal int[] CodeSheet = Array.Empty<int>();
    private string?[] codeCss = Array.Empty<string?>();
    private readonly System.Collections.Generic.Dictionary<string, UiStyleSheet> codeSheets = new(StringComparer.Ordinal);

    /// <summary>
    /// display: flex set by code (<see cref="SetShown"/>): beats a style that hides the element, as setting
    /// style.display does in UI Toolkit; <see cref="Collapsed"/> still wins.
    /// </summary>
    public bool[] ForcedShown = Array.Empty<bool>();
    public StyleDirty[] StyleState = Array.Empty<StyleDirty>();

    // ---- custom properties: an element with own --x declarations is a scope; others use the parent's
    internal int[] VarScope = Array.Empty<int>();
    internal int[] ScopeParent = Array.Empty<int>();
    internal int[] VarStart = Array.Empty<int>(), VarCount = Array.Empty<int>(), VarCap = Array.Empty<int>();
    internal readonly RangePool<VarEntry> VarPool = new();

    // ---- registered style sheets (elements refer to them by id)
    private UiStyleSheet[] sheets = new UiStyleSheet[8];
    private int sheetTotal;
    private readonly Dictionary<UiStyleSheet, int> sheetIds = new(ReferenceEqualityComparer.Instance);
    /// <summary>Pseudo-states that any registered sheet tests; changing other states restyles nothing.</summary>
    public PseudoState PseudoUsed { get; private set; }

    // ---- computed drawing style
    public Color4[] BackgroundColor = Array.Empty<Color4>();
    /// <summary>Interned path of the background image, 0 = none.</summary>
    public int[] BackgroundImage = Array.Empty<int>();
    public BackgroundPosition[] BackgroundPositionX = Array.Empty<BackgroundPosition>();
    public BackgroundPosition[] BackgroundPositionY = Array.Empty<BackgroundPosition>();
    public Repeat[] BackgroundRepeatX = Array.Empty<Repeat>();
    public Repeat[] BackgroundRepeatY = Array.Empty<Repeat>();
    public BackgroundSize[] BackgroundSize = Array.Empty<BackgroundSize>();
    public Color4[] BackgroundTint = Array.Empty<Color4>();
    /// <summary>Four per element by <see cref="Edge"/>.</summary>
    public Color4[] BorderColor = Array.Empty<Color4>();
    /// <summary>Four per element: top-left, top-right, bottom-right, bottom-left.</summary>
    public Length[] BorderRadius = Array.Empty<Length>();
    public float[] Opacity = Array.Empty<float>();
    /// <summary>9-slice insets, four per element by <see cref="Edge"/>.</summary>
    public int[] Slice = Array.Empty<int>();
    public float[] SliceScale = Array.Empty<float>();
    public SliceType[] SliceType = Array.Empty<SliceType>();
    public OverflowClipBox[] OverflowClipBox = Array.Empty<OverflowClipBox>();
    public TextOverflow[] TextOverflow = Array.Empty<TextOverflow>();
    public TextOverflowPosition[] TextOverflowPosition = Array.Empty<TextOverflowPosition>();

    // ---- computed text style (inherited)
    public Color4[] Color = Array.Empty<Color4>();
    public float[] FontSize = Array.Empty<float>();
    public int[] Font = Array.Empty<int>();
    public int[] FontDefinition = Array.Empty<int>();
    public FontStyle[] FontStyle = Array.Empty<FontStyle>();
    public TextAnchor[] TextAlign = Array.Empty<TextAnchor>();
    public WhiteSpace[] WhiteSpace = Array.Empty<WhiteSpace>();
    public Visibility[] Visibility = Array.Empty<Visibility>();
    public float[] LetterSpacing = Array.Empty<float>();
    public float[] WordSpacing = Array.Empty<float>();
    public float[] ParagraphSpacing = Array.Empty<float>();
    public Color4[] OutlineColor = Array.Empty<Color4>();
    public float[] OutlineWidth = Array.Empty<float>();
    public TextShadow[] TextShadow = Array.Empty<TextShadow>();

    // ---- computed transforms and transitions
    public Length[] TranslateX = Array.Empty<Length>();
    public Length[] TranslateY = Array.Empty<Length>();
    public float[] ScaleX = Array.Empty<float>();
    public float[] ScaleY = Array.Empty<float>();
    /// <summary>Degrees.</summary>
    public float[] Rotate = Array.Empty<float>();
    public Length[] OriginX = Array.Empty<Length>();
    public Length[] OriginY = Array.Empty<Length>();
    public TransitionSet[] Transitions = Array.Empty<TransitionSet>();

    internal UiStyle.Scratch? StyleScratch;

    /// <summary>Drawing style changed since the renderer last looked.</summary>
    public bool[] VisualDirty = Array.Empty<bool>();

    // ------------------------------------------------------------------ sheets

    public int SheetTotal => sheetTotal;

    public UiStyleSheet GetSheet(int id) => sheets[id];

    /// <summary>Registry id of the sheet (registered on first use).</summary>
    public int RegisterSheet(UiStyleSheet sheet)
    {
        if (sheetIds.TryGetValue(sheet, out int id))
        {
            return id;
        }

        if (sheetTotal == sheets.Length)
        {
            Array.Resize(ref sheets, sheets.Length * 2);
        }

        id = sheetTotal++;
        sheets[id] = sheet;
        sheetIds.Add(sheet, id);
        PseudoUsed |= sheet.PseudoUsed;
        return id;
    }

    /// <summary>Restyles every element: after sheets changed in place (hot reload).</summary>
    public void RestyleAll()
    {
        PseudoUsed = PseudoState.None;
        for (int s = 0; s < sheetTotal; s++)
        {
            PseudoUsed |= sheets[s].PseudoUsed;
            foreach (UiStyleSheet imported in sheets[s].ImportedSheets)
            {
                PseudoUsed |= imported.PseudoUsed;
            }
        }

        for (int i = 0; i < Count; i++)
        {
            if (Alive[i] && Parent[i] < 0)
            {
                MarkStyleDirty(i, true);
            }
        }

        Changed = true;
    }

    /// <summary>Attaches a sheet: it applies to the element and its descendants. Later sheets win ties.</summary>
    public void AddStyleSheet(int i, UiStyleSheet sheet)
    {
        int id = RegisterSheet(sheet);
        for (int k = 0; k < SheetCount[i]; k++)
        {
            if (SheetPool.Data[SheetStart[i] + k] == id)
            {
                return;
            }
        }

        SheetPool.Add(ref SheetStart[i], ref SheetCount[i], ref SheetCap[i], id);
        MarkStyleDirty(i, true);
    }

    public bool RemoveStyleSheet(int i, UiStyleSheet sheet)
    {
        if (!sheetIds.TryGetValue(sheet, out int id))
        {
            return false;
        }

        for (int k = 0; k < SheetCount[i]; k++)
        {
            if (SheetPool.Data[SheetStart[i] + k] == id)
            {
                SheetPool.RemoveAt(SheetStart[i], ref SheetCount[i], k);
                MarkStyleDirty(i, true);
                return true;
            }
        }

        return false;
    }

    public ReadOnlySpan<int> StyleSheetsOf(int i) => new(SheetPool.Data, SheetStart[i], SheetCount[i]);

    /// <summary>Inline declarations (from <see cref="UssParser.ParseInline"/>); they beat every rule.</summary>
    public void SetInlineStyle(int i, UiStyleSheet? inline)
    {
        InlineSheet[i] = inline == null ? -1 : RegisterSheet(inline);
        MarkStyleDirty(i, false);
    }

    /// <summary>
    /// Sets one property from code, as <c>element.style.width = …</c> does in UI Toolkit: the value is USS text
    /// ("600px", "absolute", "3.2 3.2"); null takes the property away. It beats the sheets and the inline style. Cold
    /// path: the properties of an element are kept as text and compiled again; the same text reuses its compiled sheet.
    /// </summary>
    public void SetStyle(int i, string property, string? value)
    {
        string css = codeCss[i] ?? string.Empty;
        var text = new System.Text.StringBuilder(css.Length + property.Length + 16);
        foreach (string decl in css.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = decl.IndexOf(':');
            if (colon > 0 && decl.AsSpan(0, colon).Trim().SequenceEqual(property))
            {
                continue;
            }

            text.Append(decl.Trim()).Append("; ");
        }

        if (!string.IsNullOrEmpty(value))
        {
            text.Append(property).Append(": ").Append(value).Append("; ");
        }

        SetCodeStyle(i, text.ToString());
    }

    /// <summary>Several properties at once ("left: 0; width: 600px;"), replacing what code set before.</summary>
    public void SetCodeStyle(int i, string? css)
    {
        css = string.IsNullOrWhiteSpace(css) ? null : css.Trim();
        if (codeCss[i] == css)
        {
            return;
        }

        codeCss[i] = css;
        if (css == null)
        {
            CodeSheet[i] = -1;
        }
        else
        {
            if (!codeSheets.TryGetValue(css, out UiStyleSheet? sheet))
            {
                sheet = UssParser.ParseInline(css);
                codeSheets[css] = sheet;
            }

            CodeSheet[i] = RegisterSheet(sheet);
        }

        MarkStyleDirty(i, false);
    }

    /// <summary>What code set with <see cref="SetStyle"/>, as USS text, or null.</summary>
    public string? CodeStyleOf(int i) => codeCss[i];

    /// <summary>Shown (display: flex over the styles) or hidden (display: none), as setting style.display in UI Toolkit.</summary>
    public void SetShown(int i, bool shown)
    {
        if (shown && !ForcedShown[i])
        {
            ForcedShown[i] = true;
            MarkStyleDirty(i, false);
        }

        SetCollapsed(i, !shown);
    }

    // ------------------------------------------------------------------ identity

    public void SetTypeName(int i, string type)
    {
        TypeName[i] = UiNames.Intern(type);
        MarkStyleDirty(i, true);
    }

    public void SetElementName(int i, string name)
    {
        ElementName[i] = UiNames.Intern(name);
        MarkStyleDirty(i, true);
    }

    public ReadOnlySpan<int> ClassesOf(int i) => new(ClassPool.Data, ClassStart[i], ClassCount[i]);

    public bool HasClass(int i, int name)
    {
        int s = ClassStart[i], n = ClassCount[i];
        int[] d = ClassPool.Data;
        for (int k = 0; k < n; k++)
        {
            if (d[s + k] == name)
            {
                return true;
            }
        }

        return false;
    }

    public bool HasClass(int i, string name) => HasClass(i, UiNames.Find(name));

    public void AddClass(int i, string name) => AddClass(i, UiNames.Intern(name));

    public void AddClass(int i, int name)
    {
        if (name == UiNames.None || HasClass(i, name))
        {
            return;
        }

        ClassPool.Add(ref ClassStart[i], ref ClassCount[i], ref ClassCap[i], name);
        MarkStyleDirty(i, true);
    }

    public void RemoveClass(int i, string name) => RemoveClass(i, UiNames.Find(name));

    public void RemoveClass(int i, int name)
    {
        int s = ClassStart[i];
        for (int k = 0; k < ClassCount[i]; k++)
        {
            if (ClassPool.Data[s + k] == name)
            {
                ClassPool.RemoveAt(s, ref ClassCount[i], k);
                MarkStyleDirty(i, true);
                return;
            }
        }
    }

    public void EnableClass(int i, int name, bool on)
    {
        if (on)
        {
            AddClass(i, name);
        }
        else
        {
            RemoveClass(i, name);
        }
    }

    public void ClearClasses(int i)
    {
        if (ClassCount[i] > 0)
        {
            ClassCount[i] = 0;
            MarkStyleDirty(i, true);
        }
    }

    /// <summary>Sets or clears pseudo-states (hover, active...). Restyles only if some sheet tests them.</summary>
    public void SetPseudoState(int i, PseudoState states, bool on)
    {
        PseudoState now = on ? Pseudo[i] | states : Pseudo[i] & ~states;
        if (now == Pseudo[i])
        {
            return;
        }

        PseudoState changed = now ^ Pseudo[i];
        Pseudo[i] = now;
        if ((changed & PseudoUsed) != 0)
        {
            // Descendant selectors may test this element's state (.button:hover .label).
            MarkStyleDirty(i, true);
        }
    }

    /// <summary>The element (and with <paramref name="subtree"/> everything under it) must be restyled.</summary>
    public void MarkStyleDirty(int i, bool subtree)
    {
        StyleState[i] |= subtree ? StyleDirty.Subtree : StyleDirty.Match;
        for (int p = Parent[i]; p >= 0 && (StyleState[p] & StyleDirty.Descendants) == 0; p = Parent[p])
        {
            StyleState[p] |= StyleDirty.Descendants;
        }
    }

    // ------------------------------------------------------------------ hooks from UiTree

    private void InitStyleIdentity(int i)
    {
        TypeName[i] = ElementName[i] = 0;
        Pseudo[i] = PseudoState.None;
        ClassCount[i] = SheetCount[i] = VarCount[i] = 0;
        InlineSheet[i] = CodeSheet[i] = -1;
        codeCss[i] = null;
        ForcedShown[i] = false;
        Pinned[i] = 0;
        Tilted[i] = false;
        DrawHooks[i] = null;
        VarScope[i] = ScopeParent[i] = -1;
        StyleState[i] = StyleDirty.Subtree;
    }

    private void FreeStyleIdentity(int i)
    {
        ClassPool.Free(ClassStart[i], ClassCap[i]);
        SheetPool.Free(SheetStart[i], SheetCap[i]);
        VarPool.Free(VarStart[i], VarCap[i]);
        ClassStart[i] = ClassCap[i] = ClassCount[i] = 0;
        SheetStart[i] = SheetCap[i] = SheetCount[i] = 0;
        VarStart[i] = VarCap[i] = VarCount[i] = 0;
    }

    /// <summary>Initial values of UI Toolkit (InitialStyle).</summary>
    private void ResetComputedStyle(int i)
    {
        BackgroundColor[i] = Color4.Clear;
        BackgroundImage[i] = 0;
        BackgroundPositionX[i] = BackgroundPositionY[i] = Ui.BackgroundPosition.Center;
        BackgroundRepeatX[i] = BackgroundRepeatY[i] = Repeat.NoRepeat;
        BackgroundSize[i] = Ui.BackgroundSize.Fill;
        BackgroundTint[i] = Color4.White;
        for (int e = 0; e < 4; e++)
        {
            BorderColor[i * 4 + e] = Color4.Clear;
            BorderRadius[i * 4 + e] = Length.Px(0);
            Slice[i * 4 + e] = 0;
        }

        Opacity[i] = 1;
        SliceScale[i] = 1;
        SliceType[i] = Ui.SliceType.Sliced;
        OverflowClipBox[i] = Ui.OverflowClipBox.PaddingBox;
        TextOverflow[i] = Ui.TextOverflow.Clip;
        TextOverflowPosition[i] = Ui.TextOverflowPosition.End;
        Color[i] = Color4.Black;
        FontSize[i] = 14;
        Font[i] = FontDefinition[i] = 0;
        FontStyle[i] = Ui.FontStyle.Normal;
        TextAlign[i] = TextAnchor.UpperLeft;
        WhiteSpace[i] = Ui.WhiteSpace.Normal;
        Visibility[i] = Ui.Visibility.Visible;
        LetterSpacing[i] = WordSpacing[i] = ParagraphSpacing[i] = 0;
        OutlineColor[i] = Color4.Clear;
        OutlineWidth[i] = 0;
        TextShadow[i] = default;
        TranslateX[i] = TranslateY[i] = Length.Px(0);
        ScaleX[i] = ScaleY[i] = 1;
        Rotate[i] = 0;
        OriginX[i] = OriginY[i] = Length.Percent(50);
        Transitions[i] = TransitionSet.Initial;
        VisualDirty[i] = true;
    }

    private void ResizeStyle(int capacity)
    {
        Array.Resize(ref TypeName, capacity);
        Array.Resize(ref ElementName, capacity);
        Array.Resize(ref Pseudo, capacity);
        Array.Resize(ref ClassStart, capacity);
        Array.Resize(ref ClassCount, capacity);
        Array.Resize(ref ClassCap, capacity);
        Array.Resize(ref SheetStart, capacity);
        Array.Resize(ref SheetCount, capacity);
        Array.Resize(ref SheetCap, capacity);
        Array.Resize(ref InlineSheet, capacity);
        Array.Resize(ref CodeSheet, capacity);
        Array.Resize(ref codeCss, capacity);
        Array.Resize(ref ForcedShown, capacity);
        Array.Resize(ref Pinned, capacity);
        Array.Resize(ref PinValue, capacity * PinStride);
        Array.Resize(ref PinImage, capacity);
        Array.Resize(ref Tilted, capacity);
        Array.Resize(ref TiltValue, capacity * 3);
        Array.Resize(ref DrawHooks, capacity);
        Array.Resize(ref DrawHookKey, capacity);
        Array.Resize(ref StyleState, capacity);
        Array.Resize(ref VarScope, capacity);
        Array.Resize(ref ScopeParent, capacity);
        Array.Resize(ref VarStart, capacity);
        Array.Resize(ref VarCount, capacity);
        Array.Resize(ref VarCap, capacity);

        Array.Resize(ref BackgroundColor, capacity);
        Array.Resize(ref BackgroundImage, capacity);
        Array.Resize(ref BackgroundPositionX, capacity);
        Array.Resize(ref BackgroundPositionY, capacity);
        Array.Resize(ref BackgroundRepeatX, capacity);
        Array.Resize(ref BackgroundRepeatY, capacity);
        Array.Resize(ref BackgroundSize, capacity);
        Array.Resize(ref BackgroundTint, capacity);
        Array.Resize(ref BorderColor, capacity * 4);
        Array.Resize(ref BorderRadius, capacity * 4);
        Array.Resize(ref Opacity, capacity);
        Array.Resize(ref Slice, capacity * 4);
        Array.Resize(ref SliceScale, capacity);
        Array.Resize(ref SliceType, capacity);
        Array.Resize(ref OverflowClipBox, capacity);
        Array.Resize(ref TextOverflow, capacity);
        Array.Resize(ref TextOverflowPosition, capacity);
        Array.Resize(ref Color, capacity);
        Array.Resize(ref FontSize, capacity);
        Array.Resize(ref Font, capacity);
        Array.Resize(ref FontDefinition, capacity);
        Array.Resize(ref FontStyle, capacity);
        Array.Resize(ref TextAlign, capacity);
        Array.Resize(ref WhiteSpace, capacity);
        Array.Resize(ref Visibility, capacity);
        Array.Resize(ref LetterSpacing, capacity);
        Array.Resize(ref WordSpacing, capacity);
        Array.Resize(ref ParagraphSpacing, capacity);
        Array.Resize(ref OutlineColor, capacity);
        Array.Resize(ref OutlineWidth, capacity);
        Array.Resize(ref TextShadow, capacity);
        Array.Resize(ref TranslateX, capacity);
        Array.Resize(ref TranslateY, capacity);
        Array.Resize(ref ScaleX, capacity);
        Array.Resize(ref ScaleY, capacity);
        Array.Resize(ref Rotate, capacity);
        Array.Resize(ref OriginX, capacity);
        Array.Resize(ref OriginY, capacity);
        Array.Resize(ref Transitions, capacity);
        Array.Resize(ref VisualDirty, capacity);
    }
}
