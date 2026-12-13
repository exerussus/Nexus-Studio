using System;
using NexusStudio.AppCore.Views;

namespace NexusStudio.AppCore.Ui.Tests;

internal static unsafe class ViewsTests
{
    private const string Manifest = """
        {
          // the first page is the start page
          "pages": [ "login", { "id": "world_map", "back": "none" }, { "id": "shop", "back": "page:world_map" } ],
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
        .Add("Assets/App/Pages/Shop/shop.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Label text=\"Shop\" /></ui:UXML>")
        .Add("Assets/App/Popups/Settings/settings.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:VisualElement name=\"panel\" /></ui:UXML>")
        .Add("Assets/App/Popups/Confirm/confirm.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:VisualElement name=\"panel\" /></ui:UXML>")
        .Add("Assets/App/Fragments/Hud/hud.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Label name=\"gold\" text=\"0\" /></ui:UXML>")
        .Add("Assets/App/Fragments/News/news.uxml", "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\"><ui:Label name=\"line\" text=\"news\" /></ui:UXML>");

    private static (UiTree Tree, int Root, AppViews Views) Build(string manifest = Manifest)
    {
        var tree = new UiTree(256) { Fonts = new UiFontSet(UiFont.Create("t", 0.8f, 0.2f, 1.25f, 16)) };
        int root = tree.Create();
        tree.SetSize(root, Length.Px(390), Length.Px(844));
        var views = new AppViews(AppManifest.Parse(manifest), tree, root, new UiAssets(Files()));
        return (tree, root, views);
    }

    private static void Frame(UiTree t, int root)
    {
        UiStyle.Update(t, root);
        UiLayout.Run(t, root, 390, 844, 1);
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

        Program.Add("views: slots, lookup, layers", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            Assert.True(v.Problems.Count == 0, "no problems: " + string.Join("; ", v.Problems));
            Assert.True(v.PageCount == 3 && v.PopupCount == 2 && v.FragmentCount == 2 && v.Count == 7, "slot ranges");
            Assert.True(v.TryFindPage("world_map", out PageId world) && world.Slot == 1 && v.IdOf(world) == "world_map", "page by id");
            Assert.True(v.TryFindPopup("confirm", out PopupId confirm) && confirm.Slot == 4, "popups come after pages");
            Assert.True(!v.TryFindPage("settings", out _) && !v.TryFindPopup("nope", out _), "a popup is not a page");
            Assert.True(v.StartPage.Slot == 0 && v.CurrentPage.IsNone, "start page; nothing on screen yet");
            Assert.True(v.BackTarget[2] == 1 && v.Back[1] == PageBack.None, "back resolved to slots");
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
            Assert.True(v.ShowPage(v.StartPage), "show the start page");
            Frame(t, root);
            int login = v.RootOf[0];
            Assert.True(login >= 0 && t.Parent[login] == v.PagesLayer && t.Display[login] == Display.Flex, "built under the pages layer, visible");
            Assert.True(t.FindByName(login, "enter") >= 0, "the layout is inside");
            Assert.True(inits == 1 && shows == 1 && hides == 0, "init then show: " + inits + "/" + shows);
            Assert.True(t.RectW[login] == 390 && t.RectH[login] == 844, "a page covers the screen");

            v.TryFindPage("world_map", out PageId world);
            v.ShowPage(world);
            Frame(t, root);
            Assert.True(t.Display[login] == Display.None && t.Display[v.RootOf[1]] == Display.Flex, "the previous page is collapsed");
            Assert.True(inits == 2 && shows == 2 && hides == 1, "hide before show: " + inits + "/" + shows + "/" + hides);
            Assert.True(v.CurrentPage == world, "current page");

            v.ShowPage(v.StartPage);
            Frame(t, root);
            Assert.True(v.RootOf[0] == login && inits == 2, "shown again: the same elements, no second init");
            Assert.True(v.ShowPage(v.StartPage) && shows == 3, "showing the current page does nothing");
        });

        Program.Add("views: popups — a stack on top of the page", () =>
        {
            (UiTree t, int root, AppViews v) = Build();
            v.ShowPage(v.StartPage);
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
            v.ShowPage(v.StartPage);

            Assert.True(v.ShowFragment(hud), "shown while the owner is off screen: the owner is built");
            Assert.True(v.RootOf[world.Slot] >= 0 && !v.Shown[world.Slot], "owner built, not shown");
            Assert.True(v.Shown[hud.Slot] && !v.IsVisible(hud.Slot) && hudShows == 0, "not visible yet, no show hook");
            int host = v.Host[hud.Slot];
            Assert.True(host >= 0 && t.Parent[v.RootOf[hud.Slot]] == host, "built in its named host");

            v.ShowPage(world);
            Assert.True(v.IsVisible(hud.Slot) && hudShows == 1, "visible with the owner");
            v.ShowPage(v.StartPage);
            Assert.True(!v.IsVisible(hud.Slot) && hudHides == 1, "hidden with the owner");
            v.ShowPage(world);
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
            Assert.True(!v.ShowPage(ghost) && v.CurrentPage.IsNone, "no layout: refused, nothing changes");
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
                v.ShowPage(v.StartPage);
                Frame(t, root);
                v.ShowPage(world);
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
                v.ShowPage(v.StartPage);
                Frame(t, root);
                v.ShowPage(world);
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
}
