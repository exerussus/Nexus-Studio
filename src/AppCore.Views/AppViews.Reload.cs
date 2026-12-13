using NexusStudio.AppCore.Ui;

namespace NexusStudio.AppCore.Views;

/// <summary>Rebuilding views whose layout changed (hot reload).</summary>
public sealed partial class AppViews
{
    /// <summary>
    /// Rebuilds the built views whose layout is the document at <paramref name="path"/> or uses it as a template.
    /// A rebuilt view runs OnHide (when it was visible), OnInit with the new elements, and OnShow again: it keeps
    /// whether it is shown, its place in the popup stack, and its fragments. Element indices the app kept itself are
    /// stale afterwards; the generated ones are set again by OnInit. Returns how many views were rebuilt.
    /// </summary>
    public int ReloadLayout(string path)
    {
        path = UiPaths.Normalize(path);
        int rebuilt = 0;
        for (int s = 0; s < Count; s++)
        {
            if (RootOf[s] < 0)
            {
                continue;
            }

            UxmlAsset? doc = Assets.LoadUxml(LayoutPath[s], optional: true);
            if (LayoutPath[s] == path || (doc != null && Assets.Uses(doc, path)))
            {
                Rebuild(s);
                rebuilt++;
            }
        }

        for (int k = 0; k < ScreenCount; k++)
        {
            string layout = ScreenLayoutPath((AppScreen)k);
            if (screenRoot[k] < 0 || (path != layout && !(Assets.LoadUxml(layout, optional: true) is { } doc && Assets.Uses(doc, path))))
            {
                continue;
            }

            bool up = !Tree.Collapsed[screenRoot[k]];
            Tree.Destroy(screenRoot[k]);
            screenRoot[k] = -1;
            screenBuilt[k] = false;
            Build((AppScreen)k);
            if (up)
            {
                Tree.SetCollapsed(screenRoot[k], false);
            }

            rebuilt++;
        }

        return rebuilt;
    }

    private void Rebuild(int s)
    {
        bool shown = Shown[s];
        if (IsVisible(s))
        {
            SetVisible(s, false);
        }

        Shown[s] = false;
        int root = RootOf[s];
        int parent = Tree.Parent[root];
        int next = Tree.NextSibling[root];

        // fragments in the old layout go with it; they are built again in the new hosts
        for (int f = PageCount + PopupCount; f < Count; f++)
        {
            if (Owner[f] == s)
            {
                RootOf[f] = -1;
                Host[f] = -1;
            }
        }

        Tree.Destroy(root);
        RootOf[s] = -1;
        if (!Mount(s))
        {
            return;
        }

        // the same place among its siblings (popup order)
        if (parent >= 0 && Kind[s] != ViewKind.Fragment)
        {
            Tree.InsertBefore(parent, RootOf[s], next >= 0 && Tree.Parent[next] == parent ? next : -1);
        }

        for (int f = PageCount + PopupCount; f < Count; f++)
        {
            if (Owner[f] == s && Shown[f])
            {
                Shown[f] = false;
                ShowFragment(new FragmentId(f));
            }
        }

        if (shown)
        {
            SetVisible(s, true);
        }
    }
}
