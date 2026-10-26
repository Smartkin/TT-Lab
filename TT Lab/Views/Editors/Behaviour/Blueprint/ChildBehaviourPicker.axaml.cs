using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

/// <summary>
/// What a state runs as its child: one of the behaviours the graph's scripts can name (BehaviourReferences' suggestions), one of the
/// object's behaviour slots or none, picked from a list filtered by what's typed, or typed as it is (a name, a URI, a number)
/// </summary>
public partial class ChildBehaviourPicker : UserControl
{
    public ChildBehaviourPicker()
    {
        InitializeComponent();
        Box.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble, true);
        Pick.Click += (_, _) => Commit();
    }

    private StateCardViewModel? Card => DataContext as StateCardViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Card is not { } card)
        {
            return;
        }

        var choices = card.ChildChoices();
        Box.ItemsSource = choices;
        Box.Text = card.IsObjectSlot ? card.Child : card.Child ?? "None";
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Box.Focus();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Commit();
            e.Handled = true;
        }
    }

    // The choice of the text typed when the list has one of it, the text as it is otherwise
    internal void Commit()
    {
        if (Card is not { } card)
        {
            return;
        }

        var text = Box.Text?.Trim() ?? string.Empty;
        var choice = Box.SelectedItem is ChildChoice selected && selected.ToString() == text
            ? selected
            : (Box.ItemsSource as System.Collections.Generic.IEnumerable<ChildChoice>)?.FirstOrDefault(item => item.ToString() == text);
        if (choice != null)
        {
            card.SetChild(choice);
        }
        else
        {
            card.SetChild(text);
        }
    }
}
