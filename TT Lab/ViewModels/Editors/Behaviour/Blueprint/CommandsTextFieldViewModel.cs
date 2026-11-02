using System;
using System.Linq;
using TT_Lab.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A body's commands as one text typed over their lines, many at once: the text from its first command to its last as the script has it (the
/// lines after the first without the indent they share), committed in their place (<see cref="BehaviourEdits.ReplaceCommands"/>, one step:
/// nothing written takes them all out). Ctrl+Enter commits, Enter puts in a line. It opens with the caret where the command clicked is
/// (a place in the command's own text), or on a new last line
/// </summary>
internal sealed class CommandsTextFieldViewModel : ScriptFieldViewModel
{
    private readonly int? _command;
    private readonly int _column;
    private readonly bool _addsLine;

    public CommandsTextFieldViewModel(BodyRowViewModel row, int? command = null, int column = 0, bool addsLine = false) : base(row.Card, row, FragmentKind.Commands, true)
    {
        _command = command;
        _column = column;
        _addsLine = addsLine;
    }

    public override FieldPart Part => FieldPart.Commands;

    protected override string? Read(AgentLabScript script)
    {
        if (ValueFieldViewModel.BodyOf(script, Place) is not { } body)
        {
            return null;
        }

        return body.Commands.Count == 0
            ? string.Empty
            : Dedented(script.Text[body.Commands[0].Span.Start..body.Commands[^1].Span.End]);
    }

    protected override void Opened()
    {
        if (_addsLine)
        {
            if (CommittedText.Length > 0)
            {
                Reset(CommittedText + "\n");
            }

            Caret = Text.Length;
            return;
        }

        if (_command is not { } index || Card.Script is not { } script || ValueFieldViewModel.BodyOf(script, Place) is not { } body || index >= body.Commands.Count)
        {
            return;
        }

        var first = body.Commands[0].Span.Start;
        var at = body.Commands[index].Span.Start - first + Math.Clamp(_column, 0, body.Commands[index].Span.Length);
        Caret = DedentedOffset(script.Text[first..body.Commands[^1].Span.End], at);
    }

    protected override AgentLabTextContext? ContextIn(AgentLabScript script)
    {
        try
        {
            return AgentLabTextContext.OfCommands(script, Place.State, Place.Body);
        }
        catch (AgentLabEditException)
        {
            return null;
        }
    }

    // The commands as they are but for lines' ends after them change nothing (a new last line left empty)
    protected override Func<AgentLabScript, ScriptChange>? Operation(string text, FieldPlace place)
    {
        if (text.TrimEnd() == CommittedText.TrimEnd())
        {
            return null;
        }

        return script => BehaviourEdits.ReplaceCommands(script, place.State, place.Body, text);
    }

    protected override TextSpan? PlaceIn(AgentLabScript script, FieldPlace place, string text)
    {
        return ValueFieldViewModel.BodyOf(script, place) is { Commands.Count: > 0 } body
            ? TextSpan.FromBounds(body.Commands[0].Span.Start, body.Commands[^1].Span.End)
            : null;
    }

    protected override void Followed(AgentLabScript script) => Placeholder = "Commands, a line each: Ctrl+Enter puts them in";

    // The lines after the first (which starts at the first command) without the indent they all have
    internal static string Dedented(string text)
    {
        var lines = text.Split('\n');
        if (lines.Length < 2)
        {
            return text;
        }

        var shared = SharedIndent(lines);
        for (var i = 1; i < lines.Length; i++)
        {
            lines[i] = lines[i][Cut(lines[i], shared)..];
        }

        return string.Join("\n", lines);
    }

    // Where a place of the text is once it's dedented: a place in a line's cut indent is the line's start
    internal static int DedentedOffset(string text, int offset)
    {
        var lines = text.Split('\n');
        var shared = SharedIndent(lines);
        var (start, removed) = (0, 0);
        for (var i = 0; i < lines.Length; i++)
        {
            var cut = i == 0 ? 0 : Cut(lines[i], shared);
            if (offset <= start + lines[i].Length)
            {
                return offset - removed - Math.Min(cut, Math.Max(0, offset - start));
            }

            removed += cut;
            start += lines[i].Length + 1;
        }

        return text.Length - removed;
    }

    private static int SharedIndent(string[] lines) => lines.Skip(1).Where(line => line.Trim().Length > 0).Select(IndentOf).DefaultIfEmpty(0).Min();

    // A blank line goes whole, another its share of the indent
    private static int Cut(string line, int shared) => line.Trim().Length == 0 ? line.Length - line.TrimStart(' ', '\t').Length : Math.Min(shared, IndentOf(line));

    private static int IndentOf(string line)
    {
        var indent = 0;
        while (indent < line.Length && line[indent] is ' ' or '\t')
        {
            indent++;
        }

        return indent;
    }
}
