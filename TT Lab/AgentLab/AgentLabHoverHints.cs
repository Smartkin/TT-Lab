using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.AgentLab;

/// <summary>
/// Tooltip with what the word under the pointer is: a keyword, an attribute, an action or condition with its parameters, a
/// field of a packed argument, an enum value, something the script declares or what a reference finds
/// </summary>
internal sealed class AgentLabHoverHints : IDisposable
{
    private readonly TextEditor _editor;
    private readonly Func<AgentLabReference, string>? _describe;
    private string? _shownWord;

    /// <param name="editor">The editor of the script or a part of it</param>
    /// <param name="actionDefinitionsFile">The definitions the hints come from</param>
    /// <param name="describe">What a reference finds (a behaviour, an object, a collision surface, a particle system) or why it finds
    /// nothing, which only the editor knows: null leaves the definitions' words of its place</param>
    /// <param name="context">The script the editor's text is a part of, null for the whole script</param>
    public AgentLabHoverHints(TextEditor editor, string actionDefinitionsFile, Func<AgentLabReference, string>? describe = null, AgentLabTextContext? context = null)
    {
        _editor = editor;
        ActionDefinitionsFile = actionDefinitionsFile;
        _describe = describe;
        Context = context;
        ToolTip.SetPlacement(_editor.TextArea, PlacementMode.Pointer);
        ToolTip.SetShowDelay(_editor.TextArea, 0);
        _editor.TextArea.TextView.PointerHover += OnPointerHover;
        _editor.TextArea.TextView.PointerHoverStopped += OnPointerHoverStopped;
        _editor.TextArea.TextEntered += OnTextEntered;
    }

    // The script the editor's text is a part of, null when it's the whole script: the hints are the script's at the place in it
    public AgentLabTextContext? Context { get; set; }

    // The definitions the hints come from, others once the project's change (its engine's AgentLab additions)
    public string ActionDefinitionsFile { get; set; }

    public void Dispose()
    {
        _editor.TextArea.TextView.PointerHover -= OnPointerHover;
        _editor.TextArea.TextView.PointerHoverStopped -= OnPointerHoverStopped;
        _editor.TextArea.TextEntered -= OnTextEntered;
        Hide();
    }

    /// <summary>
    /// The hint for the word at an offset of the editor's text, null when there's none
    /// </summary>
    public AgentLabHover? GetHover(int offset)
    {
        var text = _editor.Document.Text;
        var (script, at) = Context?.InScript(text, offset) ?? (text, offset);
        var hover = AgentLabCompletion.GetHover(script, at, ActionDefinitionsFile);
        // Navigation selects a declaration in the editor's text, and of a part of a script only one in it
        if (hover != null && AgentLabCompletion.GetDeclaration(script, at) is { } declaration &&
            (Context == null || Context.ToEditor(TextSpan.FromBounds(declaration.Start, declaration.End), text.Length) != null))
        {
            return new AgentLabHover(hover.Title, $"{hover.Description}, Ctrl+click or F12 goes to it");
        }

        if (hover?.Reference is not { } reference || _describe == null)
        {
            return hover;
        }

        // The editor knows the project, so the hint says what the reference finds or why it finds nothing
        return new AgentLabHover(hover.Title, _describe(reference), reference);
    }

    private void OnPointerHover(object? sender, PointerEventArgs e)
    {
        var textView = _editor.TextArea.TextView;
        var position = textView.GetPosition(e.GetPosition(textView) + textView.ScrollOffset);
        if (position == null)
        {
            Hide();
            return;
        }

        var offset = _editor.Document.GetOffset(position.Value.Location);
        var hover = GetHover(offset);
        if (hover == null)
        {
            Hide();
            return;
        }

        if (_shownWord == hover.Title && ToolTip.GetIsOpen(_editor.TextArea))
        {
            return;
        }

        _shownWord = hover.Title;
        ToolTip.SetTip(_editor.TextArea, CreateContent(hover));
        ToolTip.SetIsOpen(_editor.TextArea, true);
    }

    private void OnPointerHoverStopped(object? sender, PointerEventArgs e) => Hide();

    private void OnTextEntered(object? sender, TextInputEventArgs e) => Hide();

    private void Hide()
    {
        if (_shownWord == null)
        {
            return;
        }

        _shownWord = null;
        ToolTip.SetIsOpen(_editor.TextArea, false);
        ToolTip.SetTip(_editor.TextArea, null);
    }

    private static Control CreateContent(AgentLabHover hover)
    {
        var text = new TextBlock { MaxWidth = 640, TextWrapping = TextWrapping.Wrap };
        text.Inlines!.Add(new Run(hover.Title) { FontWeight = FontWeight.Bold });
        text.Inlines.Add(new LineBreak());
        text.Inlines.Add(new Run(hover.Description));
        return text;
    }
}
