using System.Reactive;
using Avalonia;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Blueprints;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A frame of the layout: a titled area grouping the nodes within it (membership is where they are), moved with them and resized
/// </summary>
internal sealed partial class GroupFrameViewModel : BlueprintItemViewModel
{
    public GroupFrameViewModel(BlueprintViewModel canvas, BlueprintGroup group) : base(canvas)
    {
        Id = group.Id;
        Show(group);
    }

    public string Id { get; }

    [Reactive]
    private string _title = string.Empty;

    // The title is being typed over: Enter renames the frame, Escape leaves it
    [Reactive]
    private bool _isRenaming;

    [Reactive]
    private string _renameText = string.Empty;

    private ReactiveCommand<object?, Unit>? _resizedCommand;

    // Nodify's resize of it ended, handing its size
    public ReactiveCommand<object?, Unit> ResizedCommand => _resizedCommand ??= ReactiveCommand.Create<object?>(_ => Canvas.ResizeFrame(this));

    public void StartRenaming()
    {
        if (!IsEditable)
        {
            return;
        }

        RenameText = Title;
        IsRenaming = true;
    }

    public void CancelRenaming() => IsRenaming = false;

    public void CommitRenaming()
    {
        if (!IsRenaming)
        {
            return;
        }

        IsRenaming = false;
        Canvas.RenameFrame(this, RenameText.Trim());
    }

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
