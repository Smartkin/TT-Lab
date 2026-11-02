using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using System.Threading.Tasks;
using Avalonia;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Assets.Overrides;
using TT_Lab.Blueprints;
using TT_Lab.Controls;
using TT_Lab.Project;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// The blueprint's gestures: each a BlueprintGraphEdits edit of the graph shown, one step of the document's history through the session
// (its change of the script and its layout together, or the layout alone). What an edit can't do is said in the canvas's notice and changes
// nothing; while the script doesn't parse nothing is edited
internal sealed partial class BlueprintViewModel
{
    internal const string ReadOnlyNotice = "The script doesn't parse: the blueprint is read-only until it does";
    private const string FrameTitle = "Frame";
    private const string NoteText = "Note";
    private const int FrameMargin = 24;
    private const int FrameTitleHeight = 30;
    private const int NoteWidth = 220;

    private ReactiveCommand<Unit, Unit>? _deleteCommand;
    private ReactiveCommand<Unit, Unit>? _renameCommand;
    private ReactiveCommand<Unit, Unit>? _duplicateCommand;
    private ReactiveCommand<Unit, Unit>? _autoArrangeCommand;
    private ReactiveCommand<Unit, Unit>? _resetLayoutCommand;
    private bool _resetChecked;
    private string? _whyNotReset;

    // What the last edit couldn't do
    [Reactive]
    private string? _notice;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canResetLayout;

    // Removing the state the behaviour starts in asks first, which the tests answer
    internal static Func<string, string, IReadOnlyList<string>, Task<int?>> Ask { get; set; } = ChoiceDialogue.Ask;

    public ReactiveCommand<Unit, Unit> DeleteCommand => _deleteCommand ??= ReactiveCommand.CreateFromTask(DeleteSelectionAsync);

    public ReactiveCommand<Unit, Unit> RenameCommand => _renameCommand ??= ReactiveCommand.Create(RenameSelection);

    public ReactiveCommand<Unit, Unit> DuplicateCommand => _duplicateCommand ??= ReactiveCommand.Create(DuplicateSelection);

    public ReactiveCommand<Unit, Unit> AutoArrangeCommand => _autoArrangeCommand ??= ReactiveCommand.Create(AutoArrange);

    public ReactiveCommand<Unit, Unit> ResetLayoutCommand => _resetLayoutCommand ??= ReactiveCommand.Create(ResetLayout);

    // Whether dragged nodes, frames and notes snap to the grid (Ctrl held moves them freely), an editor preference
    public bool Snaps
    {
        get => Preferences.GetPreference<bool>(UiPreferences.BlueprintSnap);
        set
        {
            if (value == Snaps)
            {
                return;
            }

            Preferences.SetPreference(UiPreferences.BlueprintSnap, value);
            this.RaisePropertyChanged();
        }
    }

    /// <summary>
    /// A gesture made of the graph shown (of the script as it is now), one step of the document's history named after it; false when it isn't
    /// made, the notice saying why
    /// </summary>
    public bool Apply(Func<BlueprintGraph, BlueprintEdit> gesture)
    {
        if (!CanEdit())
        {
            return false;
        }

        BlueprintEdit edit;
        try
        {
            edit = gesture(_graph!);
        }
        catch (AgentLabEditException e)
        {
            Notice = e.Message;
            return false;
        }

        return Apply(edit);
    }

    // An edit of the graph shown made
    private bool Apply(BlueprintEdit edit)
    {
        // The gaps the refresh after it takes, never a later one's: an edit the session refuses leaves the gaps as they are
        _gapsOfEdit = edit.Gaps;
        try
        {
            _applying = true;
            try
            {
                _session.Apply(edit);
            }
            finally
            {
                _applying = false;
            }

            Notice = null;
            Hint = null;
            // An edit of the gaps alone changes nothing of the document
            if (_refreshDue || !ReferenceEquals(edit.Gaps, _gaps))
            {
                Refresh();
            }

            return true;
        }
        catch (AgentLabEditException e)
        {
            Notice = e.Message;
            return false;
        }
        finally
        {
            _gapsOfEdit = null;
        }
    }

    // Whether a gesture can be made now: not while the script doesn't parse, of the graph of the script as it is (what's typed parsed first)
    private bool CanEdit()
    {
        if (IsReadOnly || _session.EnsureCurrent().Error != null || _graph == null)
        {
            Notice = ReadOnlyNotice;
            return false;
        }

        if (_refreshDue || !ReferenceEquals(_graph.Script, _session.LastGood))
        {
            Refresh();
        }

        return true;
    }

    /// <summary>
    /// An edit of the layout alone (frames and notes), one step of the history
    /// </summary>
    public void EditLayout(string description, Func<BlueprintLayout, BlueprintLayout> change)
    {
        Apply(graph => new BlueprintEdit(description, null, change(graph.Layout), graph.Gaps));
    }

    /// <summary>
    /// A value typed into a pin (a switch, a choice, a reference), one step
    /// </summary>
    public bool SetValue(BlueprintPinViewModel pin, string? value)
    {
        return Apply(graph => BlueprintGraphEdits.SetValue(graph, pin.Key, value));
    }

    /// <summary>
    /// Why the node can't be named so, null when it can: what the compiler takes for a redefinition of a state's, const's or packet's name
    /// </summary>
    public string? WhyNotName(BlueprintNodeViewModel node, string name)
    {
        var script = _session.LastGood;
        if (script == null)
        {
            return ReadOnlyNotice;
        }

        switch (node.Kind)
        {
            case BlueprintNodeKind.State:
                return Reasons(BehaviourEdits.WhyNotStateName(script, name, Definitions, node.Title));
            case BlueprintNodeKind.Const:
                return Reasons(BehaviourEdits.WhyNotConstName(script, name, Definitions, node.Title));
            case BlueprintNodeKind.Packet:
                return Reasons(BehaviourEdits.WhyNotPacketName(script, name, Definitions, node.Title));
            default:
                return $"A {node.KindText.ToLowerInvariant()} has no name of its own";
        }

        static string? Reasons(IReadOnlyList<string> reasons) => reasons.Count == 0 ? null : string.Join("\n", reasons);
    }

    public bool Rename(BlueprintNodeViewModel node, string name)
    {
        return Apply(graph => BlueprintGraphEdits.Rename(graph, node.Key, name));
    }

    /// <summary>
    /// A new state at a place of the canvas, named like the decompiler names states, its name typed over once it's there
    /// </summary>
    public void AddState(Point at)
    {
        if (!CanEdit())
        {
            return;
        }

        var name = BehaviourEdits.NewStateName(_graph!.Script, Definitions);
        if (Apply(graph => BlueprintGraphEdits.AddState(graph, Round(at), name)) && StateNode(name) is { } node)
        {
            Select(node);
            node.StartRenaming();
        }
    }

    public void AddConst(BlueprintPinType type, Point at) => AddNode(graph => BlueprintGraphEdits.AddConst(graph, type, Round(at)));

    public void AddPacket(Point at) => AddNode(graph => BlueprintGraphEdits.AddPacket(graph, Round(at)));

    /// <summary>
    /// An assigner at a place of the canvas: one more of the starter's, or the starter's first with the starter, which a behaviour without one
    /// gets with it (it starts on its own from then on)
    /// </summary>
    public void AddAssigner(Point at)
    {
        AddNode(graph =>
        {
            if (graph.Script.Behaviour?.Starter == null)
            {
                var started = BlueprintGraphEdits.SetValue(graph, new BlueprintPinKey(BlueprintNodeKey.Behaviour, BlueprintGraph.StarterSwitch), "true");
                var moved = BlueprintGraphEdits.Move(started.GraphAfter(graph), new Dictionary<BlueprintNodeKey, BlueprintPoint>
                {
                    [BlueprintNodeKey.Assigner(0)] = BlueprintMetrics.Snap(Round(at))
                });
                return started with { Layout = moved.Layout, Description = "Added an assigner, the behaviour starting on its own" };
            }

            var empty = graph.Node(BlueprintNodeKey.Behaviour)!.Pins.Last(pin => pin.IsEmptySlot && pin.Type == BlueprintPinType.Assigner);
            return BlueprintGraphEdits.AddAssigner(graph, Round(at), empty.Key);
        });
    }

    /// <summary>
    /// A command of the name, loose at a place of the canvas (wired nowhere: not run until it's wired into a body)
    /// </summary>
    public void AddCommand(string name, Point at) => AddNode(graph => BlueprintGraphEdits.AddCommand(graph, name, Round(at)));

    public void AddCondition(string name, Point at) => AddNode(graph => BlueprintGraphEdits.AddCondition(graph, name, Round(at)));

    // A gesture adding nodes, which are picked once they're there: the view models its refresh made (by their keys an insert renumbering
    // the nodes after it picked the last of them)
    internal void AddNode(Func<BlueprintGraph, BlueprintEdit> gesture)
    {
        if (Apply(gesture))
        {
            SelectOnly(_madeNodes.ToList());
        }
    }

    /// <summary>
    /// What Delete takes out: the picked nodes (not the behaviour's), frames and notes, one step; the state the behaviour starts in only once
    /// it's said that the first state starts it then
    /// </summary>
    public async Task DeleteSelectionAsync()
    {
        var nodes = _nodeList.Where(node => node.IsSelected && node.Kind != BlueprintNodeKind.Behaviour).ToList();
        var frames = _frames.Where(frame => frame.IsSelected).Select(frame => frame.Id).ToHashSet();
        var notes = _notes.Where(note => note.IsSelected).Select(note => note.Id).ToHashSet();
        if (nodes.Count + frames.Count + notes.Count == 0 || !CanEdit() || !await ConfirmRemovingAsync(nodes))
        {
            return;
        }

        Apply(graph =>
        {
            var edit = nodes.Count == 0 ? new BlueprintEdit(string.Empty, null, graph.Layout, graph.Gaps) : BlueprintGraphEdits.Delete(graph, nodes.Select(node => node.Key));
            var layout = edit.Layout with
            {
                Groups = edit.Layout.Groups.Where(group => !frames.Contains(group.Id)).ToList(),
                Comments = edit.Layout.Comments.Where(comment => !notes.Contains(comment.Id)).ToList()
            };
            var parts = new List<string>();
            if (nodes.Count > 0)
            {
                parts.Add(nodes.Count == 1 ? nodes[0].Title : $"{nodes.Count} nodes");
            }

            if (frames.Count > 0)
            {
                parts.Add(frames.Count == 1 ? "a frame" : $"{frames.Count} frames");
            }

            if (notes.Count > 0)
            {
                parts.Add(notes.Count == 1 ? "a note" : $"{notes.Count} notes");
            }

            return edit with { Layout = layout, Description = $"Deleted {string.Join(" and ", parts)}" };
        });
    }

    // The state the behaviour starts in goes only once it's said that the first state starts it then
    private async Task<bool> ConfirmRemovingAsync(IReadOnlyList<BlueprintNodeViewModel> nodes)
    {
        if (_graph?.Script.Behaviour?.StartState?.Name is not { } start || nodes.All(node => node.Key != BlueprintNodeKey.State(start)))
        {
            return true;
        }

        var states = nodes.Count(node => node.Kind == BlueprintNodeKind.State);
        var answer = await Ask("Delete state", $"{start} is the state the behaviour starts in: without it the behaviour starts in its first state.",
            [states == 1 ? $"Delete {start}" : $"Delete the {states} states"]);
        return answer == 0;
    }

    /// <summary>
    /// Ctrl+D: copies of the picked nodes next to them (commands, conditions and assigners loose), picked in their place
    /// </summary>
    public void DuplicateSelection()
    {
        var keys = _nodeList.Where(node => node.IsSelected && node.Kind != BlueprintNodeKind.Behaviour).Select(node => node.Key).ToList();
        if (keys.Count > 0)
        {
            AddNode(graph => BlueprintGraphEdits.Duplicate(graph, keys));
        }
    }

    /// <summary>
    /// F2: the name of the one node picked, the title of the one frame or the text of the one note
    /// </summary>
    public void RenameSelection()
    {
        var picked = Items.Where(item => item.IsSelected).ToList();
        switch (picked.Count == 1 ? picked[0] : null)
        {
            case BlueprintNodeViewModel node:
                node.StartRenaming();
                break;
            case GroupFrameViewModel frame:
                frame.StartRenaming();
                break;
            case CanvasNoteViewModel note:
                note.StartEditing();
                break;
        }
    }

    /// <summary>
    /// Every pin of the node shown (a step of the layout), or the pins at a new node's value folded away again: the ones it keeps shown
    /// (the canvas's own, no step) and, unfolded, the node folded (a step)
    /// </summary>
    public void SetUnfolded(BlueprintNodeViewModel node, bool unfolded)
    {
        if (!unfolded && _kept.RemoveWhere(pin => pin.Node == node.Key) > 0 && !node.Node.IsUnfolded)
        {
            Refresh();
            return;
        }

        Apply(graph => BlueprintGraphEdits.SetUnfolded(graph, node.Key, unfolded));
    }

    // The behaviour starts in the state
    public void MakeStart(BlueprintNodeViewModel state)
    {
        Apply(graph => BlueprintGraphEdits.Wire(graph, new BlueprintPinKey(BlueprintNodeKey.Behaviour, BlueprintGraph.Start), new BlueprintPinKey(state.Key, BlueprintGraph.In)));
    }

    public void AddBody(BlueprintNodeViewModel state) => Apply(graph => BlueprintGraphEdits.AddBody(graph, state.Title));

    public void MoveBody(BlueprintSectionViewModel section, int to) => Apply(graph => BlueprintGraphEdits.MoveBody(graph, section.Node.Title, section.Index, to));

    public void RemoveBody(BlueprintSectionViewModel section) => Apply(graph => BlueprintGraphEdits.RemoveBody(graph, section.Node.Title, section.Index));

    public void SetCompletion(BlueprintNodeViewModel state, bool on) => Apply(graph => BlueprintGraphEdits.SetCompletion(graph, state.Title, on));

    public void MakeConstant(BlueprintPinViewModel pin) => AddNode(graph => BlueprintGraphEdits.MakeConstant(graph, pin.Key));

    public void Unwire(BlueprintPinViewModel pin) => Apply(graph => BlueprintGraphEdits.Unwire(graph, pin.Key));

    public void Unwire(BlueprintWireViewModel wire) => Apply(graph => BlueprintGraphEdits.Unwire(graph, wire.Wire));

    public void InsertPin(BlueprintPinViewModel pin) => Apply(graph => BlueprintGraphEdits.InsertPin(graph, pin.Key));

    public void RemovePin(BlueprintPinViewModel pin) => Apply(graph => BlueprintGraphEdits.RemovePin(graph, pin.Key));

    public void Replace(BlueprintNodeViewModel node, string name) => Apply(graph => BlueprintGraphEdits.Replace(graph, node.Key, name));

    // The nodes picked, the others not
    internal void SelectOnly(IEnumerable<BlueprintNodeViewModel> nodes)
    {
        var picked = nodes.ToHashSet();
        foreach (var item in Items)
        {
            item.IsSelected = item is BlueprintNodeViewModel node && picked.Contains(node);
        }
    }

    private void Select(BlueprintNodeViewModel node) => SelectOnly([node]);

    // What the drag moved, one step of the layout: the nodes placed from then on (decision 4), frames and notes where they are
    private void CommitMoves()
    {
        if (IsReadOnly || _graph == null)
        {
            ShowPlaces();
            return;
        }

        var places = new Dictionary<BlueprintNodeKey, BlueprintPoint>();
        foreach (var node in _nodeList)
        {
            var place = Round(node.Location);
            if (place != node.Node.Place)
            {
                places[node.Key] = place;
            }
        }

        var groups = _frames.Select(frame => frame.ToGroup()).ToList();
        var comments = _notes.Select(note => note.ToComment()).ToList();
        var layout = _graph.Layout;
        var framesMoved = groups.Where(group => layout.Groups.FirstOrDefault(old => old.Id == group.Id) is not { } old || old != group).ToList();
        var notesMoved = comments.Count(comment => layout.Comments.FirstOrDefault(old => old.Id == comment.Id) is not { } old || old != comment);
        var parts = new List<string>();
        if (places.Count > 0)
        {
            parts.Add(places.Count == 1 ? NodeOf(places.Keys.First())!.Title : $"{places.Count} nodes");
        }

        if (framesMoved.Count > 0)
        {
            parts.Add(framesMoved.Count == 1 ? $"frame {framesMoved[0].Title}" : $"{framesMoved.Count} frames");
        }

        if (notesMoved > 0)
        {
            parts.Add(notesMoved == 1 ? "a note" : $"{notesMoved} notes");
        }

        if (parts.Count == 0 || !Apply(graph =>
            {
                var moved = places.Count > 0 ? BlueprintGraphEdits.Move(graph, places).Layout : graph.Layout;
                return new BlueprintEdit($"Moved {string.Join(" and ", parts)}", null, moved with { Groups = groups, Comments = comments }, graph.Gaps);
            }))
        {
            ShowPlaces();
        }
    }

    // Every node, frame and note where the graph has it
    private void ShowPlaces()
    {
        foreach (var node in _nodeList)
        {
            node.Location = new Point(node.Node.Place.X, node.Node.Place.Y);
        }

        if (_graph != null)
        {
            ShowFrames(_graph.Layout.Groups);
            ShowNotes(_graph.Layout.Comments);
        }
    }

    /// <summary>
    /// A frame around the picked nodes, or at a place of the canvas when none is picked; its title is being edited once it's there
    /// </summary>
    public void AddFrame(Point at)
    {
        if (!CanEdit())
        {
            return;
        }

        var picked = _nodeList.Where(node => node.IsSelected).ToList();
        var id = _graph!.Layout.NewId();
        BlueprintGroup group;
        if (picked.Count > 0)
        {
            var bounds = picked.Select(node => node.Bounds).Aggregate((all, bound) => all.Union(bound));
            group = new BlueprintGroup(id, FrameTitle, (int)Math.Floor(bounds.X) - FrameMargin, (int)Math.Floor(bounds.Y) - FrameMargin - FrameTitleHeight,
                (int)Math.Ceiling(bounds.Width) + 2 * FrameMargin, (int)Math.Ceiling(bounds.Height) + 2 * FrameMargin + FrameTitleHeight);
        }
        else
        {
            var place = BlueprintMetrics.Snap(Round(at));
            group = new BlueprintGroup(id, FrameTitle, place.X, place.Y, 400, 300);
        }

        EditLayout(picked.Count > 0 ? $"Framed {(picked.Count == 1 ? picked[0].Title : $"{picked.Count} nodes")}" : "Added a frame",
            layout => layout with { Groups = layout.Groups.Append(group).ToList() });
        _frames.FirstOrDefault(frame => frame.Id == id)?.StartRenaming();
    }

    public void RenameFrame(GroupFrameViewModel frame, string title)
    {
        if (title == frame.Title || title.Length == 0)
        {
            return;
        }

        EditLayout($"Renamed frame {frame.Title} to {title}", layout => layout with
        {
            Groups = layout.Groups.Select(group => group.Id == frame.Id ? group with { Title = title } : group).ToList()
        });
    }

    // Its size once a resize ends
    public void ResizeFrame(GroupFrameViewModel frame)
    {
        var size = frame.ToGroup();
        EditLayout($"Resized frame {frame.Title}", layout => layout with
        {
            Groups = layout.Groups.Select(group => group.Id == frame.Id ? group with { Width = size.Width, Height = size.Height } : group).ToList()
        });
        ShowPlaces();
    }

    public void RemoveFrame(GroupFrameViewModel frame)
    {
        EditLayout($"Removed frame {frame.Title}", layout => layout with { Groups = layout.Groups.Where(group => group.Id != frame.Id).ToList() });
    }

    /// <summary>
    /// A note at a place of the canvas, its text being edited once it's there
    /// </summary>
    public void AddNote(Point at)
    {
        if (!CanEdit())
        {
            return;
        }

        var place = BlueprintMetrics.Snap(Round(at));
        var id = _graph!.Layout.NewId();
        EditLayout("Added a note", layout => layout with { Comments = layout.Comments.Append(new BlueprintComment(id, NoteText, place.X, place.Y, NoteWidth)).ToList() });
        _notes.FirstOrDefault(note => note.Id == id)?.StartEditing();
    }

    public void EditNote(CanvasNoteViewModel note, string text)
    {
        if (text == note.Text)
        {
            return;
        }

        EditLayout("Edited a note", layout => layout with
        {
            Comments = layout.Comments.Select(comment => comment.Id == note.Id ? comment with { Text = text } : comment).ToList()
        });
    }

    public void RemoveNote(CanvasNoteViewModel note)
    {
        EditLayout("Removed a note", layout => layout with { Comments = layout.Comments.Where(comment => comment.Id != note.Id).ToList() });
    }

    /// <summary>
    /// Every node of the script laid out anew, the way unpacking lays graphs out, the loose nodes in a row under them; frames and notes stay
    /// where they are
    /// </summary>
    public void AutoArrange() => Apply(BlueprintGraphEdits.AutoArrange);

    /// <summary>
    /// Why the layout can't be put back to the one of the game's graph (or of the mod's it's of) below the project's override, null when it
    /// can: only the game's and mods' graphs have one, only of a .blab of theirs, and not while legacy mode writes the graph's files in place
    /// (what's below is the project's own then). The files below the project's don't change while TT Lab edits it, so it's asked once
    /// </summary>
    public string? WhyNotResetLayout()
    {
        if (!_resetChecked)
        {
            _resetChecked = true;
            _whyNotReset = Asset == null || !PackageAccess.IsLayered(Asset) ? "Only the game's and mods' graphs have a layout of their own to go back to"
                : !PackageAccess.SavesIntoOverride(Asset, ProjectContext.Current) ? "Legacy mode saves the game's graph in place: its layout is the project's, the game's isn't kept under it"
                : RetailLayout() == null ? "The graph has no layout of its own to go back to"
                : null;
        }

        return _whyNotReset;
    }

    /// <summary>
    /// The layout of the graph as the game (or the mod) has it, without what the project changed of it, one step
    /// </summary>
    public void ResetLayout()
    {
        if (IsReadOnly || WhyNotResetLayout() != null || RetailLayout() is not { } retail)
        {
            Notice = IsReadOnly ? ReadOnlyNotice : WhyNotResetLayout();
            return;
        }

        Apply(graph => new BlueprintEdit("Reset the layout to retail", null, retail, graph.Gaps));
    }

    // What the layers below the project's override make of the graph's .blab
    private BlueprintLayout? RetailLayout()
    {
        if (Asset == null || ProjectContext.Current is not { } project)
        {
            return null;
        }

        try
        {
            return project.Overrides.SidecarBaseline(Asset, BlueprintLayoutFile.Extension, typeof(BlueprintLayout)) is { } baseline
                ? BlueprintLayoutFile.FromJson(baseline)
                : null;
        }
        catch (Exception e) when (e is Newtonsoft.Json.JsonException or System.IO.InvalidDataException or System.IO.IOException or UnauthorizedAccessException)
        {
            Notice = $"The game's layout of the graph couldn't be read: {e.Message}";
            return null;
        }
    }
}
