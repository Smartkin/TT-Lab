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
/// A behaviour graph's blueprint of nodes (<see cref="BlueprintGraph"/>): a node per element of the script and per loose node of the
/// layout, wired the way the script wires them, and the layout's frames and notes. It follows the document's session of the script: each
/// model makes a new graph (with the layout and the empty pins put into lists, which are the canvas's own), whose nodes and pins are shown
/// by the view models of their keys, so what's picked, focused and made of the views stays through edits and typed code. A script that
/// doesn't parse locks it read-only on the last one that did, with the error and a way to it in the code, and what's wrong with a script
/// that parses marks the node and pin it's in. Picking a node scrolls the code to it and the caret in the code highlights the node it's in
/// </summary>
internal sealed partial class BlueprintViewModel : ReactiveObject, IDisposable
{
    private readonly BehaviourScriptSession _session;
    private readonly DocumentViewModel _document;
    private readonly Dictionary<BlueprintNodeKey, BlueprintNodeViewModel> _nodes = new();
    private readonly List<BlueprintNodeViewModel> _nodeList = [];
    // The node view models the last refresh made: the nodes it hadn't had before (an edit's new ones, the others kept by their keys)
    private readonly List<BlueprintNodeViewModel> _madeNodes = [];
    private readonly Dictionary<BlueprintWire, BlueprintWireViewModel> _wires = new();
    private readonly List<GroupFrameViewModel> _frames = [];
    private readonly List<CanvasNoteViewModel> _notes = [];
    // The graph the nodes show: of the session's last model that parsed
    private BlueprintGraph? _graph;
    // The empty pins put into lists: the canvas's own, never in the layout
    private IReadOnlyList<BlueprintGap> _gaps = [];
    // The pins kept shown at a new node's value: a pin shown stays shown (typing its new node's value took its row from under the pointer)
    // until its node is folded again or the canvas is opened again; the canvas's own, never in the layout
    private HashSet<BlueprintPinKey> _kept = [];
    // An edit of the canvas gives the gaps after it, which the model it makes doesn't remap
    private IReadOnlyList<BlueprintGap>? _gapsOfEdit;
    // The text the session's diagnostics are of
    private string? _diagnosedText;
    private int? _caret;
    private BlueprintNodeViewModel? _highlighted;
    private BlueprintSectionViewModel? _highlightedSection;
    private int _errorOffset;
    // A new model or layout waits for the edit or the history's step making it to be done with both
    private bool _refreshDue;
    private bool _applying;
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
        _document.History.Changed += OnHistoryChanged;
        Take(script);
    }

    // Frames first, so nodes lie over them, then nodes, then notes
    public ObservableCollection<BlueprintItemViewModel> Items { get; } = [];

    public ObservableCollection<BlueprintWireViewModel> Connections { get; } = [];

    public PendingWireViewModel PendingConnection { get; } = new();

    // In the graph's order
    public IReadOnlyList<BlueprintNodeViewModel> Nodes => _nodeList;

    public IReadOnlyList<GroupFrameViewModel> Frames => _frames;

    public IReadOnlyList<CanvasNoteViewModel> Notes => _notes;

    public IAsset? Asset { get; }

    public string Definitions => _session.Definitions;

    internal BehaviourScriptSession Session => _session;

    internal DocumentViewModel Document => _document;

    internal BlueprintGraph? Graph => _graph;

    internal IReadOnlyList<BlueprintGap> Gaps => _gaps;

    // The script doesn't parse: the nodes show the last model that did and nothing is edited
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isReadOnly;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _banner;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _status = string.Empty;

    // What's wrong with the script outside of its nodes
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

    // What the view does of Fit: frame every node
    public event Action? FitRequested;

    // The script's error or a node, the place the code puts its caret at
    public event Action<int>? ShowInCodeRequested;

    // A node picked, the place the code scrolls to without moving its caret
    public event Action<int>? RevealRequested;

    public BlueprintNodeViewModel? NodeOf(BlueprintNodeKey key) => _nodes.GetValueOrDefault(key);

    public BlueprintNodeViewModel? StateNode(string name) => NodeOf(BlueprintNodeKey.State(name));

    public BlueprintPinViewModel? PinOf(BlueprintPinKey key) => NodeOf(key.Node)?.PinOf(key);

    /// <summary>
    /// The caret of the code is at the offset: the node it's in (a command or condition before its state) and a state's body get
    /// highlighted while the graph is the text's
    /// </summary>
    public void HighlightAt(int offset)
    {
        _caret = offset;
        if (_session.Current is not { Error: null } current || _graph?.Script != current)
        {
            return;
        }

        var node = NodeAt(offset);
        var section = node?.Kind == BlueprintNodeKind.State ? node.Sections.FirstOrDefault(body => body.Syntax?.Span.Contains(offset) == true) : null;
        if (_highlighted != node)
        {
            if (_highlighted != null)
            {
                _highlighted.IsHighlighted = false;
            }

            _highlighted = node;
            if (node != null)
            {
                node.IsHighlighted = true;
            }
        }

        if (_highlightedSection != section)
        {
            if (_highlightedSection != null)
            {
                _highlightedSection.IsHighlighted = false;
            }

            _highlightedSection = section;
            if (section != null)
            {
                section.IsHighlighted = true;
            }
        }
    }

    /// <summary>
    /// A node picked: the code scrolls to it
    /// </summary>
    public void Pick(BlueprintNodeViewModel node)
    {
        if (node.Span is { } span && _graph?.Script.Text == _session.Text)
        {
            RevealRequested?.Invoke(span.Start);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CloseChoices();
        _session.ModelChanged -= OnModelChanged;
        _session.DiagnosticsChanged -= OnDiagnosticsChanged;
        _session.LayoutChanged -= OnLayoutChanged;
        _document.History.Changed -= OnHistoryChanged;
    }

    internal void OnItemSelected(BlueprintItemViewModel item)
    {
        if (item is BlueprintNodeViewModel node)
        {
            Pick(node);
        }
    }

    // The deepest node the offset is in: a command, condition or assigner before the state or starter it's in
    private BlueprintNodeViewModel? NodeAt(int offset)
    {
        BlueprintNodeViewModel? found = null;
        foreach (var node in _nodeList)
        {
            if (node.Span is not { } span || !span.Contains(offset))
            {
                continue;
            }

            if (found == null || found.Span!.Value.Length > span.Length)
            {
                found = node;
            }
        }

        return found;
    }

    private void OnModelChanged(AgentLabScript? before, AgentLabScript after, IReadOnlyDictionary<string, string> renames)
    {
        Take(after);
    }

    private void OnDiagnosticsChanged()
    {
        _diagnosedText = _session.Text;
        if (_graph != null && _graph.Script.Text == _diagnosedText && _session.Diagnostics is { } diagnostics)
        {
            ShowDiagnostics(diagnostics);
        }
    }

    // The layout of a model still to come waits for it (typing carries the layout along before the model's told, a rename from the code
    // sets the script and then the layout): shown with the script before, a renamed state lost its place and its node. A text known not to
    // parse brings no model, its layout's shown at once
    private void OnLayoutChanged()
    {
        if (_graph != null && _session.Text != _graph.Script.Text && _session.Current is not { Error: not null })
        {
            return;
        }

        RefreshSoon();
    }

    // An undo or redo is done with the script and the layout both
    private void OnHistoryChanged()
    {
        if (_refreshDue && !_applying && !_document.History.IsApplying)
        {
            Refresh();
        }
    }

    // A script that doesn't parse locks the canvas on the last one that did, which a canvas opened on it shows from the start
    private void Take(AgentLabScript script)
    {
        if (script.Error is { } error)
        {
            Lock(error);
            if (_graph == null && _session.LastGood != null)
            {
                RefreshSoon();
            }
            else if (_graph == null)
            {
                Status = "The script doesn't parse";
                EmptyText = "The script doesn't parse yet: the blueprint shows it once it does";
            }

            return;
        }

        Unlock();
        RefreshSoon();
    }

    private void RefreshSoon()
    {
        if (_applying || _document.History.IsApplying)
        {
            _refreshDue = true;
            return;
        }

        Refresh();
    }

    // The graph of the session's last model that parsed, its layout and the gaps: the nodes kept by their keys (those of the model before
    // followed to theirs in this one, BlueprintContinuity.MapOf), the gaps following them
    private void Refresh()
    {
        _refreshDue = false;
        if (_disposed || _session.LastGood is not { } script)
        {
            return;
        }

        var layout = _session.Layout ?? BlueprintLayout.Empty;
        // A rename is told against the layout the nodes were shown with: the new one has the state's place under its new name
        var before = _graph;
        var map = before != null && !ReferenceEquals(before.Script, script) ? BlueprintContinuity.MapOf(before.Script, script, before.Layout) : BlueprintKeyMaps.Same;
        _gaps = _gapsOfEdit ?? BlueprintKeyMaps.Remap(_gaps, map);
        _gapsOfEdit = null;
        if (before != null)
        {
            _kept = KeptAfter(before, map);
        }

        _graph = BlueprintGraph.Of(script, layout, _gaps, kept: _kept);
        ShowNodes(map);
        ShowWires();
        ShowFrames(layout.Groups);
        ShowNotes(layout.Comments);
        if (script.Behaviour is { } behaviour)
        {
            var states = _graph.States.Count();
            Status = $"{behaviour.Name}: {states} state{(states == 1 ? string.Empty : "s")}";
            EmptyText = null;
        }
        else
        {
            Status = "Not a behaviour";
            EmptyText = "Not a behaviour, the blueprint shows behaviours";
        }

        CanResetLayout = WhyNotResetLayout() == null;
        if (_diagnosedText == script.Text && _session.Diagnostics is { } diagnostics)
        {
            ShowDiagnostics(diagnostics);
        }

        if (_caret is { } caret)
        {
            HighlightAt(caret);
        }

        GraphShown?.Invoke();
    }

    // A new graph is shown, which the gestures waiting for it go on with
    internal event Action? GraphShown;

    // The pins kept shown under their nodes' keys in the new graph, with every pin the graph before showed of its own (not at a new node's
    // value: shown because their node was unfolded they fold with it, and undoing the unfolding folds them)
    private HashSet<BlueprintPinKey> KeptAfter(BlueprintGraph before, Func<BlueprintNodeKey, BlueprintNodeKey?> map)
    {
        var kept = new HashSet<BlueprintPinKey>();
        foreach (var pin in _kept)
        {
            if (map(pin.Node) is { } node)
            {
                kept.Add(new BlueprintPinKey(node, pin.Name));
            }
        }

        foreach (var node in before.Nodes)
        {
            if (map(node.Key) is not { } key)
            {
                continue;
            }

            foreach (var pin in node.AllPins.Where(pin => pin.Editor != BlueprintPinEditor.None && !pin.IsFolded && !pin.IsDefault))
            {
                kept.Add(new BlueprintPinKey(key, pin.Key.Name));
            }
        }

        return kept;
    }

    // A node of the new graph is shown by the view model of the old node of its kind at its place (an edit keeps the places of the nodes it
    // renumbers and puts a new one at a place of its own: an assigner put before another of the same text was taken for that one by the
    // keys), else by the one its key maps to, else by a new one
    private void ShowNodes(Func<BlueprintNodeKey, BlueprintNodeKey?> map)
    {
        var byPlace = _nodeList.ToLookup(node => (node.Kind, node.Node.Place));
        var byKey = new Dictionary<BlueprintNodeKey, BlueprintNodeViewModel>();
        foreach (var node in _nodeList)
        {
            if (map(node.Key) is { } key)
            {
                byKey.TryAdd(key, node);
            }
        }

        var takers = new Dictionary<BlueprintNodeKey, BlueprintNodeViewModel>();
        var taken = new HashSet<BlueprintNodeViewModel>();
        foreach (var model in _graph!.Nodes)
        {
            var atPlace = byPlace[(model.Kind, model.Place)].Where(node => !taken.Contains(node)).ToList();
            if ((atPlace.FirstOrDefault(node => node.Title == model.Title) ?? atPlace.FirstOrDefault()) is { } node && takers.TryAdd(model.Key, node))
            {
                taken.Add(node);
            }
        }

        foreach (var model in _graph.Nodes)
        {
            if (!takers.ContainsKey(model.Key) && byKey.TryGetValue(model.Key, out var node) && taken.Add(node))
            {
                takers[model.Key] = node;
            }
        }

        var shown = new List<BlueprintNodeViewModel>(_graph.Nodes.Count);
        _nodes.Clear();
        _madeNodes.Clear();
        foreach (var model in _graph.Nodes)
        {
            if (_nodes.ContainsKey(model.Key))
            {
                continue;
            }

            if (!takers.TryGetValue(model.Key, out var node))
            {
                node = new BlueprintNodeViewModel(this, model) { IsEditable = !IsReadOnly };
                Items.Insert(_frames.Count + shown.Count, node);
                _madeNodes.Add(node);
            }

            node.Show(model, _graph);
            _nodes[model.Key] = node;
            shown.Add(node);
        }

        foreach (var gone in _nodeList.Where(node => !_nodes.TryGetValue(node.Key, out var kept) || kept != node).ToList())
        {
            Items.Remove(gone);
            if (_highlighted == gone)
            {
                _highlighted = null;
            }
        }

        _nodeList.Clear();
        _nodeList.AddRange(shown);
    }

    // The graph's wires between the pins showing their ends, those kept that are the same
    private void ShowWires()
    {
        var wanted = new Dictionary<BlueprintWire, (BlueprintPinViewModel From, BlueprintPinViewModel To)>();
        foreach (var wire in _graph!.Wires)
        {
            if (PinOf(wire.From) is { } from && PinOf(wire.To) is { } to)
            {
                wanted.TryAdd(wire, (from, to));
            }
        }

        foreach (var (wire, shown) in _wires.ToList())
        {
            if (!wanted.TryGetValue(wire, out var pins) || pins.From != shown.From || pins.To != shown.To)
            {
                Connections.Remove(shown);
                _wires.Remove(wire);
            }
        }

        foreach (var (wire, pins) in wanted)
        {
            if (!_wires.ContainsKey(wire))
            {
                var shown = new BlueprintWireViewModel(wire, pins.From, pins.To);
                _wires[wire] = shown;
                Connections.Add(shown);
            }
        }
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

    // What's wrong with the script on the node and pin (or a state's body) it's in, every one of it; what's in no node is the canvas's
    private void ShowDiagnostics(AgentLabDiagnostics diagnostics)
    {
        if (_graph == null || diagnostics.SyntaxError != null)
        {
            return;
        }

        var nodes = new Dictionary<BlueprintNodeViewModel, List<(string, bool)>>();
        var pins = new Dictionary<BlueprintPinViewModel, List<(string, bool)>>();
        var sections = new Dictionary<BlueprintSectionViewModel, List<(string, bool)>>();
        var elsewhere = new List<string>();
        foreach (var (diagnostic, isError) in diagnostics.Errors.Select(error => (error, true)).Concat(diagnostics.Warnings.Select(warning => (warning, false))))
        {
            var problem = (diagnostic.Message, isError);
            var node = diagnostic.Offset >= 0 ? NodeAt(diagnostic.Offset) : null;
            if (node == null)
            {
                elsewhere.Add(diagnostic.Line > 0 ? $"Line {diagnostic.Line}: {diagnostic.Message}" : diagnostic.Message);
                continue;
            }

            Add(nodes, node, problem);
            var pin = node.Pins.FirstOrDefault(candidate => candidate.Pin.Site is { } site && ValueSites.SpanOf(_graph.Script, site) is { } span &&
                                                            (span.Contains(diagnostic.Offset) || (span.IsEmpty && span.Start == diagnostic.Offset)));
            if (pin != null)
            {
                Add(pins, pin, problem);
            }
            else if (node.Sections.FirstOrDefault(section => section.Syntax?.Span.Contains(diagnostic.Offset) == true) is { } section)
            {
                Add(sections, section, problem);
            }
        }

        foreach (var node in _nodeList)
        {
            node.ShowProblems(nodes.GetValueOrDefault(node));
            foreach (var pin in node.Pins)
            {
                pin.ShowProblems(pins.GetValueOrDefault(pin));
            }

            foreach (var section in node.Sections)
            {
                section.ShowProblems(sections.GetValueOrDefault(section));
            }
        }

        Problems = elsewhere.Count == 0 ? null : string.Join("\n", elsewhere);
    }

    private static void Add<T>(Dictionary<T, List<(string, bool)>> marks, T element, (string, bool) problem) where T : notnull
    {
        if (!marks.TryGetValue(element, out var list))
        {
            marks[element] = list = [];
        }

        list.Add(problem);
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
        CloseChoices();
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
            if (item is BlueprintNodeViewModel node)
            {
                if (!editable)
                {
                    node.CancelRenaming();
                }

                node.RaiseEditable();
            }
        }
    }

    internal static BlueprintPoint Round(Point point) => new((int)Math.Round(point.X), (int)Math.Round(point.Y));

    private void ShowInCode()
    {
        if (_session.EnsureCurrent().Error is { } error)
        {
            _errorOffset = error.Offset;
        }

        ShowInCodeRequested?.Invoke(_errorOffset);
    }

    /// <summary>
    /// The code shown with its caret at the node, the focus in it
    /// </summary>
    public void ShowNodeInCode(BlueprintNodeViewModel node)
    {
        if (node.Span is { } span && _graph?.Script.Text == _session.Text)
        {
            ShowInCodeRequested?.Invoke(span.Start);
        }
    }

    /// <summary>
    /// Where the behaviour's node and the state it starts in are, what Home brings into view and the canvas opens on (the behaviour's node
    /// alone where both don't fit); none without nodes
    /// </summary>
    public (Rect Behaviour, Rect? Start)? Home()
    {
        var behaviour = NodeOf(BlueprintNodeKey.Behaviour) ?? _nodeList.FirstOrDefault();
        if (behaviour == null)
        {
            return null;
        }

        var start = _graph?.Script.Behaviour?.StartState is { } state ? StateNode(state.Name)?.Bounds : null;
        return (behaviour.Bounds, start);
    }

    private void GoHome() => HomeRequested?.Invoke();

    // Home asked for: the view brings the behaviour's node and the state it starts in into view (Home)
    public event Action? HomeRequested;
}
