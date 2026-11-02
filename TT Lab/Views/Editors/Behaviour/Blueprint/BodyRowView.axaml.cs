using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

internal partial class BodyRowView : UserControl
{
    // What's put into the row for the field typed in a part's place
    private readonly FieldPlacement _field = new();
    private bool _dragging;
    private BodyRowViewModel? _row;
    // The head shown before and after a part of it typed in its place
    private CodeLine? _before;
    private CodeLine? _after;

    public BodyRowView()
    {
        InitializeComponent();
        // The handle moves the body among its state's bodies, the card isn't dragged
        Handle.PointerPressed += OnHandlePressed;
        Handle.PointerMoved += OnHandleMoved;
        Handle.PointerReleased += OnHandleReleased;
        Handle.PointerCaptureLost += (_, _) => EndDrag();
        // A click on a part types it in its place once the button's let go of without dragging the card (Nodify's container takes the press)
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Bubble, true);
    }

    // The field's editor while one is typed in a part's place of the row
    internal InlineScriptEditor? FieldEditor => _field.Editor;

    private BodyRowViewModel? Model => DataContext as BodyRowViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_row != null)
        {
            _row.PropertyChanged -= OnRowChanged;
        }

        _row = Model;
        if (_row != null)
        {
            _row.PropertyChanged += OnRowChanged;
        }

        ShowField();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BodyRowViewModel.Editing):
                ShowField();
                break;
            case nameof(BodyRowViewModel.Head):
                ShowAround();
                break;
        }
    }

    // A row moved to another place of its card (its body moved, an undo putting it back) gets a view there: the field typed in its place
    // shows again in that view, the one it had went with the old view
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        ShowField();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        HideField();
        base.OnDetachedFromVisualTree(e);
    }

    // What's under the pointer goes by where it is, not by the press's source: the row's own border takes presses of parts whose picture is
    // being drawn anew (the row picked by the press)
    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Model is not { } row)
        {
            return;
        }

        if (ClickAt(e, row) is { } click)
        {
            this.FindAncestorOfType<BlueprintView>()?.ArmClick(e, row.Card, click);
        }
    }

    private Action? ClickAt(PointerEventArgs e, BodyRowViewModel row)
    {
        bool In(Visual part) => FieldPlacement.IsOver(part, e);

        foreach (var line in HeadLines())
        {
            if (In(line) && line.IndexAt(e.GetPosition(line)) is { } under)
            {
                return row.HeadClick(line.ShownOffset + under, line.ShownOffset + (line.CaretAt(e.GetPosition(line)) ?? under));
            }
        }

        if (In(ThresholdChip))
        {
            return row.ValueClick(BodyValue.Threshold, CaretIn(ThresholdChip, e));
        }

        if (In(WindowChip))
        {
            return row.ValueClick(BodyValue.Window, CaretIn(WindowChip, e));
        }

        if (In(WeightChip))
        {
            return row.ValueClick(BodyValue.Weight, CaretIn(WeightChip, e));
        }

        if (In(RestartChip))
        {
            return row.RestartClick();
        }

        if (Commands.GetVisualDescendants().OfType<CodeLine>().FirstOrDefault(In) is { DataContext: CommandLineViewModel command } code)
        {
            return row.CommandClick(command, code.CaretAt(e.GetPosition(code)) ?? command.Code.Text.Length);
        }

        return In(More) ? row.MoreClick() : null;
    }

    // The head's lines of the row: its own, or what's shown around a part of it typed in its place
    private IEnumerable<CodeLine> HeadLines()
    {
        yield return HeadText;
        if (_before is { } before && before.DataContext == Model)
        {
            yield return before;
        }

        if (_after is { } after && after.DataContext == Model)
        {
            yield return after;
        }
    }

    private static int CaretIn(Border chip, PointerEventArgs e) => FieldPlacement.CaretIn((TextBlock)chip.Child!, e);

    // The field typed in a part's place shown there: in the head between what's shown around it, on a value's chip, over the commands; and
    // what's said of it under the line. Made once a part is clicked, gone with it
    private void ShowField()
    {
        var field = VisualRoot == null ? null : Model?.Editing;
        if (field == _field.Field)
        {
            return;
        }

        HideField();
        if (field == null || Model is not { } row)
        {
            return;
        }

        var editor = _field.Start(field);
        var message = editor.MessageText;
        if (row.IsEditingHead)
        {
            editor.FontSize = HeadText.FontSize;
            _before = new CodeLine { FontSize = HeadText.FontSize };
            _after = new CodeLine { FontSize = HeadText.FontSize };
            ShowAround();
            var line = new StackPanel { Orientation = Orientation.Horizontal, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
            line.Children.Add(_before);
            line.Children.Add(editor);
            line.Children.Add(_after);
            Grid.SetColumn(line, 1);
            _field.Add(Head, Head.Children.Count, line);
            message.Margin = new Thickness(14, 0, 6, 2);
            _field.Add(Lines, Lines.Children.IndexOf(Head) + 1, message);
        }
        else if (field is ValueFieldViewModel value)
        {
            var chip = value.Value switch
            {
                BodyValue.Threshold => ThresholdChip,
                BodyValue.Window => WindowChip,
                _ => WeightChip
            };
            var shown = (TextBlock)chip.Child!;
            editor.FontSize = shown.FontSize;
            var label = new TextBlock { Text = BodyRowViewModel.LabelOf(value.Value), Foreground = shown.Foreground, FontSize = shown.FontSize, VerticalAlignment = VerticalAlignment.Center };
            var typing = new Border { Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, editor } } };
            typing.Classes.Add("blueprintValue");
            _field.Add(Values, Values.Children.IndexOf(chip), typing);
            message.Margin = new Thickness(14, 0, 6, 2);
            _field.Add(Lines, Lines.Children.IndexOf(Values) + 1, message);
        }
        else
        {
            editor.FontSize = HeadText.FontSize;
            editor.Margin = new Thickness(14, 0, 6, 0);
            var at = Lines.Children.IndexOf(Commands);
            _field.Add(Lines, at, editor);
            message.Margin = new Thickness(14, 1, 6, 2);
            _field.Add(Lines, at + 1, message);
        }
    }

    // What the head shows around the part typed in its place, a head made an 'if' one's no part of the row's: its references and parts aren't
    // the row's
    private void ShowAround()
    {
        if (_before == null || _after == null || _field.Field is not { } field || Model is not { } row)
        {
            return;
        }

        var (before, after, afterAt) = row.HeadAround(field);
        _before.Code = before;
        _after.Code = after;
        _after.ShownOffset = afterAt ?? 0;
        _before.DataContext = _after.DataContext = afterAt == null ? null : row;
    }

    private void HideField()
    {
        _field.Clear();
        _before = null;
        _after = null;
    }

    private void OnHandlePressed(object? sender, PointerPressedEventArgs e)
    {
        if (Model is not { Card.IsEditable: true } || !e.GetCurrentPoint(Handle).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragging = true;
        e.Pointer.Capture(Handle);
        Row.Classes.Add("dragged");
        e.Handled = true;
    }

    private void OnHandleMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var (others, to) = Target(e);
        foreach (var other in others)
        {
            other.DropBefore.IsVisible = false;
            other.DropAfter.IsVisible = false;
        }

        if (Model is { } row && to != row.Index && others.Count > 0)
        {
            if (to < others.Count)
            {
                others[to].DropBefore.IsVisible = true;
            }
            else
            {
                others[^1].DropAfter.IsVisible = true;
            }
        }

        e.Handled = true;
    }

    private void OnHandleReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var (_, to) = Target(e);
        var row = Model;
        e.Pointer.Capture(null);
        EndDrag();
        e.Handled = true;
        if (row != null && to != row.Index)
        {
            row.Card.MoveBody(row.Index, to);
        }
    }

    private void EndDrag()
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        Row.Classes.Remove("dragged");
        foreach (var other in Siblings())
        {
            other.DropBefore.IsVisible = false;
            other.DropAfter.IsVisible = false;
        }
    }

    // The card's other rows, and where the dragged one goes among all of them: past every other row whose middle is above the pointer
    private (List<BodyRowView> Others, int To) Target(PointerEventArgs e)
    {
        var others = Siblings().Where(view => view != this).ToList();
        var panel = this.GetVisualParent<Visual>() ?? this;
        var y = e.GetPosition(panel).Y;
        var to = others.Count(other => other.TranslatePoint(new Point(0, other.Bounds.Height / 2), panel) is { } middle && y > middle.Y);
        return (others, to);
    }

    private IEnumerable<BodyRowView> Siblings() =>
        this.FindAncestorOfType<ItemsControl>()?.GetVisualDescendants().OfType<BodyRowView>() ?? [];
}
