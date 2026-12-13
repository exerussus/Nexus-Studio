namespace NexusStudio.AppCore.Views;

public enum ViewKind : byte
{
    Page = 0,
    Popup = 1,
    Fragment = 2,
}

/// <summary>What a page does with the mouse pointer when it is shown.</summary>
public enum PageCursor : byte
{
    /// <summary>Leaves it as it is (the default).</summary>
    Keep = 0,
    /// <summary>Hidden and kept in the window (the mouse reports relative motion): game controls.</summary>
    Lock = 1,
    /// <summary>Visible and free: menus.</summary>
    Unlock = 2,
}

/// <summary>What «back» does on a page when no popup is open.</summary>
public enum PageBack : byte
{
    /// <summary>Back through the page history (the default).</summary>
    Previous = 0,
    /// <summary>Nothing: the system back key is ignored on this page (a root page).</summary>
    None = 1,
    /// <summary>Go to a set page.</summary>
    ToPage = 2,
}

/// <summary>
/// A page: a dense index into the app's view table, valid for the running app only. Store the string id
/// (<see cref="AppViews.IdOf(PageId)"/>) when it has to outlive the process.
/// </summary>
public readonly record struct PageId(int Slot)
{
    public static readonly PageId None = new(-1);
    public bool IsNone => Slot < 0;
}

/// <summary>A popup (see <see cref="PageId"/>).</summary>
public readonly record struct PopupId(int Slot)
{
    public static readonly PopupId None = new(-1);
    public bool IsNone => Slot < 0;
}

/// <summary>A fragment: a part shown in a host element of a page or popup (see <see cref="PageId"/>).</summary>
public readonly record struct FragmentId(int Slot)
{
    public static readonly FragmentId None = new(-1);
    public bool IsNone => Slot < 0;
}
