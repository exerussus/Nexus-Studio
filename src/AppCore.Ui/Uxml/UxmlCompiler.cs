using System;
using System.Collections.Generic;

namespace NexusStudio.AppCore.Ui;

/// <summary>Project paths of UI assets, as UI Toolkit writes them in src attributes.</summary>
public static class UiPaths
{
    public const string DefaultTheme = "unity-theme://default";

    /// <summary>
    /// Resolves a reference from <paramref name="from"/> (a project path like Assets/App/Login.uxml):
    /// project://database/Assets/..., /Assets/..., or a path relative to the referencing file.
    /// Query and fragment are dropped. The result has no leading slash and uses '/'.
    /// </summary>
    public static string Resolve(string from, string src)
    {
        string s = src.Trim();
        if (s.StartsWith("unity-theme://", StringComparison.Ordinal))
        {
            return s;
        }

        bool absolute = false;
        const string project = "project://database/";
        if (s.StartsWith(project, StringComparison.Ordinal))
        {
            s = s.Substring(project.Length);
            absolute = true;
        }

        int cut = s.IndexOfAny(new[] { '?', '#' });
        if (cut >= 0)
        {
            s = s.Substring(0, cut);
        }

        s = Uri.UnescapeDataString(s).Replace('\\', '/');
        if (s.StartsWith('/'))
        {
            absolute = true;
            s = s.TrimStart('/');
        }

        if (!absolute)
        {
            string f = from.Replace('\\', '/');
            int slash = f.LastIndexOf('/');
            s = (slash >= 0 ? f.Substring(0, slash + 1) : "") + s;
        }

        return Normalize(s);
    }

    public static string Normalize(string path)
    {
        var parts = new List<string>();
        foreach (string p in path.Replace('\\', '/').Split('/'))
        {
            if (p.Length == 0 || p == ".")
            {
                continue;
            }

            if (p == ".." && parts.Count > 0)
            {
                parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(p);
        }

        return string.Join('/', parts);
    }
}

/// <summary>UXML text to <see cref="UxmlAsset"/>. Errors become diagnostics; the document compiles as far as it can.</summary>
public static class UxmlCompiler
{
    private const string UiNamespace = "UnityEngine.UIElements";

    public static UxmlAsset Compile(string text, string path = "")
    {
        var asset = new UxmlAsset(path);
        XmlLite.Element? root = XmlLite.Parse(text, (line, col, msg) => asset.diagnostics.Add(new UssDiagnostic(line, col, DiagnosticSeverity.Error, msg)));
        if (root == null)
        {
            return asset;
        }

        if (!IsUi(root, "UXML"))
        {
            Error(asset, root, "the root element must be <UXML>");
            return asset;
        }

        // Templates first: an Instance may come before its Template in the file.
        CollectTemplates(asset, root, path);

        asset.RootSheetStart = asset.SheetTotal;
        foreach (XmlLite.Element child in root.Children)
        {
            if (IsUi(child, "Style"))
            {
                AddStyle(asset, child, path);
            }
        }

        asset.RootSheetCount = asset.SheetTotal - asset.RootSheetStart;
        foreach (XmlLite.Element child in root.Children)
        {
            CompileElement(asset, child, -1, path);
        }

        return asset;
    }

    private static bool IsUi(XmlLite.Element e, string local) =>
        e.Local == local && (e.Namespace.Length == 0 || e.Namespace == UiNamespace);

    private static void Error(UxmlAsset a, XmlLite.Element e, string message, DiagnosticSeverity severity = DiagnosticSeverity.Error) =>
        a.diagnostics.Add(new UssDiagnostic(e.Line, e.Column, severity, message));

    private static void CollectTemplates(UxmlAsset asset, XmlLite.Element e, string path)
    {
        foreach (XmlLite.Element child in e.Children)
        {
            if (IsUi(child, "Template"))
            {
                string? name = child.Get("name");
                string? src = child.Get("src") ?? child.Get("path");
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(src))
                {
                    Error(asset, child, "<Template> needs name and src");
                    continue;
                }

                if (asset.Templates.Exists(t => t.Name == name))
                {
                    Error(asset, child, "template '" + name + "' is declared twice");
                    continue;
                }

                asset.Templates.Add(new UxmlTemplateRef { Name = name, Path = UiPaths.Resolve(path, src) });
            }
            else
            {
                CollectTemplates(asset, child, path);
            }
        }
    }

    private static void AddStyle(UxmlAsset asset, XmlLite.Element style, string path)
    {
        string? src = style.Get("src") ?? style.Get("path");
        if (string.IsNullOrEmpty(src))
        {
            Error(asset, style, "<Style> needs src");
            return;
        }

        asset.AddSheet(UiPaths.Resolve(path, src));
    }

    private static void CompileElement(UxmlAsset asset, XmlLite.Element e, int parent, string path)
    {
        if (IsUi(e, "Style") || IsUi(e, "Template"))
        {
            return; // handled by the parent / the template pass
        }

        if (IsUi(e, "AttributeOverrides"))
        {
            Error(asset, e, "<AttributeOverrides> is not supported yet; ignored", DiagnosticSeverity.Warning);
            return;
        }

        bool instance = IsUi(e, "Instance");
        var node = new UxmlNode
        {
            Parent = parent,
            Template = -1,
            Inline = -1,
            Line = e.Line,
            ClassStart = asset.ClassTotal,
            AttrStart = asset.AttrTotal,
        };

        if (instance)
        {
            node.Local = UiNames.Intern("TemplateContainer");
            node.Type = UiNames.Intern(UiNamespace + ".TemplateContainer");
            string? template = e.Get("template");
            node.Template = template == null ? -1 : asset.Templates.FindIndex(t => t.Name == template);
            if (node.Template < 0)
            {
                Error(asset, e, "<Instance> refers to an unknown template '" + template + "'");
            }
        }
        else
        {
            node.Local = UiNames.Intern(e.Local);
            node.Type = UiNames.Intern(e.Namespace.Length == 0 ? e.Local : e.Namespace + "." + e.Local);
        }

        foreach (XmlLite.Attr a in e.Attrs)
        {
            switch (a.Name)
            {
                case "name":
                    node.Name = UiNames.Intern(a.Value);
                    break;
                case "class":
                    foreach (string c in a.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    {
                        asset.AddClass(UiNames.Intern(c));
                    }

                    break;
                case "style":
                {
                    UiStyleSheet inline = UssParser.ParseInline(a.Value, path);
                    foreach (UssDiagnostic d in inline.Diagnostics)
                    {
                        asset.diagnostics.Add(new UssDiagnostic(a.Line, a.Column, d.Severity, "style: " + d.Message));
                    }

                    node.Inline = asset.Inline.Count;
                    asset.Inline.Add(inline);
                    break;
                }

                case "template" when instance:
                    break;
                default:
                    asset.AddAttr(UiNames.Intern(a.Name), a.Value);
                    break;
            }
        }

        node.ClassCount = asset.ClassTotal - node.ClassStart;
        node.AttrCount = asset.AttrTotal - node.AttrStart;
        node.SheetStart = asset.SheetTotal;
        foreach (XmlLite.Element child in e.Children)
        {
            if (IsUi(child, "Style"))
            {
                AddStyle(asset, child, path);
            }
        }

        node.SheetCount = asset.SheetTotal - node.SheetStart;
        int index = asset.AddNode(node);
        foreach (XmlLite.Element child in e.Children)
        {
            CompileElement(asset, child, index, path);
        }

        asset.Nodes[index].End = asset.NodeTotal;
    }
}
