using System.Collections.Generic;
using System.Linq;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

/// <summary>
/// A command of a body's row, coloured by its tokens; its tooltip is what hovering the command's name in the code says, worked out once
/// it's shown
/// </summary>
public sealed partial class CommandLineViewModel : ReactiveObject
{
    private LazyTip? _tip;

    public CommandLineViewModel(BodyRowViewModel row)
    {
        Row = row;
    }

    public BodyRowViewModel Row { get; }

    [Reactive]
    private ColoredCode _code = ColoredCode.Empty;

    [Reactive]
    private string? _problems;

    [Reactive]
    private bool _hasErrors;

    [Reactive]
    private bool _hasWarnings;

    public LazyTip Tip => _tip ??= new LazyTip(MakeTip);

    internal CommandSyntax? Syntax { get; private set; }

    internal void Show(CommandSyntax command)
    {
        Syntax = command;
        if (command.Text != Code.Text)
        {
            Code = ColoredCode.Of(command.Text);
        }

        ResetTip();
    }

    internal void Retarget(CommandSyntax command)
    {
        Syntax = command;
        ResetTip();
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
        ResetTip();
    }

    private void ResetTip()
    {
        if (_tip == null)
        {
            return;
        }

        _tip = null;
        this.RaisePropertyChanged(nameof(Tip));
    }

    private string MakeTip()
    {
        var lines = new List<string>();
        if (Problems != null)
        {
            lines.Add(Problems);
        }

        if (Syntax != null && Row.Card.Script is { } script && AgentLabCompletion.GetHover(script.Text, Syntax.NameSpan.Start, Row.Card.Canvas.Definitions) is { } hover)
        {
            lines.Add(hover.Title);
            if (!string.IsNullOrEmpty(hover.Description))
            {
                lines.Add(hover.Description);
            }
        }

        if (lines.Count == 0)
        {
            lines.Add(Syntax?.Text ?? Code.Text);
        }

        return string.Join("\n", lines);
    }

    public override string ToString() => Code.Text;
}
