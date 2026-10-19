using System;
using Avalonia.Input;
using Avalonia.Interactivity;
using AvaloniaEdit;
using TT_Lab.Assets;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.AgentLab;

/// <summary>
/// Ctrl+click or F12 on the behaviour a state names opens that behaviour, on a state or control packet the script names (execute,
/// [StartFrom], [ControlPacket]) goes to its declaration
/// </summary>
public sealed class AgentLabNavigation : IDisposable
{
    private readonly TextEditor _editor;
    private readonly Func<string, IAsset?> _resolve;
    private readonly Action<IAsset> _open;

    public AgentLabNavigation(TextEditor editor, Func<string, IAsset?> resolve, Action<IAsset> open, AgentLabTextContext? context = null)
    {
        _editor = editor;
        _resolve = resolve;
        _open = open;
        Context = context;
        _editor.TextArea.TextView.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        _editor.TextArea.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    // The script the editor's text is a part of, null when it's the whole script: what's named at a place is the script's, and only a
    // declaration in the editor's text can be gone to
    public AgentLabTextContext? Context { get; set; }

    public void Dispose()
    {
        _editor.TextArea.TextView.RemoveHandler(InputElement.PointerPressedEvent, OnPointerPressed);
        _editor.TextArea.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
    }

    /// <summary>
    /// Selects the declaration of the state or packet named at the offset or opens the behaviour referred to there, false when there's
    /// none or it can't be found
    /// </summary>
    public bool GoToDefinition(int offset)
    {
        var text = _editor.Document.Text;
        var (script, at) = Context?.InScript(text, offset) ?? (text, offset);
        if (AgentLabCompletion.GetDeclaration(script, at) is { } declaration)
        {
            var span = TextSpan.FromBounds(declaration.Start, declaration.End);
            if ((Context == null ? span : Context.ToEditor(span, text.Length)) is not { } inEditor)
            {
                return false;
            }

            _editor.Select(inEditor.Start, inEditor.Length);
            var location = _editor.Document.GetLocation(inEditor.Start);
            _editor.ScrollTo(location.Line, location.Column);
            return true;
        }

        var reference = AgentLabCompletion.GetBehaviourReference(script, at);
        if (reference == null)
        {
            return false;
        }

        var asset = _resolve(reference.Reference);
        if (asset == null)
        {
            return false;
        }

        _open(asset);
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
