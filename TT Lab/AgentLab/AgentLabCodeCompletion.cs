using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using Twinsanity.AgentLab;

namespace TT_Lab.AgentLab;

/// <summary>
/// Completion list and parameter hints for behaviour scripts in a text editor
/// </summary>
/// <remarks>
/// The list opens once a word starts being typed, after the characters that start something with a known set of values
/// (attributes, <c>execute</c>, <c>if</c>, assignments) and on Ctrl+Space. Parameter hints show while the caret is within an
/// action's or a condition's parentheses and on Ctrl+Shift+Space.
/// </remarks>
internal sealed class AgentLabCodeCompletion : IDisposable
{
    private readonly TextEditor _editor;
    private readonly bool _commandsOnly;
    private readonly Func<AgentLabReferenceKind, IEnumerable<AgentLabCompletionItem>>? _references;
    private CompletionWindow? _completionWindow;
    private OverloadInsightWindow? _signatureWindow;
    // A row per suggestion as it shows and writes, made once: the library hands out the same items every time, but a project's references
    // are made anew for every list (ScriptReferences), and rows kept by the item grew by every reference in scope with each list
    private readonly Dictionary<RowKey, AgentLabCompletionData> _rows = new();
    private static readonly char[] LineEnds = ['\n', '\r'];

    /// <param name="editor">The editor of the script or a part of it</param>
    /// <param name="actionDefinitionsFile">The definitions suggested from</param>
    /// <param name="commandsOnly">Whether the script can only be a list of commands, like an object's command pack</param>
    /// <param name="references">What the script can refer to of a kind (behaviours, objects, collision surfaces, particle systems), which
    /// only the editor knows, asked where a value of the kind starts</param>
    /// <param name="context">The script the editor's text is a part of, null for the whole script</param>
    public AgentLabCodeCompletion(TextEditor editor, string actionDefinitionsFile, bool commandsOnly = false,
        Func<AgentLabReferenceKind, IEnumerable<AgentLabCompletionItem>>? references = null, AgentLabTextContext? context = null)
    {
        _editor = editor;
        ActionDefinitionsFile = actionDefinitionsFile;
        _commandsOnly = commandsOnly;
        _references = references;
        Context = context;
        _editor.TextArea.TextEntering += OnTextEntering;
        _editor.TextArea.TextEntered += OnTextEntered;
        _editor.TextArea.Caret.PositionChanged += OnCaretMoved;
        _editor.TextArea.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    internal CompletionWindow? CompletionWindow => _completionWindow;
    internal OverloadInsightWindow? SignatureWindow => _signatureWindow;

    // The list closed, whatever closed it
    internal event Action? Closed;

    // How many rows of suggestions the editor keeps, which the tests count
    internal int RowCount => _rows.Count;

    // The script the editor's text is a part of, null when it's the whole script: what's suggested and the parameters shown are the
    // script's at the caret's place in it
    public AgentLabTextContext? Context { get; set; }

    // The definitions suggested from, others once the project's change (its engine's AgentLab additions)
    public string ActionDefinitionsFile { get; set; }

    /// <summary>
    /// Opens the list for the caret's place, what Ctrl+Space does; what's picked takes the place of the text up to the end given (a field's
    /// whole text picked to pick another)
    /// </summary>
    internal void Show(int? replacingTo = null)
    {
        _completionWindow?.Close();
        ShowCompletion(_ => true, false);
        if (replacingTo is { } end && _completionWindow != null)
        {
            _completionWindow.EndOffset = Math.Max(_completionWindow.EndOffset, end);
        }
    }

    public void Dispose()
    {
        _editor.TextArea.TextEntering -= OnTextEntering;
        _editor.TextArea.TextEntered -= OnTextEntered;
        _editor.TextArea.Caret.PositionChanged -= OnCaretMoved;
        _editor.TextArea.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        _completionWindow?.Close();
        _signatureWindow?.Close();
    }

    private static bool IsIdentifierChar(char character) => char.IsLetterOrDigit(character) || character == '_';

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        e.Handled = true;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            UpdateSignature(true);
            return;
        }

        _completionWindow?.Close();
        ShowCompletion(_ => true, false);
    }

    private void OnTextEntering(object? sender, TextInputEventArgs e)
    {
        if (_completionWindow == null || string.IsNullOrEmpty(e.Text) || IsIdentifierChar(e.Text[0]))
        {
            return;
        }

        // Starting a call or ending a statement takes the selected suggestion, anything else means the word is done
        if (e.Text[0] is '(' or ';')
        {
            _completionWindow.CompletionList.RequestInsertion(e);
            return;
        }

        _completionWindow.Close();
    }

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        var character = e.Text[0];
        if (_completionWindow == null)
        {
            switch (character)
            {
                case var _ when IsIdentifierChar(character) && !char.IsAsciiDigit(character) && IsStartOfWord():
                    ShowCompletion(_ => true, true);
                    break;
                case '[':
                    ShowCompletion(_ => true, false);
                    break;
                // Within an attribute's or a state's parentheses, and where a call's parameter refers to something (a condition's object):
                // other parameters can be anything
                case '(':
                    ShowCompletion(items => items.All(IsNamedValue), false);
                    break;
                case ' ' or '=' when IsAfterValueStart():
                    ShowCompletion(_ => true, false);
                    break;
            }
        }

        if (character is '(' or ',' or ')')
        {
            UpdateSignature(character == '(');
        }
    }

    // What a place takes from a set of values: a state, a packet, an enum's value, what's referred to and the none and any of where it is
    private static bool IsNamedValue(AgentLabCompletionItem item)
    {
        return item.Kind is AgentLabCompletionKind.State or AgentLabCompletionKind.ControlPacket or AgentLabCompletionKind.EnumValue or AgentLabCompletionKind.Behaviour
                   or AgentLabCompletionKind.Object or AgentLabCompletionKind.CollisionSurface or AgentLabCompletionKind.ParticleSystem
               || item is { Kind: AgentLabCompletionKind.Keyword, Text: "none" or "any" };
    }

    // The parameter hint follows the caret: it opens once the caret is inside a call, wherever it got there from
    private void OnCaretMoved(object? sender, EventArgs e) => UpdateSignature(true);

    // The script and the caret's place in it
    private (string Script, int Offset) AtCaret()
    {
        var text = _editor.Document.Text;
        var caret = _editor.CaretOffset;
        return Context?.InScript(text, caret) ?? (text, caret);
    }

    private bool IsStartOfWord()
    {
        var (script, offset) = AtCaret();
        return offset < 2 || !IsIdentifierChar(script[offset - 2]);
    }

    // Right after the words and symbols that are followed by one of a known set of values
    private bool IsAfterValueStart()
    {
        var (script, offset) = AtCaret();
        // Lines start after a \n or a \r, like the editor's
        var lineStart = offset == 0 ? 0 : script.LastIndexOfAny(LineEnds, offset - 1) + 1;
        var before = script[lineStart..offset].TrimEnd();
        if (before.EndsWith('='))
        {
            return !before.EndsWith("==") && !before.EndsWith(">=") && !before.EndsWith("<=");
        }

        var wordStart = before.Length;
        while (wordStart > 0 && IsIdentifierChar(before[wordStart - 1]))
        {
            wordStart--;
        }

        var word = before[wordStart..];
        return word is "execute" or "if";
    }

    private void ShowCompletion(Func<IReadOnlyList<AgentLabCompletionItem>, bool> shouldShow, bool closeWhenWordIsDeleted)
    {
        var document = _editor.Document;
        var caret = _editor.CaretOffset;
        var (script, offset) = AtCaret();
        var result = AgentLabCompletion.GetCompletions(script, offset, ActionDefinitionsFile, _commandsOnly, _references);
        var items = Context == null ? result.Items : result.Items.Where(Context.Offers).ToList();
        if (items.Count == 0 || !shouldShow(items))
        {
            return;
        }

        // The word completed can't start before the editor's text
        var start = Context == null ? result.StartOffset : Math.Clamp(Context.ToEditor(result.StartOffset), 0, caret);
        var window = new CompletionWindow(_editor.TextArea)
        {
            StartOffset = start,
            CloseWhenCaretAtBeginning = closeWhenWordIsDeleted,
            MinWidth = 280
        };
        // The list inserts on any press within it by default, which includes grabbing its scroll bar. Only releasing the
        // pointer over a suggestion inserts it instead
        window.CompletionList.CompletionAcceptAction = CompletionAcceptAction.DoubleTapped;
        var listBoxWithHandler = (Control?)null;
        void AttachReleaseHandler()
        {
            var listBox = window.CompletionList.ListBox;
            if (listBox == null || listBox == listBoxWithHandler)
            {
                return;
            }

            listBox.AddHandler(InputElement.PointerReleasedEvent, OnSuggestionReleased, RoutingStrategies.Bubble, true);
            listBoxWithHandler = listBox;
        }

        AttachReleaseHandler();
        window.CompletionList.TemplateApplied += (_, _) => AttachReleaseHandler();
        window.Closed += (_, _) =>
        {
            if (_completionWindow == window)
            {
                _completionWindow = null;
            }

            Closed?.Invoke();
        };
        _completionWindow = window;
        window.Show();

        // The list box only counts its items when they change while it's shown, and the arrow keys never go past that count.
        // Filling the list before showing it left the count at zero until something got typed
        var listed = new HashSet<AgentLabCompletionData>(ReferenceEqualityComparer.Instance);
        foreach (var item in items)
        {
            var key = new RowKey(item.Text, item.Kind, item.Description, item.InsertText);
            if (!_rows.TryGetValue(key, out var row))
            {
                _rows[key] = row = new AgentLabCompletionData(item);
            }

            if (listed.Add(row))
            {
                window.CompletionList.CompletionData.Add(row);
            }
        }

        window.CompletionList.SelectItem(document.GetText(start, caret - start));
    }

    private void OnSuggestionReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left || _completionWindow == null)
        {
            return;
        }

        var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true);
        if (item?.DataContext is not ICompletionData data)
        {
            return;
        }

        _completionWindow.CompletionList.SelectedItem = data;
        _completionWindow.CompletionList.RequestInsertion(e);
    }

    private void UpdateSignature(bool open)
    {
        var (script, offset) = AtCaret();
        var signature = AgentLabCompletion.GetSignature(script, offset, ActionDefinitionsFile);
        if (signature == null)
        {
            _signatureWindow?.Close();
            return;
        }

        if (_signatureWindow == null)
        {
            if (!open)
            {
                return;
            }

            var window = new OverloadInsightWindow(_editor.TextArea)
            {
                StartOffset = _editor.CaretOffset,
                // The caret moving around within the call keeps the hint, it's closed once the caret leaves the call
                CloseAutomatically = false
            };
            window.Closed += (_, _) =>
            {
                if (_signatureWindow == window)
                {
                    _signatureWindow = null;
                }
            };
            _signatureWindow = window;
            window.Provider = new SignatureProvider(signature);
            window.Show();
            return;
        }

        _signatureWindow.Provider = new SignatureProvider(signature);
    }

    // What a suggestion's row shows and writes
    private readonly record struct RowKey(string Text, AgentLabCompletionKind Kind, string Description, string InsertText);

    private sealed class SignatureProvider(AgentLabSignature signature) : IOverloadProvider
    {
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public int SelectedIndex { get; set; }

        public int Count => 1;

        public string? CurrentIndexText => null;

        public object CurrentHeader => CreateHeader();

        public object CurrentContent => signature.Parameters.Count == 0
            ? "No parameters"
            : $"Parameter {Math.Min(signature.CurrentParameter + 1, signature.Parameters.Count)} of {signature.Parameters.Count}";

        private TextBlock CreateHeader()
        {
            var header = new TextBlock();
            var inlines = header.Inlines!;
            inlines.Add(new Run($"{(signature.Kind == AgentLabCompletionKind.Action ? "action" : "condition")} {signature.Name}("));
            for (var i = 0; i < signature.Parameters.Count; i++)
            {
                if (i > 0)
                {
                    inlines.Add(new Run(", "));
                }

                inlines.Add(i == signature.CurrentParameter
                    ? new Run(signature.Parameters[i]) { FontWeight = FontWeight.Bold, Foreground = Brushes.Gold }
                    : new Run(signature.Parameters[i]));
            }

            inlines.Add(new Run(")"));
            return header;
        }
    }
}
