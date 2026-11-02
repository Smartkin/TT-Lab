using Avalonia;
using Avalonia.Media;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Blueprints;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A wire of the blueprint (<see cref="BlueprintWire"/>): from an output pin's connector to an input's, coloured by the output's type, the
/// flow's with an arrow, a const's into a pin of another type dashed
/// </summary>
internal sealed class BlueprintWireViewModel : ReactiveObject
{
    public BlueprintWireViewModel(BlueprintWire wire, BlueprintPinViewModel from, BlueprintPinViewModel to)
    {
        Wire = wire;
        From = from;
        To = to;
    }

    public BlueprintWire Wire { get; }

    public BlueprintPinViewModel From { get; }

    public BlueprintPinViewModel To { get; }

    public IBrush Brush => From.Brush;

    public bool IsFlow => From.Type.Kind == BlueprintPinKind.Flow;

    // Why a const's wire the code made into a pin of another type isn't one the canvas would make, null for a wire that fits; such a wire is
    // marked, never left out
    public string? Mismatch => Wire.Mismatch;

    public bool IsMismatched => Wire.Mismatch != null;

    public override string ToString() => $"{Wire.From} → {Wire.To}";
}

/// <summary>
/// A wire being dragged out of a pin: Nodify's pending connection tells the pin it started at, the one it's let go over and where its end is
/// on the canvas, where a node it offers goes when it's let go of over nothing
/// </summary>
internal sealed partial class PendingWireViewModel : ReactiveObject
{
    public object? Source { get; set; }

    public object? Target { get; set; }

    public Point TargetAnchor { get; set; }

    // The pin it's dragged from's colour
    [Reactive]
    private IBrush _brush = Brushes.White;
}
