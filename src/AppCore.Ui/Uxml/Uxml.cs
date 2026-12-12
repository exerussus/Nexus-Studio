using System;
using System.Collections.Generic;

namespace NexusStudio.AppCore.Ui;

/// <summary>
/// Creates the element for one UXML node. <paramref name="element"/> is added to the parent by the caller;
/// <paramref name="content"/> receives the node's children (the element itself or an inner container).
/// Name, classes, inline style, picking mode and style sheets are applied by the caller afterwards.
/// </summary>
public delegate void UiElementFactory(UiTree tree, in UxmlElementInfo info, out int element, out int content);

/// <summary>Element types known to UXML: built-in ones and those a project registers (by full type name).</summary>
public sealed class UiElementRegistry
{
    private const string UiNamespace = "UnityEngine.UIElements.";
    private readonly Dictionary<int, UiElementFactory> byType = new();

    public static UiElementRegistry CreateDefault()
    {
        var r = new UiElementRegistry();
        r.Register("VisualElement", Plain());
        r.Register("TemplateContainer", Plain());
        r.Register("TextElement", TextElement("unity-text-element"));
        r.Register("Label", TextElement("unity-text-element", "unity-label"));
        r.Register("Button", UiControls.ButtonFactory());
        r.Register("Image", Plain("unity-image"));
        r.Register("TextField", UiControls.TextFieldFactory(UiTextKind.Text));
        r.Register("IntegerField", UiControls.TextFieldFactory(UiTextKind.Integer));
        r.Register("LongField", UiControls.TextFieldFactory(UiTextKind.Integer));
        r.Register("FloatField", UiControls.TextFieldFactory(UiTextKind.Float));
        r.Register("DoubleField", UiControls.TextFieldFactory(UiTextKind.Float));
        r.Register("Toggle", UiControls.ToggleFactory());
        r.Register("Slider", UiControls.SliderFactory(false));
        r.Register("SliderInt", UiControls.SliderFactory(true));
        r.Register("ScrollView", UiControls.ScrollViewFactory());
        r.Register("ListView", UiControls.ListViewFactory());
        // Screen layers: full-size containers; the safe one keeps its content out of the notch and system bars.
        r.Register("NexusStudio.AppCore.Ui.FullLayer", Layer(false));
        r.Register("NexusStudio.AppCore.Ui.SafeLayer", Layer(true));
        return r;
    }

    /// <summary>
    /// Registers a type by its full name (Namespace.Type, as xmlns + local name in UXML).
    /// Built-in UI Toolkit types are also found by their local name.
    /// </summary>
    public void Register(string fullName, UiElementFactory factory)
    {
        if (!fullName.Contains('.'))
        {
            byType[UiNames.Intern(fullName)] = factory;
            byType[UiNames.Intern(UiNamespace + fullName)] = factory;
            return;
        }

        byType[UiNames.Intern(fullName)] = factory;
        if (fullName.StartsWith(UiNamespace, StringComparison.Ordinal))
        {
            byType[UiNames.Intern(fullName.Substring(UiNamespace.Length))] = factory;
        }
    }

    public bool TryGet(int fullType, out UiElementFactory factory) => byType.TryGetValue(fullType, out factory!);

    /// <summary>A plain element with the given classes.</summary>
    public static UiElementFactory Plain(params string[] classes)
    {
        int[] ids = Array.ConvertAll(classes, UiNames.Intern);
        return (UiTree t, in UxmlElementInfo info, out int element, out int content) =>
        {
            element = content = t.Create();
            foreach (int c in ids)
            {
                t.AddClass(element, c);
            }
        };
    }

    /// <summary>
    /// A stand-in for a custom control of another code base: a plain element with classes, picking ignored, and, with a
    /// label class, an empty label child (where the real control draws its text). Lets its screens be laid out as they are.
    /// </summary>
    public static UiElementFactory StandIn(string[] classes, string? labelClass = null)
    {
        int[] ids = Array.ConvertAll(classes, UiNames.Intern);
        int child = string.IsNullOrEmpty(labelClass) ? 0 : UiNames.Intern(labelClass);
        int label = UiNames.Intern("Label"), textElement = UiNames.Intern("unity-text-element"), labelCls = UiNames.Intern("unity-label");
        return (UiTree t, in UxmlElementInfo info, out int element, out int content) =>
        {
            element = content = t.Create();
            foreach (int c in ids)
            {
                t.AddClass(element, c);
            }

            t.Picking[element] = PickingMode.Ignore;
            if (child != 0)
            {
                int l = t.Create();
                t.TypeName[l] = label;
                t.AddClass(l, labelCls);
                t.AddClass(l, textElement);
                t.AddClass(l, child);
                t.Text[l] = string.Empty;
                t.HasMeasure[l] = true;
                t.Measure ??= UiText.Measure;
                t.Picking[l] = PickingMode.Ignore;
                t.AppendChild(element, l);
            }
        };
    }

    /// <summary>Registers a stand-in from "Full.Type.Name=class1,class2[/labelClass]" (see <see cref="StandIn"/>).</summary>
    public void RegisterStandIn(string spec)
    {
        int eq = spec.IndexOf('=');
        string type = eq < 0 ? spec : spec.Substring(0, eq);
        string[] parts = (eq < 0 ? "" : spec.Substring(eq + 1)).Split('/');
        Register(type, StandIn(parts[0].Split(',', StringSplitOptions.RemoveEmptyEntries), parts.Length > 1 ? parts[1] : null));
    }

    /// <summary>A full-size layer (absolute, all insets 0, picking ignored); a safe one is padded by the safe area.</summary>
    public static UiElementFactory Layer(bool safe)
    {
        int cls = UiNames.Intern(safe ? "nexus-safe-layer" : "nexus-full-layer");
        int layer = UiNames.Intern("nexus-layer");
        return (UiTree t, in UxmlElementInfo info, out int element, out int content) =>
        {
            element = content = t.Create();
            t.AddClass(element, layer);
            t.AddClass(element, cls);
            t.Picking[element] = PickingMode.Ignore;
            t.UseSafeArea[element] = safe;
        };
    }

    /// <summary>A text element: the text attribute becomes its text.</summary>
    public static UiElementFactory TextElement(params string[] classes)
    {
        int[] ids = Array.ConvertAll(classes, UiNames.Intern);
        int text = UiNames.Intern("text");
        return (UiTree t, in UxmlElementInfo info, out int element, out int content) =>
        {
            element = content = t.Create();
            foreach (int c in ids)
            {
                t.AddClass(element, c);
            }

            t.Text[element] = info.Get(text) ?? string.Empty;
            t.HasMeasure[element] = true;
            t.Measure ??= UiText.Measure;
        };
    }
}

/// <summary>Instantiates compiled UXML into a tree, as UI Toolkit's CloneTree does.</summary>
public static class Uxml
{
    private static readonly int PickingModeKey = UiNames.Intern("picking-mode");

    /// <summary>
    /// Clones the document under <paramref name="target"/>: top-level elements become its children and the
    /// document's top-level style sheets are attached to it. Problems (missing assets, unknown element types)
    /// go to <paramref name="warnings"/>; the rest of the document is still built.
    /// </summary>
    public static void CloneTree(UiTree tree, int target, UxmlAsset asset, UiAssets assets, UiElementRegistry registry, List<string>? warnings = null)
    {
        var ctx = new Context(tree, assets, registry, warnings);
        ctx.Clone(target, asset, 0);
    }

    private sealed class Context
    {
        private readonly UiTree t;
        private readonly UiAssets assets;
        private readonly UiElementRegistry registry;
        private readonly List<string>? warnings;
        private readonly HashSet<int> reportedTypes = new();
        private readonly UiElementFactory fallback = UiElementRegistry.Plain();

        public Context(UiTree t, UiAssets assets, UiElementRegistry registry, List<string>? warnings)
        {
            this.t = t;
            this.assets = assets;
            this.registry = registry;
            this.warnings = warnings;
        }

        private void Warn(string message) => warnings?.Add(message);

        public void Clone(int target, UxmlAsset asset, int depth)
        {
            if (depth > 32)
            {
                Warn(asset.Path + ": templates nest too deep (a template includes itself?)");
                return;
            }

            AttachSheets(target, asset, asset.RootSheetStart, asset.RootSheetCount);
            for (int n = 0; n < asset.NodeTotal; n = asset.Nodes[n].End)
            {
                Build(target, asset, n, depth);
            }
        }

        private void AttachSheets(int element, UxmlAsset asset, int start, int count)
        {
            for (int k = start; k < start + count; k++)
            {
                UiStyleSheet? sheet = assets.LoadSheet(asset.Sheets[k]);
                if (sheet == null)
                {
                    Warn(asset.Path + ": style sheet not found: " + asset.Sheets[k]);
                    continue;
                }

                t.AddStyleSheet(element, sheet);
            }
        }

        private void Build(int parent, UxmlAsset asset, int n, int depth)
        {
            ref UxmlNode node = ref asset.Nodes[n];
            if (!registry.TryGet(node.Type, out UiElementFactory? factory))
            {
                factory = fallback;
                if (reportedTypes.Add(node.Type))
                {
                    Warn(asset.Path + ":" + node.Line + ": unknown element type " + UiNames.Get(node.Type) + "; created as a plain element");
                }
            }

            factory(t, new UxmlElementInfo(asset, n), out int element, out int content);
            t.TypeName[element] = node.Local;
            if (node.Name != 0)
            {
                t.ElementName[element] = node.Name;
            }

            for (int c = node.ClassStart; c < node.ClassStart + node.ClassCount; c++)
            {
                t.AddClass(element, asset.Classes[c]);
            }

            if (node.Inline >= 0)
            {
                t.SetInlineStyle(element, asset.Inline[node.Inline]);
            }

            string? picking = new UxmlElementInfo(asset, n).Get(PickingModeKey);
            if (picking != null)
            {
                t.Picking[element] = string.Equals(picking, "Ignore", StringComparison.OrdinalIgnoreCase) ? PickingMode.Ignore : PickingMode.Position;
            }

            AttachSheets(element, asset, node.SheetStart, node.SheetCount);
            t.AppendChild(parent, element);

            if (node.Template >= 0)
            {
                UxmlTemplateRef tr = asset.Templates[node.Template];
                UxmlAsset? template = assets.LoadUxml(tr.Path);
                if (template == null)
                {
                    Warn(asset.Path + ": template not found: " + tr.Path);
                }
                else
                {
                    Clone(content, template, depth + 1);
                }
            }

            for (int c = n + 1; c < node.End; c = asset.Nodes[c].End)
            {
                Build(content, asset, c, depth);
            }
        }
    }
}
