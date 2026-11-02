using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using Avalonia;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Assets;
using TT_Lab.Blueprints;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A behaviour graph's blueprint: a card per state where the layout has it, a row per body wired to the card its <c>execute</c> goes to,
/// the layout's frames and notes. It follows the document's session of the script (<see cref="BlueprintDiff"/>): a script that doesn't
/// parse locks it read-only on the last one that did, with the error and a way to it in the code, and what's wrong with a script that parses
/// marks the cards, rows and commands it's in. Picking a card or a row scrolls the code to it, the caret in the code highlights what it's
/// in, and moving cards, frames and notes is a step of the layout once the drag ends
/// </summary>
internal sealed partial class BlueprintViewModel : ReactiveObject, IDisposable
{
    private static readonly IReadOnlyDictionary<string, string> NoRenames = new Dictionary<string, string>();

    private readonly BehaviourScriptSession _session;
    private readonly DocumentViewModel _document;
    private readonly List<StateCardViewModel> _cards = [];
    private readonly Dictionary<string, StateCardViewModel> _cardsByName = new(StringComparer.Ordinal);
    private readonly List<GroupFrameViewModel> _frames = [];
    private readonly List<CanvasNoteViewModel> _notes = [];
    // The model the cards show: the session's last one that parsed
    private AgentLabScript? _shown;
    // The text the session's diagnostics are of
    private string? _diagnosedText;
    private int? _caret;
    private StateCardViewModel? _highlightedCard;
    private BodyRowViewModel? _highlightedRow;
    private BodyRowViewModel? _pickedRow;
    private int _errorOffset;
    // Placing the states the layout has no place for runs a layout of them, the same one until the script or the layout changes
    private (AgentLabScript? Script, BlueprintLayout? Layout, BlueprintLayout Placed)? _placed;
    private bool _disposed;

    public BlueprintViewModel(BehaviourScriptSession session, DocumentViewModel document, IAsset? asset)
    {
        _session = session;
        _document = document;
        Asset = asset;
        FitCommand = ReactiveCommand.Create(() => FitRequested?.Invoke());
        HomeCommand = ReactiveCommand.Create(GoHome);
        ShowInCodeCommand = ReactiveCommand.Create(ShowInCode);
        // Nodify hands its commands parameters of its own
        ItemsDragCompletedCommand = ReactiveCommand.Create<object?>(_ => CommitMoves());
        var script = session.EnsureCurrent();
        if (session.Diagnostics != null)
        {
            _diagnosedText = session.Text;
        }

        session.ModelChanged += OnModelChanged;
        session.DiagnosticsChanged += OnDiagnosticsChanged;
        session.LayoutChanged += OnLayoutChanged;
        Take(script, NoRenames);
    }

    // Frames first, so cards lie over them, then cards, then notes
    public ObservableCollection<BlueprintItemViewModel> Items { get; } = [];

    public ObservableCollection<ConnectionViewModel> Connections { get; } = [];

    public PendingConnectionViewModel PendingConnection { get; } = new();

    // In the script's order
    public IReadOnlyList<StateCardViewModel> Cards => _cards;

    public IReadOnlyList<GroupFrameViewModel> Frames => _frames;

    public IReadOnlyList<CanvasNoteViewModel> Notes => _notes;

    public IAsset? Asset { get; }

    public string Definitions => _session.Definitions;

    internal BehaviourScriptSession Session => _session;

    internal DocumentViewModel Document => _document;

    // The script doesn't parse: the cards show the last model that did and nothing is edited
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isReadOnly;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _banner;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _status = string.Empty;

    // What's wrong with the script outside of its states
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _problems;

    // What an empty canvas says
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _emptyText;

    public bool ShowsMinimap
    {
        get => Preferences.GetPreference<bool>(UiPreferences.BlueprintMinimap);
        set
        {
            if (value == ShowsMinimap)
            {
                return;
            }

            Preferences.SetPreference(UiPreferences.BlueprintMinimap, value);
            this.RaisePropertyChanged();
        }
    }

    public ReactiveCommand<Unit, Unit> FitCommand { get; }

    public ReactiveCommand<Unit, Unit> HomeCommand { get; }

    public ReactiveCommand<Unit, Unit> ShowInCodeCommand { get; }

    public ReactiveCommand<object?, Unit> ItemsDragCompletedCommand { get; }

    // What the view does of the canvas's commands: frame every card, bring an area into view
    public event Action? FitRequested;

    public event Action<Rect>? BringIntoViewRequested;

    // The script's error, the place the code puts its caret at
    public event Action<int>? ShowInCodeRequested;

    // A card or row picked, the place the code scrolls to without moving its caret
    public event Action<int>? RevealRequested;

    public StateCardViewModel? CardOf(string name) => _cardsByName.GetValueOrDefault(name);

    /// <summary>
    /// The caret of the code is at the offset: the state and body it's in get highlighted while the model is the text's
    /// </summary>
    public void HighlightAt(int offset)
    {
        _caret = offset;
        if (_session.Current is not { Error: null } current || current != _shown)
        {
            return;
        }

        var (state, body, _) = current.ElementAt(offset);
        var card = state == null ? null : CardOf(state.Name);
        var row = card != null && body != null && card.Syntax == state && body.Index < card.Rows.Count ? card.Rows[body.Index] : null;
        if (_highlightedCard != card)
        {
            if (_highlightedCard != null)
            {
                _highlightedCard.IsHighlighted = false;
            }

            _highlightedCard = card;
            if (card != null)
            {
                card.IsHighlighted = true;
            }
        }

        if (_highlightedRow != row)
        {
            if (_highlightedRow != null)
            {
                _highlightedRow.IsHighlighted = false;
            }

            _highlightedRow = row;
            if (row != null)
            {
                row.IsHighlighted = true;
            }
        }
    }

    /// <summary>
    /// A card picked: the code scrolls to its state
    /// </summary>
    public void PickCard(StateCardViewModel card)
    {
        Pick(null);
        Reveal(card, card.Offset);
    }

    /// <summary>
    /// A row picked: it's the canvas's picked row and the code scrolls to its body
    /// </summary>
    public void PickRow(BodyRowViewModel row)
    {
        Pick(row);
        Reveal(row.Card, row.Syntax?.Span.Start ?? row.Card.Offset);
    }

    public BodyRowViewModel? PickedRow => _pickedRow;

    /// <summary>
    /// Opens the behaviour the card's state runs as its child (a name, a string or a number finding one), what Ctrl+click on it in the code
    /// opens
    /// </summary>
    public void OpenChild(StateCardViewModel card)
    {
        if (card.IsObjectSlot || card.Script is not { } script || card.Syntax?.Child is not { Reference: not null } child ||
            AgentLabCompletion.GetReference(script.Text, child.Span.Start, Definitions) is not { } reference || FindReference(reference) is not { } target)
        {
            return;
        }

        OpenTarget(target);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CloseEditor();
        _session.ModelChanged -= OnModelChanged;
        _session.DiagnosticsChanged -= OnDiagnosticsChanged;
        _session.LayoutChanged -= OnLayoutChanged;
    }

    internal void OnItemSelected(BlueprintItemViewModel item)
    {
        if (_pickedRow != null && item is StateCardViewModel card && _pickedRow.Card != card && !_pickedRow.Card.IsSelected)
        {
            Pick(null);
        }
    }

    internal void AddCard(StateCardViewModel card)
    {
        card.IsEditable = !IsReadOnly;
        Items.Insert(_frames.Count + _cards.Count, card);
        _cards.Add(card);
    }

    internal void RemoveCard(StateCardViewModel card)
    {
        if (_editing?.Card == card)
        {
            CloseEditor(_editing);
        }

        Items.Remove(card);
        _cards.Remove(card);
        foreach (var row in card.Rows)
        {
            ForgetRow(row);
        }

        if (_highlightedCard == card)
        {
            _highlightedCard = null;
        }
    }

    // A row no card shows any more (its card gone, its body taken out): its wire and the field typed in its place go with it and it's neither
    // highlighted nor picked
    internal void ForgetRow(BodyRowViewModel row)
    {
        if (_editing?.Row == row)
        {
            CloseEditor(_editing);
        }

        if (row.Connection != null)
        {
            Connections.Remove(row.Connection);
            row.Connection = null;
        }

        if (_highlightedRow == row)
        {
            _highlightedRow = null;
        }

        if (_pickedRow == row)
        {
            _pickedRow = null;
        }
    }

    // The cards in the script's order after a diff
    internal void SetCards(IReadOnlyList<StateCardViewModel> cards)
    {
        _cards.Clear();
        _cards.AddRange(cards);
        _cardsByName.Clear();
        foreach (var card in cards)
        {
            _cardsByName[card.Name] = card;
        }
    }

    /// <summary>
    /// The layout with every state of the script the cards show placed: the graph's own, the states it has no place for placed around them
    /// </summary>
    internal BlueprintLayout PlacedLayout()
    {
        var script = _session.LastGood;
        var layout = _session.Layout;
        if (_placed is { } placed && ReferenceEquals(placed.Script, script) && ReferenceEquals(placed.Layout, layout))
        {
            return placed.Placed;
        }

        var made = _session.PlacedLayout();
        _placed = (script, layout, made);
        return made;
    }

    // A rename undone or redone is one too: its card stays
    private void OnModelChanged(AgentLabScript? before, AgentLabScript after, IReadOnlyDictionary<string, string> renames)
    {
        if (renames.Count == 0 && _shown != null && after.Error == null)
        {
            renames = BlueprintContinuity.Renames(_shown, after);
        }

        Take(after, renames);
    }

    private void OnDiagnosticsChanged()
    {
        _diagnosedText = _session.Text;
        if (_shown != null && _shown.Text == _diagnosedText && _session.Diagnostics is { } diagnostics)
        {
            ShowDiagnostics(diagnostics);
        }
    }

    private void OnLayoutChanged() => ShowLayout();

    // A script that doesn't parse locks the cards on the last one that did, which a canvas opened on it shows from the start
    private void Take(AgentLabScript script, IReadOnlyDictionary<string, string> renames)
    {
        if (script.Error is { } error)
        {
            Lock(error);
            if (_shown == null && _session.LastGood is { } good)
            {
                Show(good, NoRenames);
            }
            else if (_shown == null)
            {
                Status = "The script doesn't parse";
                EmptyText = "The script doesn't parse yet: the blueprint shows it once it does";
            }

            return;
        }

        Unlock();
        Show(script, renames);
    }

    private void Show(AgentLabScript script, IReadOnlyDictionary<string, string> renames)
    {
        _shown = script;
        BlueprintDiff.Apply(this, script, renames);
        if (script.Behaviour is { } behaviour)
        {
            Status = $"{behaviour.Name}: {_cards.Count} state{(_cards.Count == 1 ? string.Empty : "s")}";
            EmptyText = _cards.Count == 0 ? "The behaviour has no states" : null;
        }
        else
        {
            Status = "Not a behaviour";
            EmptyText = "Not a behaviour, the blueprint shows behaviours";
        }

        ShowLayout();
        ShowPriorities();
        if (_diagnosedText == script.Text && _session.Diagnostics is { } diagnostics)
        {
            ShowDiagnostics(diagnostics);
        }

        if (_caret is { } caret)
        {
            HighlightAt(caret);
        }
    }

    private void ShowDiagnostics(AgentLabDiagnostics diagnostics)
    {
        if (_shown == null || diagnostics.SyntaxError != null)
        {
            return;
        }

        var elsewhere = BlueprintDiff.Mark(this, _shown, diagnostics);
        Problems = elsewhere.Count == 0 ? null : string.Join("\n", elsewhere);
        RecheckEditor();
    }

    private void Lock(AgentLabSyntaxError error)
    {
        _errorOffset = error.Offset;
        Banner = $"Line {error.Line}, column {error.Column}: {error.Message}. The blueprint shows the script as it last parsed.";
        if (IsReadOnly)
        {
            return;
        }

        IsReadOnly = true;
        CloseEditor();
        SetEditable(false);
    }

    private void Unlock()
    {
        Banner = null;
        if (!IsReadOnly)
        {
            return;
        }

        IsReadOnly = false;
        SetEditable(true);
    }

    private void SetEditable(bool editable)
    {
        foreach (var item in Items)
        {
            item.IsEditable = editable;
        }
    }

    // The cards where the layout places them, the layout's frames and notes by their IDs
    private void ShowLayout()
    {
        var placed = PlacedLayout();
        foreach (var card in _cards)
        {
            if (placed.PositionOf(card.Name) is { } position)
            {
                card.Location = new Point(position.X, position.Y);
            }
        }

        var layout = _session.Layout ?? BlueprintLayout.Empty;
        ShowFrames(layout.Groups);
        ShowNotes(layout.Comments);
    }

    private void ShowFrames(IReadOnlyList<BlueprintGroup> groups)
    {
        var frames = _frames.ToDictionary(frame => frame.Id, StringComparer.Ordinal);
        foreach (var group in groups)
        {
            if (frames.Remove(group.Id, out var frame))
            {
                frame.Show(group);
                continue;
            }

            frame = new GroupFrameViewModel(this, group) { IsEditable = !IsReadOnly };
            Items.Insert(_frames.Count, frame);
            _frames.Add(frame);
        }

        foreach (var gone in frames.Values)
        {
            Items.Remove(gone);
            _frames.Remove(gone);
        }
    }

    private void ShowNotes(IReadOnlyList<BlueprintComment> comments)
    {
        var notes = _notes.ToDictionary(note => note.Id, StringComparer.Ordinal);
        foreach (var comment in comments)
        {
            if (notes.Remove(comment.Id, out var note))
            {
                note.Show(comment);
                continue;
            }

            note = new CanvasNoteViewModel(this, comment) { IsEditable = !IsReadOnly };
            Items.Add(note);
            _notes.Add(note);
        }

        foreach (var gone in notes.Values)
        {
            Items.Remove(gone);
            _notes.Remove(gone);
        }
    }

    // What the drag moved, one step of the layout: the states the layout placed by itself become the graph's own with it
    private void CommitMoves()
    {
        if (IsReadOnly)
        {
            return;
        }

        var layout = PlacedLayout();
        var moved = new List<string>();
        foreach (var card in _cards)
        {
            var place = Round(card.Location);
            if (layout.PositionOf(card.Name) != place)
            {
                layout = layout.WithState(card.Name, place);
                moved.Add(card.Name);
            }
        }

        var groups = _frames.Select(frame => frame.ToGroup()).ToList();
        var comments = _notes.Select(note => note.ToComment()).ToList();
        var framesMoved = groups.Where(group => layout.Groups.FirstOrDefault(old => old.Id == group.Id) is not { } old || old != group).ToList();
        var notesMoved = comments.Count(comment => layout.Comments.FirstOrDefault(old => old.Id == comment.Id) is not { } old || old != comment);
        layout = layout with { Groups = groups, Comments = comments };
        var parts = new List<string>();
        if (moved.Count > 0)
        {
            parts.Add(moved.Count == 1 ? moved[0] : $"{moved.Count} cards");
        }

        if (framesMoved.Count > 0)
        {
            parts.Add(framesMoved.Count == 1 ? $"frame {framesMoved[0].Title}" : $"{framesMoved.Count} frames");
        }

        if (notesMoved > 0)
        {
            parts.Add(notesMoved == 1 ? "a note" : $"{notesMoved} notes");
        }

        if (parts.Count > 0)
        {
            _session.ApplyLayout($"Moved {string.Join(" and ", parts)}", layout);
        }

        // Whole pixels, the layout's
        ShowLayout();
    }

    internal static BlueprintPoint Round(Point point) => new((int)Math.Round(point.X), (int)Math.Round(point.Y));

    private void Pick(BodyRowViewModel? row)
    {
        if (_pickedRow == row)
        {
            return;
        }

        if (_pickedRow != null)
        {
            _pickedRow.IsSelected = false;
        }

        _pickedRow = row;
        if (row != null)
        {
            row.IsSelected = true;
        }
    }

    // Only into the text the cards show: while what was typed last isn't parsed, their places are another text's
    private void Reveal(StateCardViewModel card, int offset)
    {
        if (card.Script != null && card.Script.Text == _session.Text)
        {
            RevealRequested?.Invoke(offset);
        }
    }

    private void ShowInCode()
    {
        if (_session.EnsureCurrent().Error is { } error)
        {
            _errorOffset = error.Offset;
        }

        ShowInCodeRequested?.Invoke(_errorOffset);
    }

    private void GoHome()
    {
        if ((_cards.FirstOrDefault(card => card.IsStart) ?? _cards.FirstOrDefault()) is { } start)
        {
            BringIntoViewRequested?.Invoke(start.Bounds);
        }
    }
}
