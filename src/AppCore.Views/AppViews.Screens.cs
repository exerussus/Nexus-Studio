using NexusStudio.AppCore.Ui;

namespace NexusStudio.AppCore.Views;

/// <summary>
/// The loading screen in the screens layer: the app's layout <c>Assets/App/Screens/Loading/loading.uxml</c> when
/// there is one, otherwise a plain dark screen. An element named "status" in it shows <see cref="SetLoadingStatus"/>.
/// While up, it takes the pointer, so nothing under it can be clicked.
/// </summary>
public sealed partial class AppViews
{
    public const string LoadingLayoutPath = "Assets/App/Screens/Loading/loading.uxml";

    private int loadingRoot = -1, loadingStatus = -1;
    private bool loadingBuilt;

    /// <summary>The loading screen is up.</summary>
    public bool IsLoadingVisible => loadingRoot >= 0 && !Tree.Collapsed[loadingRoot];

    /// <summary>Text of the loading screen's "status" element (null clears it).</summary>
    public void SetLoadingStatus(string? text)
    {
        BuildLoading();
        if (loadingStatus >= 0)
        {
            Tree.SetText(loadingStatus, text);
        }
    }

    private bool ShowLoading()
    {
        BuildLoading();
        if (loadingRoot < 0)
        {
            return false;
        }

        Tree.SetCollapsed(loadingRoot, false);
        return true;
    }

    private void HideLoading()
    {
        if (loadingRoot >= 0)
        {
            Tree.SetCollapsed(loadingRoot, true);
        }
    }

    private void BuildLoading()
    {
        if (loadingBuilt)
        {
            return;
        }

        loadingBuilt = true;
        int root = Tree.Create();
        Tree.SetElementName(root, "loading");
        Tree.AddClass(root, "nexus-loading-screen");
        Tree.SetCollapsed(root, true);
        Tree.AppendChild(ScreensLayer, root);
        UxmlAsset? doc = Assets.LoadUxml(LoadingLayoutPath, optional: true);
        if (doc != null)
        {
            Tree.SetInlineStyle(root, fill);
            cloneWarnings.Clear();
            Uxml.CloneTree(Tree, root, doc, Assets, Registry, cloneWarnings);
            problems.AddRange(cloneWarnings);
        }
        else
        {
            Tree.SetInlineStyle(root, UssParser.ParseInline(
                "position: absolute; left: 0; top: 0; right: 0; bottom: 0; background-color: rgb(16, 20, 24); justify-content: center; align-items: center;",
                "app-views"));
            int status = Tree.Create();
            Tree.SetElementName(status, "status");
            Tree.TypeName[status] = UiNames.Intern("Label");
            Tree.AddClass(status, "unity-label");
            Tree.AddClass(status, "unity-text-element");
            Tree.HasMeasure[status] = true;
            Tree.Measure ??= UiText.Measure;
            Tree.SetInlineStyle(status, UssParser.ParseInline("color: rgb(200, 205, 210);", "app-views"));
            Tree.AppendChild(root, status);
        }

        loadingRoot = root;
        loadingStatus = Tree.FindByName(root, "status");
    }
}
