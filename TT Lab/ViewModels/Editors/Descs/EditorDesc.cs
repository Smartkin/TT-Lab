using System;
using System.Collections.Generic;
using System.Reflection;
using TT_Lab.Attributes;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.ViewModels.Editors.Descs;

/// <summary>
/// What makes the editor of a property: the inspector takes the desc of the property's editor key (<see cref="EditorDescRegistry.RegisterEditor"/>)
/// or type (<see cref="EditorDescRegistry.Register"/>) and asks it for the editor's view model, then gives the editor the property's
/// caption, hint, read-only state and parameters and applies its attributes, and last calls <see cref="Finish"/>
/// </summary>
/// <remarks>
/// A plugin's editor is a desc (a record deriving from this one, with a constructor taking no parameters) whose
/// <see cref="ConstructInternal"/> makes its view model, a <see cref="DocumentDataViewModel{T}"/>; TT Lab's view locator shows the plugin's
/// view of it (a <see cref="Views.Editors.DocumentBaseView{T}"/> of the plugin's editor assembly). Descs are made on the UI thread whenever an
/// editor is shown.
/// </remarks>
/// <example>
/// The sample plugin's color editor:
/// <code>
/// public sealed record NoteColorEditorDesc : EditorDesc
/// {
///     protected override DocumentNodeViewModel ConstructInternal() => new NoteColorFieldViewModel(Document, Node);
/// }
///
/// // In the editor part's entry point, the key NoteData.Color's [Editable(Editor = ...)] names
/// EditorDescRegistry.RegisterEditor("smartkin.notes/color", typeof(NoteColorEditorDesc));
/// </code>
/// </example>
public abstract partial record EditorDesc
{
    /// <summary>
    /// A desc, made by TT Lab with the constructor taking no parameters of the type registered for a key (or by a factory registered for a
    /// type), its <see cref="Document"/> and <see cref="Node"/> given
    /// </summary>
    protected EditorDesc()
    {
    }

    /// <summary>
    /// The document the editor is in
    /// </summary>
    public required DocumentViewModel Document { get; init; }

    /// <summary>
    /// The property's node the editor edits
    /// </summary>
    public required PropertyNode Node { get; init; }

    /// <summary>
    /// Whether the editor goes in the document's side pane, next to the other editors, like code and text editors that need the room
    /// </summary>
    public virtual bool ShowsInSidePane => false;

    internal DocumentNodeViewModel Construct()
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
        result.EditorParameters = Over(result.EditorParameters, EditorAttributeAppliers.ParametersOf(Node.Metadata));
        ApplyAttributeWrappers(result);
        Finish(result);
        return result;
    }

    /// <summary>
    /// What an editor of the kind sets over its property's attributes, once they're applied (its caption shown above it). Nothing by default
    /// </summary>
    /// <param name="editor">The editor <see cref="ConstructInternal"/> made</param>
    protected virtual void Finish(DocumentNodeViewModel editor)
    {
    }

    /// <summary>
    /// The editor's view model of <see cref="Node"/> in <see cref="Document"/>; by default the value's properties laid out like a class's.
    /// Parameters it gives the editor stay under the property's own, which win where they have the key
    /// </summary>
    protected virtual DocumentNodeViewModel ConstructInternal() => new DocumentModelViewModel(Document, Node)
    {
        IsConstructible = Node.Metadata?.Editable?.IsConstructible ?? false,
    };

    // What ConstructInternal gave the editor (a desc's own settings, CodeEditorDesc.ValidateCode) under the property's parameters, which say
    // otherwise where they have the key: they replaced them whole. The property's dictionary as it is when there's nothing under it
    private static Dictionary<string, object> Over(Dictionary<string, object> own, Dictionary<string, object> property)
    {
        if (own.Count == 0)
        {
            return property;
        }

        var parameters = new Dictionary<string, object>(own);
        foreach (var (key, value) in property)
        {
            parameters[key] = value;
        }

        return parameters;
    }

    // The side of the editor its caption goes on
    internal static Avalonia.Controls.Dock OrientationOf(EditableAttribute? editable)
    {
        return editable?.Orientation switch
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
    
    internal static string ToSpacedWords(string input)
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