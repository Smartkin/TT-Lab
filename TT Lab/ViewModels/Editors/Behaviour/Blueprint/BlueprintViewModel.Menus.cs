using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using TT_Lab.Assets.Overrides;
using TT_Lab.Blueprints;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// The context menus of what's right clicked: a pin, a body's head, a node, a wire, a frame, a note, or the canvas at a place of it
internal sealed partial class BlueprintViewModel
{
    public IReadOnlyList<BlueprintMenuItem?> MenuFor(object? target, Point at)
    {
        if (IsReadOnly)
        {
            return [new BlueprintMenuItem("The blueprint is read-only while the script doesn't parse") { IsEnabled = false }];
        }

        return target switch
        {
            BlueprintPinViewModel pin => [.. PinMenu(pin), null, .. NodeMenu(pin.Node)],
            BlueprintSectionViewModel section => [.. SectionMenu(section), null, .. NodeMenu(section.Node)],
            BlueprintRowViewModel row => NodeMenu(row.Node),
            BlueprintNodeViewModel node => NodeMenu(node),
            BlueprintWireViewModel wire => [new BlueprintMenuItem("Unwire", () => Unwire(wire)) { Gesture = "Alt+Click", ToolTip = WhatUnwiringDoes(wire.To) }],
            GroupFrameViewModel frame =>
            [
                new BlueprintMenuItem("Rename frame", frame.StartRenaming) { Gesture = "F2" },
                new BlueprintMenuItem("Remove frame", () => RemoveFrame(frame)) { Gesture = "Delete", ToolTip = "Takes the frame away, its nodes stay" }
            ],
            CanvasNoteViewModel note =>
            [
                new BlueprintMenuItem("Edit note", note.StartEditing) { Gesture = "F2" },
                new BlueprintMenuItem("Remove note", () => RemoveNote(note)) { Gesture = "Delete" }
            ],
            _ => CanvasMenu(at)
        };
    }

    // What's right clicked is picked the way Nodify's containers picked it: a node, frame or note (a pin's or row's node) not picked becomes
    // the one picked, the ones picked staying picked when it's one of them
    internal void PickForMenu(object? target)
    {
        BlueprintItemViewModel? item = target switch
        {
            BlueprintRowViewModel row => row.Node,
            BlueprintItemViewModel other => other,
            _ => null
        };
        if (item == null || item.IsSelected)
        {
            return;
        }

        foreach (var other in Items)
        {
            other.IsSelected = other == item;
        }
    }

    private List<BlueprintMenuItem?> NodeMenu(BlueprintNodeViewModel node)
    {
        var menu = new List<BlueprintMenuItem?>();
        if (node.CanRename)
        {
            menu.Add(new BlueprintMenuItem("Rename", node.StartRenaming) { Gesture = "F2" });
        }

        if (node.Kind is BlueprintNodeKind.Command or BlueprintNodeKind.Condition)
        {
            var place = BlueprintMetrics.Snap(Round(node.Location));
            menu.Add(new BlueprintMenuItem("Replace with...", () => OpenChoices(node.Kind == BlueprintNodeKind.Command
                ? CommandChoices($"Replace {node.Title} with", name => Replace(node, name), place)
                : ConditionChoices($"Replace {node.Title} with", name => Replace(node, name), place)))
            {
                ToolTip = "Another of the game's, keeping the values of the pins of the same names and types"
            });
        }

        if (node.Kind != BlueprintNodeKind.Behaviour)
        {
            menu.Add(new BlueprintMenuItem("Duplicate", () =>
            {
                SelectOnly(node.IsSelected ? _nodeList.Where(item => item.IsSelected) : [node]);
                DuplicateSelection();
            })
            {
                Gesture = "Ctrl+D",
                ToolTip = node.Kind is BlueprintNodeKind.Command or BlueprintNodeKind.Condition or BlueprintNodeKind.Assigner
                    ? "A copy next to it, wired nowhere (not run until it's wired in)"
                    : "A copy next to it under a new name"
            });
            menu.Add(new BlueprintMenuItem("Delete", () =>
            {
                SelectOnly(node.IsSelected ? _nodeList.Where(item => item.IsSelected) : [node]);
                DeleteCommand.Execute().Subscribe();
            }) { Gesture = "Delete" });
        }

        menu.Add(null);
        if (node.Node.FoldedCount > 0)
        {
            menu.Add(new BlueprintMenuItem("Show every pin", () => SetUnfolded(node, true)) { ToolTip = "Shows the pins at a new node's value it folds away" });
        }

        if (node.CanFold)
        {
            menu.Add(new BlueprintMenuItem("Fold pins", () => SetUnfolded(node, false)) { ToolTip = "Folds the pins at a new node's value under Show N more" });
        }

        if (node.Kind == BlueprintNodeKind.State)
        {
            var isStart = _graph?.Script.Behaviour?.StartState?.Name == node.Title && _graph.WiresOf(new BlueprintPinKey(node.Key, BlueprintGraph.In))
                .Any(wire => wire.From.Name == BlueprintGraph.Start);
            menu.Add(new BlueprintMenuItem("Make it the start state", () => MakeStart(node))
            {
                IsEnabled = !isStart,
                ToolTip = isStart ? "The behaviour starts in it" : "The behaviour starts in it from then on ([StartFrom])"
            });
            menu.Add(new BlueprintMenuItem("Add body", () => AddBody(node)) { ToolTip = "An else body after its last" });
            if (node.PinNamed(BlueprintGraph.Child) is { Pin.Value: not null } child)
            {
                menu.Add(new BlueprintMenuItem("Open the child behaviour", () => OpenReference(child)) { IsEnabled = CanOpenReference(child) });
            }
        }

        if (node.Span != null)
        {
            menu.Add(new BlueprintMenuItem("Show in code", () => ShowNodeInCode(node)) { ToolTip = "Puts the code's caret at it" });
        }

        return menu;
    }

    private List<BlueprintMenuItem?> PinMenu(BlueprintPinViewModel pin)
    {
        var menu = new List<BlueprintMenuItem?>();
        var model = pin.Pin;
        if (pin.IsInput && !model.Type.IsStructural && pin.HasConnector)
        {
            var why = model.TakesConstants ? pin.IsConnected ? $"{model.Label} is wired to a const already" : model.IsProperty ? $"{model.Label} is the instance's own value" : null
                : model.WhyNoConstants ?? $"{model.Label} takes no const";
            menu.Add(new BlueprintMenuItem("Make a constant", () => MakeConstant(pin))
            {
                IsEnabled = why == null,
                ToolTip = why ?? $"A const of {model.Label}'s value, named after it and wired into it"
            });
        }

        if (pin.IsConnected)
        {
            menu.Add(new BlueprintMenuItem("Unwire", () => Unwire(pin)) { Gesture = "Alt+Click", ToolTip = WhatUnwiringDoes(pin) });
        }

        if (model.ListIndex >= 0)
        {
            menu.Add(new BlueprintMenuItem("Insert an empty pin before", () => InsertPin(pin))
            {
                ToolTip = model.Type == BlueprintPinType.Command ? "A place for a command before this one" : "A place for an assigner before this one"
            });
            var isLast = model.IsEmptySlot && model.Gap == null;
            menu.Add(new BlueprintMenuItem("Remove this pin", () => RemovePin(pin))
            {
                IsEnabled = !isLast,
                ToolTip = isLast ? "The list's last pin stays" : model.IsEmptySlot ? "Takes the empty pin out" : "Takes the pin out, what's wired to it kept but not run"
            });
        }

        if (model.Type.Kind == BlueprintPinKind.Reference && model.Value != null)
        {
            menu.Add(new BlueprintMenuItem("Open", () => OpenReference(pin)) { IsEnabled = CanOpenReference(pin), ToolTip = "Opens what it refers to" });
        }

        return menu;
    }

    private List<BlueprintMenuItem?> SectionMenu(BlueprintSectionViewModel section)
    {
        var state = section.Node;
        var menu = new List<BlueprintMenuItem?>
        {
            new("Move up", () => MoveBody(section, section.Index - 1)) { IsEnabled = !section.IsFirst },
            new("Move down", () => MoveBody(section, section.Index + 1)) { IsEnabled = !section.IsLast },
            new("Remove body", () => RemoveBody(section)) { ToolTip = "Takes the body out with its condition and commands" }
        };
        if (section.IsFirst)
        {
            menu.Add(new BlueprintMenuItem("Runs on completion", () => SetCompletion(state, section.Kind != Twinsanity.AgentLab.Syntax.BodyKind.Completion))
            {
                IsChecked = section.Kind == Twinsanity.AgentLab.Syntax.BodyKind.Completion,
                ToolTip = "The first body runs once the state's control packet or child behaviour finishes (its condition kept, not run)"
            });
        }

        menu.Add(new BlueprintMenuItem("Add body", () => AddBody(state)) { ToolTip = "An else body after the state's last" });
        return menu;
    }

    private List<BlueprintMenuItem?> CanvasMenu(Point at)
    {
        var place = BlueprintMetrics.Snap(Round(at));
        var menu = new List<BlueprintMenuItem?>
        {
            new("Add state here", () => AddState(at)),
            new("Add command here...", () => OpenChoices(CommandChoices("Add a command", name => AddCommand(name, at), place)))
            {
                ToolTip = "A command wired nowhere (not run) until it's wired into a body's command pin"
            },
            new("Add condition here...", () => OpenChoices(ConditionChoices("Add a condition", name => AddCondition(name, at), place)))
            {
                ToolTip = "A condition wired nowhere until it's wired into a body's Condition pin"
            },
            new("Add const here")
            {
                Children =
                [
                    new BlueprintMenuItem("Float", () => AddConst(new BlueprintPinType(BlueprintPinKind.Float), at)),
                    new BlueprintMenuItem("Int", () => AddConst(new BlueprintPinType(BlueprintPinKind.Int), at)),
                    new BlueprintMenuItem("Hex word", () => AddConst(new BlueprintPinType(BlueprintPinKind.Hex), at)),
                    new BlueprintMenuItem("Bool", () => AddConst(BlueprintPinType.Bool, at)),
                    new BlueprintMenuItem("Angle", () => AddConst(new BlueprintPinType(BlueprintPinKind.Angle), at)),
                    null,
                    .. EnumConstItems(at)
                ]
            },
            new("Add control packet here", () => AddPacket(at)) { ToolTip = "A packet no state uses yet: wire it into states' Control packet pins" },
            new("Add assigner here", () => AddAssigner(at))
            {
                ToolTip = _graph?.Script.Behaviour?.Starter == null
                    ? "The behaviour starts on its own from then on, its starter's first assigner here"
                    : "One more of the starter's assigners"
            },
            null,
            new(_nodeList.Any(node => node.IsSelected) ? "Frame the picked nodes" : "Add frame here", () => AddFrame(at)),
            new("Add note here", () => AddNote(at)),
            null,
            new("Auto-arrange", AutoArrange) { ToolTip = "Lays every node out anew the way unpacking lays graphs out" }
        };
        if (Asset != null && PackageAccess.IsLayered(Asset))
        {
            var whyNot = WhyNotResetLayout();
            menu.Add(new BlueprintMenuItem("Reset layout to retail", ResetLayout)
            {
                IsEnabled = whyNot == null,
                ToolTip = whyNot ?? "Puts the nodes, frames and notes back where the game's graph has them (the mod's, for a graph a mod has)"
            });
        }

        return menu;
    }

    // Every enum a place takes a const of is a const's type of its own
    private IEnumerable<BlueprintMenuItem?> EnumConstItems(Point at)
    {
        if (_graph == null)
        {
            return [];
        }

        return BlueprintGraph.ConstEnums(_graph.Definitions).Select(name => new BlueprintMenuItem(name, () => AddConst(new BlueprintPinType(BlueprintPinKind.Enum, name), at))
        {
            ToolTip = $"A const of a value of {name}, wired into its places"
        });
    }

    // What unwiring a pin's wire does, by what goes there
    private static string WhatUnwiringDoes(BlueprintPinViewModel input)
    {
        return input.Type.Kind switch
        {
            BlueprintPinKind.Flow => "Takes the jump out",
            BlueprintPinKind.Packet => "The state runs without a control packet",
            BlueprintPinKind.Command or BlueprintPinKind.Condition or BlueprintPinKind.Assigner => "What's wired is kept on the canvas, not run",
            _ => "The const's value is written in its place"
        };
    }
}
