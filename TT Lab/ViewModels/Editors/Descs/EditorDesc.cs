using System;
using System.Collections.Generic;
using System.Reflection;
using TT_Lab.Attributes;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.ViewModels.Editors.Descs;

public abstract partial record EditorDesc
{
    public required DocumentViewModel Document { get; init; }
    public required PropertyNode Node { get; init; }

    /// <summary>
    /// Whether the editor goes in the document's side pane, next to the other editors, like code and text editors that need the room
    /// </summary>
    public virtual bool ShowsInSidePane => false;

    public DocumentNodeViewModel Construct()
    {
        var result = ConstructInternal();
        result.Orientation = OrientationOf(Node.Metadata?.Editable);
        var caption = Node.Metadata?.Editable?.Caption;
        if (string.IsNullOrEmpty(caption))
        {
            caption = ToSpacedWords(Node.Name);
        }
        result.Caption = caption;
        result.Hint = Node.Metadata?.Editable?.Hint;
        result.IsReadOnly = Node.IsReadOnly;
        result.EditorParameters = Node.Metadata?.EditorParams ?? new Dictionary<String, Object>();
        ApplyAttributeWrappers(result);
        Finish(result);
        return result;
    }

    // What an editor of the kind sets over its property's attributes
    protected virtual void Finish(DocumentNodeViewModel editor)
    {
    }

    protected virtual DocumentNodeViewModel ConstructInternal() => new DocumentModelViewModel(Document, Node)
    {
        IsConstructible = Node.Metadata?.Editable?.IsConstructible ?? false,
    };

    // The side of the editor its caption goes on: the attribute's Avalonia one while it isn't the default, else its Orientation
    internal static Avalonia.Controls.Dock OrientationOf(EditableAttribute? editable)
    {
        if (editable == null)
        {
            return Avalonia.Controls.Dock.Left;
        }

        if (editable.EditorOrientation != Avalonia.Controls.Dock.Left)
        {
            return editable.EditorOrientation;
        }

        return editable.Orientation switch
        {
            EditorOrientation.Top => Avalonia.Controls.Dock.Top,
            EditorOrientation.Right => Avalonia.Controls.Dock.Right,
            EditorOrientation.Bottom => Avalonia.Controls.Dock.Bottom,
            _ => Avalonia.Controls.Dock.Left,
        };
    }

    private void ApplyAttributeWrappers(DocumentNodeViewModel documentNode)
    {
        var wrappers = Node.Metadata?.EditorParamWrappers;
        if (wrappers == null)
        {
            return;
        }
        
        foreach (var wrapper in wrappers)
        {
            EditorAttributeAppliers.Apply(wrapper, documentNode);
        }
    }
    
    private static string ToSpacedWords(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        var spaced = SpaceSplitRegex().Replace(input, " ");
        spaced = DuplicatedSpacesRegex().Replace(spaced, " ").Trim();

        return spaced.Length > 0 ? $"{char.ToUpperInvariant(spaced[0])}{spaced[1..]}" : spaced;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\s+")]
    private static partial System.Text.RegularExpressions.Regex DuplicatedSpacesRegex();
    [System.Text.RegularExpressions.GeneratedRegex(@"(?<!^)(?=[A-Z][a-z])|(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial System.Text.RegularExpressions.Regex SpaceSplitRegex();
}