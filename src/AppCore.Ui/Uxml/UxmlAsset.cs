using System;
using System.Collections.Generic;

namespace NexusStudio.AppCore.Ui;

/// <summary>One element of a compiled UXML document, in pre-order.</summary>
internal struct UxmlNode
{
    /// <summary>Full type name (namespace.Local), interned.</summary>
    public int Type;
    /// <summary>Local type name (what type selectors see), interned.</summary>
    public int Local;
    /// <summary>Index of the parent node, -1 at the top level.</summary>
    public int Parent;
    /// <summary>One past the last node of this subtree: the next sibling.</summary>
    public int End;
    public int Name;
    public int ClassStart, ClassCount;
    public int AttrStart, AttrCount;
    public int SheetStart, SheetCount;
    /// <summary>For an Instance: index into the templates, otherwise -1.</summary>
    public int Template;
    /// <summary>Index of the compiled inline style, or -1.</summary>
    public int Inline;
    public int Line;
}

internal struct UxmlAttr
{
    public int Key;
    public string Value;
}

internal struct UxmlTemplateRef
{
    public string Name;
    public string Path;
}

/// <summary>
/// A compiled UXML document: flat node table in pre-order, attribute and class pools, referenced style
/// sheets and templates (as project paths). Built by <see cref="UxmlCompiler"/>, instantiated by <see cref="Uxml"/>.
/// </summary>
public sealed class UxmlAsset
{
    public string Path { get; }
    public IReadOnlyList<UssDiagnostic> Diagnostics => diagnostics;
    public int NodeCount => NodeTotal;
    public bool HasErrors => diagnostics.Exists(d => d.Severity == DiagnosticSeverity.Error);

    internal readonly List<UssDiagnostic> diagnostics = new();
    internal UxmlNode[] Nodes = new UxmlNode[16];
    internal int NodeTotal;
    internal int[] Classes = new int[16];
    internal int ClassTotal;
    internal UxmlAttr[] Attrs = new UxmlAttr[16];
    internal int AttrTotal;
    internal string[] Sheets = new string[4];
    internal int SheetTotal;
    /// <summary>Sheets listed directly under &lt;UXML&gt;: attached to the element the document is cloned into.</summary>
    internal int RootSheetStart, RootSheetCount;
    internal readonly List<UxmlTemplateRef> Templates = new();
    internal readonly List<UiStyleSheet> Inline = new();

    internal UxmlAsset(string path)
    {
        Path = path;
    }

    /// <summary>
    /// Named elements of the document in order, each with the line it is on and, for a template instance, the
    /// template's project path (its own named elements are inside it). For code generators and checks.
    /// </summary>
    public IEnumerable<(string Name, int Line, string? Template)> NamedElements()
    {
        for (int n = 0; n < NodeTotal; n++)
        {
            UxmlNode node = Nodes[n];
            string? template = node.Template >= 0 ? Templates[node.Template].Path : null;
            if (node.Name != 0)
            {
                yield return (UiNames.Get(node.Name), node.Line, template);
            }
            else if (template != null)
            {
                yield return ("", node.Line, template);
            }
        }
    }

    /// <summary>Names of the elements that have the class or are of the type (full name): for code generators.</summary>
    public IEnumerable<string> NamesWith(string className, string fullType)
    {
        int cls = UiNames.Intern(className), type = UiNames.Intern(fullType);
        for (int n = 0; n < NodeTotal; n++)
        {
            UxmlNode node = Nodes[n];
            if (node.Name == 0)
            {
                continue;
            }

            bool match = node.Type == type;
            for (int c = 0; c < node.ClassCount && !match; c++)
            {
                match = Classes[node.ClassStart + c] == cls;
            }

            if (match)
            {
                yield return UiNames.Get(node.Name);
            }
        }
    }

    /// <summary>Files the document's inline styles point to with url(...) (see <see cref="UiStyleSheet.Urls"/>).</summary>
    public IEnumerable<string> InlineUrls()
    {
        foreach (UiStyleSheet s in Inline)
        {
            foreach (string url in s.Urls())
            {
                yield return url;
            }
        }
    }

    /// <summary>Style sheets and templates this document needs.</summary>
    public IEnumerable<string> Dependencies()
    {
        for (int i = 0; i < SheetTotal; i++)
        {
            yield return Sheets[i];
        }

        foreach (UxmlTemplateRef t in Templates)
        {
            yield return t.Path;
        }
    }

    internal int AddNode(in UxmlNode n)
    {
        if (NodeTotal == Nodes.Length)
        {
            Array.Resize(ref Nodes, Nodes.Length * 2);
        }

        Nodes[NodeTotal] = n;
        return NodeTotal++;
    }

    internal void AddClass(int name)
    {
        if (ClassTotal == Classes.Length)
        {
            Array.Resize(ref Classes, Classes.Length * 2);
        }

        Classes[ClassTotal++] = name;
    }

    internal void AddAttr(int key, string value)
    {
        if (AttrTotal == Attrs.Length)
        {
            Array.Resize(ref Attrs, Attrs.Length * 2);
        }

        Attrs[AttrTotal++] = new UxmlAttr { Key = key, Value = value };
    }

    internal void AddSheet(string path)
    {
        if (SheetTotal == Sheets.Length)
        {
            Array.Resize(ref Sheets, Sheets.Length * 2);
        }

        Sheets[SheetTotal++] = path;
    }
}

/// <summary>What a factory sees of a UXML element: its type and attributes.</summary>
public readonly ref struct UxmlElementInfo
{
    private readonly UxmlAsset asset;
    private readonly int node;

    internal UxmlElementInfo(UxmlAsset asset, int node)
    {
        this.asset = asset;
        this.node = node;
    }

    /// <summary>Local type name id (Button, Label...).</summary>
    public int TypeName => asset.Nodes[node].Local;

    public int FullTypeName => asset.Nodes[node].Type;

    public string? Get(int key)
    {
        ref UxmlNode n = ref asset.Nodes[node];
        for (int a = n.AttrStart; a < n.AttrStart + n.AttrCount; a++)
        {
            if (asset.Attrs[a].Key == key)
            {
                return asset.Attrs[a].Value;
            }
        }

        return null;
    }

    public string? Get(string key) => Get(UiNames.Find(key));

    public bool GetBool(string key, bool fallback = false)
    {
        string? v = Get(key);
        return v == null ? fallback : string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
    }

    public int GetInt(string key, int fallback = 0) =>
        int.TryParse(Get(key), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : fallback;

    public float GetFloat(string key, float fallback = 0) =>
        float.TryParse(Get(key), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : fallback;
}
