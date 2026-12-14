using System;
using System.Collections.Generic;

namespace NexusStudio.AppCore.Ui;

public enum DiagnosticSeverity : byte
{
    Warning,
    Error,
}

public readonly struct UssDiagnostic
{
    public readonly int Line;
    public readonly int Column;
    public readonly DiagnosticSeverity Severity;
    public readonly string Message;

    public UssDiagnostic(int line, int column, DiagnosticSeverity severity, string message)
    {
        Line = line;
        Column = column;
        Severity = severity;
        Message = message;
    }

    public override string ToString() => $"{Line}:{Column}: {(Severity == DiagnosticSeverity.Error ? "error" : "warning")}: {Message}";
}

internal enum Combinator : byte
{
    None,
    Descendant,
    Child,
}

/// <summary>One compound selector (type, #name, classes, pseudo-classes) and its relation to the part on its left.</summary>
internal struct SelectorPart
{
    /// <summary>Type name id, 0 = any.</summary>
    public int Type;
    /// <summary>#name id, 0 = any.</summary>
    public int Name;
    public int ClassStart, ClassCount;
    /// <summary>States that must be set / must be clear.</summary>
    public PseudoState On, Off;
    public bool Root;
    /// <summary>Contains an unknown pseudo-class: never matches.</summary>
    public bool Never;
    public Combinator ToLeft;
}

internal struct ComplexSelector
{
    public int PartStart, PartCount;
    /// <summary>(ids &lt;&lt; 16) | (classes and pseudo-classes &lt;&lt; 8) | types.</summary>
    public int Specificity;
    public int Rule;
    public int Order;
}

internal struct RuleBlock
{
    public int DeclStart, DeclCount;
    public int Line;
}

internal struct Declaration
{
    public StyleProp Prop;
    public bool HasVar;
    /// <summary>Custom property name id for <see cref="StyleProp.Custom"/>.</summary>
    public int Name;
    public int TokenStart, TokenCount;
    /// <summary>Index of the parsed value, or -1 when the value has var() and is parsed after substitution.</summary>
    public int Value;
    public int Line;
}

internal readonly struct IndexRange
{
    public readonly int Start, Count;

    public IndexRange(int start, int count)
    {
        Start = start;
        Count = count;
    }
}

/// <summary>
/// A compiled USS sheet: immutable after parsing. Values without var() are parsed once here; selectors are
/// indexed by their rightmost key (class, type, #name or universal) so matching looks at few candidates.
/// </summary>
public sealed class UiStyleSheet
{
    public string Path { get; }
    public SheetTier Tier { get; set; } = SheetTier.Regular;
    public IReadOnlyList<UssDiagnostic> Diagnostics => diagnostics;
    /// <summary>@import targets in order (resolved by the loader).</summary>
    public IReadOnlyList<string> Imports => imports;

    /// <summary>Sheets pulled in by @import, filled by the loader; they apply just before this sheet.</summary>
    public List<UiStyleSheet> ImportedSheets { get; } = new();

    public int RuleCount => RuleTotal;
    public int SelectorCount => SelectorTotal;
    public bool HasErrors
    {
        get
        {
            foreach (UssDiagnostic d in diagnostics)
            {
                if (d.Severity == DiagnosticSeverity.Error)
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal readonly List<UssDiagnostic> diagnostics = new();
    internal readonly List<string> imports = new();

    internal UssToken[] Tokens = new UssToken[64];
    internal int TokenTotal;
    internal Declaration[] Decls = new Declaration[32];
    internal int DeclTotal;
    internal StyleValue[] Values = new StyleValue[32];
    internal int ValueTotal;
    internal RuleBlock[] Rules = new RuleBlock[16];
    internal int RuleTotal;
    internal ComplexSelector[] Selectors = new ComplexSelector[16];
    internal int SelectorTotal;
    internal SelectorPart[] Parts = new SelectorPart[16];
    internal int PartTotal;
    internal int[] PartClasses = new int[16];
    internal int PartClassTotal;

    internal readonly Dictionary<int, IndexRange> ByClass = new();
    internal readonly Dictionary<int, IndexRange> ByType = new();
    internal readonly Dictionary<int, IndexRange> ByName = new();
    internal IndexRange Universal;
    internal int[] Index = Array.Empty<int>();

    /// <summary>States tested by any selector of this sheet.</summary>
    public PseudoState PseudoUsed { get; internal set; }

    internal UiStyleSheet(string path)
    {
        Path = path;
    }

    /// <summary>
    /// Takes the rules of another compile of the same file (hot reload): trees that use this sheet see the new
    /// rules once they are restyled (<see cref="UiTree.RestyleAll"/>). Imports are resolved again by the loader.
    /// </summary>
    internal void ReplaceContent(UiStyleSheet from)
    {
        diagnostics.Clear();
        diagnostics.AddRange(from.diagnostics);
        imports.Clear();
        imports.AddRange(from.imports);
        ImportedSheets.Clear();
        Tokens = from.Tokens;
        TokenTotal = from.TokenTotal;
        Decls = from.Decls;
        DeclTotal = from.DeclTotal;
        Values = from.Values;
        ValueTotal = from.ValueTotal;
        Rules = from.Rules;
        RuleTotal = from.RuleTotal;
        Selectors = from.Selectors;
        SelectorTotal = from.SelectorTotal;
        Parts = from.Parts;
        PartTotal = from.PartTotal;
        PartClasses = from.PartClasses;
        PartClassTotal = from.PartClassTotal;
        Copy(from.ByClass, ByClass);
        Copy(from.ByType, ByType);
        Copy(from.ByName, ByName);
        Universal = from.Universal;
        Index = from.Index;
        PseudoUsed = from.PseudoUsed;
    }

    private static void Copy(Dictionary<int, IndexRange> from, Dictionary<int, IndexRange> to)
    {
        to.Clear();
        foreach (KeyValuePair<int, IndexRange> kv in from)
        {
            to.Add(kv.Key, kv.Value);
        }
    }

    internal ReadOnlySpan<UssToken> TokenSpan(int start, int count) => new(Tokens, start, count);

    /// <summary>
    /// The files the sheet's values point to with url(...) (images, fonts), as project paths without the leading
    /// "/" — what an app has to ship for it. Paths of other schemes (unity-theme://) are left out.
    /// </summary>
    public IEnumerable<string> Urls()
    {
        for (int i = 0; i < TokenTotal; i++)
        {
            if (Tokens[i].Kind == UssTokenKind.Url)
            {
                string p = UiNames.Get(Tokens[i].Name);
                if (p.Length > 0 && !p.Contains("://", StringComparison.Ordinal))
                {
                    yield return UiPaths.Normalize(p);
                }
            }
        }
    }

    internal int AddToken(in UssToken t)
    {
        if (TokenTotal == Tokens.Length)
        {
            Array.Resize(ref Tokens, Tokens.Length * 2);
        }

        Tokens[TokenTotal] = t;
        return TokenTotal++;
    }

    internal void AddDecl(in Declaration d)
    {
        if (DeclTotal == Decls.Length)
        {
            Array.Resize(ref Decls, Decls.Length * 2);
        }

        Decls[DeclTotal++] = d;
    }

    internal int AddValue(in StyleValue v)
    {
        if (ValueTotal == Values.Length)
        {
            Array.Resize(ref Values, Values.Length * 2);
        }

        Values[ValueTotal] = v;
        return ValueTotal++;
    }

    internal int AddRule(in RuleBlock r)
    {
        if (RuleTotal == Rules.Length)
        {
            Array.Resize(ref Rules, Rules.Length * 2);
        }

        Rules[RuleTotal] = r;
        return RuleTotal++;
    }

    internal void AddSelector(in ComplexSelector s)
    {
        if (SelectorTotal == Selectors.Length)
        {
            Array.Resize(ref Selectors, Selectors.Length * 2);
        }

        Selectors[SelectorTotal++] = s;
    }

    internal int AddPart(in SelectorPart p)
    {
        if (PartTotal == Parts.Length)
        {
            Array.Resize(ref Parts, Parts.Length * 2);
        }

        Parts[PartTotal] = p;
        return PartTotal++;
    }

    internal int AddPartClass(int name)
    {
        if (PartClassTotal == PartClasses.Length)
        {
            Array.Resize(ref PartClasses, PartClasses.Length * 2);
        }

        PartClasses[PartClassTotal] = name;
        return PartClassTotal++;
    }

    internal void Diagnostic(int line, int column, DiagnosticSeverity severity, string message) =>
        diagnostics.Add(new UssDiagnostic(line, column, severity, message));

    /// <summary>Builds the rightmost-key index; called once after parsing.</summary>
    internal void BuildIndex()
    {
        var classes = new Dictionary<int, List<int>>();
        var types = new Dictionary<int, List<int>>();
        var names = new Dictionary<int, List<int>>();
        var universal = new List<int>();
        PseudoState used = 0;
        for (int s = 0; s < SelectorTotal; s++)
        {
            ref ComplexSelector cs = ref Selectors[s];
            for (int p = 0; p < cs.PartCount; p++)
            {
                used |= Parts[cs.PartStart + p].On | Parts[cs.PartStart + p].Off;
            }

            ref SelectorPart last = ref Parts[cs.PartStart + cs.PartCount - 1];
            if (last.Name != 0)
            {
                Bucket(names, last.Name).Add(s);
            }
            else if (last.ClassCount > 0)
            {
                Bucket(classes, PartClasses[last.ClassStart]).Add(s);
            }
            else if (last.Type != 0)
            {
                Bucket(types, last.Type).Add(s);
            }
            else
            {
                universal.Add(s);
            }
        }

        PseudoUsed = used;
        Index = new int[SelectorTotal];
        int at = 0;
        Flatten(classes, ByClass, ref at);
        Flatten(types, ByType, ref at);
        Flatten(names, ByName, ref at);
        universal.CopyTo(Index, at);
        Universal = new IndexRange(at, universal.Count);
    }

    private static List<int> Bucket(Dictionary<int, List<int>> d, int key)
    {
        if (!d.TryGetValue(key, out List<int>? list))
        {
            list = new List<int>();
            d.Add(key, list);
        }

        return list;
    }

    private void Flatten(Dictionary<int, List<int>> from, Dictionary<int, IndexRange> to, ref int at)
    {
        foreach (KeyValuePair<int, List<int>> kv in from)
        {
            kv.Value.CopyTo(Index, at);
            to.Add(kv.Key, new IndexRange(at, kv.Value.Count));
            at += kv.Value.Count;
        }
    }
}
