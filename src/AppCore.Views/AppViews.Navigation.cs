using System;
using System.Collections.Generic;
using NexusStudio.AppCore.Ui;

namespace NexusStudio.AppCore.Views;

/// <summary>
/// Navigation: actions from layout classes, page switches with a history for «back», popups closed on a page
/// switch, and transitions under the loading screen.
/// </summary>
public sealed unsafe partial class AppViews
{
    /// <summary>Pages remembered for «back»; the oldest is dropped beyond this.</summary>
    public const int HistoryCapacity = 8;

    public const string BackClass = "to-back-page__navigation";

    /// <summary>A click on an element with this class sends <see cref="AppSignal"/> with the element's name.</summary>
    public const string SignalClass = "signal-button";

    private enum ActionKind
    {
        ToPage = 1,
        OpenPopup = 2,
        Back = 3,
        Signal = 4,
    }

    private enum Phase : byte
    {
        Idle,
        /// <summary>The loading screen is up; the switch happens at the next update, after it was drawn.</summary>
        Covering,
        /// <summary>The page is switched; the screen stays until its minimum time is over.</summary>
        Holding,
    }

    // action classes: interned class name → kind << 16 | target slot
    private readonly Dictionary<int, int> actionByClass = new();
    private EventReader clicks;

    // history: slots of pages to go back to, oldest first
    private readonly int[] history;
    private int historyCount;

    private Phase phase;
    private int target = -1;
    private bool targetIsBack;
    private double holdUntil, lastNow;
    private int pending = -1;
    private bool pendingScreen, pendingIsBack;

    /// <summary>Minimum time the loading screen stays up during a transition, in seconds.</summary>
    public double LoadingMinSeconds = 0.4;

    /// <summary>Platform services for the page's cursor setting (usually the surface's: <c>surface.Input.Platform</c>).</summary>
    public IUiPlatform? Platform;

    /// <summary>A page switch under the loading screen is in progress.</summary>
    public bool IsChangingPage => phase != Phase.Idle;

    /// <summary>Pages «back» would go through, oldest first.</summary>
    public ReadOnlySpan<int> History => history.AsSpan(0, historyCount);

    /// <summary>When <see cref="Update"/> must run again (a transition step), +∞ when nothing waits.</summary>
    public double NextWake => phase switch
    {
        Phase.Covering => lastNow,
        Phase.Holding => holdUntil,
        _ => double.PositiveInfinity,
    };

    // ------------------------------------------------------------------ start, switching

    /// <summary>Shows the start page (the first in app.json). Nothing goes to the history.</summary>
    public bool Start()
    {
        if (!CurrentPage.IsNone || PageCount == 0)
        {
            return !CurrentPage.IsNone;
        }

        return Swap(0, false);
    }

    /// <summary>
    /// Goes to the page; the page left goes to the history and open popups close. With
    /// <paramref name="withScreen"/> the loading screen covers the switch: it is drawn first (the first
    /// <see cref="Update"/> after the host drew the tree builds and switches the page), and the screen stays at least
    /// <see cref="LoadingMinSeconds"/> from then.
    /// A request during such a transition waits and runs after it (the last one wins), under the same screen.
    /// </summary>
    public bool SwitchToPage(PageId page, bool withScreen = false) => Navigate(page.Slot, withScreen, false);

    /// <summary>Back to the last page of the history; the entry is taken off, the page left is not put on it (A→B→C, back, back = A).</summary>
    public bool SwitchToPrevPage(bool withScreen = false) => historyCount > 0 && Navigate(history[historyCount - 1], withScreen, true);

    /// <summary>
    /// «Back», the same for a layout button and the system key: an open popup closes; otherwise the page's
    /// back setting — previous page, a set page, or (none) nothing for the system key and the previous page for a
    /// layout button. Ignored while a transition runs.
    /// </summary>
    public bool Back(bool systemKey = false)
    {
        if (phase != Phase.Idle)
        {
            return false;
        }

        if (IsCriticalVisible)
        {
            return true; // nothing goes past it
        }

        if (IsErrorVisible)
        {
            HideError();
            return true;
        }

        if (popupCount > 0)
        {
            return CloseTopPopup();
        }

        int page = CurrentPage.Slot;
        if (page < 0)
        {
            return false;
        }

        return BackAction[page] switch
        {
            PageBack.ToPage when BackTarget[page] >= 0 => SwitchToPage(new PageId(BackTarget[page])),
            PageBack.None when systemKey => false,
            _ => SwitchToPrevPage(),
        };
    }

    /// <summary>
    /// Runs actions of clicks on this tree and the steps of a transition. Call once per update, after the app's own
    /// click handlers (an action runs after them), and wake the loop at <see cref="NextWake"/>.
    /// </summary>
    public void Update(double now)
    {
        lastNow = now;
        foreach (ref readonly UiClick c in Events<UiClick>.Read(clicks))
        {
            if (c.Tree == Tree.TreeId && Tree.IsAlive(c.Element) && !RunScreenClick(c.Element.Index))
            {
                RunAction(c.Element.Index, c.Target.Index);
            }
        }

        UpdateProgressWidth();

        // the page is built once the screen is on the display: the host clears Tree.Changed when it draws
        if (phase == Phase.Covering && !Tree.Changed)
        {
            if (!Swap(target, targetIsBack))
            {
                HideLoading();
                phase = Phase.Idle;
                return;
            }

            phase = Phase.Holding;
            holdUntil = now + LoadingMinSeconds;
        }

        if (phase == Phase.Holding && now >= holdUntil)
        {
            // requests that came during the transition run under the same screen
            while (pending >= 0)
            {
                int next = pending;
                bool back = pendingIsBack;
                pending = -1;
                if (back)
                {
                    next = historyCount > 0 ? history[historyCount - 1] : -1;
                }

                if (next >= 0 && next != CurrentPage.Slot)
                {
                    Swap(next, back);
                }
            }

            HideLoading();
            phase = Phase.Idle;
        }
    }

    private bool Navigate(int slot, bool withScreen, bool isBack)
    {
        if (!IsKind(slot, ViewKind.Page))
        {
            return false;
        }

        if (phase != Phase.Idle)
        {
            pending = slot;
            pendingScreen |= withScreen;
            pendingIsBack = isBack;
            return true;
        }

        if (slot == CurrentPage.Slot)
        {
            return true;
        }

        if (!withScreen)
        {
            return Swap(slot, isBack);
        }

        if (!ShowLoading())
        {
            return Swap(slot, isBack);
        }

        phase = Phase.Covering;
        target = slot;
        targetIsBack = isBack;
        pendingScreen = false;
        return true;
    }

    /// <summary>The switch itself: build the page, close popups, hide the old page, update the history, show the new one.</summary>
    private bool Swap(int slot, bool isBack)
    {
        if (!Mount(slot))
        {
            return false;
        }

        while (popupCount > 0)
        {
            CloseTopPopup();
        }

        int previous = CurrentPage.Slot;
        if (previous >= 0)
        {
            SetVisible(previous, false);
        }

        CommitHistory(previous, slot, isBack);
        CurrentPage = new PageId(slot);
        SetVisible(slot, true);
        ApplyPageCursor();
        Raise(AppViewAction.PageShown, slot);
        return true;
    }

    /// <summary>The current page's cursor setting; a locked cursor waits while an error or critical screen is up.</summary>
    private void ApplyPageCursor()
    {
        int page = CurrentPage.Slot;
        if (Platform == null || page < 0 || Cursor[page] == PageCursor.Keep)
        {
            return;
        }

        bool locked = Cursor[page] == PageCursor.Lock && !IsErrorVisible && !IsCriticalVisible;
        Platform.SetCursor(locked ? UiCursor.Locked : UiCursor.Visible);
    }

    private void CommitHistory(int from, int to, bool isBack)
    {
        if (isBack && historyCount > 0 && history[historyCount - 1] == to)
        {
            historyCount--;
            return;
        }

        if (from < 0)
        {
            return;
        }

        if (historyCount == history.Length)
        {
            Array.Copy(history, 1, history, 0, historyCount - 1);
            historyCount--;
        }

        history[historyCount++] = from;
    }

    // ------------------------------------------------------------------ actions

    private void BuildActions()
    {
        for (int s = 0; s < PageCount; s++)
        {
            actionByClass[UiNames.Intern("to-" + Ids[s].ToLowerInvariant() + "__navigation")] = (int)ActionKind.ToPage << 16 | s;
        }

        for (int s = PageCount; s < PageCount + PopupCount; s++)
        {
            actionByClass[UiNames.Intern("open-" + Ids[s].ToLowerInvariant() + "__navigation")] = (int)ActionKind.OpenPopup << 16 | s;
        }

        actionByClass[UiNames.Intern(BackClass)] = (int)ActionKind.Back << 16;
        actionByClass[UiNames.Intern(SignalClass)] = (int)ActionKind.Signal << 16;
    }

    /// <summary>The action of an element's classes, -1 = none.</summary>
    private int ActionOf(int element)
    {
        foreach (int c in Tree.ClassesOf(element))
        {
            if (actionByClass.TryGetValue(c, out int action))
            {
                return action;
            }
        }

        return -1;
    }

    /// <summary>Elements of a new layout with an action class become clickable (a card, a dimmer), buttons already are.</summary>
    private void MarkActions(int root)
    {
        int e = root;
        while (true)
        {
            if ((Tree.Interact[e] & UiInteract.Clickable) == 0 && ActionOf(e) >= 0)
            {
                Tree.Interact[e] |= UiInteract.Clickable;
            }

            if (Tree.FirstChild[e] >= 0)
            {
                e = Tree.FirstChild[e];
                continue;
            }

            while (e != root && Tree.NextSibling[e] < 0)
            {
                e = Tree.Parent[e];
            }

            if (e == root)
            {
                return;
            }

            e = Tree.NextSibling[e];
        }
    }

    /// <summary>
    /// The clicked element's action. The click goes to the nearest clickable element, so a control inside a card
    /// keeps it. «Back» on an element that is not a button is a dimmer: only a click on it, not inside it, counts.
    /// </summary>
    private void RunAction(int element, int hit)
    {
        int action = ActionOf(element);
        if (action < 0)
        {
            return;
        }

        var kind = (ActionKind)(action >> 16);
        int slot = action & 0xFFFF;
        switch (kind)
        {
            case ActionKind.ToPage:
                SwitchToPage(new PageId(slot));
                break;
            case ActionKind.OpenPopup:
                OpenPopup(new PopupId(slot));
                break;
            case ActionKind.Back:
                if (Tree.Control[element] == UiControl.Button || hit == element)
                {
                    Back();
                }

                break;
            case ActionKind.Signal:
                Events<AppSignal>.Write(new AppSignal(Tree.ElementName[element], ViewOf(element), Tree.Id(element)));
                break;
        }
    }

    /// <summary>The slot of the view an element belongs to (the nearest view root above it), -1 for none.</summary>
    public int ViewOf(int element)
    {
        for (int e = element; e >= 0; e = Tree.Parent[e])
        {
            if (e == PagesLayer || e == PopupsLayer || e == ScreensLayer)
            {
                return -1;
            }

            for (int s = 0; s < Count; s++)
            {
                if (RootOf[s] == e)
                {
                    return s;
                }
            }
        }

        return -1;
    }
}
