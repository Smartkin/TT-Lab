using System;
using Avalonia.Input;
using Avalonia.Interactivity;
using AvaloniaEdit;
using TT_Lab.Assets.Code;
using Twinsanity.AgentLab;

namespace TT_Lab.AgentLab;

/// <summary>
/// Ctrl+click or F12 on a reference opens what it finds: the behaviour a state runs, the object, collision surface or particle system a
/// command's argument or a condition's parameter refers to. On a state or control packet the script names (execute, [StartFrom],
/// [ControlPacket]) it goes to its declaration
/// </summary>
internal sealed class AgentLabNavigation : IDisposable
{
    private readonly TextEditor _editor;
    private readonly Func<AgentLabReference, ScriptTarget?> _find;
    private readonly Action<ScriptTarget> _open;

    /// <param name="editor">The editor of the script</param>
    /// <param name="actionDefinitionsFile">The definitions that say where the script refers to something</param>
    /// <param name="find">What a reference finds, which only the editor knows, null for nothing</param>
    /// <param name="open">Opens what a reference found</param>
    public AgentLabNavigation(TextEditor editor, string actionDefinitionsFile, Func<AgentLabReference, ScriptTarget?> find, Action<ScriptTarget> open)
    {
        _editor = editor;
        ActionDefinitionsFile = actionDefinitionsFile;
        _find = find;
        _open = open;
        _editor.TextArea.TextView.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        _editor.TextArea.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    // The definitions the references are found by, others once the project's change (its engine's AgentLab additions)
    public string ActionDefinitionsFile { get; set; }

    public void Dispose()
    {
        _editor.TextArea.TextView.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
        _editor.TextArea.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
    }

    /// <summary>
    /// Selects the declaration of the state or packet named at the offset or opens what the reference there finds, false when there's
    /// none or it finds nothing
    /// </summary>
    public bool GoToDefinition(int offset)
    {
        var script = _editor.Document.Text;
        if (AgentLabCompletion.GetDeclaration(script, offset) is { } declaration)
        {
            _editor.Select(declaration.Start, declaration.End - declaration.Start);
            var location = _editor.Document.GetLocation(declaration.Start);
            _editor.ScrollTo(location.Line, location.Column);
            return true;
        }

        if (AgentLabCompletion.GetReference(script, offset, ActionDefinitionsFile) is not { } reference || _find(reference) is not { } target)
        {
            return false;
        }

        _open(target);
        return true;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var textView = _editor.TextArea.TextView;
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || !e.GetCurrentPoint(textView).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var position = textView.GetPosition(e.GetPosition(textView) + textView.ScrollOffset);
        if (position != null && GoToDefinition(_editor.Document.GetOffset(position.Value.Location)))
        {
            e.Handled = true;
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F12 && e.KeyModifiers == KeyModifiers.None && GoToDefinition(_editor.CaretOffset))
        {
            e.Handled = true;
        }
    }
}
