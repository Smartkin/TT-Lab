using ReactiveUI;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A body's <c>execute</c>: a wire from its row's pin to the card of the state it goes to
/// </summary>
internal sealed class ConnectionViewModel : ReactiveObject
{
    public ConnectionViewModel(BodyRowViewModel source, StateCardViewModel target)
    {
        Source = source;
        Target = target;
    }

    public BodyRowViewModel Source { get; }

    public StateCardViewModel Target { get; }

    public override string ToString() => $"{Source.Card.Name}[{Source.Index}] → {Target.Name}";
}

/// <summary>
/// A wire being dragged out of a pin: Nodify's pending connection tells the pin it started at and the one it's let go over
/// </summary>
internal sealed class PendingConnectionViewModel : ReactiveObject
{
    public object? Source { get; set; }

    public object? Target { get; set; }
}
