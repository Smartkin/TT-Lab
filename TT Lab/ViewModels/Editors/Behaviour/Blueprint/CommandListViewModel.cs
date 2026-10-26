using System.Collections.ObjectModel;
using System.Linq;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A body's commands to edit, opened from its row: a one line editor per command (dragged by its handle to another place, its X taking it
/// out), a line after them a new one is typed on, and Edit as text for all of them as lines of one text. Each commit, removal and move is one
/// step of the document's history through TwinTech's edits of the body's commands
/// </summary>
public sealed partial class CommandListViewModel : ReactiveObject, IBodyEditor
{
    private bool _closed;

    public CommandListViewModel(BodyRowViewModel row, int? focus = null)
    {
        Row = row;
        Focus = focus;
        NewCommand = Watched(new CommandEditorViewModel(this, -1));
        Follow();
    }

    public BodyRowViewModel Row { get; }

    // The command whose editor gets the focus as the list opens, the new command's line for none
    public int? Focus { get; }

    public string Title => $"Commands of body {Row.Index} of {Row.Card.Name}";

    public ObservableCollection<CommandEditorViewModel> Commands { get; } = [];

    public CommandEditorViewModel NewCommand { get; }

    // The commands as lines of one text, while they're edited so
    [Reactive(SetModifier = AccessModifier.Private)]
    private CommandsTextFieldViewModel? _asText;

    public bool IsEditingAsText => AsText != null;

    public void Remove(CommandEditorViewModel command)
    {
        if (!command.IsNew)
        {
            var index = command.Index;
            Row.Card.Canvas.Edit(script => BehaviourEdits.RemoveCommand(script, Row.Card.Name, Row.Index, index));
        }
    }

    // A command dragged to another place among the body's
    public void Move(int index, int to)
    {
        if (index != to && index >= 0 && to >= 0 && index < Commands.Count && to < Commands.Count)
        {
            Row.Card.Canvas.Edit(script => BehaviourEdits.MoveCommand(script, Row.Card.Name, Row.Index, index, to));
        }
    }

    public void EditAsText()
    {
        if (AsText != null)
        {
            return;
        }

        CommitLines();
        var field = new CommandsTextFieldViewModel(this);
        field.Escaped += StopEditingAsText;
        field.Start();
        AsText = field;
        this.RaisePropertyChanged(nameof(IsEditingAsText));
    }

    // Commits the text, the list showing the commands it made
    public bool CommitText()
    {
        if (AsText is not { } field || !field.Commit())
        {
            return false;
        }

        StopEditingAsText();
        return true;
    }

    // Back to the list, what's typed in the text dropped
    public void StopEditingAsText()
    {
        if (AsText is not { } field)
        {
            return;
        }

        AsText = null;
        field.Escaped -= StopEditingAsText;
        field.Dispose();
        this.RaisePropertyChanged(nameof(IsEditingAsText));
    }

    // Each command's editor goes with its command wherever the change of the script put it (CommandAlignment), and so does what's typed in it,
    // which a commit then puts in that command's place: a command dragged or taken out above a line, or the document's undo, kept it at its
    // index over another command. The editors of commands gone go, new commands get one; only a dragged command's editor leaves its place in
    // the list, so the line being typed in keeps its view and the focus
    public void Follow()
    {
        if (_closed)
        {
            return;
        }

        var editors = Commands.ToList();
        var commands = Row.Syntax?.Commands ?? [];
        var (before, moved) = CommandAlignment.Align(editors.Select(editor => editor.CommittedText).ToList(), commands.Select(command => command.Text).ToList());
        var kept = before.Where(index => index >= 0).ToHashSet();
        for (var i = editors.Count - 1; i >= 0; i--)
        {
            if (!kept.Contains(i))
            {
                Commands.RemoveAt(i);
                Forget(editors[i]);
            }
        }

        for (var at = 0; at < before.Length; at++)
        {
            if (moved[at])
            {
                Commands.Remove(editors[before[at]]);
            }
        }

        // What's left is in the commands' order: the dragged editors and new ones go in at their places
        for (var at = 0; at < before.Length; at++)
        {
            if (before[at] < 0)
            {
                Commands.Insert(at, Watched(new CommandEditorViewModel(this, at)));
            }
            else if (moved[at])
            {
                Commands.Insert(at, editors[before[at]]);
            }
        }

        for (var at = 0; at < before.Length; at++)
        {
            if (before[at] >= 0)
            {
                var editor = editors[before[at]];
                editor.Index = at;
                editor.Follow();
            }
        }

        NewCommand.Follow();
        AsText?.Follow();
        this.RaisePropertyChanged(nameof(Title));
    }

    public void Recheck()
    {
        foreach (var command in Commands)
        {
            command.Recheck();
        }

        NewCommand.Recheck();
        AsText?.Recheck();
    }

    public void Close(bool commit)
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        if (commit)
        {
            if (AsText != null)
            {
                AsText.CommitIfItReads();
            }
            else
            {
                CommitLines();
            }
        }

        foreach (var command in Commands)
        {
            Forget(command);
        }

        Forget(NewCommand);
        if (AsText != null)
        {
            AsText.Escaped -= StopEditingAsText;
            AsText.Dispose();
        }
    }

    // What's typed and reads on the lines, the commands' from the last (their indexes stay) and the new one's
    private void CommitLines()
    {
        foreach (var command in Commands.Reverse().ToList())
        {
            command.CommitIfItReads();
        }

        NewCommand.CommitIfItReads();
    }

    private CommandEditorViewModel Watched(CommandEditorViewModel command)
    {
        command.Escaped += Escape;
        command.Start();
        return command;
    }

    private void Forget(CommandEditorViewModel command)
    {
        command.Escaped -= Escape;
        command.Dispose();
    }

    private void Escape() => Row.CloseEditor(false);
}
