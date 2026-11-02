using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// What a card's view puts in for the field typed in a part's place (its editor, the line it's typed on, what's said under it) and takes
/// out again once the field isn't shown there; and where a click on a part is, by where the pointer is
/// </summary>
internal sealed class FieldPlacement
{
    private readonly List<(Panel Parent, Control Control)> _added = [];

    public ScriptFieldViewModel? Field { get; private set; }

    public InlineScriptEditor? Editor { get; private set; }

    // Whether the pointer is over a part shown, by where it is: a view's own border takes presses of parts whose picture is being drawn anew
    public static bool IsOver(Visual part, PointerEventArgs e) => part.IsEffectivelyVisible && new Rect(part.Bounds.Size).Contains(e.GetPosition(part));

    // The place between characters of a text nearest the pointer, where a click there puts the caret; its end past the text
    public static int CaretIn(TextBlock text, PointerEventArgs e)
    {
        var point = e.GetPosition(text);
        var hit = text.TextLayout.HitTestPoint(new Point(point.X - text.Padding.Left, point.Y - text.Padding.Top));
        return hit.IsInside ? hit.CharacterHit.FirstCharacterIndex + hit.CharacterHit.TrailingLength : text.Text?.Length ?? 0;
    }

    /// <summary>
    /// The field's editor, opened once it's laid out (its completion's list is placed by it): the view puts it where the field's part is
    /// </summary>
    public InlineScriptEditor Start(ScriptFieldViewModel field)
    {
        Clear();
        Field = field;
        var editor = new InlineScriptEditor { DataContext = field };
        Editor = editor;
        Dispatcher.UIThread.Post(() =>
        {
            if (Editor == editor)
            {
                editor.Open();
            }
        }, DispatcherPriority.Loaded);
        return editor;
    }

    public void Add(Panel parent, int index, Control control)
    {
        parent.Children.Insert(index, control);
        _added.Add((parent, control));
    }

    public void Clear()
    {
        foreach (var (parent, control) in _added)
        {
            parent.Children.Remove(control);
        }

        _added.Clear();
        Field = null;
        Editor = null;
    }
}
