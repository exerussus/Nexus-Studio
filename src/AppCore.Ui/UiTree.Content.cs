using System;

namespace NexusStudio.AppCore.Ui;

public enum PickingMode : byte
{
    /// <summary>The element receives pointer events.</summary>
    Position = 0,
    /// <summary>Pointer events pass through to what is below.</summary>
    Ignore = 1,
}

public sealed partial class UiTree
{
    /// <summary>Text of text elements (Label, Button...), null for others.</summary>
    public string?[] Text = Array.Empty<string?>();
    public PickingMode[] Picking = Array.Empty<PickingMode>();

    /// <summary>
    /// Something visible changed since the host last drew (layout, a computed style, text). Set by the tree and
    /// the style system, cleared by whoever draws: when it stays false a new frame would look the same.
    /// </summary>
    public bool Changed = true;

    /// <summary>Fonts for measuring and drawing text; text elements measure as empty without them.</summary>
    public UiFontSet? Fonts;

    public void SetText(int i, string? text)
    {
        if (string.Equals(Text[i], text, StringComparison.Ordinal))
        {
            return;
        }

        Text[i] = text;
        VisualDirty[i] = true;
        Changed = true;
        if (HasMeasure[i])
        {
            MarkDirty(i);
        }
    }

    /// <summary>First element named <paramref name="name"/> in the subtree (depth first, the root included), or -1.</summary>
    public int FindByName(int root, int name)
    {
        if (name == UiNames.None)
        {
            return -1;
        }

        if (ElementName[root] == name)
        {
            return root;
        }

        for (int c = FirstChild[root]; c >= 0; c = NextSibling[c])
        {
            int found = FindByName(c, name);
            if (found >= 0)
            {
                return found;
            }
        }

        return -1;
    }

    public int FindByName(int root, string name) => FindByName(root, UiNames.Find(name));

    private void InitContent(int i)
    {
        Text[i] = null;
        Picking[i] = PickingMode.Position;
    }

    private void ResizeContent(int capacity)
    {
        Array.Resize(ref Text, capacity);
        Array.Resize(ref Picking, capacity);
    }
}
