using Avalonia;
using ReactiveUI.SourceGenerators;
using TT_Lab.Blueprints;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A frame of the layout: a titled area grouping the cards within it (membership is where they are), moved with them and resized
/// </summary>
public sealed partial class GroupFrameViewModel : BlueprintItemViewModel
{
    public GroupFrameViewModel(BlueprintViewModel canvas, BlueprintGroup group) : base(canvas)
    {
        Id = group.Id;
        Show(group);
    }

    public string Id { get; }

    [Reactive]
    private string _title = string.Empty;

    internal void Show(BlueprintGroup group)
    {
        Title = group.Title;
        Location = new Point(group.X, group.Y);
        Size = new Size(group.Width, group.Height);
    }

    // What the layout keeps of it as it is on the canvas
    internal BlueprintGroup ToGroup() => new(Id, Title, (int)System.Math.Round(Location.X), (int)System.Math.Round(Location.Y),
        (int)System.Math.Round(Size.Width), (int)System.Math.Round(Size.Height));

    public override string ToString() => $"Frame {Title}";
}
