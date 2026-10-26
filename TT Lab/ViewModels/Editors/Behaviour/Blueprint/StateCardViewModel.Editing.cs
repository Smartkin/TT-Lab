using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Assets.Code;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// What a child behaviour picker offers
internal enum ChildChoiceKind
{
    None,
    Behaviour,
    Slot
}

// What a picker offers: a behaviour by the name it's shown by and what the state's parentheses get for it (its name, or its URI where the name
// finds more than one), an object slot by its name, or none
internal sealed record ChildChoice(string Name, ChildChoiceKind Kind, string? Description, string? Reference = null)
{
    public string Written => Reference ?? Name;

    public override string ToString() => Kind == ChildChoiceKind.Slot ? $"Slot {Name}" : Name;
}

// A card's edits of its state, its rows' by their index: each one step of the document's history through the canvas (BlueprintViewModel.Edit)
internal sealed partial class StateCardViewModel
{
    private string _renameText = string.Empty;

    // The card's name is being typed over: Enter renames the state, Escape leaves it
    [Reactive]
    private bool _isRenaming;

    // Why what's typed can't be the state's name, live
    [Reactive(SetModifier = AccessModifier.Private)]
    private string? _renameError;

    // The child behaviour picker and the condition an 'if' body is added with are open
    [Reactive]
    private bool _isPickingChild;

    [Reactive]
    private bool _isPickingCondition;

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

    // Its first body runs on completion: the 'completion' body or [SkipFirstBody], the same bit of the state
    public bool HasCompletionBody => SkipsFirstBody || StartsWithCompletion;

    private bool StartsWithCompletion => Rows.Count > 0 && Rows[0].Kind == BodyKind.Completion;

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

    public void StartRenaming()
    {
        if (!IsEditable)
        {
            return;
        }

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

    public void SetInterrupting(bool interrupting) => Edit(state => script => BehaviourEdits.SetInterrupting(script, state, interrupting));

    public void SetSkipFirstBody(bool skip) => Edit(state => script => BehaviourEdits.SetSkipFirstBody(script, state, skip));

    /// <summary>
    /// What the child behaviour picker offers: no child, the behaviours the graph's scripts can name (what the code editor suggests in a state's
    /// parentheses) and the object's behaviour slots
    /// </summary>
    public IReadOnlyList<ChildChoice> ChildChoices()
    {
        var choices = new List<ChildChoice> { new("None", ChildChoiceKind.None, "Runs no child behaviour") };
        if (Canvas.Asset is { } asset)
        {
            choices.AddRange(ScriptReferences.GetCompletionItems(asset, AgentLabReferenceKind.Behaviour)
                .Select(item => new ChildChoice(item.Text, ChildChoiceKind.Behaviour, item.Description, WrittenOf(item))));
        }

        choices.AddRange(Enum.GetNames<ITwinBehaviourState.ObjectBehaviourSlots>()
            .Select(slot => new ChildChoice(slot, ChildChoiceKind.Slot, AgentLabCompletion.GetHover(slot, 0, Canvas.Definitions)?.Description)));
        return choices;
    }

    public void SetChild(ChildChoice choice)
    {
        IsPickingChild = false;
        switch (choice.Kind)
        {
            case ChildChoiceKind.None:
                var slot = IsObjectSlot;
                Edit(state => script => slot ? BehaviourEdits.SetObjectSlot(script, state, null) : BehaviourEdits.SetChild(script, state, (string?)null));
                break;
            case ChildChoiceKind.Slot:
                Edit(state => script => BehaviourEdits.SetObjectSlot(script, state, choice.Name));
                break;
            default:
                if (!RunsBehaviour(choice.Written))
                {
                    Edit(state => script => BehaviourEdits.SetChild(script, state, choice.Written));
                }

                break;
        }
    }

    // What a suggestion writes without its quotes (a URI, a name that isn't an identifier), null for its text
    private static string? WrittenOf(AgentLabCompletionItem item)
    {
        return item.InsertText != item.Text && AgentLabFragment.Parse(FragmentKind.BehaviourReference, item.InsertText).Reference is { Form: AgentLabReferenceForm.String } quoted
            ? quoted.Reference
            : null;
    }

    // The behaviour the state runs already, by its name or a string: picked again, a string keeps its quotes
    private bool RunsBehaviour(string name) =>
        !IsObjectSlot && Syntax?.Child is { Form: AgentLabReferenceForm.Name or AgentLabReferenceForm.String } child && child.Reference == name;

    // The child as the picker opens on it: the object slot as it's offered, the behaviour's name, URI or number without a string's quotes,
    // None for none
    public string ChildPickerText => IsObjectSlot ? Child ?? "None" : Syntax?.Child.Reference ?? "None";

    /// <summary>
    /// The child typed into the picker: a behaviour's name or URI (a string as scripts write it is what's between its quotes), an object
    /// slot's name, nothing for none, and a number, which is written as one the way the decompiler writes a child nothing names. The child
    /// the picker opened on changes nothing
    /// </summary>
    public void SetChild(string text)
    {
        text = text.Trim();
        if (text == ChildPickerText)
        {
            IsPickingChild = false;
        }
        else if (AgentLabFragment.Parse(FragmentKind.BehaviourReference, text).Reference is { Form: AgentLabReferenceForm.String } quoted)
        {
            SetChild(new ChildChoice(quoted.Reference, ChildChoiceKind.Behaviour, null));
        }
        else if (text.Length == 0 || text == "None")
        {
            SetChild(new ChildChoice("None", ChildChoiceKind.None, null));
        }
        else if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            IsPickingChild = false;
            Edit(state => script => BehaviourEdits.SetChild(script, state, number));
        }
        else if (text.StartsWith("Slot ", StringComparison.Ordinal) && Enum.TryParse<ITwinBehaviourState.ObjectBehaviourSlots>(text[5..], out _))
        {
            SetChild(new ChildChoice(text[5..], ChildChoiceKind.Slot, null));
        }
        else
        {
            SetChild(new ChildChoice(text, ChildChoiceKind.Behaviour, null));
        }
    }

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
            Canvas.Edit(script => BehaviourEdits.SetPacketValue(script, packet, block, name, value));
        }
    }

    public void TogglePacket() => IsPacketExpanded = !IsPacketExpanded;

    public void Remove() => _ = Canvas.RemoveStatesAsync([this]);

    internal IReadOnlyList<BlueprintMenuItem?> Menu()
    {
        var menu = new List<BlueprintMenuItem?>
        {
            new("Rename", StartRenaming) { Gesture = "F2" },
            new("Make it the start state", MakeStart) { IsEnabled = !IsStart, ToolTip = "[StartFrom]: the behaviour starts in this state" },
            null,
            new("Add an 'if' body...", () => IsPickingCondition = true) { ToolTip = "A body whose condition is picked first" },
            new("Add an 'else' body", () => AddBody(BodyKind.Else)) { ToolTip = "The body that runs when no other passes" },
            new("Add the 'completion' body", () => AddBody(BodyKind.Completion))
            {
                IsEnabled = !HasCompletionBody,
                ToolTip = SkipsFirstBody ? "[SkipFirstBody]: the first body runs on completion already"
                    : StartsWithCompletion ? "The state has its 'completion' body"
                    : "The first body, run when the control packet or child behaviour finishes"
            },
            null,
            new("Interrupting", () => SetInterrupting(!IsInterrupting))
            {
                IsChecked = IsInterrupting, ToolTip = "The conditions are evaluated while the child behaviour runs, a passing body ends it"
            },
            new("Skip first body", () => SetSkipFirstBody(!SkipsFirstBody))
            {
                IsChecked = HasCompletionBody,
                IsEnabled = !StartsWithCompletion,
                ToolTip = StartsWithCompletion ? "Its first body is the 'completion' body, which only runs when the control packet or child behaviour finishes"
                    : "The first body only runs when the control packet or child behaviour finishes"
            },
            new("Child behaviour...", () => IsPickingChild = true) { ToolTip = "The behaviour or object slot the state runs as its child" },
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
        var targets = Canvas.Cards.Select(card => (BlueprintMenuItem?)new BlueprintMenuItem(card.Name, () => SetExecute(index, card.Name))
        {
            IsChecked = row.Target == card.Name
        }).ToList();
        targets.Add(null);
        targets.Add(new BlueprintMenuItem("Nowhere", () => SetExecute(index, null)) { IsChecked = row.Target == null, ToolTip = "The body goes to no state" });
        var menu = new List<BlueprintMenuItem?>
        {
            new("Edit condition and values...", () => row.EditCondition())
            {
                ToolTip = "The body's kind, condition, threshold, window, weight and restart (a double click on its head)"
            },
            new("Edit commands...", () => row.EditCommands())
            {
                ToolTip = "The body's commands one by one or as text (a double click on them)"
            },
            null,
            new("Execute") { Children = targets, ToolTip = "The state the body goes to" },
            new("Restart", () => SetRestart(index, !row.Restarts))
            {
                IsChecked = row.Restarts, ToolTip = "restart = true: a jump to its own state enters it again, its child behaviour and timer starting over"
            },
            null
        };
        if (row.Kind != BodyKind.Else)
        {
            menu.Add(new BlueprintMenuItem("Make it an 'else' body", () => SetBodyKind(index, BodyKind.Else)));
        }

        if (index == 0 && row.Kind != BodyKind.Completion)
        {
            menu.Add(new BlueprintMenuItem("Make it the 'completion' body", () => SetBodyKind(index, BodyKind.Completion)));
        }

        menu.Add(null);
        menu.Add(new BlueprintMenuItem("Move up", () => MoveBody(index, index - 1)) { IsEnabled = index > 0 });
        menu.Add(new BlueprintMenuItem("Move down", () => MoveBody(index, index + 1)) { IsEnabled = index < Rows.Count - 1 });
        menu.Add(null);
        menu.Add(new BlueprintMenuItem("Remove body", () => RemoveBody(index)));
        return menu;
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

    // The state's edit by its name as it is when it's made
    private bool Edit(Func<string, Func<AgentLabScript, ScriptChange>> edit) => Canvas.Edit(edit(Name));
}
