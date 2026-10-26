using System;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using TT_Lab.AgentLab;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// A node editor's line of script: an AvaloniaEdit editor of a field of the blueprint (<see cref="ScriptFieldViewModel"/>, its DataContext)
/// with the script's completion, signatures, hover and Ctrl+click or F12 at the field's place (the field's <see cref="AgentLabTextContext"/>),
/// coloured like the cards' lines, what doesn't read underlined and what's said of it under it (red, a warning amber). Enter commits (Ctrl+Enter
/// for many lines), Escape closes the editor without committing, Tab goes to the next field committing this one. Ctrl+Z and Ctrl+Y undo
/// and redo what's typed while there's any, the document's history otherwise: its key bindings come before the tabs' (Avalonia asks the
/// focused element's first), which would undo the document under what's typed
/// </summary>
public sealed class InlineScriptEditor : UserControl
{
    private static readonly IImmutableSolidColorBrush FieldBackground = new ImmutableSolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));
    private static readonly IImmutableSolidColorBrush FieldBorder = new ImmutableSolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x46));
    private static readonly IImmutableSolidColorBrush FocusBorder = new ImmutableSolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xCC));
    private static readonly IImmutableSolidColorBrush PlaceholderBrush = new ImmutableSolidColorBrush(Color.FromRgb(0x6A, 0x6A, 0x78));
    private static readonly IImmutableSolidColorBrush ErrorBrush = new ImmutableSolidColorBrush(Colors.IndianRed);
    private static readonly IImmutableSolidColorBrush WarningBrush = new ImmutableSolidColorBrush(Colors.Goldenrod);

    private readonly TextEditor _editor;
    private readonly TextBlock _placeholder;
    private readonly TextBlock _message;
    private readonly Border _frame;
    private readonly ErrorUnderline _underline = new();
    private ScriptFieldViewModel? _field;
    // The text set from the field, not typed
    private bool _taking;

    public InlineScriptEditor()
    {
        _editor = new TextEditor
        {
            FontFamily = CodeEditorView.Monospace,
            FontSize = 12,
            Background = Brushes.Transparent,
            Foreground = CodeLine.BrushOf(CodeColor.Plain),
            ShowLineNumbers = false,
            WordWrap = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MinHeight = 18,
            Options = new TextEditorOptions
            {
                ConvertTabsToSpaces = true,
                AllowScrollBelowDocument = false,
                EnableHyperlinks = false,
                EnableEmailHyperlinks = false,
                HighlightCurrentLine = false
            }
        };
        _editor.TextArea.TextView.LineTransformers.Add(new CodeColorizer());
        _editor.TextArea.TextView.BackgroundRenderers.Add(_underline);
        _placeholder = new TextBlock
        {
            FontFamily = CodeEditorView.Monospace,
            FontSize = 12,
            Foreground = PlaceholderBrush,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(1, 1, 0, 0)
        };
        var text = new Grid();
        text.Children.Add(_editor);
        text.Children.Add(_placeholder);
        _frame = new Border
        {
            Background = FieldBackground,
            BorderBrush = FieldBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(4, 2),
            Child = text
        };
        _message = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(2, 2, 0, 0) };
        var panel = new StackPanel();
        panel.Children.Add(_frame);
        panel.Children.Add(_message);
        Content = panel;

        _editor.TextChanged += OnTextChanged;
        _editor.TextArea.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        _editor.TextArea.LostFocus += OnLostFocus;
        this.GetObservable(IsKeyboardFocusWithinProperty).Subscribe(focused => _frame.BorderBrush = focused ? FocusBorder : FieldBorder);
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new KeyCommand(Undo) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Y, KeyModifiers.Control), Command = new KeyCommand(Redo) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control | KeyModifiers.Shift), Command = new KeyCommand(Redo) });
    }

    internal TextEditor Editor => _editor;

    internal TextBlock MessageText => _message;

    internal AgentLabCodeCompletion? Completion { get; private set; }

    internal AgentLabHoverHints? Hints { get; private set; }

    internal AgentLabNavigation? Navigation { get; private set; }

    internal ScriptFieldViewModel? Field => _field;

    /// <summary>
    /// The focus in the field, the caret at the end of its text
    /// </summary>
    public void FocusText()
    {
        _editor.TextArea.Focus();
        _editor.CaretOffset = _editor.Document.TextLength;
    }

    // Ctrl+Z: what's typed in the field while there is any, else the document's history
    internal void Undo()
    {
        if (_editor.CanUndo)
        {
            _editor.Undo();
        }
        else
        {
            _field?.UndoDocument();
        }
    }

    internal void Redo()
    {
        if (_editor.CanRedo)
        {
            _editor.Redo();
        }
        else
        {
            _field?.RedoDocument();
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Attach(VisualRoot != null ? DataContext as ScriptFieldViewModel : null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Attach(DataContext as ScriptFieldViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Attach(null);
    }

    private void Attach(ScriptFieldViewModel? field)
    {
        if (field == _field)
        {
            return;
        }

        if (_field != null)
        {
            _field.TextReset -= OnTextReset;
            _field.PropertyChanged -= OnFieldChanged;
        }

        Completion?.Dispose();
        Hints?.Dispose();
        Navigation?.Dispose();
        Completion = null;
        Hints = null;
        Navigation = null;
        _field = field;
        if (field == null)
        {
            return;
        }

        field.TextReset += OnTextReset;
        field.PropertyChanged += OnFieldChanged;
        _editor.IsReadOnly = field.IsReadOnly;
        _editor.MaxHeight = field.IsMultiLine ? 320 : 96;
        _editor.MinHeight = field.IsMultiLine ? 120 : 18;
        Take(field.Text);
        // The script's completion, hover and navigation at the field's place, of the graph's version's definitions
        var definitions = field.Canvas.Definitions;
        Completion = new AgentLabCodeCompletion(_editor, definitions, false, field.ReferenceSuggestions, field.Context);
        Hints = new AgentLabHoverHints(_editor, definitions, field.DescribeReference, field.Context);
        Navigation = new AgentLabNavigation(_editor, definitions, field.FindReference, field.OpenTarget, field.Context);
        ShowError();
        ShowMessage();
        ShowPlaceholder();
    }

    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ScriptFieldViewModel.Context):
                if (Completion != null && Hints != null && Navigation != null)
                {
                    Completion.Context = Hints.Context = Navigation.Context = _field?.Context;
                }

                break;
            case nameof(ScriptFieldViewModel.Error):
                ShowError();
                break;
            case nameof(ScriptFieldViewModel.Message):
            case nameof(ScriptFieldViewModel.IsWarning):
                ShowMessage();
                break;
            case nameof(ScriptFieldViewModel.Placeholder):
                ShowPlaceholder();
                break;
        }
    }

    // The field's text from the script: undoing what's typed starts over from it
    private void OnTextReset()
    {
        if (_field != null)
        {
            Take(_field.Text);
        }
    }

    private void Take(string text)
    {
        _taking = true;
        try
        {
            if (_editor.Text != text)
            {
                _editor.Document.Text = text;
                _editor.CaretOffset = text.Length;
            }
        }
        finally
        {
            _taking = false;
        }

        _editor.Document.UndoStack.ClearAll();
        ShowPlaceholder();
    }

    private void OnTextChanged(object? sender, EventArgs e)
    {
        if (!_taking && _field != null)
        {
            _field.Text = _editor.Text;
        }

        ShowPlaceholder();
    }

    private void ShowError()
    {
        _underline.Error = _field?.Error;
        _editor.TextArea.TextView.InvalidateLayer(_underline.Layer);
    }

    private void ShowMessage()
    {
        var message = _field?.Message;
        _message.Text = message;
        _message.IsVisible = message != null;
        _message.Foreground = _field?.IsWarning == true ? WarningBrush : ErrorBrush;
    }

    private void ShowPlaceholder()
    {
        _placeholder.Text = _field?.Placeholder;
        _placeholder.IsVisible = _field?.Placeholder != null && _editor.Document.TextLength == 0;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_field == null || Completion?.CompletionWindow != null)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter when !_field.IsMultiLine || e.KeyModifiers == KeyModifiers.Control:
                e.Handled = true;
                if (_field is CommandsTextFieldViewModel text)
                {
                    text.List.CommitText();
                }
                else
                {
                    _field.Commit();
                }

                break;
            // A parameter hint open closes first
            case Key.Escape when Completion?.SignatureWindow == null:
                e.Handled = true;
                _field.Escape();
                break;
            case Key.Tab when !_field.IsMultiLine && (e.KeyModifiers & ~KeyModifiers.Shift) == KeyModifiers.None:
                e.Handled = true;
                _field.CommitIfItReads();
                FocusNext(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
                break;
        }
    }

    // The next or previous field of the editor it's in
    private void FocusNext(int step)
    {
        var fields = FormOf(this)?.GetVisualDescendants().OfType<InlineScriptEditor>().Where(field => field.IsEffectivelyVisible && field.IsEffectivelyEnabled).ToList();
        if (fields == null || fields.Count < 2)
        {
            return;
        }

        var index = fields.IndexOf(this);
        fields[((index + step) % fields.Count + fields.Count) % fields.Count].FocusText();
    }

    // The focus going to another field of the same editor commits what reads; elsewhere (the completion's list) it's the editor closing that
    // commits
    private void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_field == null || _editor.TextArea.IsKeyboardFocusWithin || FormOf(this) is not { } form)
            {
                return;
            }

            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Visual focused && form.IsVisualAncestorOf(focused))
            {
                _field.CommitIfItReads();
            }
        }, DispatcherPriority.Background);
    }

    // The node editor the field is a part of
    private static Control? FormOf(Visual field) => field.GetVisualAncestors().OfType<Control>().LastOrDefault(ancestor => ancestor is ConditionEditorView or CommandListView);

    // A wavy line under what keeps the text from reading, a short one where it ends too soon
    private sealed class ErrorUnderline : IBackgroundRenderer
    {
        private static readonly Pen Wave = new(ErrorBrush, 1);

        public FieldError? Error { get; set; }

        public KnownLayer Layer => KnownLayer.Selection;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (Error is not { } error || textView.Document is not { } document)
            {
                return;
            }

            var start = Math.Clamp(error.Offset, 0, document.TextLength);
            var end = Math.Clamp(start + error.Length, start, document.TextLength);
            textView.EnsureVisualLines();
            if (end > start)
            {
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, new TextSegment { StartOffset = start, EndOffset = end }))
                {
                    DrawWave(drawingContext, rect.Left, rect.Right, rect.Bottom);
                }

                return;
            }

            var place = textView.GetVisualPosition(new TextViewPosition(document.GetLocation(start)), VisualYPosition.LineBottom) - textView.ScrollOffset;
            DrawWave(drawingContext, place.X, place.X + 8, place.Y);
        }

        private static void DrawWave(DrawingContext context, double left, double right, double bottom)
        {
            var geometry = new StreamGeometry();
            using (var figure = geometry.Open())
            {
                figure.BeginFigure(new Point(left, bottom - 1), false);
                var up = true;
                for (var x = left + 2; x <= right + 0.5; x += 2, up = !up)
                {
                    figure.LineTo(new Point(x, up ? bottom - 3 : bottom - 1));
                }

                figure.EndFigure(false);
            }

            context.DrawGeometry(null, Wave, geometry);
        }
    }

    // A key binding's command of an action that can always run
    private sealed class KeyCommand(Action run) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => run();
    }
}
