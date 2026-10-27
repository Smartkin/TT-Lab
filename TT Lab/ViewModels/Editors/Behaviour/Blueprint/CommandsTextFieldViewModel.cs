using System;
using System.Linq;
using TT_Lab.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A body's commands as one text, many lines at once: the text from its first command to its last as the script has it (the lines after the
/// first without the indent they share), committed in their place (<see cref="BehaviourEdits.ReplaceCommands"/>, one step). Ctrl+Enter
/// commits, Enter puts in a line
/// </summary>
internal sealed class CommandsTextFieldViewModel : ScriptFieldViewModel
{
    public CommandsTextFieldViewModel(CommandListViewModel list) : base(list.Row, FragmentKind.Commands, true)
    {
        List = list;
    }

    public CommandListViewModel List { get; }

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

    protected override Func<AgentLabScript, ScriptChange>? Operation(string text, FieldPlace place)
    {
        return script => BehaviourEdits.ReplaceCommands(script, place.State, place.Body, text);
    }

    protected override TextSpan? PlaceIn(AgentLabScript script, FieldPlace place, string text)
    {
        return ValueFieldViewModel.BodyOf(script, place) is { Commands.Count: > 0 } body
            ? TextSpan.FromBounds(body.Commands[0].Span.Start, body.Commands[^1].Span.End)
            : null;
    }

    // The lines after the first (which starts at the first command) without the indent they all have
    internal static string Dedented(string text)
    {
        var lines = text.Split('\n');
        if (lines.Length < 2)
        {
            return text;
        }

        var shared = lines.Skip(1).Where(line => line.Trim().Length > 0).Select(IndentOf).DefaultIfEmpty(0).Min();
        for (var i = 1; i < lines.Length; i++)
        {
            lines[i] = lines[i].Trim().Length == 0 ? lines[i].TrimStart(' ', '\t') : lines[i][Math.Min(shared, IndentOf(lines[i]))..];
        }

        return string.Join("\n", lines);
    }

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
