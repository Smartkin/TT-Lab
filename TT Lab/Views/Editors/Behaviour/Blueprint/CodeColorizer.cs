using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// Colours the lines of a part typed in a card's place by their tokens the way the cards colour theirs (<see cref="ColoredCode"/>): a line is a
/// value, a call or a command or two, which a grammar installed for every field would cost more than it shows
/// </summary>
internal sealed class CodeColorizer : DocumentColorizingTransformer
{
    protected override void ColorizeLine(DocumentLine line)
    {
        var text = CurrentContext.Document.GetText(line);
        foreach (var run in ColoredCode.Of(text).Runs)
        {
            if (run.Color == CodeColor.Plain || run.Start + run.Text.Length > text.Length)
            {
                continue;
            }

            var brush = CodeLine.BrushOf(run.Color);
            ChangeLinePart(line.Offset + run.Start, line.Offset + run.Start + run.Text.Length, element => element.TextRunProperties.SetForegroundBrush(brush));
        }
    }
}
