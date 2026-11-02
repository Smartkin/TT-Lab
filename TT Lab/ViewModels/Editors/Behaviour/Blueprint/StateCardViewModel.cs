using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using Avalonia;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Blueprints;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A state's card: its name and Start badge, its child behaviour or object slot and attributes, its control packet, the comment lines above
/// it and a row per body. The card's sizes are <see cref="BlueprintMetrics"/>' (its view's are the same), so the layout's places fit it,
/// but for its packet's editor expanded and a part typed in its place, which grow it (a row's, or the card's own: its child, its object slot,
/// the condition of an 'if' body being added, <see cref="Editing"/>)
/// </summary>
internal sealed partial class StateCardViewModel : BlueprintItemViewModel
{
    // What the card shows of the script: the state's text and the comments above it. A card whose state's text is the same in a new model
    // only takes the new model's spans
    private string? _shownText;
    private ScriptFieldViewModel? _editing;

    public StateCardViewModel(BlueprintViewModel canvas, string name) : base(canvas)
    {
        _name = name;
    }

    [Reactive]
    private string _name;

    [Reactive]
    private bool _isStart;

    // The child behaviour as it's written, or the object slot it runs instead
    [Reactive]
    private string? _child;

    [Reactive]
    private string? _childHint;

    [Reactive]
    private bool _isObjectSlot;

    [Reactive]
    private bool _hasChips;

    [Reactive]
    private bool _isInterrupting;

    [Reactive]
    private string? _packet;

    [Reactive]
    private string? _packetSharedWith;

    [Reactive]
    private string? _packetHint;

    // The comment lines right above the state, the first three
    [Reactive]
    private string? _description;

    [Reactive]
    private double _descriptionHeight;

    [Reactive]
    private bool _endsBehaviour;

    // Where the card's input connector is on the canvas, which connections go to
    [Reactive]
    private Point _inputAnchor;

    // The caret of the code is in the state
    [Reactive]
    private bool _isHighlighted;

    // What's wrong with the state that no row or command of it has
    [Reactive]
    private string? _problems;

    [Reactive]
    private bool _hasErrors;

    [Reactive]
    private bool _hasWarnings;

    public ObservableCollection<BodyRowViewModel> Rows { get; } = [];

    /// <summary>
    /// The field typed in the place of one of the card's own parts (its child, its object slot, a new body's condition), none for none: the
    /// canvas has one open at a time
    /// </summary>
    public ScriptFieldViewModel? Editing
    {
        get => _editing;
        internal set
        {
            if (_editing == value)
            {
                return;
            }

            _editing = value;
            this.RaisePropertyChanged();
            RaiseChips();
        }
    }

    // The child's or slot's field shows on the chips' line, which shows for it while the state has no chips
    public bool ShowsChips => HasChips || _editing is { Part: FieldPart.Child or FieldPart.Slot };

    public bool ShowsChildChip => Child != null && _editing is not { Part: FieldPart.Child or FieldPart.Slot };

    // The model the card shows and its state in it
    internal AgentLabScript? Script { get; private set; }

    internal StateSyntax? Syntax { get; private set; }

    internal bool HasProblems => Problems != null;

    // Where the state starts in the text the card shows
    internal int Offset => Syntax?.Span.Start ?? 0;

    internal void Show(AgentLabScript script, StateSyntax state, BehaviourSyntax behaviour)
    {
        Script = script;
        var shown = ShownText(script, state);
        if (shown == _shownText && Syntax != null && Rows.Count == state.Bodies.Count)
        {
            Syntax = state;
            for (var i = 0; i < Rows.Count; i++)
            {
                Rows[i].Retarget(state.Bodies[i]);
            }
        }
        else
        {
            _shownText = shown;
            Syntax = state;
            ShowState(script, state);
        }

        IsStart = behaviour.StartState == state;
        ShowPacket(behaviour, state);
        ShowPacketEditor(behaviour);
        // The field typed in the card's place reads its place in the script the card shows now, closed once it isn't there
        if (_editing is { } field && !field.Follow())
        {
            Canvas.CloseEditor(field);
        }
    }

    private void ShowState(AgentLabScript script, StateSyntax state)
    {
        Name = state.Name;
        if (state.ObjectSlot is { } slot)
        {
            Child = $"{SlotLabel}{slot.Value}";
            ChildHint = AgentLabCompletion.GetHover(slot.Value ?? string.Empty, 0, Canvas.Definitions) is { } hover
                ? hover.Description
                : $"Runs the object's behaviour of slot {slot.Value}";
            IsObjectSlot = true;
        }
        else if (state.Child.Reference is { } reference)
        {
            Child = script.Text.Substring(state.Child.Span.Start, state.Child.Span.Length);
            ChildHint = $"Runs {reference} as its child behaviour while the state lasts\nCtrl+click opens it";
            IsObjectSlot = false;
        }
        else
        {
            Child = null;
            ChildHint = null;
            IsObjectSlot = false;
        }

        IsInterrupting = state.Interrupting != null;
        HasChips = Child != null || IsInterrupting;
        RaiseChips();
        var lines = state.LeadingComments.Take(BlueprintMetrics.MaxDescriptionLines).Select(comment => comment.Text.TrimStart('/').Trim()).ToList();
        Description = lines.Count == 0 ? null : string.Join("\n", lines);
        DescriptionHeight = lines.Count * BlueprintMetrics.DescriptionLineHeight;
        EndsBehaviour = state.Bodies.Count == 0;
        ShowRows(script, state);
        Size = new Size(BlueprintMetrics.CardWidth, BlueprintMetrics.CardHeight(state));
    }

    // Each body's row goes with its body wherever the change of the script put it (CommandAlignment of their texts), and so does the field
    // typed in its place: rows kept by their index made an undo moving bodies within the card put the field in another body's place. The rows
    // of bodies gone go, new bodies get one; only a moved body's row leaves its place in the card
    private void ShowRows(AgentLabScript script, StateSyntax state)
    {
        var bodies = state.Bodies;
        var alignment = CommandAlignment.Align(Rows.Select(row => row.ShownText).ToList(), bodies.Select(body => script.Text.Substring(body.Span.Start, body.Span.Length)).ToList());
        CommandAlignment.Apply(Rows, alignment, at =>
        {
            var row = new BodyRowViewModel(this);
            row.Show(script, bodies[at]);
            return row;
        }, Canvas.ForgetRow, (row, at) => row.Show(script, bodies[at]));
    }

    private void ShowPacket(BehaviourSyntax behaviour, StateSyntax state)
    {
        if (state.ControlPacket?.Value is not { } name)
        {
            Packet = null;
            PacketSharedWith = null;
            PacketHint = null;
            return;
        }

        Packet = name;
        if (behaviour.FindPacket(name) is not { } packet)
        {
            PacketSharedWith = null;
            PacketHint = $"No control packet {name} is declared";
            return;
        }

        var others = packet.UsedBy.Where(user => user != state.Name).Distinct().ToList();
        PacketSharedWith = others.Count == 0 ? null : $"shared with {string.Join(", ", others)}";
        var hint = new StringBuilder($"Control packet {name}");
        foreach (var setting in packet.Settings)
        {
            hint.Append('\n').Append(setting.Name).Append(" = ").Append(setting.ValueText);
        }

        if (packet.Data.Count > 0)
        {
            hint.Append("\nData:");
            foreach (var value in packet.Data)
            {
                hint.Append('\n').Append(value.Name).Append(" = ").Append(value.ValueText);
            }
        }

        PacketHint = hint.ToString();
    }

    internal void ShowProblems(IReadOnlyList<(string Message, bool IsError)>? problems)
    {
        var text = problems == null || problems.Count == 0 ? null : string.Join("\n", problems.Select(problem => problem.Message));
        var hasErrors = problems?.Any(problem => problem.IsError) == true;
        if (text == Problems && hasErrors == HasErrors)
        {
            return;
        }

        Problems = text;
        HasErrors = hasErrors;
        HasWarnings = !hasErrors && text != null;
    }

    private void RaiseChips()
    {
        this.RaisePropertyChanged(nameof(ShowsChips));
        this.RaisePropertyChanged(nameof(ShowsChildChip));
    }

    private static string ShownText(AgentLabScript script, StateSyntax state)
    {
        var text = script.Text.Substring(state.Span.Start, state.Span.Length);
        if (state.LeadingComments.Count == 0)
        {
            return text;
        }

        var shown = new StringBuilder(text);
        foreach (var comment in state.LeadingComments)
        {
            shown.Append('\n').Append(comment.Text);
        }

        return shown.ToString();
    }

    public override string ToString() => $"Card {Name}";
}
