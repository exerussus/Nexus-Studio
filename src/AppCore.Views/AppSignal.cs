using NexusStudio.AppCore.Ui;

namespace NexusStudio.AppCore.Views;

/// <summary>
/// A click on a signal button: an element with the class <c>signal-button</c> (or a <c>SignalButton</c> in UXML),
/// whose name is the signal's id. Read with <see cref="Events{T}"/>; compare <see cref="Id"/> with an interned name
/// (the generated <c>Signals</c> class holds one per signal found in the layouts).
/// </summary>
public readonly struct AppSignal
{
    /// <summary>The element's name, interned (<see cref="UiNames"/>).</summary>
    public readonly int Id;
    /// <summary>Slot of the view the element is in, -1 for a screen.</summary>
    public readonly int View;
    public readonly ElementId Element;

    public AppSignal(int id, int view, ElementId element)
    {
        Id = id;
        View = view;
        Element = element;
    }
}
