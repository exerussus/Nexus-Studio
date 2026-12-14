using System;

namespace NexusStudio.AppCore.Ui;

/// <summary>
/// Building and finding elements from code, as UI Toolkit code does with <c>new Label()</c>, <c>Add</c>, <c>Q</c> and
/// <c>AddToClassList</c>: each made element gets the type name and classes its UXML twin gets, so the same styles apply.
/// Cold path (building screens); finding walks the subtree depth first, the root included.
/// </summary>
public static class UiBuild
{
    private static readonly int VisualElementType = UiNames.Intern("VisualElement");
    private static readonly int LabelType = UiNames.Intern("Label");
    private static readonly int ButtonType = UiNames.Intern("Button");
    private static readonly int ScrollViewType = UiNames.Intern("ScrollView");
    private static readonly int TextFieldType = UiNames.Intern("TextField");
    private static readonly int ToggleType = UiNames.Intern("Toggle");
    private static readonly int TextElementClass = UiNames.Intern("unity-text-element");
    private static readonly int LabelClass = UiNames.Intern("unity-label");

    /// <summary>A VisualElement with the classes (space separated), appended to <paramref name="parent"/> (-1 = none).</summary>
    public static int Box(UiTree t, int parent, string? classes = null)
    {
        int e = t.Create();
        t.TypeName[e] = VisualElementType;
        return Finish(t, parent, e, classes);
    }

    /// <summary>A Label.</summary>
    public static int Label(UiTree t, int parent, string? text, string? classes = null)
    {
        int e = t.Create();
        t.TypeName[e] = LabelType;
        t.AddClass(e, TextElementClass);
        t.AddClass(e, LabelClass);
        t.Text[e] = text ?? string.Empty;
        t.HasMeasure[e] = true;
        t.Measure ??= UiText.Measure;
        return Finish(t, parent, e, classes);
    }

    /// <summary>A Button; its clicks come as <see cref="UiClick"/> events.</summary>
    public static int Button(UiTree t, int parent, string? text, string? classes = null)
    {
        int e = UiControls.CreateButton(t, text ?? string.Empty);
        t.TypeName[e] = ButtonType;
        return Finish(t, parent, e, classes);
    }

    /// <summary>A ScrollView; children go into <paramref name="content"/>.</summary>
    public static int ScrollView(UiTree t, int parent, UiScrollMode mode, out int content, string? classes = null)
    {
        int e = UiControls.CreateScrollView(t, mode, out content);
        t.TypeName[e] = ScrollViewType;
        return Finish(t, parent, e, classes);
    }

    public static int TextField(UiTree t, int parent, string? label, string? value, string? classes = null)
    {
        int e = UiControls.CreateTextField(t, label, value);
        t.TypeName[e] = TextFieldType;
        return Finish(t, parent, e, classes);
    }

    public static int Toggle(UiTree t, int parent, string? label, bool value, string? classes = null)
    {
        int e = UiControls.CreateToggle(t, label, null, value);
        t.TypeName[e] = ToggleType;
        return Finish(t, parent, e, classes);
    }

    /// <summary>Adds classes given as one string, separated by spaces.</summary>
    public static void AddClasses(UiTree t, int e, string? classes)
    {
        if (string.IsNullOrEmpty(classes))
        {
            return;
        }

        foreach (string c in classes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            t.AddClass(e, c);
        }
    }

    /// <summary>Shown or display: none, as setting style.display does (<see cref="UiTree.SetShown"/>).</summary>
    public static void Show(UiTree t, int e, bool show) => t.SetShown(e, show);

    /// <summary>Destroys every child (<c>Clear()</c>); for a ScrollView, what is in its content.</summary>
    public static void Clear(UiTree t, int e)
    {
        int c = ContentOf(t, e);
        while (t.FirstChild[c] >= 0)
        {
            t.Destroy(t.FirstChild[c]);
        }
    }

    /// <summary>Where children of the element go: the content of a ScrollView, the element itself otherwise.</summary>
    public static int ContentOf(UiTree t, int e) => t.Control[e] == UiControl.ScrollView ? t.ScrollViews[t.ControlSlot[e]].Content : e;

    /// <summary>Appends <paramref name="child"/> where the parent keeps its children (<see cref="ContentOf"/>).</summary>
    public static void Add(UiTree t, int parent, int child) => t.AppendChild(ContentOf(t, parent), child);

    /// <summary>First element with the class in the subtree, or -1 (<c>Q(className: …)</c>).</summary>
    public static int Find(UiTree t, int root, string className) => Find(t, root, UiNames.Find(className));

    public static int Find(UiTree t, int root, int className)
    {
        if (className == UiNames.None || root < 0)
        {
            return -1;
        }

        if (t.HasClass(root, className))
        {
            return root;
        }

        for (int c = t.FirstChild[root]; c >= 0; c = t.NextSibling[c])
        {
            int found = Find(t, c, className);
            if (found >= 0)
            {
                return found;
            }
        }

        return -1;
    }

    /// <summary>First element of the type (local name: "Label", or a full name) in the subtree, or -1 (<c>Q&lt;T&gt;()</c>).</summary>
    public static int FindType(UiTree t, int root, string type)
    {
        int name = UiNames.Find(type);
        int local = UiNames.Find(type.Substring(type.LastIndexOf('.') + 1));
        return FindType(t, root, name, local);
    }

    private static int FindType(UiTree t, int root, int name, int local)
    {
        if (root < 0)
        {
            return -1;
        }

        int own = t.TypeName[root];
        if (own != UiNames.None && (own == name || own == local))
        {
            return root;
        }

        for (int c = t.FirstChild[root]; c >= 0; c = t.NextSibling[c])
        {
            int found = FindType(t, c, name, local);
            if (found >= 0)
            {
                return found;
            }
        }

        return -1;
    }

    /// <summary>Every element with the class in the subtree, in document order, added to <paramref name="into"/>.</summary>
    public static void FindAll(UiTree t, int root, string className, System.Collections.Generic.List<int> into)
    {
        int name = UiNames.Find(className);
        if (name != UiNames.None && root >= 0)
        {
            FindAll(t, root, name, into);
        }
    }

    private static void FindAll(UiTree t, int root, int name, System.Collections.Generic.List<int> into)
    {
        if (t.HasClass(root, name))
        {
            into.Add(root);
        }

        for (int c = t.FirstChild[root]; c >= 0; c = t.NextSibling[c])
        {
            FindAll(t, c, name, into);
        }
    }

    private static int Finish(UiTree t, int parent, int e, string? classes)
    {
        AddClasses(t, e, classes);
        if (parent >= 0)
        {
            Add(t, parent, e);
        }

        return e;
    }
}
