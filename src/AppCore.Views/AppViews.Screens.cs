using NexusStudio.AppCore.Ui;

namespace NexusStudio.AppCore.Views;

/// <summary>The app's own screens over the views, bottom to top.</summary>
public enum AppScreen : byte
{
    /// <summary>Covers page switches and the boot; names: "status", "progress".</summary>
    Loading = 0,
    /// <summary>A message the user closes; names: "message", "close".</summary>
    Error = 1,
    /// <summary>Nothing works past it: reboot or quit; names: "title", "message", "details", "reboot", "quit".</summary>
    Critical = 2,
}

public enum AppScreenAction : byte
{
    /// <summary>The error screen was closed ("close", or «back»).</summary>
    ErrorClosed = 0,
    /// <summary>"reboot" on the critical screen: the app decides (usually a restart).</summary>
    Reboot = 1,
    /// <summary>"quit" on the critical screen.</summary>
    Quit = 2,
}

/// <summary>What the user did on a screen (<see cref="Events{T}"/>).</summary>
public readonly struct AppScreenEvent
{
    public readonly AppScreenAction Action;

    public AppScreenEvent(AppScreenAction action) => Action = action;
}

public enum AppViewAction : byte
{
    PageShown = 0,
    PopupOpened = 1,
    PopupClosed = 2,
    ErrorShown = 3,
    CriticalShown = 4,
}

/// <summary>
/// A view came or went (<see cref="Events{T}"/>): modules follow the app through it (sound, analytics) without the
/// views knowing them. <see cref="View"/> is the view's slot (<see cref="AppViews.Ids"/>), -1 for the screens.
/// </summary>
public readonly struct AppViewEvent
{
    public readonly AppViewAction Action;
    public readonly int View;

    public AppViewEvent(AppViewAction action, int view)
    {
        Action = action;
        View = view;
    }
}

/// <summary>
/// Screens in the screens layer: the app's layouts <c>Assets/App/Screens/Loading|Error|Critical/*.uxml</c> when there
/// are, otherwise plain built-in ones. Elements are found by name (see <see cref="AppScreen"/>); any may be missing.
/// A screen is built the first time it is shown and then kept collapsed. While up, it takes the pointer.
/// </summary>
public sealed partial class AppViews
{
    public const string LoadingLayoutPath = "Assets/App/Screens/Loading/loading.uxml";
    public const string ErrorLayoutPath = "Assets/App/Screens/Error/error.uxml";
    public const string CriticalLayoutPath = "Assets/App/Screens/Critical/critical.uxml";

    private const int ScreenCount = 3;
    private readonly int[] screenRoot = { -1, -1, -1 };
    private readonly bool[] screenBuilt = new bool[ScreenCount];
    private int loadingStatus = -1, loadingProgress = -1, loadingTrack = -1;
    private int errorMessage = -1, errorClose = -1;
    private int criticalTitle = -1, criticalMessage = -1, criticalDetails = -1, criticalReboot = -1, criticalQuit = -1;
    private float loadingFraction = -1;

    public static string ScreenLayoutPath(AppScreen screen) => screen switch
    {
        AppScreen.Error => ErrorLayoutPath,
        AppScreen.Critical => CriticalLayoutPath,
        _ => LoadingLayoutPath,
    };

    /// <summary>The screen is up.</summary>
    public bool IsScreenVisible(AppScreen screen) => screenRoot[(int)screen] >= 0 && !Tree.Collapsed[screenRoot[(int)screen]];

    public bool IsLoadingVisible => IsScreenVisible(AppScreen.Loading);

    public bool IsErrorVisible => IsScreenVisible(AppScreen.Error);

    public bool IsCriticalVisible => IsScreenVisible(AppScreen.Critical);

    /// <summary>Text of the loading screen's "status" element (null clears it).</summary>
    public void SetLoadingStatus(string? text)
    {
        Build(AppScreen.Loading);
        if (loadingStatus >= 0)
        {
            Tree.SetText(loadingStatus, text);
        }
    }

    /// <summary>
    /// Progress on the loading screen: the "progress" element takes this part (0..1) of its parent's width; below 0
    /// there is no progress (an empty bar; the built-in screen hides its bar).
    /// </summary>
    public void SetLoadingProgress(float fraction)
    {
        Build(AppScreen.Loading);
        loadingFraction = fraction;
        ApplyProgress();
    }

    /// <summary>Puts the loading screen up outside a page switch (the boot); <see cref="HideLoadingScreen"/> takes it down.</summary>
    public bool ShowLoadingScreen() => ShowLoading();

    public void HideLoadingScreen()
    {
        if (!IsChangingPage)
        {
            HideLoading();
        }
    }

    /// <summary>Shows the error screen with a message; "close" or «back» takes it down (<see cref="AppScreenAction.ErrorClosed"/>).</summary>
    public bool ShowError(string message)
    {
        if (!Show(AppScreen.Error))
        {
            return false;
        }

        if (errorMessage >= 0)
        {
            Tree.SetText(errorMessage, message);
        }

        Raise(AppViewAction.ErrorShown, -1);
        Platform?.SetCursor(UiCursor.Visible); // the user has to reach "close"
        return true;
    }

    /// <summary>Takes the error screen down, as "close" does.</summary>
    public void HideError()
    {
        if (IsErrorVisible)
        {
            Tree.SetCollapsed(screenRoot[(int)AppScreen.Error], true);
            ApplyPageCursor();
            Events<AppScreenEvent>.Write(new AppScreenEvent(AppScreenAction.ErrorClosed));
        }
    }

    /// <summary>
    /// The critical screen: over everything, «back» does nothing. "reboot" (hidden unless <paramref name="canReboot"/>)
    /// and "quit" send <see cref="AppScreenEvent"/>; the app decides what they do.
    /// </summary>
    public bool ShowCritical(string message, string? details = null, bool canReboot = true, string? title = null)
    {
        if (!Show(AppScreen.Critical))
        {
            return false;
        }

        if (criticalTitle >= 0 && title != null)
        {
            Tree.SetText(criticalTitle, title);
        }

        if (criticalMessage >= 0)
        {
            Tree.SetText(criticalMessage, message);
        }

        if (criticalDetails >= 0)
        {
            Tree.SetText(criticalDetails, details);
            Tree.SetCollapsed(criticalDetails, string.IsNullOrEmpty(details));
        }

        if (criticalReboot >= 0)
        {
            Tree.SetCollapsed(criticalReboot, !canReboot);
        }

        Raise(AppViewAction.CriticalShown, -1);

        Platform?.SetCursor(UiCursor.Visible);
        return true;
    }

    public void HideCritical()
    {
        if (IsCriticalVisible)
        {
            Tree.SetCollapsed(screenRoot[(int)AppScreen.Critical], true);
            ApplyPageCursor();
        }
    }

    private bool ShowLoading()
    {
        if (!Show(AppScreen.Loading))
        {
            return false;
        }

        ApplyProgress();
        return true;
    }

    private void HideLoading()
    {
        int root = screenRoot[(int)AppScreen.Loading];
        if (root >= 0)
        {
            Tree.SetCollapsed(root, true);
        }
    }

    private bool Show(AppScreen screen)
    {
        Build(screen);
        int root = screenRoot[(int)screen];
        if (root < 0)
        {
            return false;
        }

        Tree.SetCollapsed(root, false);
        return true;
    }

    private void ApplyProgress()
    {
        if (loadingProgress < 0)
        {
            return;
        }

        bool has = loadingFraction >= 0;
        if (loadingTrack >= 0)
        {
            Tree.SetCollapsed(loadingTrack, !has);
        }

        int parent = Tree.Parent[loadingProgress];
        float width = parent >= 0 ? Tree.LayoutW[parent] : 0;
        Tree.SetFixedSize(loadingProgress, has ? System.Math.Clamp(loadingFraction, 0, 1) * width : 0, float.NaN);
    }

    /// <summary>The bar of the loading screen follows its track's width once the track is laid out.</summary>
    private void UpdateProgressWidth()
    {
        if (loadingFraction >= 0 && loadingProgress >= 0 && IsLoadingVisible)
        {
            ApplyProgress();
        }
    }

    /// <summary>A click on a screen's own button; true when it was one.</summary>
    private bool RunScreenClick(int element)
    {
        if (element < 0)
        {
            return false;
        }

        if (element == errorClose && IsErrorVisible)
        {
            HideError();
            return true;
        }

        if (IsCriticalVisible && (element == criticalReboot || element == criticalQuit))
        {
            Events<AppScreenEvent>.Write(new AppScreenEvent(element == criticalReboot ? AppScreenAction.Reboot : AppScreenAction.Quit));
            return true;
        }

        return false;
    }

    private void Build(AppScreen screen)
    {
        int k = (int)screen;
        if (screenBuilt[k])
        {
            return;
        }

        screenBuilt[k] = true;
        int root = Tree.Create();
        Tree.SetElementName(root, screen switch { AppScreen.Error => "error", AppScreen.Critical => "critical", _ => "loading" });
        Tree.AddClass(root, "nexus-screen");
        Tree.SetCollapsed(root, true);
        Tree.SetInlineStyle(root, fill);

        // bottom to top: loading, error, critical, whatever order they are built in
        int before = -1;
        for (int higher = k + 1; higher < ScreenCount && before < 0; higher++)
        {
            before = screenRoot[higher];
        }

        Tree.InsertBefore(ScreensLayer, root, before);
        UxmlAsset? doc = Assets.LoadUxml(ScreenLayoutPath(screen), optional: true);
        bool builtIn = doc == null;
        doc ??= UxmlCompiler.Compile(BuiltInLayout(screen), "app-views://" + Tree.ElementName[root]);
        cloneWarnings.Clear();
        Uxml.CloneTree(Tree, root, doc, Assets, Registry, cloneWarnings);
        problems.AddRange(cloneWarnings);
        MarkActions(root);
        screenRoot[k] = root;
        switch (screen)
        {
            case AppScreen.Loading:
                loadingStatus = Tree.FindByName(root, "status");
                loadingProgress = Tree.FindByName(root, "progress");
                loadingTrack = builtIn && loadingProgress >= 0 ? Tree.Parent[loadingProgress] : -1;
                break;
            case AppScreen.Error:
                errorMessage = Tree.FindByName(root, "message");
                errorClose = Tree.FindByName(root, "close");
                break;
            case AppScreen.Critical:
                criticalTitle = Tree.FindByName(root, "title");
                criticalMessage = Tree.FindByName(root, "message");
                criticalDetails = Tree.FindByName(root, "details");
                criticalReboot = Tree.FindByName(root, "reboot");
                criticalQuit = Tree.FindByName(root, "quit");
                break;
        }

        foreach (int named in stackalloc[] { errorClose, criticalReboot, criticalQuit })
        {
            if (named >= 0)
            {
                Tree.Interact[named] |= UiInteract.Clickable;
            }
        }
    }

    /// <summary>The screens an app gets without layouts of its own: plain, dark, readable.</summary>
    private static string BuiltInLayout(AppScreen screen) => screen switch
    {
        AppScreen.Error => """
            <ui:UXML xmlns:ui="UnityEngine.UIElements">
                <ui:VisualElement style="flex-grow: 1; background-color: rgba(0, 0, 0, 0.6); justify-content: center; align-items: center; padding: 24px;">
                    <ui:VisualElement style="width: 100%; max-width: 420px; padding: 20px; border-radius: 12px; background-color: rgb(30, 36, 46);">
                        <ui:Label name="message" style="color: rgb(226, 230, 236); white-space: normal; margin-bottom: 16px;" />
                        <ui:Button name="close" text="OK" style="height: 44px; border-width: 0; border-radius: 8px; background-color: rgb(52, 60, 74); color: rgb(226, 230, 236);" />
                    </ui:VisualElement>
                </ui:VisualElement>
            </ui:UXML>
            """,
        AppScreen.Critical => """
            <ui:UXML xmlns:ui="UnityEngine.UIElements">
                <ui:VisualElement style="flex-grow: 1; background-color: rgb(12, 14, 18); justify-content: center; padding: 24px;">
                    <ui:Label name="title" text="Something went wrong" style="color: rgb(255, 120, 110); font-size: 22px; margin-bottom: 12px;" />
                    <ui:Label name="message" style="color: rgb(226, 230, 236); white-space: normal; margin-bottom: 12px;" />
                    <ui:Label name="details" style="color: rgb(140, 150, 166); font-size: 12px; white-space: normal; margin-bottom: 20px;" />
                    <ui:Button name="reboot" text="Restart" style="height: 44px; border-width: 0; border-radius: 8px; margin-bottom: 8px; background-color: rgb(86, 156, 255); color: rgb(255, 255, 255);" />
                    <ui:Button name="quit" text="Quit" style="height: 44px; border-width: 0; border-radius: 8px; background-color: rgb(52, 60, 74); color: rgb(226, 230, 236);" />
                </ui:VisualElement>
            </ui:UXML>
            """,
        _ => """
            <ui:UXML xmlns:ui="UnityEngine.UIElements">
                <ui:VisualElement style="flex-grow: 1; background-color: rgb(16, 20, 24); justify-content: center; align-items: center;">
                    <ui:Label name="status" style="color: rgb(200, 205, 210);" />
                    <ui:VisualElement style="width: 160px; height: 4px; margin-top: 12px; border-radius: 2px; background-color: rgb(40, 46, 54);">
                        <ui:VisualElement name="progress" style="height: 100%; border-radius: 2px; background-color: rgb(86, 156, 255);" />
                    </ui:VisualElement>
                </ui:VisualElement>
            </ui:UXML>
            """,
    };
}
