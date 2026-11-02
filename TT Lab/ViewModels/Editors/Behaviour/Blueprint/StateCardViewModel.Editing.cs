using System;
using System.Collections.Generic;
using System.Linq;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// A card's edits of its state, its rows' by their index: each one step of the document's history through the canvas (BlueprintViewModel.Edit),
// the field typed in place committed first; and its parts typed in their place (BlueprintViewModel.OpenEditor)
internal sealed partial class StateCardViewModel
{
    private string _renameText = string.Empty;

    // The card's name is being typed over: Enter renames the state, Escape leaves it
    [Reactive]
    private bool _isRenaming;

    // Why what's typed can't be the state's name, live
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _renameError;

    private bool _isPacketExpanded;

    // The control packet's settings and data, made once it's expanded
    [Reactive(SetModifier = AccessModifier.Private)]
    private PacketEditorViewModel? _packetEditor;

    public string RenameText
    {
        get => _renameText;
        set
        {
            this.RaiseAndSetIfChanged(ref _renameText, value);
            RenameError = IsRenaming ? WhyNotName(value) : null;
        }
    }

    // Where the caret goes in the name as it's being typed over, a place of the name clicked; none picks it all (F2, a state added)
    public int? RenameCaret { get; private set; }

    // Its first body is the 'completion' body, run when its control packet or child behaviour finishes
    public bool HasCompletionBody => Rows.Count > 0 && Rows[0].Kind == BodyKind.Completion;

    // The control packet's editor is shown under its line
    public bool IsPacketExpanded
    {
        get => _isPacketExpanded;
        set
        {
            this.RaiseAndSetIfChanged(ref _isPacketExpanded, value);
            ShowPacketEditor(Script?.Behaviour);
        }
    }

    // The name typed over in its place, the field typed in place committed first
    public void StartRenaming(int? caret = null)
    {
        if (!IsEditable)
        {
            return;
        }

        Canvas.CloseEditor(commit: true);
        RenameCaret = caret;
        IsRenaming = true;
        RenameText = Name;
    }

    public void CancelRenaming()
    {
        IsRenaming = false;
        RenameError = null;
    }

    /// <summary>
    /// The state renamed to what's typed everywhere the script names it, its card following; false while the name can't be the state's
    /// </summary>
    public bool CommitRenaming()
    {
        var name = RenameText.Trim();
        if (name == Name)
        {
            CancelRenaming();
            return true;
        }

        if (WhyNotName(name) is { } whyNot)
        {
            RenameError = whyNot;
            return false;
        }

        CancelRenaming();
        var state = Name;
        return Canvas.Edit(script => BehaviourEdits.RenameState(script, state, name, Canvas.Definitions));
    }

    // Null when the name can be the state's
    internal string? WhyNotName(string name)
    {
        var reasons = BehaviourEdits.WhyNotStateName(Canvas.Session.EnsureCurrent(), name.Trim(), Canvas.Definitions, Name);
        return reasons.Count == 0 ? null : string.Join(" ", reasons);
    }

    /// <summary>
    /// What the state runs as its child typed in the place of its chip, the caret at a place of what's written or its end; picked, the text
    /// picked and the behaviours' list open
    /// </summary>
    public ChildFieldViewModel? EditChild(int? caret = null, bool pick = false) => Canvas.OpenEditor(new ChildFieldViewModel(this) { Caret = caret, Picks = pick });

    // The object slot the state runs typed in the place of its chip
    public SlotFieldViewModel? EditSlot(int? caret = null, bool pick = false) => Canvas.OpenEditor(new SlotFieldViewModel(this) { Caret = caret, Picks = pick });

    // An 'if' body added once its condition's typed in a row of its own under the others, the game's conditions offered
    public NewBodyFieldViewModel? AddIfBody() => Canvas.OpenEditor(new NewBodyFieldViewModel(this) { Picks = true });

    // A click on the child's chip at a place of what it shows: what the state runs typed there, a slot's name past "Slot "
    internal Action? ChildClick(int caret)
    {
        if (!IsEditable || Child == null)
        {
            return null;
        }

        return IsObjectSlot ? () => EditSlot(Math.Max(0, caret - SlotLabel.Length)) : () => EditChild(caret);
    }

    // A click on the name at a place of it: the name typed over, the caret there
    internal Action? NameClick(int caret) => IsEditable ? () => StartRenaming(Math.Clamp(caret, 0, Name.Length)) : null;

    // A click on the Interrupting chip switches it off
    internal Action? InterruptingClick() => IsEditable ? () => SetInterrupting(false) : null;

    // What a slot's chip says before its name
    internal const string SlotLabel = "Slot ";

    public void MakeStart() => Edit(state => script => BehaviourEdits.SetStartState(script, state));

    public void AddBody(BodyKind kind, string? condition = null)
    {
        Edit(state => script => BehaviourEdits.AddBody(script, state, kind, condition));
    }

    public void RemoveBody(int index) => Edit(state => script => BehaviourEdits.RemoveBody(script, state, index));

    public void MoveBody(int index, int to)
    {
        if (to != index && to >= 0 && to < Rows.Count)
        {
            Edit(state => script => BehaviourEdits.MoveBody(script, state, index, to));
        }
    }

    public void SetExecute(int index, string? target) => Edit(state => script => BehaviourEdits.SetExecute(script, state, index, target));

    public void SetBodyKind(int index, BodyKind kind) => Edit(state => script => BehaviourEdits.SetBodyKind(script, state, index, kind));

    public void SetRestart(int index, bool restart) => Edit(state => script => BehaviourEdits.SetRestart(script, state, index, restart));

    // The body's head passes below its threshold (<) or above it (>): the head's other parts as they are
    public void SetComparison(int index, bool isNot)
    {
        Edit(state => script =>
        {
            var body = script.Behaviour?.FindState(state)?.Bodies.ElementAtOrDefault(index);
            if (body is not { Kind: BodyKind.If, Condition: { } condition })
            {
                throw new AgentLabEditException($"Body {index} of {state} has no condition");
            }

            return BehaviourEdits.SetCondition(script, state, index, condition.Name, condition.ParameterText, isNot, body.Threshold.Text);
        });
    }

    // A click on a row's comparison: the other one
    internal void SwitchComparison(BodyRowViewModel row) => SetComparison(row.Index, !row.IsNot);

    // A value the body doesn't write taken out
    public void RemoveValue(int index, BodyValue value) => Edit(state => script => BehaviourEdits.SetBodyValue(script, state, index, value, null));

    public void SetInterrupting(bool interrupting) => Edit(state => script => BehaviourEdits.SetInterrupting(script, state, interrupting));

    // The object's behaviour slot the state runs instead of a child, none taking it off
    public void SetObjectSlot(string? slot) => Edit(state => script => BehaviourEdits.SetObjectSlot(script, state, slot));

    public void AddPacket()
    {
        if (Edit(state => script => BehaviourEdits.AddControlPacket(script, state)))
        {
            IsPacketExpanded = true;
        }
    }

    public void RemovePacket()
    {
        IsPacketExpanded = false;
        Edit(state => script => BehaviourEdits.RemoveControlPacket(script, state));
    }

    public void CopyPacket() => Edit(state => script => BehaviourEdits.CopyControlPacket(script, state));

    public void SetPacketValue(PacketBlock block, string name, string? value)
    {
        if (Packet is { } packet)
        {
            Canvas.CloseEditor(commit: true);
            Canvas.Edit(script => BehaviourEdits.SetPacketValue(script, packet, block, name, value));
        }
    }

    public void TogglePacket() => IsPacketExpanded = !IsPacketExpanded;

    public void Remove() => _ = Canvas.RemoveStatesAsync([this]);

    internal IReadOnlyList<BlueprintMenuItem?> Menu()
    {
        var slots = Enum.GetNames<ITwinBehaviourState.ObjectBehaviourSlots>().Select(slot => (BlueprintMenuItem?)new BlueprintMenuItem(slot, () => SetObjectSlot(slot))
        {
            IsChecked = IsObjectSlot && Syntax?.ObjectSlot?.Value == slot
        }).ToList();
        slots.Add(null);
        slots.Add(new BlueprintMenuItem("None", () => SetObjectSlot(null)) { IsChecked = !IsObjectSlot, ToolTip = "The state runs no slot of the object's" });
        var menu = new List<BlueprintMenuItem?>
        {
            new("Rename", () => StartRenaming()) { Gesture = "F2" },
            new("Make it the start state", MakeStart) { IsEnabled = !IsStart, ToolTip = "[StartFrom]: the behaviour starts in this state" },
            null,
            new("Add an 'if' body", () => AddIfBody()) { ToolTip = "A body whose condition is typed in a row under the others, the game's conditions offered" },
            new("Add an 'else' body", () => AddBody(BodyKind.Else)) { ToolTip = "The body that runs when no other passes" },
            new("Add the 'completion' body", () => AddBody(BodyKind.Completion))
            {
                IsEnabled = !HasCompletionBody,
                ToolTip = HasCompletionBody ? "The state has its 'completion' body" : "The first body, run when the control packet or child behaviour finishes"
            },
            null,
            new("Interrupting", () => SetInterrupting(!IsInterrupting))
            {
                IsChecked = IsInterrupting, ToolTip = "The conditions are evaluated while the child behaviour runs, a passing body ends it"
            },
            new("Child behaviour", () => EditChild(pick: true))
            {
                ToolTip = "The behaviour the state runs as its child, typed on its chip, the behaviours offered (nothing for none)"
            },
            new("Object slot") { Children = slots, ToolTip = "The object's behaviour slot the state runs instead of a child" },
            null
        };
        if (Packet == null)
        {
            menu.Add(new BlueprintMenuItem("Add a control packet", AddPacket) { ToolTip = "Moves the object the way the packet says while the state lasts" });
        }
        else
        {
            menu.Add(new BlueprintMenuItem(IsPacketExpanded ? "Hide the control packet" : "Edit the control packet", TogglePacket));
            if (PacketSharedWith != null)
            {
                menu.Add(new BlueprintMenuItem("Copy the control packet for this state", CopyPacket) { ToolTip = $"The packet is {PacketSharedWith}" });
            }

            menu.Add(new BlueprintMenuItem("Remove the control packet", RemovePacket));
        }

        menu.Add(null);
        menu.Add(new BlueprintMenuItem("Remove state", Remove) { Gesture = "Delete" });
        return menu;
    }

    internal IReadOnlyList<BlueprintMenuItem?> RowMenu(int index)
    {
        var row = Rows[index];
        var body = row.Syntax;
        var targets = Canvas.Cards.Select(card => (BlueprintMenuItem?)new BlueprintMenuItem(card.Name, () => SetExecute(index, card.Name))
        {
            IsChecked = row.Target == card.Name
        }).ToList();
        targets.Add(null);
        targets.Add(new BlueprintMenuItem("Nowhere", () => SetExecute(index, null)) { IsChecked = row.Target == null, ToolTip = "The body goes to no state" });
        var menu = new List<BlueprintMenuItem?>();
        if (row.Kind == BodyKind.If)
        {
            menu.Add(new BlueprintMenuItem("Edit the condition", () => row.EditCondition(pick: true))
            {
                ToolTip = "The condition typed in the head, the game's conditions offered"
            });
            menu.Add(new BlueprintMenuItem("Comparison")
            {
                ToolTip = "What the condition's result passes the threshold by",
                Children =
                [
                    new BlueprintMenuItem("> passes above the threshold", () => SetComparison(index, false)) { IsChecked = !row.IsNot },
                    new BlueprintMenuItem("< passes below the threshold", () => SetComparison(index, true)) { IsChecked = row.IsNot }
                ]
            });
        }
        else
        {
            menu.Add(new BlueprintMenuItem("Make it an 'if' body", () => row.EditCondition(pick: true))
            {
                ToolTip = "Its condition typed in the head, the game's conditions offered: it's an 'if' body once one is"
            });
        }

        if (row.Kind != BodyKind.Else)
        {
            menu.Add(new BlueprintMenuItem("Make it an 'else' body", () => SetBodyKind(index, BodyKind.Else)));
        }

        if (index == 0 && row.Kind != BodyKind.Completion)
        {
            menu.Add(new BlueprintMenuItem("Make it the 'completion' body", () => SetBodyKind(index, BodyKind.Completion)));
        }

        menu.Add(null);
        if (row.Kind != BodyKind.If)
        {
            menu.Add(ValueItem(row, BodyValue.Threshold, body?.Threshold != null, "What the condition's result is compared with, 0.5 while it isn't written"));
        }

        menu.Add(ValueItem(row, BodyValue.Window, body?.Window != null, "The time window in seconds the event conditions read"));
        menu.Add(ValueItem(row, BodyValue.Weight, body?.Weight != null, "What the passing body's result past its threshold is weighed by, 1 / threshold while it isn't written"));
        menu.Add(new BlueprintMenuItem("Restart", () => SetRestart(index, !row.Restarts))
        {
            IsChecked = row.Restarts, ToolTip = "restart = true: a jump to its own state enters it again, its child behaviour and timer starting over"
        });
        menu.Add(null);
        menu.Add(new BlueprintMenuItem("Add commands", () => row.AddCommands()) { ToolTip = "The body's commands typed in their place, on a new line after them" });
        menu.Add(new BlueprintMenuItem("Execute") { Children = targets, ToolTip = "The state the body goes to" });
        menu.Add(null);
        menu.Add(new BlueprintMenuItem("Move up", () => MoveBody(index, index - 1)) { IsEnabled = index > 0 });
        menu.Add(new BlueprintMenuItem("Move down", () => MoveBody(index, index + 1)) { IsEnabled = index < Rows.Count - 1 });
        menu.Add(null);
        menu.Add(new BlueprintMenuItem("Remove body", () => RemoveBody(index)));
        return menu;
    }

    // A value the body writes is taken out, one it doesn't is typed on its chip
    private BlueprintMenuItem ValueItem(BodyRowViewModel row, BodyValue value, bool written, string tip)
    {
        var name = BodyRowViewModel.LabelOf(value).Trim();
        return written
            ? new BlueprintMenuItem($"Take the {name} out", () => RemoveValue(row.Index, value)) { ToolTip = tip }
            : new BlueprintMenuItem($"Add a {name}", () => row.EditValue(value)) { ToolTip = $"{tip}: typed on its chip" };
    }

    internal void ShowPacketEditor(BehaviourSyntax? behaviour)
    {
        if (!IsPacketExpanded || Packet == null || behaviour?.FindPacket(Packet) is not { } packet)
        {
            PacketEditor = null;
            return;
        }

        if (PacketEditor?.Name == packet.Name)
        {
            PacketEditor.Show(packet, PacketSharedWith);
        }
        else
        {
            PacketEditor = new PacketEditorViewModel(this, packet, PacketSharedWith);
        }
    }

    // The state's edit by its name as it is when it's made, the field typed in place committed first
    private bool Edit(Func<string, Func<AgentLabScript, ScriptChange>> edit)
    {
        Canvas.CloseEditor(commit: true);
        return Canvas.Edit(edit(Name));
    }
}
