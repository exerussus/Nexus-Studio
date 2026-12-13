using System;
using NexusStudio.AppCore.Ui;
using NexusStudio.AppCore.Views;

namespace NexusStudio.AppDemo;

// The views' code: hooks of the generated partial classes (Views, LoginPage, WorldPage, SettingsPopup, HudFragment
// come from Assets/App/app.json and the layouts; E holds the named elements of each layout).

public static partial class LoginPage
{
    /// <summary>The name typed on the login page, kept in a buffer: no string per login.</summary>
    internal static readonly char[] Player = new char[32];
    internal static int PlayerLength;

    internal static void Enter(AppViews views)
    {
        ReadOnlySpan<char> name = UiControls.GetTextFieldValue(views.Tree, E.Player).Trim();
        PlayerLength = Math.Min(name.Length, Player.Length);
        name.Slice(0, PlayerLength).CopyTo(Player);
        views.SetLoadingStatus("Entering the world…");
        views.SwitchToPage(WorldPage.Id, withScreen: true);
    }
}

public static partial class WorldPage
{
    private static int gold;
    private static readonly char[] Line = new char[64];

    static partial void OnInit(AppViews views) => views.ShowFragment(HudFragment.Id);

    static partial void OnShow(AppViews views)
    {
        Span<char> b = Line;
        int n = Text.Put(b, 0, "Hello, ");
        n = Text.Put(b, n, LoginPage.PlayerLength > 0 ? LoginPage.Player.AsSpan(0, LoginPage.PlayerLength) : "player");
        views.Tree.SetTextChars(E.Greeting, b.Slice(0, n));
        ShowGold(views);
    }

    internal static void Add(AppViews views)
    {
        gold++;
        ShowGold(views);
    }

    internal static void LogOut(AppViews views)
    {
        views.SetLoadingStatus("Leaving…");
        views.SwitchToPage(LoginPage.Id, withScreen: true);
    }

    private static void ShowGold(AppViews views)
    {
        Span<char> b = Line;
        gold.TryFormat(b, out int w, default, System.Globalization.CultureInfo.InvariantCulture);
        views.Tree.SetTextChars(E.Counter, b.Slice(0, w));
        if (HudFragment.E.Gold >= 0 && views.RootOf[HudFragment.Id.Slot] >= 0)
        {
            int n = Text.Put(b, 0, "Gold: ");
            gold.TryFormat(b.Slice(n), out w, default, System.Globalization.CultureInfo.InvariantCulture);
            views.Tree.SetTextChars(HudFragment.E.Gold, b.Slice(0, n + w));
        }
    }
}

internal static class Text
{
    public static int Put(Span<char> b, int at, ReadOnlySpan<char> s)
    {
        int n = Math.Min(s.Length, b.Length - at);
        s.Slice(0, n).CopyTo(b.Slice(at));
        return at + n;
    }
}
