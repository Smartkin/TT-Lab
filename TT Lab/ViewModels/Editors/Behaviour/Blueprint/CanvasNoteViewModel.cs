using System;
using Avalonia;
using ReactiveUI.SourceGenerators;
using TT_Lab.Blueprints;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A note of the layout: text on the canvas, as wide as the layout says and as tall as its text
/// </summary>
public sealed partial class CanvasNoteViewModel : BlueprintItemViewModel
{
    // About the lines of a note of its width, what the minimap and Fit go by
    private const int LineHeight = 18;
    private const int CharacterWidth = 7;

    public CanvasNoteViewModel(BlueprintViewModel canvas, BlueprintComment comment) : base(canvas)
    {
        Id = comment.Id;
        Show(comment);
    }

    public string Id { get; }

    [Reactive]
    private string _text = string.Empty;

    [Reactive]
    private double _width;

    internal void Show(BlueprintComment comment)
    {
        Text = comment.Text;
        Width = comment.Width;
        Location = new Point(comment.X, comment.Y);
        var perLine = Math.Max(1, comment.Width / CharacterWidth);
        var lines = 0;
        foreach (var line in comment.Text.Split('\n'))
        {
            lines += Math.Max(1, (line.Length + perLine - 1) / perLine);
        }

        Size = new Size(comment.Width, Math.Max(1, lines) * LineHeight + 12);
    }

    internal BlueprintComment ToComment() => new(Id, Text, (int)Math.Round(Location.X), (int)Math.Round(Location.Y), (int)Math.Round(Width));

    public override string ToString() => $"Note {Text}";
}
