using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

internal partial class StateCardView : UserControl
{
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

    // The flyouts open last: the child behaviour picker and the condition an 'if' body is added with
    internal Flyout? ChildFlyout { get; private set; }

    internal Flyout? ConditionFlyout { get; private set; }

    protected override void OnDataContextChanged(System.EventArgs e)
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
    }

    // A card the edit making it starts renaming (a state added) is laid out once it's renaming already, and a card whose view LazyCard makes
    // for a picker is asked for it before the view hears the card: the view is made in the change asking for it
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_card is not { } card)
        {
            return;
        }

        if (card.IsRenaming)
        {
            FocusRenameBox();
        }

        ShowChildPicker(card);
        ShowConditionPicker(card);
    }

    private void FocusRenameBox()
    {
        Dispatcher.UIThread.Post(() =>
        {
            RenameBox.Focus();
            RenameBox.SelectAll();
        });
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(StateCardViewModel.IsRenaming) when _card is { IsRenaming: true }:
                FocusRenameBox();
                break;
            case nameof(StateCardViewModel.IsPickingChild) when _card is { } card:
                ShowChildPicker(card);
                break;
            case nameof(StateCardViewModel.IsPickingCondition) when _card is { } card:
                ShowConditionPicker(card);
                break;
        }
    }

    private void ShowChildPicker(StateCardViewModel card)
    {
        ChildFlyout = Show(ChildFlyout, card.IsPickingChild, () => Open(new ChildBehaviourPicker { DataContext = card }, ChildChip.IsVisible ? ChildChip : Header,
            () => card.IsPickingChild = false));
    }

    private void ShowConditionPicker(StateCardViewModel card)
    {
        ConditionFlyout = Show(ConditionFlyout, card.IsPickingCondition, () => Open(ConditionPicker(card), Header, () => card.IsPickingCondition = false));
    }

    // A picker's flyout is open while the card asks for it, opened once the view is in a window
    private Flyout? Show(Flyout? flyout, bool asked, System.Func<Flyout> open)
    {
        if (!asked)
        {
            flyout?.Hide();
            return flyout;
        }

        return flyout is { IsOpen: true } || VisualRoot == null ? flyout : open();
    }

    private static Flyout Open(Control content, Control anchor, System.Action closed)
    {
        var flyout = new Flyout { Content = content, Placement = PlacementMode.Bottom };
        flyout.Closed += (_, _) => closed();
        flyout.ShowAt(anchor);
        return flyout;
    }

    // An 'if' body is made with its condition: the game's conditions to pick from, Enter adds the body
    private Control ConditionPicker(StateCardViewModel card)
    {
        var box = new AutoCompleteBox
        {
            Name = "ConditionBox",
            ItemsSource = card.Canvas.Conditions,
            FilterMode = AutoCompleteFilterMode.ContainsOrdinal,
            MinimumPrefixLength = 0,
            MaxDropDownHeight = 280,
            Watermark = "A condition"
        };
        var add = new Button { Content = "Add", Padding = new Thickness(10, 2), HorizontalAlignment = HorizontalAlignment.Right };
        void Add()
        {
            if (box.Text?.Trim() is { Length: > 0 } condition)
            {
                card.IsPickingCondition = false;
                card.AddBody(BodyKind.If, condition);
            }
        }

        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Add();
                e.Handled = true;
            }
        }, RoutingStrategies.Bubble, true);
        add.Click += (_, _) => Add();
        box.Loaded += (_, _) => box.Focus();
        var panel = new StackPanel { Spacing = 6, Width = 300 };
        panel.Children.Add(new TextBlock { Text = $"An 'if' body of {card.Name} with the condition", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(box);
        panel.Children.Add(add);
        return panel;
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
            if (e.Source is Visual source && (source == ChildChip || source.GetVisualAncestors().Contains(ChildChip)))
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

        // A double click on the name renames the state: Nodify's container takes the pointer as it's pressed, so the gestures raise
        // DoubleTapped on it, never on the title (by where the pointer is, the card's border taking the presses of parts drawn anew)
        if (e.ClickCount == 2 && Title.IsEffectivelyVisible && new Rect(Title.Bounds.Size).Contains(e.GetPosition(Title)))
        {
            Dispatcher.UIThread.Post(card.StartRenaming);
            return;
        }

        if (e.Source is Visual visual && (visual as BodyRowView ?? visual.FindAncestorOfType<BodyRowView>()) is { DataContext: BodyRowViewModel row })
        {
            card.Canvas.PickRow(row);
            return;
        }

        card.Canvas.PickCard(card);
    }

    // The line of the card's code under the pointer whose references it finds (a body's head, a command) and the place of what it shows there
    private (IReferenceLine Line, int Index)? ReferenceLineAt(PointerEventArgs e)
    {
        var code = this.GetVisualDescendants().OfType<CodeLine>()
            .FirstOrDefault(line => line.DataContext is IReferenceLine && line.IsEffectivelyVisible && new Rect(line.Bounds.Size).Contains(e.GetPosition(line)));
        return code is { DataContext: IReferenceLine line } && code.IndexAt(e.GetPosition(code)) is { } index ? (line, index) : null;
    }
}
