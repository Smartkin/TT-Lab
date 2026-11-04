using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Blueprints;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A node of the blueprint (<see cref="BlueprintNode"/>), kept by its key across the canvas's graphs and shown anew from each: its title, its
/// header's pins (a state's In, the behaviour's Start, the node's own output) and its rows (<see cref="BlueprintRowViewModel"/>, the pins it
/// shows with a packed argument's name above its fields' pins, a state's bodies as sections, "Show N more", Add body), where it is and how big
/// <see cref="BlueprintMetrics"/> makes it, the view's sizes being the same
/// </summary>
internal sealed partial class BlueprintNodeViewModel : BlueprintItemViewModel
{
    private readonly Dictionary<string, BlueprintPinViewModel> _pins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BlueprintGroupRowViewModel> _groups = new(StringComparer.Ordinal);
    private readonly List<BlueprintSectionViewModel> _sections = [];
    private BlueprintMoreRowViewModel? _more;
    private BlueprintAddBodyRowViewModel? _addBody;

    public BlueprintNodeViewModel(BlueprintViewModel canvas, BlueprintNode node) : base(canvas)
    {
        _node = node;
    }

    // The model shown, of the canvas's graph
    [Reactive(SetModifier = AccessModifier.Private)]
    private BlueprintNode _node;

    public BlueprintNodeKey Key => Node.Key;

    // Picked, or showing pins at a new node's value, it's drawn over the nodes it grew onto
    public override int Layer => IsSelected ? 2 : CanFold ? 1 : 0;

    public BlueprintNodeKind Kind => Node.Kind;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _title = string.Empty;

    // What the header says it is: a state, a command, a loose condition (not run), ...
    [Reactive(SetModifier = AccessModifier.Private)]
    private string _kindText = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _description;

    [Reactive(SetModifier = AccessModifier.Private)]
    private IBrush _headerBrush = Brushes.Transparent;

    // Wired nowhere: kept, not run (decision 3)
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _isLoose;

    // Why a loose node's text doesn't read
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _problem;

    // It shows pins at a new node's value, unfolded or kept shown (BlueprintGraph.Kept): its fold button folds them
    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canFold;

    [Reactive(SetModifier = AccessModifier.Private)]
    private BlueprintPinViewModel? _headerInput;

    [Reactive(SetModifier = AccessModifier.Private)]
    private BlueprintPinViewModel? _headerOutput;

    // The caret of the code is in it
    [Reactive]
    private bool _isHighlighted;

    // What's wrong with the script in it
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _problems;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _hasErrors;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _hasWarnings;

    // Its name is being typed over (F2, a double click): Enter renames it, Escape leaves it
    [Reactive]
    private bool _isRenaming;

    private string _renameText = string.Empty;

    // The name typed is checked as it's typed
    public string RenameText
    {
        get => _renameText;
        set
        {
            if (_renameText == value)
            {
                return;
            }

            this.RaiseAndSetIfChanged(ref _renameText, value);
            if (IsRenaming)
            {
                var name = value.Trim();
                RenameError = name == Title ? null : Canvas.WhyNotName(this, name);
            }
        }
    }

    // Why the name typed can't be the node's, said under it
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _renameError;

    public ObservableCollection<BlueprintRowViewModel> Rows { get; } = [];

    public IReadOnlyList<BlueprintSectionViewModel> Sections => _sections;

    // Every pin it has, shown or folded away
    public IEnumerable<BlueprintPinViewModel> Pins => _pins.Values;

    // A state's, const's or packet's of the script: the names typed on the node
    public bool CanRename => !Node.IsLoose && Kind is BlueprintNodeKind.State or BlueprintNodeKind.Const or BlueprintNodeKind.Packet;

    // Where it is in the script the canvas shows, none for a loose node's own
    public TextSpan? Span => Node.IsLoose ? null : Node.Span;

    // The node's model is shown anew: the view's connectors work their anchors out again once it's arranged
    public event Action? Shown;

    // Its view isn't in the canvas (not made yet, or taken out of it): the metrics place its pins' anchors (LazyNode), and what its view's
    // connectors write is passed over, a connector out of the canvas putting its anchor at the container's corner
    internal bool AnchorsByMetrics { get; set; }

    public BlueprintPinViewModel? PinOf(BlueprintPinKey key) => key.Node == Key ? _pins.GetValueOrDefault(key.Name) : null;

    public BlueprintPinViewModel? PinNamed(string name) => _pins.GetValueOrDefault(name);

    /// <summary>
    /// Shows the node's model of the canvas's new graph: its pins kept by their names and its sections by their places, its rows made again
    /// only where they changed
    /// </summary>
    internal void Show(BlueprintNode node, BlueprintGraph graph)
    {
        Node = node;
        Title = node.Title;
        KindText = KindOf(node);
        if (Description != node.Description)
        {
            Description = node.Description;
            this.RaisePropertyChanged(nameof(TitleTip));
        }

        IsLoose = node.IsLoose;
        Problem = node.Problem;
        var canFold = node.IsUnfolded || node.KeptCount > 0;
        if (CanFold != canFold)
        {
            CanFold = canFold;
            this.RaisePropertyChanged(nameof(Layer));
        }

        HeaderBrush = BlueprintLook.HeaderOf(node);
        Location = new Point(node.Place.X, node.Place.Y);
        var size = new Size(node.Width, node.Height);
        var anchorsMove = Size != size;
        Size = size;
        if (IsRenaming && !CanRename)
        {
            IsRenaming = false;
        }

        var kept = new HashSet<string>(StringComparer.Ordinal);
        BlueprintPinViewModel PinFor(BlueprintPin pin)
        {
            kept.Add(pin.Key.Name);
            if (_pins.TryGetValue(pin.Key.Name, out var shown))
            {
                shown.Show(pin);
            }
            else
            {
                _pins[pin.Key.Name] = shown = new BlueprintPinViewModel(this, pin);
                anchorsMove = true;
            }

            shown.ShowConnected(graph.WiresOf(pin.Key).Count > 0);
            return shown;
        }

        BlueprintPinViewModel? input = null;
        BlueprintPinViewModel? output = null;
        var rows = new List<BlueprintRowViewModel>();
        string? group = null;
        foreach (var pin in node.Pins)
        {
            if (BlueprintMetrics.InHeader(pin))
            {
                if (pin.Direction == BlueprintPinDirection.In)
                {
                    input = PinFor(pin);
                }
                else
                {
                    output = PinFor(pin);
                }

                continue;
            }

            var shown = PinFor(pin);
            if (pin.IsFolded)
            {
                continue;
            }

            if (pin.Group != null && pin.Group != group)
            {
                rows.Add(GroupRow(pin.Group));
            }

            group = pin.Group;
            rows.Add(shown);
        }

        for (var i = 0; i < node.Sections.Count; i++)
        {
            var section = node.Sections[i];
            if (_sections.Count <= i)
            {
                _sections.Add(new BlueprintSectionViewModel(this, i));
            }

            var head = _sections[i];
            BlueprintPinViewModel? condition = null;
            BlueprintPinViewModel? next = null;
            var pins = new List<BlueprintRowViewModel>();
            foreach (var pin in section.Pins)
            {
                var shown = PinFor(pin);
                if (BlueprintMetrics.InSectionHeader(pin))
                {
                    if (pin.Direction == BlueprintPinDirection.In)
                    {
                        condition = shown;
                    }
                    else
                    {
                        next = shown;
                    }
                }
                else if (!pin.IsFolded)
                {
                    pins.Add(shown);
                }
            }

            anchorsMove |= head.Condition != condition || head.Next != next;
            head.Show(section, condition, next!, node.Sections.Count);
            rows.Add(head);
            rows.AddRange(pins);
        }

        _sections.RemoveRange(node.Sections.Count, _sections.Count - node.Sections.Count);
        if (node.FoldedCount > 0)
        {
            _more ??= new BlueprintMoreRowViewModel(this);
            _more.Text = node.FoldedCount == 1 ? "Show 1 more" : $"Show {node.FoldedCount} more";
            rows.Add(_more);
        }

        if (node.Kind == BlueprintNodeKind.State)
        {
            rows.Add(_addBody ??= new BlueprintAddBodyRowViewModel(this));
        }

        foreach (var gone in _pins.Keys.Where(name => !kept.Contains(name)).ToList())
        {
            _pins.Remove(gone);
            anchorsMove = true;
        }

        anchorsMove |= HeaderInput != input || HeaderOutput != output;
        HeaderInput = input;
        HeaderOutput = output;
        anchorsMove |= SyncRows(rows);
        // Only a node whose size, rows or pins changed has its view's connectors work their anchors out again: the others' stay where they
        // are, the container's moves Nodify follows
        if (anchorsMove)
        {
            Shown?.Invoke();
        }
    }

    // The title's tooltip: what the node is (a command's or condition's description) and what's wrong in it
    public string? TitleTip => Problems == null ? Description : Description == null ? Problems : $"{Description}\n{Problems}";

    internal void ShowProblems(IReadOnlyList<(string Message, bool IsError)>? problems)
    {
        var (text, hasErrors) = BlueprintProblems.Of(problems);
        if (text == Problems && hasErrors == HasErrors)
        {
            return;
        }

        Problems = text;
        HasErrors = hasErrors;
        HasWarnings = !hasErrors && text != null;
        this.RaisePropertyChanged(nameof(TitleTip));
    }

    /// <summary>
    /// F2 or a double click on the title: the name typed over, checked as it's typed
    /// </summary>
    public void StartRenaming()
    {
        if (!CanRename || !IsEditable)
        {
            return;
        }

        _renameText = Title;
        this.RaisePropertyChanged(nameof(RenameText));
        RenameError = null;
        IsRenaming = true;
    }

    public void CancelRenaming()
    {
        IsRenaming = false;
        RenameError = null;
    }

    /// <summary>
    /// The name typed: renamed everywhere the script names it, one step; false for a name it can't have (said under it, kept typed)
    /// </summary>
    public bool CommitRenaming()
    {
        if (!IsRenaming)
        {
            return true;
        }

        var name = RenameText.Trim();
        if (name == Title)
        {
            CancelRenaming();
            return true;
        }

        if (Canvas.WhyNotName(this, name) is { } why)
        {
            RenameError = why;
            return false;
        }

        IsRenaming = false;
        RenameError = null;
        return Canvas.Rename(this, name);
    }

    // The editors follow whether the canvas can be edited
    internal void RaiseEditable()
    {
        foreach (var pin in _pins.Values)
        {
            pin.RaiseEditable();
        }
    }

    private BlueprintGroupRowViewModel GroupRow(string name)
    {
        if (!_groups.TryGetValue(name, out var row))
        {
            _groups[name] = row = new BlueprintGroupRowViewModel(this, name);
        }

        return row;
    }

    // The rows in their new order, only the ones that changed taken out and put in: a row's view stays while it does. False when they're
    // as they were
    private bool SyncRows(List<BlueprintRowViewModel> rows)
    {
        if (Rows.SequenceEqual(rows))
        {
            return false;
        }

        var wanted = rows.ToHashSet();
        for (var i = Rows.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(Rows[i]))
            {
                Rows.RemoveAt(i);
            }
        }

        for (var i = 0; i < rows.Count; i++)
        {
            if (i < Rows.Count && Rows[i] == rows[i])
            {
                continue;
            }

            var at = Rows.IndexOf(rows[i]);
            if (at >= 0)
            {
                Rows.Move(at, i);
            }
            else
            {
                Rows.Insert(i, rows[i]);
            }
        }

        return true;
    }

    private static string KindOf(BlueprintNode node)
    {
        var kind = node.Kind switch
        {
            BlueprintNodeKind.Behaviour => "Behaviour",
            BlueprintNodeKind.State => "State",
            BlueprintNodeKind.Condition => "Condition",
            BlueprintNodeKind.Command => "Command",
            BlueprintNodeKind.Packet => "Control packet",
            BlueprintNodeKind.Const => node.ConstEnum is { } enumName ? $"Const · {enumName}" : "Const",
            _ => "Assigner"
        };
        return node.IsLoose ? $"{kind} · not run" : kind;
    }

    public override string ToString() => $"Node {Key}";
}
