using Avalonia;
using ReactiveUI;
using ReactiveUI.SourceGenerators;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A node, frame or note on a blueprint's canvas: where its top left corner is, what the layout keeps (Nodify's container moves it, and
/// the drag's end writes it into the layout), how big it is and whether it's picked
/// </summary>
internal abstract partial class BlueprintItemViewModel : ReactiveObject
{
    private bool _isSelected;

    protected BlueprintItemViewModel(BlueprintViewModel canvas)
    {
        Canvas = canvas;
    }

    public BlueprintViewModel Canvas { get; }

    [Reactive]
    private Point _location;

    // A node's as the metrics work it out, a note's and a frame's their own
    [Reactive]
    private Size _size;

    // Not while the script doesn't parse: nothing is dragged or edited then
    [Reactive]
    private bool _isEditable = true;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _isSelected, value);
            this.RaisePropertyChanged(nameof(Layer));
            if (value)
            {
                Canvas.OnItemSelected(this);
            }
        }
    }

    public Rect Bounds => new(Location, Size);

    // Items of a higher layer are drawn over the others (the container's ZIndex), in the list's order within one
    public virtual int Layer => 0;
}
