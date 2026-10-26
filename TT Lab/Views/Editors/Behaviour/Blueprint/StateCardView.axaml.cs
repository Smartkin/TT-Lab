using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

public partial class StateCardView : UserControl
{
    public StateCardView()
    {
        InitializeComponent();
        // Before Nodify's container takes the press for picking and dragging the card, which it still gets
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Bubble, true);
    }

    private StateCardViewModel? Model => DataContext as StateCardViewModel;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Model is not { } card || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Source is Visual source && (source == ChildChip || source.GetVisualAncestors().Contains(ChildChip)))
        {
            card.Canvas.OpenChild(card);
            e.Handled = true;
            return;
        }

        if (e.Source is Visual visual && (visual as BodyRowView ?? visual.FindAncestorOfType<BodyRowView>()) is { DataContext: BodyRowViewModel row })
        {
            card.Canvas.PickRow(row);
            return;
        }

        card.Canvas.PickCard(card);
    }
}
