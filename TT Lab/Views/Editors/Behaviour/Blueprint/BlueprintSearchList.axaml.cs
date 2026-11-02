using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Views.Editors.Behaviour.Blueprint;

internal partial class BlueprintSearchList : UserControl
{
    private const int PageStep = 8;

    public BlueprintSearchList()
    {
        InitializeComponent();
        // The search box keeps the keyboard: the arrows move through what it shows
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        Results.Tapped += OnResultTapped;
    }

    private BlueprintChoicesViewModel? Choices => DataContext as BlueprintChoicesViewModel;

    internal void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Choices is not { } choices)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down:
                choices.MoveHighlight(1);
                break;
            case Key.Up:
                choices.MoveHighlight(-1);
                break;
            case Key.PageDown:
                choices.MoveHighlight(PageStep);
                break;
            case Key.PageUp:
                choices.MoveHighlight(-PageStep);
                break;
            case Key.Enter:
                choices.PickHighlighted();
                break;
            case Key.Escape:
                choices.Close();
                break;
            default:
                return;
        }

        if (choices.Highlighted is { } highlighted)
        {
            Results.ScrollIntoView(highlighted);
        }

        e.Handled = true;
    }

    private void OnResultTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Avalonia.Visual source || source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: BlueprintChoice choice })
        {
            return;
        }

        Choices?.Pick(choice);
    }
}
