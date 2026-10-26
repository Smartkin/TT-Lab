using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Assets.Overrides;
using TT_Lab.Blueprints;
using TT_Lab.Controls;
using TT_Lab.Project;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// The blueprint's edits: each one step of the document's history through the session (Apply for the script and the layout together,
// ApplyLayout for the layout alone), the script changed by TwinTech's edits. What an edit can't do is said in the canvas's notice and changes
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
    private ReactiveCommand<Unit, Unit>? _autoArrangeCommand;
    private ReactiveCommand<Unit, Unit>? _resetLayoutCommand;
    private ReactiveCommand<object?, Unit>? _connectCommand;
    private ReactiveCommand<object?, Unit>? _disconnectCommand;
    private IReadOnlyList<string>? _conditions;
    private string? _conditionsOf;
    private bool _resetChecked;
    private string? _whyNotReset;

    // What the last edit couldn't do
    [Reactive]
    private string? _notice;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _priority = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _graphPriority = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canResetLayout;

    // Removing the state the behaviour starts in asks first, which the tests answer
    internal static Func<string, string, IReadOnlyList<string>, Task<int?>> Ask { get; set; } = ChoiceDialogue.Ask;

    public ReactiveCommand<Unit, Unit> DeleteCommand => _deleteCommand ??= ReactiveCommand.CreateFromTask(DeleteSelectionAsync);

    public ReactiveCommand<Unit, Unit> RenameCommand => _renameCommand ??= ReactiveCommand.Create(RenameSelection);

    public ReactiveCommand<Unit, Unit> AutoArrangeCommand => _autoArrangeCommand ??= ReactiveCommand.Create(AutoArrange);

    public ReactiveCommand<Unit, Unit> ResetLayoutCommand => _resetLayoutCommand ??= ReactiveCommand.Create(ResetLayout);

    // A wire let go of over a card: the pins' data, a pair of Nodify's
    public ReactiveCommand<object?, Unit> ConnectCommand => _connectCommand ??= ReactiveCommand.Create<object?>(parameter =>
    {
        if (parameter is ITuple { Length: 2 } pair)
        {
            Connect(pair[0], pair[1]);
        }
    });

    // A pin's or a wire's disconnect gesture (Alt and a click)
    public ReactiveCommand<object?, Unit> DisconnectCommand => _disconnectCommand ??= ReactiveCommand.Create<object?>(Disconnect);

    // The game's conditions, what an 'if' body is made with
    public IReadOnlyList<string> Conditions
    {
        get
        {
            var definitions = Definitions;
            if (_conditions == null || _conditionsOf != definitions)
            {
                _conditions = ConditionNamesOf(definitions);
                _conditionsOf = definitions;
            }

            return _conditions;
        }
    }

    /// <summary>
    /// An edit of the script, and of the layout when given, one step of the document's history named after the edit; false when it isn't
    /// made, the notice saying why
    /// </summary>
    public bool Edit(Func<AgentLabScript, ScriptChange> edit, Func<BlueprintLayout, BlueprintLayout>? layout = null)
    {
        if (IsReadOnly)
        {
            Notice = ReadOnlyNotice;
            return false;
        }

        try
        {
            _session.Apply(edit, layout);
            Notice = null;
            return true;
        }
        catch (AgentLabEditException e)
        {
            Notice = e.Message;
            return false;
        }
    }

    /// <summary>
    /// An edit of the layout alone, one step of the history; the states the layout placed itself become the graph's own with it
    /// </summary>
    public void EditLayout(string description, Func<BlueprintLayout, BlueprintLayout> change)
    {
        if (IsReadOnly)
        {
            Notice = ReadOnlyNotice;
            return;
        }

        _session.ApplyLayout(description, change(PlacedLayout()));
        Notice = null;
    }

    /// <summary>
    /// A new state at a place of the canvas, named like the decompiler names states; its card's name is being edited once it's there
    /// </summary>
    public void AddState(Point at)
    {
        var name = BehaviourEdits.NewStateName(_session.EnsureCurrent(), Definitions);
        if (Edit(script => BehaviourEdits.AddState(script, Definitions, name), layout => layout.WithState(name, Round(at))))
        {
            CardOf(name)?.StartRenaming();
        }
    }

    /// <summary>
    /// Takes the states out, one step: their cards' places too, and a [StartFrom] naming one after asking (the first state starts the
    /// behaviour then)
    /// </summary>
    public async Task RemoveStatesAsync(IReadOnlyList<StateCardViewModel> cards)
    {
        if (cards.Count == 0 || IsReadOnly || !await ConfirmRemovingAsync(cards))
        {
            return;
        }

        RemoveStates(cards);
    }

    /// <summary>
    /// What Delete takes out: the picked cards' states, frames and notes, one step
    /// </summary>
    public async Task DeleteSelectionAsync()
    {
        var cards = _cards.Where(card => card.IsSelected).ToList();
        var frames = _frames.Where(frame => frame.IsSelected).Select(frame => frame.Id).ToHashSet();
        var notes = _notes.Where(note => note.IsSelected).Select(note => note.Id).ToHashSet();
        if (IsReadOnly || cards.Count + frames.Count + notes.Count == 0 || !await ConfirmRemovingAsync(cards))
        {
            return;
        }

        if (frames.Count + notes.Count == 0)
        {
            RemoveStates(cards);
            return;
        }

        using (_document.History.BeginGroup("Deleted from the blueprint"))
        {
            RemoveStates(cards);
            EditLayout("Deleted from the blueprint", layout => layout with
            {
                Groups = layout.Groups.Where(group => !frames.Contains(group.Id)).ToList(),
                Comments = layout.Comments.Where(comment => !notes.Contains(comment.Id)).ToList()
            });
        }
    }

    // The state the behaviour starts in goes only once it's said that the first state starts it then
    private async Task<bool> ConfirmRemovingAsync(IReadOnlyList<StateCardViewModel> cards)
    {
        if (_session.EnsureCurrent().Behaviour?.StartFrom?.Value is not { } start || cards.All(card => card.Name != start))
        {
            return true;
        }

        var answer = await Ask("Remove state", $"{start} is the state the behaviour starts in: without it the behaviour starts in its first state.",
            [cards.Count == 1 ? $"Remove {start}" : $"Remove the {cards.Count} states"]);
        return answer == 0;
    }

    private void RemoveStates(IReadOnlyList<StateCardViewModel> cards)
    {
        if (cards.Count == 0)
        {
            return;
        }

        var names = cards.Select(card => card.Name).ToList();
        using (_document.History.BeginGroup(names.Count == 1 ? $"Removed state {names[0]}" : $"Removed {names.Count} states"))
        {
            foreach (var name in names)
            {
                if (!Edit(script => BehaviourEdits.RemoveState(script, name), layout => layout.WithoutState(name)))
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// F2: the name of the one card picked, the title of the one frame or the text of the one note
    /// </summary>
    public void RenameSelection()
    {
        var picked = Items.Where(item => item.IsSelected).ToList();
        switch (picked.Count == 1 ? picked[0] : null)
        {
            case StateCardViewModel card:
                card.StartRenaming();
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
    /// A wire dragged from a row's pin to a card (either way round): the row's body executes the card's state
    /// </summary>
    public void Connect(object? source, object? target)
    {
        if (source is not BodyRowViewModel && target is BodyRowViewModel)
        {
            (source, target) = (target, source);
        }

        var card = target switch
        {
            StateCardViewModel state => state,
            BodyRowViewModel other => other.Card,
            _ => null
        };
        if (source is BodyRowViewModel row && card != null)
        {
            row.Card.SetExecute(row.Index, card.Name);
        }
    }

    private void Disconnect(object? parameter)
    {
        var row = parameter switch
        {
            BodyRowViewModel pin => pin,
            ConnectionViewModel connection => connection.Source,
            _ => null
        };
        if (row?.Target != null)
        {
            row.Card.SetExecute(row.Index, null);
        }
    }

    /// <summary>
    /// A frame around the picked cards, or at a place of the canvas when none is picked; its title is being edited once it's there
    /// </summary>
    public void AddFrame(Point at)
    {
        var picked = _cards.Where(card => card.IsSelected).ToList();
        var layout = PlacedLayout();
        var id = layout.NewId();
        BlueprintGroup group;
        if (picked.Count > 0)
        {
            var bounds = picked.Select(card => card.Bounds).Aggregate((all, bound) => all.Union(bound));
            group = new BlueprintGroup(id, FrameTitle, (int)Math.Floor(bounds.X) - FrameMargin, (int)Math.Floor(bounds.Y) - FrameMargin - FrameTitleHeight,
                (int)Math.Ceiling(bounds.Width) + 2 * FrameMargin, (int)Math.Ceiling(bounds.Height) + 2 * FrameMargin + FrameTitleHeight);
        }
        else
        {
            var place = Round(at);
            group = new BlueprintGroup(id, FrameTitle, place.X, place.Y, 400, 300);
        }

        EditLayout(picked.Count > 0 ? $"Framed {(picked.Count == 1 ? picked[0].Name : $"{picked.Count} cards")}" : "Added a frame",
            current => current with { Groups = current.Groups.Append(group).ToList() });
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
        ShowLayout();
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
        var place = Round(at);
        var id = PlacedLayout().NewId();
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
    /// Every card laid out anew, the way unpacking lays graphs out; frames and notes stay where they are
    /// </summary>
    public void AutoArrange()
    {
        if (_session.LastGood is not { } script)
        {
            return;
        }

        var arranged = BlueprintAutoLayout.Layout(BlueprintGraphShape.Of(script));
        EditLayout("Auto-arranged the blueprint", layout => layout with { States = arranged.States });
    }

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

        _session.ApplyLayout("Reset the layout to retail", retail);
        Notice = null;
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

    /// <summary>
    /// The behaviour's [Priority(n)] typed: a number, or nothing to take it off
    /// </summary>
    public void SetPriority(string? text)
    {
        if (ReadPriority(text, out var priority) && priority != PriorityOf(_shown?.Behaviour?.Priority))
        {
            Edit(script => BehaviourEdits.SetPriority(script, priority));
        }

        ShowPriorities();
    }

    /// <summary>
    /// The behaviour's [GraphPriority(n)] typed: a number, or nothing to take it off
    /// </summary>
    public void SetGraphPriority(string? text)
    {
        if (ReadPriority(text, out var priority) && priority != PriorityOf(_shown?.Behaviour?.GraphPriority))
        {
            Edit(script => BehaviourEdits.SetGraphPriority(script, priority));
        }

        ShowPriorities();
    }

    private bool ReadPriority(string? text, out int? priority)
    {
        priority = null;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            priority = value;
            return true;
        }

        Notice = $"{text} isn't a priority: a priority is a whole number";
        return false;
    }

    private static int? PriorityOf(AttributeSyntax? attribute) =>
        attribute?.Value is { } value && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var priority) ? priority : null;

    // What the toolbar's fields and the reset show of the script the cards show
    private void ShowPriorities()
    {
        Priority = _shown?.Behaviour?.Priority?.Value ?? string.Empty;
        GraphPriority = _shown?.Behaviour?.GraphPriority?.Value ?? string.Empty;
        CanResetLayout = WhyNotResetLayout() == null;
    }

    /// <summary>
    /// The context menu of what's right clicked: a row, a card, a wire, a frame, a note, or the canvas at a place of it
    /// </summary>
    public IReadOnlyList<BlueprintMenuItem?> MenuFor(object? target, Point at)
    {
        if (IsReadOnly)
        {
            return [new BlueprintMenuItem("The blueprint is read-only while the script doesn't parse") { IsEnabled = false }];
        }

        return target switch
        {
            BodyRowViewModel row => row.Card.RowMenu(row.Index),
            CommandLineViewModel line => line.Row.Card.RowMenu(line.Row.Index),
            StateCardViewModel card => card.Menu(),
            ConnectionViewModel connection => [new BlueprintMenuItem("Disconnect", () => Disconnect(connection))
            {
                ToolTip = $"Takes the execute of {connection.Source.Card.Name}'s body out"
            }],
            GroupFrameViewModel frame =>
            [
                new BlueprintMenuItem("Rename frame", frame.StartRenaming) { Gesture = "F2" },
                new BlueprintMenuItem("Remove frame", () => RemoveFrame(frame)) { Gesture = "Delete", ToolTip = "Takes the frame away, its cards stay" }
            ],
            CanvasNoteViewModel note =>
            [
                new BlueprintMenuItem("Edit note", note.StartEditing) { Gesture = "F2" },
                new BlueprintMenuItem("Remove note", () => RemoveNote(note)) { Gesture = "Delete" }
            ],
            _ => CanvasMenu(at)
        };
    }

    private IReadOnlyList<BlueprintMenuItem?> CanvasMenu(Point at)
    {
        var menu = new List<BlueprintMenuItem?>
        {
            new("Add state here", () => AddState(at)),
            new(_cards.Any(card => card.IsSelected) ? "Frame the picked cards" : "Add frame here", () => AddFrame(at)),
            new("Add note here", () => AddNote(at)),
            null,
            new("Auto-arrange", AutoArrange) { ToolTip = "Lays every card out anew the way unpacking lays graphs out" }
        };
        if (Asset != null && PackageAccess.IsLayered(Asset))
        {
            var whyNot = WhyNotResetLayout();
            menu.Add(new BlueprintMenuItem("Reset layout to retail", ResetLayout)
            {
                IsEnabled = whyNot == null,
                ToolTip = whyNot ?? "Puts the cards, frames and notes back where the game's graph has them (the mod's, for a graph a mod has)"
            });
        }

        return menu;
    }

    // The conditions' names of the definitions, every one the game has
    private static IReadOnlyList<string> ConditionNamesOf(string definitions)
    {
        string text;
        try
        {
            text = AgentLabDefinitionFiles.ReadText(AgentLabDefinitionFiles.ConditionsFor(definitions));
        }
        catch (Exception e) when (e is System.IO.IOException)
        {
            return [];
        }

        var names = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("condition ", StringComparison.Ordinal))
            {
                continue;
            }

            var name = trimmed["condition ".Length..];
            var end = name.IndexOf('(');
            if (end > 0)
            {
                names.Add(name[..end].Trim());
            }
        }

        return names.Where(name => name is not ("Next" or "Else")).Distinct().OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
