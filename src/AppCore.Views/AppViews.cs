using System;
using System.Collections.Generic;
using NexusStudio.AppCore.Ui;
using NexusStudio.AppCore;

namespace NexusStudio.AppCore.Views;

/// <summary>Hooks of a view: plain static functions, set by the app (generated code or by hand). Null = none.</summary>
public unsafe struct ViewHooks
{
    /// <summary>Once, right after the layout is built: find elements, set up.</summary>
    public delegate*<AppViews, void> OnInit;
    /// <summary>The view became visible.</summary>
    public delegate*<AppViews, void> OnShow;
    /// <summary>The view stops being visible.</summary>
    public delegate*<AppViews, void> OnHide;
}

/// <summary>
/// The screens of an app in a UI tree: a table of views (pages, popups, fragments) by dense slot — pages first,
/// then popups, then fragments — and their layers under the root: pages, popups above them, screens on top.
/// A view's layout is built the first time it is shown; a view that is not shown stays in the tree collapsed
/// (display: none), so showing it again costs no allocation. Setting up (the table, first mounts) allocates;
/// switching views does not.
/// </summary>
public sealed unsafe partial class AppViews : IDisposable
{
    /// <summary>Element type of a fragment host in layouts; host-id names it.</summary>
    public const string FragmentHostType = "NexusStudio.AppCore.Views.FragmentHost";

    public readonly UiTree Tree;
    public readonly UiAssets Assets;
    public readonly UiElementRegistry Registry;
    /// <summary>Element the layers are created under.</summary>
    public readonly int Root;
    public readonly int PagesLayer, PopupsLayer, ScreensLayer;

    public readonly int PageCount, PopupCount, FragmentCount, Count;

    // ---- by slot
    public readonly string[] Ids;
    public readonly ViewKind[] Kind;
    /// <summary>Project path of the view's layout.</summary>
    public readonly string[] LayoutPath;
    /// <summary>Root element of the view's layout; -1 = not built yet.</summary>
    public readonly int[] RootOf;
    /// <summary>Shown by the app (a fragment is visible only while its owner is visible too).</summary>
    public readonly bool[] Shown;
    public readonly ViewHooks[] Hooks;

    // ---- pages (by slot; only page slots are used)
    public readonly PageBack[] BackAction;
    /// <summary>Page slot for <see cref="PageBack.ToPage"/>, -1 = none.</summary>
    public readonly int[] BackTarget;
    /// <summary>Pages: what the page does with the mouse pointer when shown (applied through <see cref="Platform"/>).</summary>
    public readonly PageCursor[] Cursor;

    // ---- fragments (by slot; only fragment slots are used)
    /// <summary>Slot of the page or popup a fragment is shown in.</summary>
    public readonly int[] Owner;
    /// <summary>host-id of the fragment's host (interned); 0 in the manifest = the owner's only host, filled when found.</summary>
    public readonly int[] HostName;
    /// <summary>Host element, found when the owner is built; -1 = not yet or missing.</summary>
    public readonly int[] Host;

    // ---- state
    /// <summary>The page on screen; none before <see cref="Start"/>.</summary>
    public PageId CurrentPage { get; private set; } = PageId.None;
    private readonly int[] popupStack;
    private int popupCount;

    private readonly List<string> problems = new();
    private readonly Dictionary<string, int> slotById = new(StringComparer.Ordinal);
    private readonly UiStyleSheet fill, grow;
    private readonly int hostIdKey;
    private readonly int viewClass, pageClass, popupClass, fragmentClass;

    // hosts created while a layout is being built: (element, host-id)
    private readonly List<(int Element, int Name)> pendingHosts = new();
    private readonly List<string> cloneWarnings = new();

    public IReadOnlyList<string> Problems => problems;

    /// <summary>Popups open now, bottom to top.</summary>
    public ReadOnlySpan<int> PopupStack => popupStack.AsSpan(0, popupCount);

    /// <summary>
    /// Builds the table from a manifest and creates the layers under <paramref name="root"/>. The manifest's
    /// problems are copied to <see cref="Problems"/>; views with an invalid id are left out.
    /// </summary>
    public AppViews(AppManifest manifest, UiTree tree, int root, UiAssets assets, UiElementRegistry? registry = null)
    {
        Tree = tree;
        Assets = assets;
        Registry = registry ?? UiElementRegistry.CreateDefault();
        Root = root;
        problems.AddRange(manifest.Problems);
        hostIdKey = UiNames.Intern("host-id");
        viewClass = UiNames.Intern("nexus-view");
        pageClass = UiNames.Intern("nexus-page");
        popupClass = UiNames.Intern("nexus-popup");
        fragmentClass = UiNames.Intern("nexus-fragment");
        RegisterHostType(FragmentHostType);

        var entries = new List<AppManifest.Entry>();
        Collect(manifest.Pages, entries);
        PageCount = entries.Count;
        Collect(manifest.Popups, entries);
        PopupCount = entries.Count - PageCount;
        Collect(manifest.Fragments, entries);
        Count = entries.Count;
        FragmentCount = Count - PageCount - PopupCount;

        Ids = new string[Count];
        Kind = new ViewKind[Count];
        LayoutPath = new string[Count];
        RootOf = new int[Count];
        Shown = new bool[Count];
        Hooks = new ViewHooks[Count];
        BackAction = new PageBack[Count];
        BackTarget = new int[Count];
        Cursor = new PageCursor[Count];
        Owner = new int[Count];
        HostName = new int[Count];
        Host = new int[Count];
        popupStack = new int[Math.Max(1, PopupCount)];
        for (int s = 0; s < Count; s++)
        {
            AppManifest.Entry e = entries[s];
            Ids[s] = e.Id;
            Kind[s] = e.Kind;
            LayoutPath[s] = AppManifest.UxmlPath(e.Kind, e.Id);
            RootOf[s] = BackTarget[s] = Owner[s] = Host[s] = -1;
            slotById[e.Id] = s;
        }

        for (int s = 0; s < Count; s++)
        {
            AppManifest.Entry e = entries[s];
            BackAction[s] = e.Back;
            Cursor[s] = e.Cursor;
            if (e.Back == PageBack.ToPage && e.BackTarget != null && slotById.TryGetValue(e.BackTarget, out int target) && Kind[target] == ViewKind.Page)
            {
                BackTarget[s] = target;
            }

            if (e.Kind == ViewKind.Fragment && e.Owner != null && slotById.TryGetValue(e.Owner, out int owner) && Kind[owner] == e.OwnerKind)
            {
                Owner[s] = owner;
                HostName[s] = e.Host != null ? UiNames.Intern(e.Host) : 0;
            }
        }

        fill = UssParser.ParseInline("position: absolute; left: 0; top: 0; right: 0; bottom: 0;", "app-views");
        history = new int[HistoryCapacity];
        grow = UssParser.ParseInline("flex-grow: 1;", "app-views");
        PagesLayer = Layer("nexus-pages-layer");
        PopupsLayer = Layer("nexus-popups-layer");
        ScreensLayer = Layer("nexus-screens-layer");
        BuildActions();
        clicks = Events<UiClick>.Subscribe();

        // <v:SignalButton name="buy" text="Buy" /> = a button with the signal class
        if (Registry.TryGet(UiNames.Intern("Button"), out UiElementFactory button))
        {
            Registry.Register(SignalButtonType, (UiTree t, in UxmlElementInfo info, out int element, out int content) =>
            {
                button(t, info, out element, out content);
                t.AddClass(element, SignalClass);
            });
        }
    }

    public const string SignalButtonType = "NexusStudio.AppCore.Views.SignalButton";

    /// <summary>Stops reading clicks (the tree and its elements stay).</summary>
    public void Dispose() => Events<UiClick>.Unsubscribe(ref clicks);

    private void Collect(List<AppManifest.Entry> from, List<AppManifest.Entry> to)
    {
        foreach (AppManifest.Entry e in from)
        {
            if (AppManifest.IsValidId(e.Id) && !slotById.ContainsKey(e.Id) && !to.Exists(x => x.Id == e.Id))
            {
                to.Add(e);
            }
        }
    }

    private int Layer(string name)
    {
        int e = Tree.Create();
        Tree.SetElementName(e, name);
        Tree.AddClass(e, "nexus-app-layer");
        Tree.SetInlineStyle(e, fill);
        Tree.Picking[e] = PickingMode.Ignore;
        Tree.AppendChild(Root, e);
        return e;
    }

    /// <summary>Another element type that is a fragment host (a layout written for another runtime).</summary>
    public void RegisterHostType(string fullTypeName)
    {
        Registry.Register(fullTypeName, (UiTree t, in UxmlElementInfo info, out int element, out int content) =>
        {
            element = content = t.Create();
            t.AddClass(element, "nexus-fragment-host");
            string? id = info.Get(hostIdKey);
            pendingHosts.Add((element, string.IsNullOrEmpty(id) ? 0 : UiNames.Intern(id)));
        });
    }

    // ------------------------------------------------------------------ lookup

    public bool TryFindPage(string id, out PageId page)
    {
        bool found = slotById.TryGetValue(id, out int s) && Kind[s] == ViewKind.Page;
        page = found ? new PageId(s) : PageId.None;
        return found;
    }

    public bool TryFindPopup(string id, out PopupId popup)
    {
        bool found = slotById.TryGetValue(id, out int s) && Kind[s] == ViewKind.Popup;
        popup = found ? new PopupId(s) : PopupId.None;
        return found;
    }

    public bool TryFindFragment(string id, out FragmentId fragment)
    {
        bool found = slotById.TryGetValue(id, out int s) && Kind[s] == ViewKind.Fragment;
        fragment = found ? new FragmentId(s) : FragmentId.None;
        return found;
    }

    public string IdOf(PageId page) => Ids[page.Slot];

    public string IdOf(PopupId popup) => Ids[popup.Slot];

    public string IdOf(FragmentId fragment) => Ids[fragment.Slot];

    /// <summary>The first page: where the app starts.</summary>
    public PageId StartPage => PageCount > 0 ? new PageId(0) : PageId.None;

    public PopupId TopPopup => popupCount > 0 ? new PopupId(popupStack[popupCount - 1]) : PopupId.None;

    /// <summary>On screen: shown, built, and (for a fragment) its owner on screen too.</summary>
    public bool IsVisible(int slot) => Shown[slot] && RootOf[slot] >= 0 && (Kind[slot] != ViewKind.Fragment || IsVisible(Owner[slot]));

    public void SetHooks(PageId page, ViewHooks hooks) => Hooks[page.Slot] = hooks;

    public void SetHooks(PopupId popup, ViewHooks hooks) => Hooks[popup.Slot] = hooks;

    public void SetHooks(FragmentId fragment, ViewHooks hooks) => Hooks[fragment.Slot] = hooks;

    private static void Raise(AppViewAction action, int view)
    {
        if (Events<AppViewEvent>.HasReaders)
        {
            Events<AppViewEvent>.Write(new AppViewEvent(action, view));
        }
    }

    // ------------------------------------------------------------------ popups

    /// <summary>Opens the popup on top of the others. Opening the one on top again does nothing; one lower in the stack is refused.</summary>
    public bool OpenPopup(PopupId popup)
    {
        int s = popup.Slot;
        if (!IsKind(s, ViewKind.Popup))
        {
            return false;
        }

        if (Shown[s])
        {
            return popupCount > 0 && popupStack[popupCount - 1] == s;
        }

        if (!Mount(s))
        {
            return false;
        }

        // later siblings are drawn on top: move the popup above the open ones only when it is below one of them
        // (moving restyles its subtree, so popups opened in their usual order never move)
        if (popupCount > 0 && IsBefore(RootOf[s], RootOf[popupStack[popupCount - 1]]))
        {
            Tree.AppendChild(PopupsLayer, RootOf[s]);
        }

        popupStack[popupCount++] = s;
        SetVisible(s, true);
        Raise(AppViewAction.PopupOpened, s);
        return true;
    }

    /// <summary>Closes the popup on top; false when none is open.</summary>
    public bool CloseTopPopup()
    {
        if (popupCount == 0)
        {
            return false;
        }

        int s = popupStack[--popupCount];
        SetVisible(s, false);
        Raise(AppViewAction.PopupClosed, s);
        return true;
    }

    // ------------------------------------------------------------------ fragments

    /// <summary>
    /// Shows the fragment in its host, in place of another fragment shown there. The owner's layout is built if it
    /// is not yet (without showing the owner); the fragment is visible while the owner is.
    /// </summary>
    public bool ShowFragment(FragmentId fragment)
    {
        int s = fragment.Slot;
        if (!IsKind(s, ViewKind.Fragment) || Owner[s] < 0 || !Mount(Owner[s]))
        {
            return false;
        }

        if (Host[s] < 0)
        {
            problems.Add("fragment \"" + Ids[s] + "\": no fragment host" + (HostName[s] != 0 ? " \"" + UiNames.Get(HostName[s]) + "\"" : "") +
                         " in " + Ids[Owner[s]]);
            return false;
        }

        if (Shown[s])
        {
            return true;
        }

        for (int f = PageCount + PopupCount; f < Count; f++)
        {
            if (f != s && Shown[f] && Host[f] == Host[s])
            {
                HideFragment(new FragmentId(f));
            }
        }

        if (!Mount(s))
        {
            return false;
        }

        SetVisible(s, true);
        return true;
    }

    public bool HideFragment(FragmentId fragment)
    {
        int s = fragment.Slot;
        if (!IsKind(s, ViewKind.Fragment) || !Shown[s])
        {
            return false;
        }

        SetVisible(s, false);
        return true;
    }

    /// <summary>The fragment shown in a host of the view, none when the host is empty.</summary>
    public FragmentId ShownFragment(int ownerSlot, string hostId)
    {
        int name = UiNames.Find(hostId);
        for (int f = PageCount + PopupCount; f < Count; f++)
        {
            if (Shown[f] && Owner[f] == ownerSlot && Host[f] >= 0 && HostName[f] == name)
            {
                return new FragmentId(f);
            }
        }

        return FragmentId.None;
    }

    // ------------------------------------------------------------------ building and visibility

    /// <summary>Builds the view's layout now, collapsed (prewarm). True when it is built.</summary>
    public bool Prewarm(int slot) => slot >= 0 && slot < Count && Mount(slot);

    private bool Mount(int s)
    {
        if (RootOf[s] >= 0)
        {
            return true;
        }

        if (Kind[s] == ViewKind.Fragment && Host[s] < 0)
        {
            return false;
        }

        UxmlAsset? doc = Assets.LoadUxml(LayoutPath[s]);
        if (doc == null)
        {
            problems.Add(Kind[s].ToString().ToLowerInvariant() + " \"" + Ids[s] + "\": layout not found: " + LayoutPath[s]);
            return false;
        }

        int root = Tree.Create();
        Tree.SetElementName(root, Ids[s]);
        Tree.AddClass(root, viewClass);
        Tree.AddClass(root, Kind[s] switch
        {
            ViewKind.Page => pageClass,
            ViewKind.Popup => popupClass,
            _ => fragmentClass,
        });
        Tree.Picking[root] = PickingMode.Ignore;
        Tree.SetCollapsed(root, true);
        // pages and popups cover the screen; a fragment fills its host along the host's direction
        Tree.SetInlineStyle(root, Kind[s] != ViewKind.Fragment ? fill : grow);

        int parent = Kind[s] switch
        {
            ViewKind.Page => PagesLayer,
            ViewKind.Popup => PopupsLayer,
            _ => Host[s],
        };
        Tree.AppendChild(parent, root);

        pendingHosts.Clear();
        cloneWarnings.Clear();
        Uxml.CloneTree(Tree, root, doc, Assets, Registry, cloneWarnings);
        foreach (string w in cloneWarnings)
        {
            problems.Add(w);
        }

        RootOf[s] = root;
        MarkActions(root);
        if (Kind[s] != ViewKind.Fragment)
        {
            BindHosts(s);
        }

        if (Hooks[s].OnInit != null)
        {
            Hooks[s].OnInit(this);
        }

        return true;
    }

    /// <summary>Fragment hosts found while building the owner: each of its fragments takes its named host, or the only one.</summary>
    private void BindHosts(int owner)
    {
        for (int f = PageCount + PopupCount; f < Count; f++)
        {
            if (Owner[f] != owner)
            {
                continue;
            }

            int found = -1, matches = 0;
            foreach ((int element, int name) in pendingHosts)
            {
                if (HostName[f] == 0 || name == HostName[f])
                {
                    found = element;
                    matches++;
                }
            }

            if (HostName[f] == 0 && matches > 1)
            {
                problems.Add("fragment \"" + Ids[f] + "\": " + Ids[owner] + " has " + matches + " fragment hosts; name one with \"host\"");
                continue;
            }

            Host[f] = found;
            if (found >= 0 && HostName[f] == 0)
            {
                // the only host: remember its host-id, so the fragment is found by it
                foreach ((int element, int name) in pendingHosts)
                {
                    if (element == found)
                    {
                        HostName[f] = name;
                    }
                }
            }
        }
    }

    /// <summary>Shows or hides a built view; hooks fire for every view whose visibility changes (its fragments too).</summary>
    private void SetVisible(int s, bool shown)
    {
        bool wasVisible = IsVisible(s);
        Shown[s] = shown;
        Tree.SetCollapsed(RootOf[s], !shown);
        bool visible = IsVisible(s);
        if (visible == wasVisible)
        {
            return;
        }

        if (!visible)
        {
            FireChildren(s, false);
            Fire(s, false);
        }
        else
        {
            Fire(s, true);
            FireChildren(s, true);
        }
    }

    private void FireChildren(int owner, bool shown)
    {
        if (Kind[owner] == ViewKind.Fragment)
        {
            return;
        }

        for (int f = PageCount + PopupCount; f < Count; f++)
        {
            if (Owner[f] == owner && Shown[f] && RootOf[f] >= 0)
            {
                Fire(f, shown);
            }
        }
    }

    private void Fire(int s, bool shown)
    {
        delegate*<AppViews, void> hook = shown ? Hooks[s].OnShow : Hooks[s].OnHide;
        if (hook != null)
        {
            hook(this);
        }
    }

    private bool IsBefore(int element, int sibling)
    {
        for (int e = Tree.NextSibling[element]; e >= 0; e = Tree.NextSibling[e])
        {
            if (e == sibling)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsKind(int s, ViewKind kind) => s >= 0 && s < Count && Kind[s] == kind;
}
