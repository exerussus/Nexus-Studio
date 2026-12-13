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

    internal static void Reset() => PlayerLength = 0;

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

    /// <summary>A restart starts from zero, unless the gold was carried over.</summary>
    internal static void Reset() => gold = AppCarryOver<int>.TryTake(out int carried) ? carried : 0;

    /// <summary>Kept over a restart the user asked for (an example of <see cref="AppCarryOver{T}"/>).</summary>
    internal static void CarryOver() => AppCarryOver<int>.Set(gold);

    internal static void Signal(AppViews views, in AppSignal s)
    {
        if (s.Id == Signals.Bonus)
        {
            gold += 10;
            ShowGold(views);
#if NX_AUDIO
            NexusStudio.AppCore.Audio.AppAudio.Play(Sounds.GameBonus);
#endif
        }
        else if (s.Id == Signals.Spend)
        {
            if (gold < 50)
            {
                views.ShowError("Not enough gold: 50 needed, " + gold.ToString(System.Globalization.CultureInfo.InvariantCulture) + " in the purse.");
                return;
            }

            gold -= 50;
            ShowGold(views);
        }
    }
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

/// <summary>The boot: two short steps under the loading screen. NX_BOOT_FAIL=1 makes the second fail (the critical screen).</summary>
internal static class Boot
{
    private static double started;

    internal static unsafe void Add(AppBoot boot)
    {
        boot.Add("Reading settings", &Settings);
        boot.Add("Connecting", &Connect);
    }

    private static BootStepResult Settings(ref BootContext c) => Wait(ref c, 0.3, null);

    private static BootStepResult Connect(ref BootContext c)
    {
        if (System.Environment.GetEnvironmentVariable("NX_BOOT_FAIL") == "1")
        {
            c.Error = "The server is not reachable.";
            c.Details = "NX_BOOT_FAIL=1 (a test of the critical screen)";
            return BootStepResult.Failed;
        }

        return Wait(ref c, 0.3, "Connecting to the server…");
    }

    /// <summary>A step that takes some time: progress follows the clock.</summary>
    private static BootStepResult Wait(ref BootContext c, double seconds, string? status)
    {
        if (c.Call == 0)
        {
            started = c.Now;
        }

        c.Status = status;
        c.Progress = (float)Math.Min(1, (c.Now - started) / seconds);
        return c.Now - started >= seconds ? BootStepResult.Done : BootStepResult.Running;
    }
}

#if NX_AUDIO
public static partial class SettingsPopup
{
    /// <summary>The sound toggle and the volume show the module's settings (changes are read in DemoApp.OnUpdate).</summary>
    static partial void OnShow(AppViews views)
    {
        if (E.Sound >= 0)
        {
            UiControls.SetToggle(views.Tree, E.Sound, !NexusStudio.AppCore.Audio.AppAudio.Muted, notify: false);
        }

        if (E.Volume >= 0)
        {
            UiControls.SetSlider(views.Tree, E.Volume, NexusStudio.AppCore.Audio.AppAudio.MasterVolume * 100, notify: false);
        }
    }
}
#endif
