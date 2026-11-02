using System;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

internal partial class StateCardView : UserControl
{
    // What's put into the card for the field typed in the place of one of its own parts
    private readonly FieldPlacement _field = new();
    private StateCardViewModel? _card;

    public StateCardView()
    {
        InitializeComponent();
        // Before Nodify's container takes the press for picking and dragging the card, which it still gets
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Bubble, true);
        RenameBox.AddHandler(KeyDownEvent, OnRenameKeyDown, RoutingStrategies.Tunnel);
        // Clicking away renames the state like Enter does, a name it can't have is left
        RenameBox.LostFocus += (_, _) =>
        {
            if (_card is { IsRenaming: true } card && !card.CommitRenaming())
            {
                card.CancelRenaming();
            }
        };
    }

    // The field's editor while one is typed in the place of the card's own parts
    internal InlineScriptEditor? FieldEditor => _field.Editor;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_card != null)
        {
            _card.PropertyChanged -= OnCardChanged;
        }

        _card = DataContext as StateCardViewModel;
        if (_card != null)
        {
            _card.PropertyChanged += OnCardChanged;
        }

        ShowField();
    }

    // A card the edit making it starts renaming (a state added) is laid out once it's renaming already, and a card whose view LazyCard makes
    // for a field typed in its place is asked for it before the view hears the card: the view is made in the change asking for it
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_card is { IsRenaming: true })
        {
            FocusRenameBox();
        }

        ShowField();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _field.Clear();
        base.OnDetachedFromVisualTree(e);
    }

    private void FocusRenameBox()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_card is not { IsRenaming: true } card)
            {
                return;
            }

            RenameBox.Focus();
            if (card.RenameCaret is { } caret)
            {
                RenameBox.ClearSelection();
                RenameBox.CaretIndex = Math.Clamp(caret, 0, RenameBox.Text?.Length ?? 0);
            }
            else
            {
                RenameBox.SelectAll();
            }
        });
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(StateCardViewModel.IsRenaming) when _card is { IsRenaming: true }:
                FocusRenameBox();
                break;
            case nameof(StateCardViewModel.Editing):
                ShowField();
                break;
        }
    }

    // The field typed in the place of one of the card's own parts shown there: the child or object slot on the chips' line, a new body's
    // condition in a row under the others; and what's said of it under it. Made once a part is clicked or the menu asks, gone with it
    private void ShowField()
    {
        var field = VisualRoot == null ? null : _card?.Editing;
        if (field == _field.Field)
        {
            return;
        }

        _field.Clear();
        if (field == null)
        {
            return;
        }

        var editor = _field.Start(field);
        var message = editor.MessageText;
        if (field.Part == FieldPart.NewBody)
        {
            // The rows' heads' font
            const double size = 12;
            var (before, after) = BodyRowViewModel.HeadAroundCondition(ConditionFieldViewModel.DefaultThreshold);
            editor.FontSize = size;
            var line = new StackPanel { Orientation = Orientation.Horizontal, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
            line.Children.Add(new CodeLine { Code = before, FontSize = size });
            line.Children.Add(editor);
            line.Children.Add(new CodeLine { Code = after, FontSize = size });
            var head = new Grid { Height = 24, ColumnDefinitions = new ColumnDefinitions("14,*") };
            Grid.SetColumn(line, 1);
            head.Children.Add(line);
            message.Margin = new Thickness(14, 0, 6, 2);
            var row = new Border { Margin = new Thickness(6, 4, 6, 0), Padding = new Thickness(0, 3), Child = new StackPanel { Children = { head, message } } };
            row.Classes.Add("blueprintRow");
            _field.Add(CardLines, CardLines.Children.IndexOf(Rows) + 1, row);
        }
        else
        {
            var chip = new Border { VerticalAlignment = VerticalAlignment.Center };
            chip.Classes.Add("blueprintChip");
            chip.Classes.Add("child");
            var shown = (TextBlock)ChildChip.Child!;
            editor.FontSize = shown.FontSize;
            if (field.Part == FieldPart.Slot)
            {
                var label = new TextBlock { Text = StateCardViewModel.SlotLabel, FontSize = shown.FontSize, Foreground = shown.Foreground, VerticalAlignment = VerticalAlignment.Center };
                chip.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, editor } };
            }
            else
            {
                chip.Child = editor;
            }

            _field.Add(Chips, 0, chip);
            message.Margin = new Thickness(8, 0, 8, 2);
            _field.Add(CardLines, CardLines.Children.IndexOf(Chips) + 1, message);
        }
    }

    private void OnRenameKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                _card?.CommitRenaming();
                e.Handled = true;
                break;
            case Key.Escape:
                _card?.CancelRenaming();
                e.Handled = true;
                break;
        }
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_card is not { } card || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (FieldPlacement.IsOver(ChildChip, e))
            {
                card.Canvas.OpenChild(card);
                e.Handled = true;
                return;
            }

            // A reference on a line of the card's code opens what it finds, the line found by where the pointer is
            if (ReferenceLineAt(e) is { } at && at.Line.OpenAt(at.Index))
            {
                e.Handled = true;
                return;
            }
        }

        // The rows' parts are their views' (by the press's source: what's under the pointer in the row, its own border taking presses of
        // parts drawn anew), what's typed in place takes its own presses
        if (e.Source is Visual visual && (visual as BodyRowView ?? visual.FindAncestorOfType<BodyRowView>()) is { DataContext: BodyRowViewModel row })
        {
            card.Canvas.PickRow(row);
            return;
        }

        if (!e.Handled && e.KeyModifiers == KeyModifiers.None && ClickAt(e, card) is { } click)
        {
            this.FindAncestorOfType<BlueprintView>()?.ArmClick(e, card, click);
        }

        card.Canvas.PickCard(card);
    }

    // A click on the name, the child's chip or the Interrupting chip, by where the pointer is
    private Action? ClickAt(PointerEventArgs e, StateCardViewModel card)
    {
        if (FieldPlacement.IsOver(TitleBox, e))
        {
            return card.NameClick(FieldPlacement.CaretIn(Title, e));
        }

        if (FieldPlacement.IsOver(ChildChip, e))
        {
            return card.ChildClick(FieldPlacement.CaretIn((TextBlock)ChildChip.Child!, e));
        }

        return FieldPlacement.IsOver(InterruptingChip, e) ? card.InterruptingClick() : null;
    }

    // The line of the card's code under the pointer whose references it finds (a body's head, a command) and the place of what it shows there
    private (IReferenceLine Line, int Index)? ReferenceLineAt(PointerEventArgs e)
    {
        var code = this.GetVisualDescendants().OfType<CodeLine>()
            .FirstOrDefault(line => line.DataContext is IReferenceLine && line.IsEffectivelyVisible && new Rect(line.Bounds.Size).Contains(e.GetPosition(line)));
        return code is { DataContext: IReferenceLine line } && code.IndexAt(e.GetPosition(code)) is { } index ? (line, code.ShownOffset + index) : null;
    }
}
