using System;
using NexusStudio.AppCore.Views;
using NexusStudio.AppCore;

namespace NexusStudio.AppCore.Ui.Tests;

internal static unsafe class ViewsTests
{
    private const string Manifest = """
        {
          // the first page is the start page
          "pages": [ "login", { "id": "world_map", "back": "none", "cursor": "lock" }, { "id": "shop", "back": "page:world_map", "cursor": "unlock" } ],
          "popups": [ "settings", "confirm" ],
          "fragments": [ { "id": "hud", "in": "page:world_map", "host": "hud-slot" }, { "id": "news", "in": "page:login" } ]
        }
        """;

    private static int inits, shows, hides, hudShows, hudHides;

    private static void Init(AppViews v) => inits++;

    private static void Show(AppViews v) => shows++;

    private static void Hide(AppViews v) => hides++;

    private static void HudShow(AppViews v) => hudShows++;

    private static void HudHide(AppViews v) => hudHides++;

    private static MemoryAssetSource Files() => new MemoryAssetSource()
        .Add("Assets/App/Pages/Login/login.uxml", """
            <ui:UXML xmlns:ui="UnityEngine.UIElements" xmlns:v="NexusStudio.AppCore.Views">
                <ui:Button name="enter" text="Enter" class="to-world_map__navigation" />
                <v:FragmentHost host-id="news-slot" />
            </ui:UXML>
            """)
        .Add("Assets/App/Pages/WorldMap/world_map.uxml", """
            <ui:UXML xmlns:ui="UnityEngine.UIElements" xmlns:v="NexusStudio.AppCore.Views">
                <ui:Label name="title" text="World" />
                <v:FragmentHost host-id="hud-slot" />
                <v:FragmentHost host-id="other-slot" />
            </ui:UXML>
            """)
        .Add("Assets/App/Pages/Shop/shop.uxml", """
            <ui:UXML xmlns:ui="UnityEngine.UIElements" xmlns:v="NexusStudio.AppCore.Views">
                <ui:VisualElement name="card" class="open-settings__navigation"><ui:Label name="caption" text="Shop" /></ui:VisualElement>
                <ui:Button name="back" class="to-back-page__navigation" />
                <v:SignalButton name="buy" text="Buy" />
                <ui:VisualElement name="gift" class="signal-button" />
            </ui:UXML>
            """)
        .Add("Assets/App/Popups/Settings/settings.uxml", """
            <ui:UXML xmlns:ui="UnityEngine.UIElements">
                <ui:VisualElement name="dimmer" class="to-back-page__navigation">
                    <ui:VisualElement name="panel">
                        <ui:Toggle name="sound" />
                        <ui:Button name="close" class="to-back-page__navigation" />
                    </ui:VisualElement>
                </ui:VisualElement>
            </ui:UXML>
            """)
        .Add("Assets/App/Popups/Confirm/confirm.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:VisualElement name=\"panel\" /></ui:UXML>")
        .Add("Assets/App/Fragments/Hud/hud.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Label name=\"gold\" text=\"0\" /></ui:UXML>")
        .Add("Assets/App/Fragments/News/news.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Label name=\"line\" text=\"news\" /></ui:UXML>");

    private static AppViews? last;

    private static (UiTree Tree, int Root, AppViews Views) Build(string manifest = Manifest)
    {
        // each table reads the click stream: the one of the previous test stops reading
        last?.Dispose();
        var tree = new UiTree(256) { Fonts = new UiFontSet(UiFont.Create("t", 0.8f, 0.2f, 1.25f, 16)) };
        int root = tree.Create();
        tree.SetSize(root, Length.Px(390), Length.Px(844));
        var views = new AppViews(AppManifest.Parse(manifest), tree, root, new UiAssets(Files()));
        last = views;
        return (tree, root, views);
    }

    private static void Frame(UiTree t, int root)
    {
        UiStyle.Update(t, root);
        UiLayout.Run(t, root, 390, 844, 1);
        t.Changed = false; // drawn
    }

    public static void Register()
    {
        Program.Add("views: manifest — entries, back, owners, conventions", () =>
        {
            AppManifest m = AppManifest.Parse(Manifest);
            Assert.True(m.Problems.Count == 0, "no problems: " + string.Join("; ", m.Problems));
            Assert.True(m.Pages.Count == 3 && m.Popups.Count == 2 && m.Fragments.Count == 2, "counts");
            Assert.True(m.Pages[0].Id == "login" && m.Pages[0].Back == PageBack.Previous, "a bare id, back by history");
            Assert.True(m.Pages[1].Back == PageBack.None && m.Pages[2].Back == PageBack.ToPage && m.Pages[2].BackTarget == "world_map", "back values");
            Assert.True(m.Fragments[0].Owner == "world_map" && m.Fragments[0].OwnerKind == ViewKind.Page && m.Fragments[0].Host == "hud-slot", "fragment owner and host");
            Assert.True(m.Fragments[1].Host == null, "a fragment without host takes the owner's only host");
            Assert.True(AppManifest.TypeName("world_map") == "WorldMap" && AppManifest.TypeName("game-over") == "GameOver" && AppManifest.TypeName("2d_view") == "_2dView", "type names");
            Assert.True(AppManifest.UxmlPath(ViewKind.Popup, "settings") == "Assets/App/Popups/Settings/settings.uxml", "layout path by convention");
        });

        Program.Add("views: manifest — problems with lines", () =>
        {
            AppManifest m = AppManifest.Parse("""
                {
                  "pages": [ "a", "a", "b c", { "id": "d", "back": "page:nowhere" }, { "id": "e", "back": "sideways" } ],
                  "fragments": [ { "id": "f", "in": "popup:none" }, { "id": "g" } ],
                  "extra": 1
                }
                """);
            string all = string.Join("\n", m.Problems);
            Assert.True(all.Contains(":2: page \"a\": the id is taken by line 2"), "duplicate id: " + all);
            Assert.True(all.Contains("page \"b c\": an id is"), "invalid id");
            Assert.True(all.Contains("unknown page \"nowhere\""), "unknown back target");
            Assert.True(all.Contains("back is \"previous\""), "invalid back");
            Assert.True(all.Contains("unknown popup \"none\"") && all.Contains("fragment \"g\": \"in\" is missing"), "fragment owners");
            Assert.True(all.Contains(":4: unknown key \"extra\""), "unknown key with its line");
            Assert.True(AppManifest.Parse("{ \"popups\": [] }").Problems.Exists(p => p.Contains("no pages")), "an app needs a page");
            Assert.True(AppManifest.Parse("{ \"pages\": [ \"a\" ").Problems.Count == 1, "broken JSON is one problem, not an exception");
        });

        Program.Add("views: manifest — ui settings", () =>
        {
            AppManifest m = AppManifest.Parse("""
                {
                  "pages": [ "a" ],
                  "ui": { "theme": "Assets/App/Theme.tss", "referenceWidth": 600, "rootType": "UIDocumentRootElement",
                          "layers": [ "Other.FullLayer" ], "safeLayers": [ "Other.SafeLayer" ], "hostTypes": [ "Other.FragmentHost" ],
                          "elements": [ "Other.Ring=ring" ], "colorSpace": "linear", "colour": 1 }
                }
                """);
            Assert.True(m.Ui.Theme == "Assets/App/Theme.tss" && m.Ui.ReferenceWidth == 600 && m.Ui.RootType == "UIDocumentRootElement", "scalars");
            Assert.True(m.Ui.Layers.Count == 1 && m.Ui.SafeLayers[0] == "Other.SafeLayer" && m.Ui.HostTypes[0] == "Other.FragmentHost" && m.Ui.Elements.Count == 1, "lists");
            Assert.True(m.Problems.Count == 1 && m.Problems[0].Contains("\"colour\" in \"ui\""), "an unknown key in ui: " + string.Join("; ", m.Problems));
            Assert.True(m.Ui.Linear, "colorSpace linear");
            Assert.True(AppManifest.Parse(Manifest).Ui.Theme == null && !AppManifest.Parse(Manifest).Ui.Linear, "no ui: defaults");
            AppManifest bad = AppManifest.Parse("""{ "pages": [ "a" ], "ui": { "colorSpace": "hdr" } }""");
            Assert.True(!bad.Ui.Linear && bad.Problems.Count == 1 && bad.Problems[0].Contains("\"colorSpace\""), "an unknown colour space is a problem");
        });

        Program.Add("views: slots, lookup, layers", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            Assert.True(v.Problems.Count == 0, "no problems: " + string.Join("; ", v.Problems));
            Assert.True(v.PageCount == 3 && v.PopupCount == 2 && v.FragmentCount == 2 && v.Count == 7, "slot ranges");
            Assert.True(v.TryFindPage("world_map", out PageId world) && world.Slot == 1 && v.IdOf(world) == "world_map", "page by id");
            Assert.True(v.TryFindPopup("confirm", out PopupId confirm) && confirm.Slot == 4, "popups come after pages");
            Assert.True(!v.TryFindPage("settings", out _) && !v.TryFindPopup("nope", out _), "a popup is not a page");
            Assert.True(v.StartPage.Slot == 0 && v.CurrentPage.IsNone, "start page; nothing on screen yet");
            Assert.True(v.BackTarget[2] == 1 && v.BackAction[1] == PageBack.None, "back resolved to slots");
            Assert.True(t.FirstChild[root] == v.PagesLayer && t.NextSibling[v.PagesLayer] == v.PopupsLayer && t.LastChild[root] == v.ScreensLayer, "layer order");
            Assert.True(v.RootOf[0] < 0 && v.RootOf[1] < 0, "nothing is built before it is shown");
        });

        Program.Add("views: pages — built once, collapsed when hidden, hooks", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            inits = shows = hides = 0;
            var hooks = new ViewHooks { OnInit = &Init, OnShow = &Show, OnHide = &Hide };
            v.SetHooks(new PageId(0), hooks);
            v.SetHooks(new PageId(1), hooks);
            Assert.True(v.SwitchToPage(v.StartPage), "show the start page");
            Frame(t, root);
            int login = v.RootOf[0];
            Assert.True(login >= 0 && t.Parent[login] == v.PagesLayer && t.Display[login] == Display.Flex, "built under the pages layer, visible");
            Assert.True(t.FindByName(login, "enter") >= 0, "the layout is inside");
            Assert.True(inits == 1 && shows == 1 && hides == 0, "init then show: " + inits + "/" + shows);
            Assert.True(t.RectW[login] == 390 && t.RectH[login] == 844, "a page covers the screen");

            v.TryFindPage("world_map", out PageId world);
            v.SwitchToPage(world);
            Frame(t, root);
            Assert.True(t.Display[login] == Display.None && t.Display[v.RootOf[1]] == Display.Flex, "the previous page is collapsed");
            Assert.True(inits == 2 && shows == 2 && hides == 1, "hide before show: " + inits + "/" + shows + "/" + hides);
            Assert.True(v.CurrentPage == world, "current page");

            v.SwitchToPage(v.StartPage);
            Frame(t, root);
            Assert.True(v.RootOf[0] == login && inits == 2, "shown again: the same elements, no second init");
            Assert.True(v.SwitchToPage(v.StartPage) && shows == 3, "showing the current page does nothing");
        });

        Program.Add("views: popups — a stack on top of the page", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            v.SwitchToPage(v.StartPage);
            v.TryFindPopup("settings", out PopupId settings);
            v.TryFindPopup("confirm", out PopupId confirm);
            Assert.True(v.OpenPopup(settings) && v.OpenPopup(confirm), "open two");
            Assert.True(v.TopPopup == confirm && v.PopupStack.Length == 2, "stack order");
            Assert.True(v.OpenPopup(confirm) && v.PopupStack.Length == 2, "opening the top one again does nothing");
            Assert.True(!v.OpenPopup(settings), "a popup lower in the stack is refused");
            Assert.True(v.CloseTopPopup() && v.CloseTopPopup() && !v.CloseTopPopup(), "close both, then nothing to close");

            // opened in the other order: confirm must move above settings to be drawn on top
            v.OpenPopup(confirm);
            v.OpenPopup(settings);
            Assert.True(t.LastChild[v.PopupsLayer] == v.RootOf[settings.Slot], "the top popup is the last child (drawn last)");
            Frame(t, root);
            Assert.True(t.Display[v.RootOf[settings.Slot]] == Display.Flex && t.Display[v.RootOf[confirm.Slot]] == Display.Flex, "both visible");
        });

        Program.Add("views: fragments — in their hosts, visible with the owner", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            hudShows = hudHides = 0;
            v.TryFindFragment("hud", out FragmentId hud);
            v.TryFindPage("world_map", out PageId world);
            v.SetHooks(hud, new ViewHooks { OnShow = &HudShow, OnHide = &HudHide });
            v.SwitchToPage(v.StartPage);

            Assert.True(v.ShowFragment(hud), "shown while the owner is off screen: the owner is built");
            Assert.True(v.RootOf[world.Slot] >= 0 && !v.Shown[world.Slot], "owner built, not shown");
            Assert.True(v.Shown[hud.Slot] && !v.IsVisible(hud.Slot) && hudShows == 0, "not visible yet, no show hook");
            int host = v.Host[hud.Slot];
            Assert.True(host >= 0 && t.Parent[v.RootOf[hud.Slot]] == host, "built in its named host");

            v.SwitchToPage(world);
            Assert.True(v.IsVisible(hud.Slot) && hudShows == 1, "visible with the owner");
            v.SwitchToPage(v.StartPage);
            Assert.True(!v.IsVisible(hud.Slot) && hudHides == 1, "hidden with the owner");
            v.SwitchToPage(world);
            Assert.True(v.HideFragment(hud) && hudHides == 2 && !v.HideFragment(hud), "hide; hiding again does nothing");
            Assert.True(v.ShownFragment(world.Slot, "hud-slot").IsNone, "the host is empty");
            v.ShowFragment(hud);
            Assert.True(v.ShownFragment(world.Slot, "hud-slot") == hud, "found by host-id");

            v.TryFindFragment("news", out FragmentId news);
            Assert.True(v.ShowFragment(news) && v.ShownFragment(0, "news-slot") == news, "the owner's only host, found without a name");
            Assert.True(v.Problems.Count == 0, "no problems: " + string.Join("; ", v.Problems));
        });

        Program.Add("views: missing layout and host are problems, not exceptions", () =>
        {
            (UiTree t, int root, AppViews v) = Build("""
                { "pages": [ "login", "ghost" ], "fragments": [ { "id": "hud", "in": "page:login", "host": "nope" } ] }
                """);
            v.TryFindPage("ghost", out PageId ghost);
            Assert.True(!v.SwitchToPage(ghost) && v.CurrentPage.IsNone, "no layout: refused, nothing changes");
            v.TryFindFragment("hud", out FragmentId hud);
            Assert.True(!v.ShowFragment(hud), "no such host: refused");
            string all = string.Join("\n", v.Problems);
            Assert.True(all.Contains("layout not found: Assets/App/Pages/Ghost/ghost.uxml") && all.Contains("no fragment host \"nope\" in login"), all);
        });

        Program.Add("views: switching after warm-up allocates nothing", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            v.TryFindPage("world_map", out PageId world);
            v.TryFindPopup("settings", out PopupId settings);
            v.TryFindFragment("hud", out FragmentId hud);
            for (int round = 0; round < 3; round++)
            {
                v.SwitchToPage(v.StartPage);
                Frame(t, root);
                v.SwitchToPage(world);
                v.ShowFragment(hud);
                v.OpenPopup(settings);
                Frame(t, root);
                v.CloseTopPopup();
                v.HideFragment(hud);
                Frame(t, root);
            }

            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int round = 0; round < 20; round++)
            {
                v.SwitchToPage(v.StartPage);
                Frame(t, root);
                v.SwitchToPage(world);
                v.ShowFragment(hud);
                v.OpenPopup(settings);
                Frame(t, root);
                v.CloseTopPopup();
                v.HideFragment(hud);
                Frame(t, root);
            }

            long bytes = GC.GetAllocatedBytesForCurrentThread() - a0;
            Assert.True(bytes == 0, "allocated " + bytes + " bytes in 20 rounds");
        });
    }

    /// <summary>A click on an element as the input would send it (target = the leaf under the pointer).</summary>
    private static void Click(UiTree t, int element, int target = -1) =>
        Events<UiClick>.Write(new UiClick(t, element, target < 0 ? element : target, 0, 0));

    private static int Named(AppViews v, int slot, string name) => v.Tree.FindByName(v.RootOf[slot], name);

    public static void RegisterNavigation()
    {
        Program.Add("views: history — back takes the entry off (A→B→C, back, back = A)", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            v.TryFindPage("world_map", out PageId world);
            v.TryFindPage("shop", out PageId shop);
            Assert.True(v.Start() && v.CurrentPage == v.StartPage && v.History.Length == 0, "start: no history");
            v.SwitchToPage(world);
            v.SwitchToPage(shop);
            Assert.True(v.History.Length == 2 && v.History[0] == 0 && v.History[1] == world.Slot, "login, world in the history");
            Assert.True(v.SwitchToPrevPage() && v.CurrentPage == world && v.History.Length == 1, "back to world");
            Assert.True(v.SwitchToPrevPage() && v.CurrentPage == v.StartPage && v.History.Length == 0, "back to login");
            Assert.True(!v.SwitchToPrevPage(), "nothing left");
            for (int i = 0; i < 12; i++)
            {
                v.SwitchToPage(i % 2 == 0 ? world : shop);
            }

            Assert.True(v.History.Length == AppViews.HistoryCapacity, "the history keeps the last pages only");
            v.Dispose();
        });

        Program.Add("views: back — popup first, then the page's setting; the system key on a root page does nothing", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            v.TryFindPage("world_map", out PageId world);
            v.TryFindPage("shop", out PageId shop);
            v.TryFindPopup("settings", out PopupId settings);
            v.Start();
            v.SwitchToPage(world);
            Assert.True(!v.Back(systemKey: true) && v.CurrentPage == world, "system back on a root page: nothing");
            v.OpenPopup(settings);
            Assert.True(v.Back(systemKey: true) && v.TopPopup.IsNone && v.CurrentPage == world, "an open popup closes first");
            Assert.True(v.Back() && v.CurrentPage == v.StartPage, "a layout back button on a root page goes back by the history");
            v.SwitchToPage(shop);
            Assert.True(v.Back() && v.CurrentPage == world, "back to the set page");
            v.OpenPopup(settings);
            v.SwitchToPage(shop);
            Assert.True(v.TopPopup.IsNone && !v.Shown[settings.Slot], "a page switch closes popups");
            v.Dispose();
        });

        Program.Add("views: actions — buttons, cards, dimmers, controls keep their clicks", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            v.TryFindPage("world_map", out PageId world);
            v.TryFindPage("shop", out PageId shop);
            v.TryFindPopup("settings", out PopupId settings);
            v.Start();
            Click(t, Named(v, 0, "enter"));
            v.Update(0);
            Assert.True(v.CurrentPage == world, "a button with to-<id>__navigation switches the page");

            v.SwitchToPage(shop);
            int card = Named(v, shop.Slot, "card");
            Assert.True((t.Interact[card] & UiInteract.Clickable) != 0, "a card with an action class became clickable");
            Click(t, card, Named(v, shop.Slot, "caption"));
            v.Update(0);
            Assert.True(v.TopPopup == settings, "a click inside the card opens the popup");

            int dimmer = Named(v, settings.Slot, "dimmer");
            Click(t, dimmer, Named(v, settings.Slot, "panel"));
            v.Update(0);
            Assert.True(v.TopPopup == settings, "a click on the panel inside the dimmer does not close it");
            Click(t, Named(v, settings.Slot, "sound"));
            v.Update(0);
            Assert.True(v.TopPopup == settings, "a control inside keeps its click");
            Click(t, dimmer);
            v.Update(0);
            Assert.True(v.TopPopup.IsNone, "a click on the dimmer itself closes the popup");

            v.OpenPopup(settings);
            Click(t, Named(v, settings.Slot, "close"));
            v.Update(0);
            Assert.True(v.TopPopup.IsNone && v.CurrentPage == shop, "a back button closes the popup, the page stays");
            Click(t, Named(v, shop.Slot, "back"));
            v.Update(0);
            Assert.True(v.CurrentPage == world, "a back button on the page follows its back setting");
            v.Dispose();
        });

        Program.Add("views: transition under the loading screen", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            v.TryFindPage("world_map", out PageId world);
            v.TryFindPage("shop", out PageId shop);
            v.Start();
            v.Update(1.0);
            Assert.True(v.SwitchToPage(world, withScreen: true), "accepted");
            Assert.True(v.IsLoadingVisible && v.IsChangingPage && v.CurrentPage == v.StartPage, "the screen is up; the page has not changed yet");
            Assert.True(v.RootOf[world.Slot] < 0, "the page is built only after the screen was drawn");
            Assert.True(v.NextWake == 1.0, "wake at once for the next step");
            v.SwitchToPage(shop);
            Assert.True(v.CurrentPage == v.StartPage, "a request during the transition waits");

            v.Update(1.02);
            Assert.True(v.CurrentPage == v.StartPage, "not before the screen was drawn");
            t.Changed = false; // the host drew the frame
            v.Update(1.05);
            Assert.True(v.CurrentPage == world && v.IsLoadingVisible, "switched under the screen");
            Assert.True(Math.Abs(v.NextWake - 1.45) < 1e-9, "the screen stays its minimum time: " + v.NextWake);
            v.Update(1.2);
            Assert.True(v.IsLoadingVisible, "still up");
            v.Update(1.46);
            Assert.True(!v.IsLoadingVisible && !v.IsChangingPage && v.CurrentPage == shop, "the waiting request ran, the screen went down");
            Assert.True(v.History.Length == 2 && v.History[1] == world.Slot, "history: login, world");

            v.SetLoadingStatus("Loading world");
            Assert.True(t.Text[t.FindByName(t.LastChild[v.ScreensLayer], "status")] == "Loading world", "status text");
            Assert.True(v.SwitchToPrevPage(withScreen: true) && v.CurrentPage == shop, "back with the screen waits too");
            t.Changed = false;
            v.Update(2.0);
            v.Update(2.5);
            Assert.True(v.CurrentPage == world && !v.IsLoadingVisible, "back done");
            Assert.True(v.Problems.Count == 0, "no problems: " + string.Join("; ", v.Problems));
            v.Dispose();
        });

        Program.Add("views: navigating with actions and the screen after warm-up allocates nothing", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            v.TryFindPage("shop", out PageId shop);
            v.Start();
            double now = 0;
            void Round()
            {
                Click(t, Named(v, 0, "enter"));
                v.Update(now += 0.1);
                Frame(t, root);
                v.SwitchToPage(shop, withScreen: true);
                Frame(t, root);
                v.Update(now += 0.1);
                v.Update(now += 0.5);
                Frame(t, root);
                Click(t, Named(v, shop.Slot, "card"));
                v.Update(now += 0.1);
                Click(t, Named(v, 3, "dimmer"));
                v.Update(now += 0.1);
                Frame(t, root);
                v.SwitchToPage(v.StartPage);
                Frame(t, root);
            }

            for (int i = 0; i < 3; i++)
            {
                Round();
            }

            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++)
            {
                Round();
            }

            long bytes = GC.GetAllocatedBytesForCurrentThread() - a0;
            v.Dispose();
            Assert.True(bytes == 0, "allocated " + bytes + " bytes in 20 rounds");
        });
    }

    public static void RegisterReload()
    {
        Program.Add("views: hot reload — a changed sheet restyles, a changed layout rebuilds its views", () =>
        {
            last?.Dispose();
            MemoryAssetSource files = new MemoryAssetSource()
                .Add("Assets/App/Pages/Login/login.uxml", """
                    <ui:UXML xmlns:ui="UnityEngine.UIElements">
                        <Style src="/Assets/App/app.uss" />
                        <ui:Label name="title" class="title" text="a" />
                    </ui:UXML>
                    """)
                .Add("Assets/App/Popups/Settings/settings.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Instance template=\"Row\" /><ui:Template name=\"Row\" src=\"/Assets/App/row.uxml\" /></ui:UXML>")
                .Add("Assets/App/row.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Label name=\"row\" text=\"1\" /></ui:UXML>")
                .Add("Assets/App/app.uss", ".title { width: 100px; }");
            var tree = new UiTree(64) { Fonts = new UiFontSet(UiFont.Create("t", 0.8f, 0.2f, 1.25f, 16)) };
            int root = tree.Create();
            tree.SetSize(root, Length.Px(390), Length.Px(844));
            var assets = new UiAssets(files);
            var v = new AppViews(AppManifest.Parse("""{ "pages": [ "login" ], "popups": [ "settings" ] }"""), tree, root, assets);
            last = v;
            inits = shows = hides = 0;
            v.SetHooks(new PageId(0), new ViewHooks { OnInit = &Init, OnShow = &Show, OnHide = &Hide });
            v.Start();
            v.TryFindPopup("settings", out PopupId settings);
            v.OpenPopup(settings);
            Frame(tree, root);
            int title = tree.FindByName(v.RootOf[0], "title");
            Assert.True(tree.RectW[title] == 100, "styled from the sheet: " + tree.RectW[title]);

            files.Add("Assets/App/app.uss", ".title { width: 150px; }");
            Assert.True(assets.Reload("Assets/App/app.uss") == UiReload.Sheet, "the sheet reloads in place");
            tree.RestyleAll();
            Frame(tree, root);
            Assert.True(tree.RectW[title] == 150, "restyled: " + tree.RectW[title]);

            files.Add("Assets/App/Pages/Login/login.uxml", """
                <ui:UXML xmlns:ui="UnityEngine.UIElements">
                    <Style src="/Assets/App/app.uss" />
                    <ui:Label name="title" class="title" text="b" />
                    <ui:Label name="more" text="c" />
                </ui:UXML>
                """);
            Assert.True(assets.Reload("Assets/App/Pages/Login/login.uxml") == UiReload.Document, "the layout reloads");
            Assert.True(v.ReloadLayout("Assets/App/Pages/Login/login.uxml") == 1, "one view rebuilt");
            Assert.True(inits == 2 && hides == 1 && shows == 2, "hide, init, show again: " + inits + "/" + hides + "/" + shows);
            Assert.True(v.CurrentPage == v.StartPage && v.IsVisible(0) && tree.FindByName(v.RootOf[0], "more") >= 0, "the new layout is on screen");
            Assert.True(!tree.IsAlive(tree.Id(title)) || tree.Text[tree.FindByName(v.RootOf[0], "title")] == "b", "new elements");

            files.Add("Assets/App/row.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Label name=\"row\" text=\"2\" /></ui:UXML>");
            assets.Reload("Assets/App/row.uxml");
            Assert.True(v.ReloadLayout("Assets/App/row.uxml") == 1, "a view that uses the changed template is rebuilt");
            Assert.True(v.TopPopup == settings && v.IsVisible(settings.Slot), "the popup stays open");
            Assert.True(tree.Text[tree.FindByName(v.RootOf[settings.Slot], "row")] == "2", "with the new template");
            Assert.True(assets.Reload("Assets/App/never.uss") == UiReload.None, "a file never loaded is not reloaded");
        });
    }

    public static void RegisterWatcher()
    {
        Program.Add("views: hot reload watches the project folder and applies a saved sheet", () =>
        {
            last?.Dispose();
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nx-reload-" + Environment.ProcessId);
            string app = System.IO.Path.Combine(dir, "Assets", "App");
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(app, "Pages", "Login"));
            try
            {
                System.IO.File.WriteAllText(System.IO.Path.Combine(app, "Pages", "Login", "login.uxml"),
                    "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><Style src=\"/Assets/App/app.uss\" /><ui:Label name=\"title\" class=\"title\" text=\"a\" /></ui:UXML>");
                System.IO.File.WriteAllText(System.IO.Path.Combine(app, "app.uss"), ".title { width: 100px; }");
                var tree = new UiTree(64) { Fonts = new UiFontSet(UiFont.Create("t", 0.8f, 0.2f, 1.25f, 16)) };
                int root = tree.Create();
                tree.SetSize(root, Length.Px(390), Length.Px(844));
                var assets = new UiAssets(new DirectoryAssetSource(dir));
                var v = new AppViews(AppManifest.Parse("""{ "pages": [ "login" ] }"""), tree, root, assets);
                last = v;
                v.Start();
                int woken = 0;
                using var reload = new AppHotReload(dir, assets, v, () => System.Threading.Interlocked.Increment(ref woken));
                Assert.True(reload.Active, "the folder is watched");
                Frame(tree, root);
                int title = tree.FindByName(v.RootOf[0], "title");
                Assert.True(tree.RectW[title] == 100, "before: " + tree.RectW[title]);

                System.IO.File.WriteAllText(System.IO.Path.Combine(app, "app.uss"), ".title { width: 150px; }");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                int applied = 0;
                while (applied == 0 && sw.Elapsed.TotalSeconds < 5)
                {
                    System.Threading.Thread.Sleep(20);
                    applied = reload.Apply(sw.Elapsed.TotalSeconds);
                }

                Assert.True(applied == 1 && woken > 0, "the change was seen: " + applied + ", woken " + woken);
                Frame(tree, root);
                Assert.True(tree.RectW[title] == 150, "after: " + tree.RectW[title]);
                Assert.True(reload.Apply(sw.Elapsed.TotalSeconds) == 0, "nothing more to do");
            }
            finally
            {
                try
                {
                    System.IO.Directory.Delete(dir, true);
                }
                catch (System.IO.IOException)
                {
                }
            }
        });
    }

    private sealed class CursorLog : IUiPlatform
    {
        public readonly System.Collections.Generic.List<UiCursor> Modes = new();

        public void SetTextInput(bool active, float x, float y, float width, float height)
        {
        }

        public string? GetClipboard() => null;

        public void SetClipboard(ReadOnlySpan<char> text)
        {
        }

        public void SetCursor(UiCursor mode) => Modes.Add(mode);
    }

    private static int step1Calls;

    private static BootStepResult Step1(ref BootContext c)
    {
        step1Calls++;
        c.Progress = c.Call == 0 ? 0.5f : 1;
        return c.Call == 0 ? BootStepResult.Running : BootStepResult.Done;
    }

    private static BootStepResult Step2(ref BootContext c) => BootStepResult.Done;

    private static BootStepResult Fails(ref BootContext c)
    {
        c.Error = "no server";
        c.Details = "timeout";
        return BootStepResult.Failed;
    }

    private static BootStepResult Throws(ref BootContext c) => throw new InvalidOperationException("broken step");

    private struct Carried
    {
        public int Gold;
    }

    public static unsafe void RegisterScreens()
    {
        Program.Add("views: error and critical screens — built-in, events, «back», order", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            EventReader screens = Events<AppScreenEvent>.Subscribe();
            try
            {
                v.Start();
                Assert.True(v.ShowError("Not enough gold") && v.IsErrorVisible, "error up");
                Frame(t, root);
                int message = t.FindByName(t.LastChild[v.ScreensLayer], "message");
                Assert.True(t.Text[message] == "Not enough gold", "message text");
                Assert.True(v.Back(systemKey: true) && !v.IsErrorVisible, "«back» closes it");
                int closed = 0;
                foreach (ref readonly AppScreenEvent e in Events<AppScreenEvent>.Read(screens))
                {
                    closed += e.Action == AppScreenAction.ErrorClosed ? 1 : 0;
                }

                Assert.True(closed == 1, "ErrorClosed sent: " + closed);

                v.ShowError("again");
                int close = t.FindByName(v.ScreensLayer, "close");
                Click(t, close);
                v.Update(0);
                Assert.True(!v.IsErrorVisible, "\"close\" closes it");

                Assert.True(v.ShowCritical("Lost", "stack", canReboot: false) && v.IsCriticalVisible, "critical up");
                int reboot = t.FindByName(v.ScreensLayer, "reboot"), quit = t.FindByName(v.ScreensLayer, "quit");
                Assert.True(t.Collapsed[reboot] && !t.Collapsed[quit], "no reboot when it cannot reboot");
                Assert.True(v.Back(systemKey: true) && v.IsCriticalVisible, "«back» does nothing past it");
                v.ShowLoadingScreen();
                v.ShowError("under");
                int loading = -1, error = -1, critical = -1, k = 0;
                for (int c = t.FirstChild[v.ScreensLayer]; c >= 0; c = t.NextSibling[c], k++)
                {
                    string name = UiNames.Get(t.ElementName[c]);
                    if (name == "loading") loading = k;
                    if (name == "error") error = k;
                    if (name == "critical") critical = k;
                }

                Assert.True(loading < error && error < critical, "loading < error < critical whatever the order built: " + loading + " " + error + " " + critical);
                foreach (ref readonly AppScreenEvent e in Events<AppScreenEvent>.Read(screens))
                {
                }

                Click(t, quit);
                v.Update(0);
                AppScreenAction last = AppScreenAction.ErrorClosed;
                foreach (ref readonly AppScreenEvent e in Events<AppScreenEvent>.Read(screens))
                {
                    last = e.Action;
                }

                Assert.True(last == AppScreenAction.Quit, "quit sent");
                v.HideCritical();
                Assert.True(!v.IsCriticalVisible && v.Problems.Count == 0, "down; problems: " + string.Join("; ", v.Problems));
            }
            finally
            {
                Events<AppScreenEvent>.Unsubscribe(ref screens);
            }
        });

        Program.Add("views: signal buttons and the class send AppSignal with the name and the view", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            EventReader signals = Events<AppSignal>.Subscribe();
            try
            {
                v.TryFindPage("shop", out PageId shop);
                v.Start();
                v.SwitchToPage(shop);
                Click(t, Named(v, shop.Slot, "buy"));
                Click(t, Named(v, shop.Slot, "gift"));
                v.Update(0);
                int buy = 0, gift = 0;
                foreach (ref readonly AppSignal s in Events<AppSignal>.Read(signals))
                {
                    Assert.True(s.View == shop.Slot, "the view is known");
                    buy += s.Id == UiNames.Intern("buy") ? 1 : 0;
                    gift += s.Id == UiNames.Intern("gift") ? 1 : 0;
                }

                Assert.True(buy == 1 && gift == 1, "both: " + buy + " " + gift);
                Assert.True((t.Interact[Named(v, shop.Slot, "gift")] & UiInteract.Clickable) != 0, "a signal element is clickable");
            }
            finally
            {
                Events<AppSignal>.Unsubscribe(ref signals);
            }
        });

        Program.Add("views: a page's cursor setting goes to the platform; screens free the pointer", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            var log = new CursorLog();
            v.Platform = log;
            v.TryFindPage("world_map", out PageId world);
            v.TryFindPage("shop", out PageId shop);
            v.Start();
            Assert.True(log.Modes.Count == 0, "keep: nothing");
            v.SwitchToPage(world);
            Assert.True(log.Modes.Count == 1 && log.Modes[0] == UiCursor.Locked, "lock");
            v.ShowError("x");
            Assert.True(log.Modes[^1] == UiCursor.Visible, "free for the error screen");
            v.HideError();
            Assert.True(log.Modes[^1] == UiCursor.Locked, "locked again");
            v.SwitchToPage(shop);
            Assert.True(log.Modes[^1] == UiCursor.Visible, "unlock");
            AppManifest bad = AppManifest.Parse("""{ "pages": [ { "id": "a", "cursor": "grab" } ] }""");
            Assert.True(bad.Problems.Count == 1, "a wrong value is reported");
        });

        Program.Add("views: boot — steps polled under the loading screen, progress, then the start page", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            var boot = new AppBoot(v);
            step1Calls = 0;
            boot.Add("one", &Step1);
            boot.Add("two", &Step2);
            boot.Start();
            Assert.True(v.IsLoadingVisible && boot.State == BootState.Running, "screen up");
            boot.Update(0.1);
            Assert.True(step1Calls == 0, "nothing before the screen was drawn");
            Frame(t, root);
            boot.Update(0.2);
            Assert.True(step1Calls == 1 && Math.Abs(boot.Progress - 0.25f) < 1e-4, "half of step one = a quarter: " + boot.Progress);
            Assert.True(boot.NextWake == 0.2, "wake at once while booting");
            boot.Update(0.3);
            boot.Update(0.4);
            Assert.True(boot.State == BootState.Ready && !v.IsLoadingVisible && v.CurrentPage == v.StartPage, "ready, start page shown");
            Assert.True(double.IsPositiveInfinity(boot.NextWake), "no more wakes");

            (t, root, v) = Build();
            boot = new AppBoot(v);
            boot.Add("connect", &Fails);
            boot.Start();
            Frame(t, root);
            boot.Update(0);
            Assert.True(boot.State == BootState.Failed && v.IsCriticalVisible && !v.IsLoadingVisible, "failure: critical screen");
            Assert.True(t.Text[t.FindByName(v.ScreensLayer, "message")] == "no server" && boot.ErrorDetails == "timeout", "its message");

            (t, root, v) = Build();
            boot = new AppBoot(v);
            boot.Add("throws", &Throws);
            boot.Start();
            Frame(t, root);
            boot.Update(0);
            Assert.True(boot.State == BootState.Failed && boot.Error == "broken step" && boot.ErrorDetails!.Contains("InvalidOperationException"), "an exception is a failure");
        });

        Program.Add("restart: requests merge, the first reason wins; a carried value lives one restart", () =>
        {
            AppRestart.Request(RestartReason.Server, "maintenance");
            AppRestart.Request(RestartReason.User);
            Assert.True(AppRestart.IsRequested, "requested");
            AppCarryOver<Carried>.Set(new Carried { Gold = 70 });
            Assert.True(AppRestart.TryTake(out RestartInfo info) && info.Reason == RestartReason.Server && info.Message == "maintenance", "first reason");
            Assert.True(!AppRestart.TryTake(out _) && AppRestart.Last.Count == info.Count, "taken once");
            Assert.True(AppCarryOver<Carried>.TryTake(out Carried c) && c.Gold == 70, "carried over");
            Assert.True(!AppCarryOver<Carried>.TryTake(out _), "taken once");
            AppCarryOver<Carried>.Set(new Carried { Gold = 1 });
            AppRestart.Request(RestartReason.User);
            AppRestart.TryTake(out _);
            AppRestart.Request(RestartReason.User);
            AppRestart.TryTake(out _);
            Assert.True(!AppCarryOver<Carried>.TryTake(out _), "gone after the next restart");
        });

        Program.Add("views: a table disposed gives back its event reader", () =>
        {
            last?.Dispose();
            last = null;
            int before = EventReaders.Total;
            (UiTree t, int root, AppViews v) = Build();
            Assert.True(EventReaders.Total == before + 1, "one reader");
            v.Dispose();
            last = null;
            Assert.True(EventReaders.Total == before, "back to " + before + ": " + EventReaders.Total);
        });
    }
}
