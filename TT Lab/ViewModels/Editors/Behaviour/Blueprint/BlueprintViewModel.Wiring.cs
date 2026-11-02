using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Input;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Blueprints;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// Wiring: a wire dragged out of a pin lights up the pins it fits and dims the others; let go on a pin it wires them (BlueprintGraphEdits.Wire),
// on a pin it doesn't fit the status line says why; let go over nothing from an empty command pin, a body's Condition pin, an assigner pin or a
// state's Control packet pin it offers the node to make wired there, from a Next or Start pin a new state, from a value's pin a const, each one
// step. Ctrl and a drag picks a wired pin's wires up and moves their end (Rewire); Alt and a click unwires a pin or a wire
internal sealed partial class BlueprintViewModel
{
    private ReactiveCommand<object?, Unit>? _startWireCommand;
    private ReactiveCommand<object?, Unit>? _connectCommand;
    private ReactiveCommand<object?, Unit>? _disconnectCommand;
    private ReactiveCommand<object?, Unit>? _removeWireCommand;
    private BlueprintPinViewModel? _wireSource;
    // The wires Ctrl picked up with the pin the wire's dragged from, whose ends there move
    private IReadOnlyList<BlueprintWire>? _pickedUp;

    // What a wire let go of said: the status line's while there's one
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _hint;

    // The searchable list open, at a place of the canvas or under a pin's box
    [Reactive(SetModifier = AccessModifier.Private)]
    private BlueprintChoicesViewModel? _choices;

    // The keys held when the button starting the wire went down, which the view tells
    internal KeyModifiers PressModifiers { get; set; }

    // A wire's drag started at a pin (Nodify's connector)
    public ReactiveCommand<object?, Unit> StartWireCommand => _startWireCommand ??= ReactiveCommand.Create<object?>(parameter =>
    {
        if (parameter is BlueprintPinViewModel pin)
        {
            StartWire(pin);
        }
    });

    // A wire let go of: the pins' data, a pair of Nodify's (the second null over nothing)
    public ReactiveCommand<object?, Unit> ConnectCommand => _connectCommand ??= ReactiveCommand.Create<object?>(parameter =>
    {
        if (parameter is ITuple { Length: 2 } pair && pair[0] is BlueprintPinViewModel source)
        {
            CompleteWire(source, pair[1] as BlueprintPinViewModel, PendingConnection.TargetAnchor);
        }
    });

    // Alt and a click on a pin
    public ReactiveCommand<object?, Unit> DisconnectCommand => _disconnectCommand ??= ReactiveCommand.Create<object?>(parameter =>
    {
        if (parameter is BlueprintPinViewModel pin)
        {
            Unwire(pin);
        }
    });

    // Alt and a click on a wire
    public ReactiveCommand<object?, Unit> RemoveWireCommand => _removeWireCommand ??= ReactiveCommand.Create<object?>(parameter =>
    {
        if (parameter is BlueprintWireViewModel wire)
        {
            Unwire(wire);
        }
    });

    // A menu the canvas asks the view to open at a place of it (what a wire let go of over nothing offers)
    public event Action<IReadOnlyList<BlueprintMenuItem?>, Point>? MenuRequested;

    /// <summary>
    /// A wire dragged out of the pin: the pins it fits light up and the others dim. With Ctrl held (PressModifiers) it's the pin's wires
    /// picked up, their other ends staying
    /// </summary>
    public void StartWire(BlueprintPinViewModel pin)
    {
        CloseChoices();
        Hint = null;
        _wireSource = pin;
        PendingConnection.Brush = pin.Brush;
        _pickedUp = PressModifiers.HasFlag(KeyModifiers.Control) && _graph?.WiresOf(pin.Key) is { Count: > 0 } wires ? wires.ToList() : null;
        var from = _pickedUp is { } picked ? (pin.IsInput ? picked[0].From : picked[0].To) : pin.Key;
        foreach (var node in _nodeList)
        {
            foreach (var candidate in node.Pins)
            {
                candidate.Fits = candidate == pin || !candidate.HasConnector || _graph == null ? null
                    : _pickedUp != null && candidate.IsInput != pin.IsInput ? false
                    : _graph.CanWire(from, candidate.Key) == null;
            }
        }
    }

    /// <summary>
    /// The wire dragged out of the source let go of over the target pin, or over nothing at the place of the canvas
    /// </summary>
    public void CompleteWire(BlueprintPinViewModel source, BlueprintPinViewModel? target, Point at)
    {
        var pickedUp = _pickedUp;
        EndWire();
        if (target == source || _graph == null)
        {
            return;
        }

        if (target == null)
        {
            DropOnCanvas(source, at);
            return;
        }

        if (pickedUp != null && target.IsInput == source.IsInput)
        {
            Apply(graph => Rewired(graph, pickedUp, target.Key));
            return;
        }

        if (_graph.CanWire(source.Key, target.Key) is { } why)
        {
            Hint = why;
            return;
        }

        Apply(graph => BlueprintGraphEdits.Wire(graph, source.Key, target.Key));
    }

    /// <summary>
    /// The wire's drag ended, made or not: the pins shown as they are
    /// </summary>
    public void EndWire()
    {
        _wireSource = null;
        _pickedUp = null;
        foreach (var node in _nodeList)
        {
            foreach (var pin in node.Pins)
            {
                pin.Fits = null;
            }
        }
    }

    // The wires picked up moved to the pin, one after the other, their other ends' keys staying (a pin of several wires is a state's In, a
    // packet's or const's output)
    private static BlueprintEdit Rewired(BlueprintGraph graph, IReadOnlyList<BlueprintWire> wires, BlueprintPinKey moved)
    {
        BlueprintEdit? edit = null;
        var current = graph;
        foreach (var wire in wires)
        {
            var next = BlueprintGraphEdits.Rewire(current, wire, moved);
            edit = edit == null ? next : Join(edit, next);
            current = next.GraphAfter(current);
        }

        return edit!;
    }

    // Two edits one after the other as one step: the first's description, the second's layout and gaps
    private static BlueprintEdit Join(BlueprintEdit first, BlueprintEdit second)
    {
        var change = first.Change == null ? second.Change : second.Change == null ? first.Change : first.Change.Then(second.Change);
        return new BlueprintEdit(first.Description, change, second.Layout, second.Gaps);
    }

    // What a wire let go of over nothing offers at the place: the node made wired to its pin, else why nothing is wired
    private void DropOnCanvas(BlueprintPinViewModel source, Point at)
    {
        var pin = source.Pin;
        var place = Round(at);
        switch (pin.Type.Kind)
        {
            case BlueprintPinKind.Command when pin.IsEmptySlot:
                OpenChoices(CommandChoices($"A command of {source.Node.Title} at {pin.Label}", name =>
                    Apply(graph => BlueprintGraphEdits.AddCommand(graph, name, place, source.Key)), place));
                return;
            case BlueprintPinKind.Condition when source.IsInput:
                OpenChoices(ConditionChoices($"The condition of {source.Node.Title}'s body", name =>
                    Apply(graph => BlueprintGraphEdits.AddCondition(graph, name, place, source.Key)), place));
                return;
            case BlueprintPinKind.Assigner when source.IsInput:
                RequestMenu(at, new BlueprintMenuItem("New assigner here", () => AddNode(graph => BlueprintGraphEdits.AddAssigner(graph, place, source.Key)))
                {
                    ToolTip = "An assigner of the object itself, wired into the starter here"
                });
                return;
            case BlueprintPinKind.Packet when source.IsInput:
                RequestMenu(at, new BlueprintMenuItem("New control packet here", () => AddNode(graph => BlueprintGraphEdits.AddPacket(graph, place, source.Key)))
                {
                    ToolTip = $"A control packet of {source.Node.Title}'s"
                });
                return;
            case BlueprintPinKind.Flow when !source.IsInput:
                RequestMenu(at, new BlueprintMenuItem("New state here", () => AddWiredState(source, place))
                {
                    ToolTip = source.Key.Name == BlueprintGraph.Start ? "A state the behaviour starts in" : "A state the body goes to"
                });
                return;
        }

        if (pin.TakesConstants && !source.IsConnected && !pin.IsProperty)
        {
            RequestMenu(at, new BlueprintMenuItem("Make a constant here", () => AddNode(graph => BlueprintGraphEdits.AddConst(graph, pin.Type, place, source.Key)))
            {
                ToolTip = $"A const of {pin.Label}'s value, wired into it"
            });
            return;
        }

        Hint = source.IsConnected && !source.IsInput
            ? "Nothing is wired: let go on a pin it fits, the lit ones"
            : $"Nothing is wired: let go on a pin {BlueprintGraph.Describe(pin.Type)} fits, the lit ones";
    }

    private void RequestMenu(Point at, params BlueprintMenuItem?[] items) => MenuRequested?.Invoke(items, at);

    // A new state at the place, the body's Next or the behaviour's Start wired to it, one step; its name typed over
    private void AddWiredState(BlueprintPinViewModel source, BlueprintPoint place)
    {
        if (!CanEdit())
        {
            return;
        }

        var name = BehaviourEdits.NewStateName(_graph!.Script, Definitions);
        var made = Apply(graph =>
        {
            var added = BlueprintGraphEdits.AddState(graph, place, name);
            var wired = BlueprintGraphEdits.Wire(added.GraphAfter(graph), source.Key, new BlueprintPinKey(BlueprintNodeKey.State(name), BlueprintGraph.In));
            return Join(added, wired) with { Description = $"Added {name}, wired from {source.Node.Title}" };
        });
        if (made && StateNode(name) is { } node)
        {
            Select(node);
            node.StartRenaming();
        }
    }

    // The game's commands with their descriptions, a pick giving the name; opened at the place of the canvas given
    internal BlueprintChoicesViewModel CommandChoices(string title, Action<string> pick, BlueprintPoint place)
    {
        var choices = _graph?.Definitions.Commands.Select(command => new BlueprintChoice(command.Name, command.Description, command.Name)).ToList() ?? [];
        return new BlueprintChoicesViewModel(title, choices, choice => pick(choice.Value!)) { Place = place };
    }

    internal BlueprintChoicesViewModel ConditionChoices(string title, Action<string> pick, BlueprintPoint place)
    {
        var choices = _graph?.Definitions.Conditions.Select(condition => new BlueprintChoice(condition.Name, condition.Description, condition.Name)).ToList() ?? [];
        return new BlueprintChoicesViewModel(title, choices, choice => pick(choice.Value!)) { Place = place };
    }

    /// <summary>
    /// Opens a searchable list, the one open closed first
    /// </summary>
    public void OpenChoices(BlueprintChoicesViewModel choices)
    {
        CloseChoices();
        if (IsReadOnly)
        {
            Notice = ReadOnlyNotice;
            return;
        }

        choices.Closed += () =>
        {
            if (Choices == choices)
            {
                Choices = null;
            }
        };
        Choices = choices;
    }

    public void CloseChoices() => Choices?.Close();

    // Escape: a wire's drag or a list dropped
    internal bool Escape()
    {
        if (Choices != null)
        {
            CloseChoices();
            return true;
        }

        if (_wireSource != null)
        {
            EndWire();
            return true;
        }

        return false;
    }
}
