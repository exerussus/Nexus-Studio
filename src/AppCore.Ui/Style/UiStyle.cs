using System;

namespace NexusStudio.AppCore.Ui;

/// <summary>
/// The style system: matches rules, runs the cascade and writes computed values into the tree, only for
/// elements marked dirty. Order of precedence follows UI Toolkit: sheet tier, then specificity, then the
/// sheet's position in the hierarchy (closer to the element wins), then rule order; inline style last.
/// Steady state allocates nothing: scratch buffers live in <see cref="Scratch"/> and only grow.
/// </summary>
public static class UiStyle
{
    internal struct StackEntry
    {
        public int Sheet;
        public int Host;
    }

    internal struct Match
    {
        public int SortKey;
        public int Stack;
        public int Order;
        public int Sheet;
        public int Rule;
    }

    /// <summary>Per-tree working memory.</summary>
    public sealed class Scratch
    {
        internal StackEntry[] Stack = new StackEntry[16];
        internal int StackCount;
        internal Match[] Matches = new Match[64];
        internal int MatchCount;
        internal UssToken[] Tokens = new UssToken[64];
        internal int TokenCount;
        internal VarEntry[] OldVars = new VarEntry[16];
        /// <summary>Elements restyled by the last update.</summary>
        public int Restyled;
        /// <summary>Declarations dropped because a var() did not resolve to a valid value.</summary>
        public int InvalidAtComputedTime;
    }

    public static Scratch ScratchOf(UiTree t) => t.StyleScratch ??= new Scratch();

    /// <summary>Restyles dirty elements under <paramref name="root"/> (normally the root of the tree).</summary>
    public static void Update(UiTree t, int root)
    {
        Scratch s = ScratchOf(t);
        s.StackCount = 0;
        s.Restyled = 0;
        // Sheets attached to ancestors of a subtree root still apply.
        PushAncestors(t, s, t.Parent[root]);
        Visit(t, s, root, false);
    }

    private static void PushAncestors(UiTree t, Scratch s, int i)
    {
        if (i < 0)
        {
            return;
        }

        PushAncestors(t, s, t.Parent[i]);
        PushSheets(t, s, i);
    }

    private static void PushSheets(UiTree t, Scratch s, int i)
    {
        ReadOnlySpan<int> ids = t.StyleSheetsOf(i);
        for (int k = 0; k < ids.Length; k++)
        {
            PushSheet(t, s, ids[k], i);
        }
    }

    private static void PushSheet(UiTree t, Scratch s, int id, int host)
    {
        // Imported sheets come right before the importing one, so the importer wins ties.
        UiStyleSheet sheet = t.GetSheet(id);
        foreach (UiStyleSheet imported in sheet.ImportedSheets)
        {
            PushSheet(t, s, t.RegisterSheet(imported), host);
        }

        if (s.StackCount == s.Stack.Length)
        {
            Array.Resize(ref s.Stack, s.Stack.Length * 2);
        }

        s.Stack[s.StackCount++] = new StackEntry { Sheet = id, Host = host };
    }

    private static void Visit(UiTree t, Scratch s, int i, bool force)
    {
        StyleDirty flags = t.StyleState[i];
        t.StyleState[i] = StyleDirty.None;
        bool forceChildren = force || (flags & StyleDirty.Subtree) != 0;
        int stackBefore = s.StackCount;
        PushSheets(t, s, i);
        if (force || (flags & (StyleDirty.Match | StyleDirty.Subtree)) != 0)
        {
            if (Resolve(t, s, i))
            {
                forceChildren = true;
            }
        }

        if (forceChildren || (flags & StyleDirty.Descendants) != 0)
        {
            for (int c = t.FirstChild[i]; c >= 0; c = t.NextSibling[c])
            {
                Visit(t, s, c, forceChildren);
            }
        }

        s.StackCount = stackBefore;
    }

    /// <summary>Restyles one element. Returns true when its children must be restyled too (inherited values or custom properties changed).</summary>
    private static bool Resolve(UiTree t, Scratch s, int i)
    {
        s.Restyled++;
        CollectMatches(t, s, i);
        SortMatches(s);

        int parent = t.Parent[i];
        int parentScope = parent >= 0 ? t.VarScope[parent] : -1;
        bool varsChanged = ResolveCustomProperties(t, s, i, parentScope);

        var cs = new ComputedStyle();
        cs.Init(t, parent);
        Span<StyleDecl> expanded = stackalloc StyleDecl[StyleValues.MaxExpansion];
        for (int m = 0; m < s.MatchCount; m++)
        {
            ref Match match = ref s.Matches[m];
            ApplyRule(t, s, ref cs, i, match.Sheet, match.Rule, expanded);
        }

        int inline = t.InlineSheet[i];
        if (inline >= 0)
        {
            UiStyleSheet sheet = t.GetSheet(inline);
            for (int r = 0; r < sheet.RuleTotal; r++)
            {
                ApplyRule(t, s, ref cs, i, inline, r, expanded);
            }
        }

        int code = t.CodeSheet[i];
        if (code >= 0)
        {
            UiStyleSheet sheet = t.GetSheet(code);
            for (int r = 0; r < sheet.RuleTotal; r++)
            {
                ApplyRule(t, s, ref cs, i, code, r, expanded);
            }
        }

        if (t.Collapsed[i])
        {
            cs.Display = Display.None;
        }
        else if (t.ForcedShown[i] && cs.Display == Display.None)
        {
            cs.Display = Display.Flex;
        }

        if (t.Pinned[i] != 0)
        {
            t.ApplyPins(i, ref cs); // before transitions: a pinned value is shown as it is, never transitioned to
        }

        UiTransitions.Intercept(t, i, ref cs);
        ComputedStyle.Change change = cs.Store(t, i);
        t.Styled[i] = true;
        if ((change & ComputedStyle.Change.Layout) != 0)
        {
            t.MarkDirty(i);
        }

        if ((change & ComputedStyle.Change.Visual) != 0)
        {
            t.VisualDirty[i] = true;
            t.Changed = true;
        }

        return varsChanged || (change & ComputedStyle.Change.Inherited) != 0;
    }

    // ------------------------------------------------------------------ matching

    private static void CollectMatches(UiTree t, Scratch s, int i)
    {
        s.MatchCount = 0;
        ReadOnlySpan<int> classes = t.ClassesOf(i);
        int type = t.TypeName[i];
        int name = t.ElementName[i];
        for (int k = 0; k < s.StackCount; k++)
        {
            StackEntry entry = s.Stack[k];
            UiStyleSheet sheet = t.GetSheet(entry.Sheet);
            if (sheet.SelectorTotal == 0)
            {
                continue;
            }

            for (int c = 0; c < classes.Length; c++)
            {
                if (sheet.ByClass.TryGetValue(classes[c], out IndexRange r))
                {
                    TestRange(t, s, sheet, r, i, k, entry);
                }
            }

            if (type != 0 && sheet.ByType.TryGetValue(type, out IndexRange tr))
            {
                TestRange(t, s, sheet, tr, i, k, entry);
            }

            if (name != 0 && sheet.ByName.TryGetValue(name, out IndexRange nr))
            {
                TestRange(t, s, sheet, nr, i, k, entry);
            }

            TestRange(t, s, sheet, sheet.Universal, i, k, entry);
        }
    }

    private static void TestRange(UiTree t, Scratch s, UiStyleSheet sheet, IndexRange r, int i, int stack, StackEntry entry)
    {
        for (int n = 0; n < r.Count; n++)
        {
            ref ComplexSelector sel = ref sheet.Selectors[sheet.Index[r.Start + n]];
            if (!MatchFrom(t, sheet, sel.PartStart, sel.PartStart + sel.PartCount - 1, i, entry.Host))
            {
                continue;
            }

            if (s.MatchCount == s.Matches.Length)
            {
                Array.Resize(ref s.Matches, s.Matches.Length * 2);
            }

            s.Matches[s.MatchCount++] = new Match
            {
                SortKey = ((int)sheet.Tier << 24) | sel.Specificity,
                Stack = stack,
                Order = sel.Order,
                Sheet = entry.Sheet,
                Rule = sel.Rule,
            };
        }
    }

    /// <summary>Matches parts [first..p] right to left with backtracking over descendant combinators.</summary>
    private static bool MatchFrom(UiTree t, UiStyleSheet sheet, int first, int p, int e, int host)
    {
        ref SelectorPart part = ref sheet.Parts[p];
        if (!MatchPart(t, sheet, ref part, e, host))
        {
            return false;
        }

        if (p == first)
        {
            return true;
        }

        if (part.ToLeft == Combinator.Child)
        {
            int parent = t.Parent[e];
            return parent >= 0 && MatchFrom(t, sheet, first, p - 1, parent, host);
        }

        for (int a = t.Parent[e]; a >= 0; a = t.Parent[a])
        {
            if (MatchFrom(t, sheet, first, p - 1, a, host))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchPart(UiTree t, UiStyleSheet sheet, ref SelectorPart part, int e, int host)
    {
        if (part.Never)
        {
            return false;
        }

        if (part.Type != 0 && t.TypeName[e] != part.Type)
        {
            return false;
        }

        if (part.Name != 0 && t.ElementName[e] != part.Name)
        {
            return false;
        }

        PseudoState state = t.Pseudo[e];
        if ((state & part.On) != part.On || (state & part.Off) != 0)
        {
            return false;
        }

        if (part.Root && e != host)
        {
            return false;
        }

        for (int c = 0; c < part.ClassCount; c++)
        {
            if (!t.HasClass(e, sheet.PartClasses[part.ClassStart + c]))
            {
                return false;
            }
        }

        return true;
    }

    private static void SortMatches(Scratch s)
    {
        // Few matches per element: insertion sort, stable, no allocation.
        Match[] m = s.Matches;
        for (int a = 1; a < s.MatchCount; a++)
        {
            Match x = m[a];
            int b = a - 1;
            while (b >= 0 && Greater(m[b], x))
            {
                m[b + 1] = m[b];
                b--;
            }

            m[b + 1] = x;
        }
    }

    private static bool Greater(in Match a, in Match b)
    {
        if (a.SortKey != b.SortKey)
        {
            return a.SortKey > b.SortKey;
        }

        if (a.Stack != b.Stack)
        {
            return a.Stack > b.Stack;
        }

        return a.Order > b.Order;
    }

    // ------------------------------------------------------------------ custom properties

    /// <summary>Collects the element's own --x declarations; returns true if what descendants see changed.</summary>
    private static bool ResolveCustomProperties(UiTree t, Scratch s, int i, int parentScope)
    {
        int oldCount = t.VarCount[i];
        if (s.OldVars.Length < oldCount)
        {
            Array.Resize(ref s.OldVars, Math.Max(oldCount, s.OldVars.Length * 2));
        }

        Array.Copy(t.VarPool.Data, t.VarStart[i], s.OldVars, 0, oldCount);
        int oldScope = t.VarScope[i];
        int oldParent = t.ScopeParent[i];
        t.VarCount[i] = 0;

        for (int m = 0; m < s.MatchCount; m++)
        {
            AddCustom(t, i, s.Matches[m].Sheet, s.Matches[m].Rule);
        }

        int inline = t.InlineSheet[i];
        if (inline >= 0)
        {
            UiStyleSheet sheet = t.GetSheet(inline);
            for (int r = 0; r < sheet.RuleTotal; r++)
            {
                AddCustom(t, i, inline, r);
            }
        }

        int code = t.CodeSheet[i];
        if (code >= 0)
        {
            UiStyleSheet sheet = t.GetSheet(code);
            for (int r = 0; r < sheet.RuleTotal; r++)
            {
                AddCustom(t, i, code, r);
            }
        }

        t.ScopeParent[i] = parentScope;
        t.VarScope[i] = t.VarCount[i] > 0 ? i : parentScope;
        if (t.VarScope[i] != oldScope || t.ScopeParent[i] != oldParent || t.VarCount[i] != oldCount)
        {
            return true;
        }

        ReadOnlySpan<VarEntry> now = new(t.VarPool.Data, t.VarStart[i], oldCount);
        for (int k = 0; k < oldCount; k++)
        {
            VarEntry a = s.OldVars[k], b = now[k];
            if (a.Name != b.Name || a.Sheet != b.Sheet || a.TokenStart != b.TokenStart || a.TokenCount != b.TokenCount)
            {
                return true;
            }
        }

        return false;
    }

    private static void AddCustom(UiTree t, int i, int sheetId, int rule)
    {
        UiStyleSheet sheet = t.GetSheet(sheetId);
        ref RuleBlock block = ref sheet.Rules[rule];
        for (int d = block.DeclStart; d < block.DeclStart + block.DeclCount; d++)
        {
            ref Declaration decl = ref sheet.Decls[d];
            if (decl.Prop != StyleProp.Custom)
            {
                continue;
            }

            var entry = new VarEntry { Name = decl.Name, Sheet = sheetId, TokenStart = decl.TokenStart, TokenCount = decl.TokenCount };
            int start = t.VarStart[i];
            bool replaced = false;
            for (int k = 0; k < t.VarCount[i]; k++)
            {
                if (t.VarPool.Data[start + k].Name == decl.Name)
                {
                    t.VarPool.Data[start + k] = entry;
                    replaced = true;
                    break;
                }
            }

            if (!replaced)
            {
                t.VarPool.Add(ref t.VarStart[i], ref t.VarCount[i], ref t.VarCap[i], entry);
            }
        }
    }

    /// <summary>Finds a custom property visible from <paramref name="scope"/>; returns the scope that declares it.</summary>
    internal static bool FindVar(UiTree t, int scope, int name, out VarEntry entry, out int declaringScope)
    {
        for (int sc = scope; sc >= 0; sc = t.ScopeParent[sc])
        {
            int start = t.VarStart[sc], count = t.VarCount[sc];
            for (int k = 0; k < count; k++)
            {
                if (t.VarPool.Data[start + k].Name == name)
                {
                    entry = t.VarPool.Data[start + k];
                    declaringScope = sc;
                    return true;
                }
            }
        }

        entry = default;
        declaringScope = -1;
        return false;
    }

    /// <summary>Appends <paramref name="src"/> to the scratch tokens with every var() replaced. False when a var has no value and no fallback.</summary>
    private static bool Substitute(UiTree t, Scratch s, ReadOnlySpan<UssToken> src, int scope, int depth)
    {
        if (depth > 16)
        {
            return false; // a cycle
        }

        for (int k = 0; k < src.Length; k++)
        {
            UssToken token = src[k];
            if (token.Kind != UssTokenKind.Var)
            {
                if (s.TokenCount == s.Tokens.Length)
                {
                    Array.Resize(ref s.Tokens, s.Tokens.Length * 2);
                }

                s.Tokens[s.TokenCount++] = token;
                continue;
            }

            int fallback = token.Fallback;
            if (FindVar(t, scope, token.Name, out VarEntry entry, out int declaring))
            {
                UiStyleSheet sheet = t.GetSheet(entry.Sheet);
                // A var() inside a custom property resolves where that property is declared.
                if (!Substitute(t, s, sheet.TokenSpan(entry.TokenStart, entry.TokenCount), declaring, depth + 1))
                {
                    return false;
                }
            }
            else if (fallback < 0 || !Substitute(t, s, src.Slice(k + 1, fallback), scope, depth + 1))
            {
                return false;
            }

            if (fallback > 0)
            {
                k += fallback;
            }
        }

        return true;
    }

    // ------------------------------------------------------------------ cascade

    private static void ApplyRule(UiTree t, Scratch s, ref ComputedStyle cs, int i, int sheetId, int rule, Span<StyleDecl> expanded)
    {
        UiStyleSheet sheet = t.GetSheet(sheetId);
        ref RuleBlock block = ref sheet.Rules[rule];
        for (int d = block.DeclStart; d < block.DeclStart + block.DeclCount; d++)
        {
            ref Declaration decl = ref sheet.Decls[d];
            if (decl.Prop == StyleProp.Custom)
            {
                continue;
            }

            if (decl.Value >= 0)
            {
                cs.Apply(decl.Prop, sheet.Values[decl.Value]);
                continue;
            }

            s.TokenCount = 0;
            if (!Substitute(t, s, sheet.TokenSpan(decl.TokenStart, decl.TokenCount), t.VarScope[i], 0))
            {
                s.InvalidAtComputedTime++;
                continue;
            }

            ReadOnlySpan<UssToken> tokens = new(s.Tokens, 0, s.TokenCount);
            if (StyleProps.IsShorthand(decl.Prop))
            {
                int n = StyleValues.Expand(decl.Prop, tokens, expanded, out _);
                if (n < 0)
                {
                    s.InvalidAtComputedTime++;
                    continue;
                }

                for (int k = 0; k < n; k++)
                {
                    cs.Apply(expanded[k].Prop, expanded[k].Value);
                }
            }
            else if (StyleValues.ParseLonghand(decl.Prop, tokens, out StyleValue v, out _))
            {
                cs.Apply(decl.Prop, v);
            }
            else
            {
                s.InvalidAtComputedTime++;
            }
        }
    }

    // ------------------------------------------------------------------ custom property reads (for custom elements)

    /// <summary>Resolves a custom property for an element (after <see cref="Update"/>) into tokens; empty when not set.</summary>
    public static ReadOnlySpan<UssToken> GetCustomProperty(UiTree t, int i, int name)
    {
        Scratch s = ScratchOf(t);
        if (!FindVar(t, t.VarScope[i], name, out VarEntry entry, out int declaring))
        {
            return ReadOnlySpan<UssToken>.Empty;
        }

        s.TokenCount = 0;
        UiStyleSheet sheet = t.GetSheet(entry.Sheet);
        return Substitute(t, s, sheet.TokenSpan(entry.TokenStart, entry.TokenCount), declaring, 0)
            ? new ReadOnlySpan<UssToken>(s.Tokens, 0, s.TokenCount)
            : ReadOnlySpan<UssToken>.Empty;
    }

    public static bool TryGetFloat(UiTree t, int i, int name, out float value)
    {
        ReadOnlySpan<UssToken> v = GetCustomProperty(t, i, name);
        value = 0;
        if (v.Length == 1 && v[0].Kind is UssTokenKind.Number or UssTokenKind.Dimension)
        {
            value = v[0].Number;
            return true;
        }

        return false;
    }

    public static bool TryGetColor(UiTree t, int i, int name, out Color4 value)
    {
        ReadOnlySpan<UssToken> v = GetCustomProperty(t, i, name);
        value = default;
        return v.Length == 1 && StyleValues.ReadColor(v[0], out value);
    }
}
