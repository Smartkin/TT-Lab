using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaEdit;
using TT_Lab.ViewModels.Editors.Behaviour;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.AgentLab;

/// <summary>
/// F2 on a state's name, an <c>execute</c>'s target or the <c>[StartFrom]</c> argument opens a box under it for the state's new name: what
/// keeps the name from being one shows as it's typed (<see cref="BehaviourEdits.WhyNotStateName"/>), Enter renames the state everywhere
/// the script names it through the document's session of the script (one step of the history, its blueprint node following), Escape or a
/// click elsewhere leaves it
/// </summary>
internal sealed class AgentLabRename : IDisposable
{
    private readonly TextEditor _editor;
    private readonly BehaviourScriptSession _session;
    private Flyout? _box;
    private TextBox? _name;
    private TextBlock? _error;
    private string? _state;

    public AgentLabRename(TextEditor editor, BehaviourScriptSession session)
    {
        _editor = editor;
        _session = session;
        _editor.TextArea.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    // The box while it's open, which the tests type into
    internal Flyout? Box => _box;

    internal TextBox? NameBox => _name;

    internal TextBlock? ErrorText => _error;

    public void Dispose()
    {
        _editor.TextArea.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        _box?.Hide();
    }

    /// <summary>
    /// The state named at the offset (in it or right after it): a state's own name, an execute's target or the [StartFrom] argument naming a
    /// state the script has. None in a script that doesn't parse
    /// </summary>
    public static string? StateAt(AgentLabScript script, int offset)
    {
        if (script.Behaviour is not { } behaviour)
        {
            return null;
        }

        string? named = null;
        foreach (var state in behaviour.States)
        {
            if (Touches(state.NameSpan, offset))
            {
                named = state.Name;
                break;
            }

            foreach (var body in state.Bodies)
            {
                if (body.Execute is { } execute && Touches(execute.TargetSpan, offset))
                {
                    named = execute.Target;
                    break;
                }
            }

            if (named != null)
            {
                break;
            }
        }

        if (named == null && behaviour.StartFrom is { ValueSpan: { } value } start && Touches(value, offset))
        {
            named = start.Value;
        }

        return named != null && behaviour.FindState(named) != null ? named : null;
    }

    /// <summary>
    /// Opens the box for the state named at the offset, false when there's none
    /// </summary>
    public bool Start(int offset)
    {
        if (StateAt(_session.EnsureCurrent(), offset) is not { } state)
        {
            return false;
        }

        Open(state, offset);
        return true;
    }

    private static bool Touches(TextSpan span, int offset) => span.Start <= offset && offset <= span.End;

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None && Start(_editor.CaretOffset))
        {
            e.Handled = true;
        }
    }

    private void Open(string state, int offset)
    {
        _box?.Hide();
        _state = state;
        var name = new TextBox { Text = state, MinWidth = 220 };
        var error = new TextBlock { Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap, MaxWidth = 320, IsVisible = false };
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock { Text = $"Rename {state} to" });
        panel.Children.Add(name);
        panel.Children.Add(error);
        var textView = _editor.TextArea.TextView;
        var caret = _editor.TextArea.Caret;
        caret.Offset = offset;
        var place = caret.CalculateCaretRectangle().BottomLeft - textView.ScrollOffset;
        var box = new Flyout
        {
            Content = panel,
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.TopLeft,
            PlacementGravity = PopupGravity.BottomRight,
            HorizontalOffset = place.X,
            VerticalOffset = place.Y
        };
        name.TextChanged += (_, _) => ShowWhyNot();
        name.AddHandler(InputElement.KeyDownEvent, OnNameKeyDown, RoutingStrategies.Tunnel);
        box.Opened += (_, _) =>
        {
            name.Focus();
            name.SelectAll();
        };
        box.Closed += (_, _) =>
        {
            if (_box != box)
            {
                return;
            }

            _box = null;
            _name = null;
            _error = null;
            _editor.TextArea.Focus();
        };
        _box = box;
        _name = name;
        _error = error;
        box.ShowAt(textView);
    }

    // Live, so the box says why Enter doesn't rename while what's typed can't be the state's name
    private string? WhyNot()
    {
        if (_state == null || _name?.Text is not { } typed)
        {
            return "There's no state to rename";
        }

        if (typed == _state)
        {
            return string.Empty;
        }

        var reasons = BehaviourEdits.WhyNotStateName(_session.EnsureCurrent(), typed, _session.Definitions, _state);
        return reasons.Count == 0 ? null : string.Join(" ", reasons);
    }

    private void ShowWhyNot()
    {
        if (_error == null)
        {
            return;
        }

        var why = WhyNot();
        _error.Text = why ?? string.Empty;
        _error.IsVisible = !string.IsNullOrEmpty(why);
    }

    private void OnNameKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                Commit();
                break;
            case Key.Escape:
                e.Handled = true;
                _box?.Hide();
                break;
        }
    }

    private void Commit()
    {
        var why = WhyNot();
        if (why == string.Empty)
        {
            _box?.Hide();
            return;
        }

        if (why != null || _state == null || _name?.Text is not { } typed)
        {
            ShowWhyNot();
            return;
        }

        try
        {
            _session.RenameState(_state, typed);
        }
        catch (AgentLabEditException exception)
        {
            _error!.Text = exception.Message;
            _error.IsVisible = true;
            return;
        }

        _box?.Hide();
    }
}
