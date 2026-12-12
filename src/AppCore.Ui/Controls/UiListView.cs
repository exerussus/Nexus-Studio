using System;

namespace NexusStudio.AppCore.Ui;

public enum UiAlternatingRows : byte
{
    None = 0,
    ContentOnly = 1,
    All = 2,
}

public enum UiSelectionType : byte
{
    None = 0,
    Single = 1,
}

/// <summary>A virtualized list: a pool of row elements recycled while it scrolls, bound to data by index.</summary>
public unsafe struct UiListState
{
    public int Root, Scroll, Content;
    public int Count;
    public float ItemHeight;
    public UiAlternatingRows Alternating;
    public UiSelectionType SelectionType;
    /// <summary>Selected index, -1 = none.</summary>
    public int Selected;
    /// <summary>Row elements and the index each one shows (-1 = none).</summary>
    public int[] Pool, Bound;
    public int PoolCount;
    /// <summary>Builds the content of a new row element once: (tree, list, row).</summary>
    public delegate* managed<UiTree, int, int, void> Make;
    /// <summary>Fills a row with the data of an index: (tree, list, row, index).</summary>
    public delegate* managed<UiTree, int, int, int, void> Bind;
    /// <summary>Bind calls since creation (rows recycled).</summary>
    public long Binds;
    public bool Dirty;
}

public sealed partial class UiTree
{
    public UiListState[] Lists = new UiListState[2];
    public int ListCount;
}

public static partial class UiControls
{
    private static readonly int ItemClass = UiNames.Intern("unity-collection-view__item");
    private static readonly int ListItemClass = UiNames.Intern("unity-list-view__item");
    private static readonly int AltClass = UiNames.Intern("unity-collection-view__item--alternative-background");
    private static readonly int SelectedClass = UiNames.Intern("unity-collection-view__item--selected");

    /// <summary>
    /// A ListView: a scroll view whose content is as tall as all the rows, holding only the rows that can be seen
    /// (plus two). Rows are positioned by offset and rebound as they scroll out and back in: 10 000 rows cost
    /// a dozen elements, and scrolling costs no layout. Rows have a fixed height.
    /// </summary>
    public static int CreateListView(UiTree t, float itemHeight)
    {
        int root = t.Create();
        t.AddClass(root, "unity-collection-view");
        t.AddClass(root, "unity-list-view");
        t.Control[root] = UiControl.ListView;
        t.ControlOwner[root] = root;
        int scroll = CreateScrollView(t, UiScrollMode.Vertical, out int content);
        t.AddClass(scroll, "unity-collection-view__scroll-view");
        t.AppendChild(root, scroll);
        int slot = t.AddSlot(ref t.Lists, ref t.ListCount);
        t.Lists[slot] = new UiListState
        {
            Root = root, Scroll = scroll, Content = content, ItemHeight = Math.Max(1, itemHeight), Selected = -1,
            SelectionType = UiSelectionType.Single, Pool = new int[8], Bound = new int[8],
        };
        t.ControlSlot[root] = slot;
        t.SetFixedSize(content, float.NaN, 0);
        return root;
    }

    /// <summary>Connects the list to data: how many rows, how a row is built and how it is filled.</summary>
    public static unsafe void SetListItems(UiTree t, int list, int count, delegate* managed<UiTree, int, int, void> make,
        delegate* managed<UiTree, int, int, int, void> bind)
    {
        ref UiListState s = ref t.Lists[t.ControlSlot[list]];
        s.Make = make;
        s.Bind = bind;
        SetListCount(t, list, count);
    }

    /// <summary>The number of rows changed: visible rows are bound again.</summary>
    public static void SetListCount(UiTree t, int list, int count)
    {
        ref UiListState s = ref t.Lists[t.ControlSlot[list]];
        s.Count = Math.Max(0, count);
        if (s.Selected >= s.Count)
        {
            s.Selected = -1;
        }

        s.Dirty = true;
        t.SetFixedSize(s.Content, float.NaN, s.Count * s.ItemHeight);
        t.Changed = true;
    }

    /// <summary>The data changed: visible rows are bound again.</summary>
    public static void RefreshList(UiTree t, int list)
    {
        t.Lists[t.ControlSlot[list]].Dirty = true;
        t.Changed = true;
    }

    public static int GetSelectedIndex(UiTree t, int list) => t.Lists[t.ControlSlot[list]].Selected;

    public static void SetSelectedIndex(UiTree t, int list, int index, bool notify = true)
    {
        ref UiListState s = ref t.Lists[t.ControlSlot[list]];
        if (s.SelectionType == UiSelectionType.None)
        {
            index = -1;
        }

        index = index < 0 || index >= s.Count ? -1 : index;
        if (index == s.Selected)
        {
            return;
        }

        s.Selected = index;
        for (int k = 0; k < s.PoolCount; k++)
        {
            t.EnableClass(s.Pool[k], SelectedClass, s.Bound[k] >= 0 && s.Bound[k] == index);
        }

        if (notify)
        {
            Events<UiSelectionChanged>.Write(new UiSelectionChanged(t, list, index));
        }
    }

    /// <summary>Scrolls so that the row is at the top (as far as the content allows).</summary>
    public static void ScrollToIndex(UiTree t, int list, int index)
    {
        ref UiListState s = ref t.Lists[t.ControlSlot[list]];
        ScrollTo(t, s.Scroll, 0, Math.Clamp(index, 0, Math.Max(0, s.Count - 1)) * s.ItemHeight);
    }

    /// <summary>Index shown by a row element of the list, -1 = not a row.</summary>
    public static int IndexOfRow(UiTree t, int list, int row)
    {
        ref UiListState s = ref t.Lists[t.ControlSlot[list]];
        for (int k = 0; k < s.PoolCount; k++)
        {
            if (s.Pool[k] == row)
            {
                return s.Bound[k];
            }
        }

        return -1;
    }

    /// <summary>
    /// Recycles rows for the current scroll offset: grows the pool to the viewport (from the last layout), binds
    /// the rows that came into view. Call before styles are updated (new rows and their classes need styling).
    /// Rows are bound only when the first visible index changes.
    /// </summary>
    public static unsafe void UpdateLists(UiTree t)
    {
        for (int i = 0; i < t.ListCount; i++)
        {
            ref UiListState s = ref t.Lists[i];
            if (!t.Alive[s.Root])
            {
                continue;
            }

            ref UiScrollState sv = ref t.ScrollViews[t.ControlSlot[s.Scroll]];
            int need = Math.Min(s.Count, PoolNeed(t, s, sv));
            if (need > s.PoolCount)
            {
                GrowPool(t, ref s, need);
            }

            // the offset as it will be once clamped to the (maybe new) row count
            float y = Math.Clamp(sv.Y, 0, Math.Max(0, s.Count * s.ItemHeight - InnerH(t, sv.Viewport)));
            int first = s.Count == 0 ? 0 : Math.Clamp((int)MathF.Floor(y / s.ItemHeight), 0, Math.Max(0, s.Count - 1));
            int pool = s.PoolCount;
            for (int k = 0; k < pool; k++)
            {
                int index = first + k;
                int slot = index % pool;
                int row = s.Pool[slot];
                if (index >= s.Count)
                {
                    s.Bound[slot] = -1;
                    t.SetHidden(row, true);
                    continue;
                }

                if (s.Bound[slot] == index && !s.Dirty)
                {
                    continue;
                }

                s.Bound[slot] = index;
                t.SetHidden(row, false);
                t.SetOffset(row, 0, index * s.ItemHeight);
                t.EnableClass(row, AltClass, s.Alternating != UiAlternatingRows.None && (index & 1) == 1);
                t.EnableClass(row, SelectedClass, index == s.Selected);
                if (s.Bind != null)
                {
                    s.Bind(t, s.Root, row, index);
                }

                s.Binds++;
            }

            s.Dirty = false;
        }
    }

    private static int PoolNeed(UiTree t, in UiListState s, in UiScrollState sv)
    {
        float h = InnerH(t, sv.Viewport);
        return h <= 0 ? 0 : (int)MathF.Ceiling(h / s.ItemHeight) + 2;
    }

    private static unsafe void GrowPool(UiTree t, ref UiListState s, int need)
    {
        if (s.Pool.Length < need)
        {
            Array.Resize(ref s.Pool, Math.Max(need, s.Pool.Length * 2));
            Array.Resize(ref s.Bound, s.Pool.Length);
        }

        for (int k = s.PoolCount; k < need; k++)
        {
            int row = t.Create();
            t.TypeName[row] = UiNames.Intern("VisualElement");
            t.AddClass(row, ItemClass);
            t.AddClass(row, ListItemClass);
            t.Interact[row] |= UiInteract.Clickable;
            t.ControlOwner[row] = s.Root;
            t.SetFixedSize(row, float.NaN, s.ItemHeight);
            t.AppendChild(s.Content, row);
            if (s.Make != null)
            {
                s.Make(t, s.Root, row);
            }

            s.Pool[k] = row;
            s.Bound[k] = -1;
        }

        // the ring of rows changes size: every row is placed again
        s.PoolCount = need;
        for (int k = 0; k < need; k++)
        {
            s.Bound[k] = -1;
        }
    }

    /// <summary>True when a list's pool no longer covers its viewport (after layout): run lists, styles and layout again.</summary>
    internal static bool ListsNeedRows(UiTree t)
    {
        for (int i = 0; i < t.ListCount; i++)
        {
            ref UiListState s = ref t.Lists[i];
            if (t.Alive[s.Root] && Math.Min(s.Count, PoolNeed(t, s, t.ScrollViews[t.ControlSlot[s.Scroll]])) > s.PoolCount)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A tap on a row: selects it and reports it.</summary>
    internal static void ClickRow(UiTree t, int list, int row)
    {
        int index = IndexOfRow(t, list, row);
        if (index < 0)
        {
            return;
        }

        SetSelectedIndex(t, list, index);
        Events<UiItemClicked>.Write(new UiItemClicked(t, list, index));
    }

    private static readonly int ItemHeightKey = UiNames.Intern("fixed-item-height");
    private static readonly int AlternatingKey = UiNames.Intern("show-alternating-row-backgrounds");
    private static readonly int SelectionKey = UiNames.Intern("selection-type");

    internal static UiElementFactory ListViewFactory() => (UiTree t, in UxmlElementInfo info, out int element, out int content) =>
    {
        element = content = CreateListView(t, Float(info.Get(ItemHeightKey), 22));
        ref UiListState s = ref t.Lists[t.ControlSlot[element]];
        s.Alternating = info.Get(AlternatingKey) switch { "ContentOnly" => UiAlternatingRows.ContentOnly, "All" => UiAlternatingRows.All, _ => UiAlternatingRows.None };
        s.SelectionType = info.Get(SelectionKey) is "None" ? UiSelectionType.None : UiSelectionType.Single;
    };
}
