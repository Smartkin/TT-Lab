using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ReactiveUI.Avalonia;
using TT_Lab.Commands;
using TT_Lab.ViewModels.Usages;

namespace TT_Lab.Views.Usages;

internal partial class UsagesView : ReactiveUserControl<UsagesViewModel>
{
    public UsagesView()
    {
        InitializeComponent();
    }

    private void UsagesTree_OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Control)?.DataContext is UsageRow row)
        {
            Open(row);
        }
    }

    private void UsagesTree_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && UsagesTree.SelectedItem is UsageRow row)
        {
            e.Handled = true;
            Open(row);
        }
    }

    private void Open_OnClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is UsageRow row)
        {
            Open(row);
        }
    }

    private void Locate_OnClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is UsageHolderRow holder)
        {
            ViewModel?.Locate(holder);
        }
    }

    private void Refresh_OnClick(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is { } usages)
        {
            CommandMenus.Start(usages.RefreshAsync, "Finding usages again");
        }
    }

    private void Open(UsageRow row)
    {
        if (ViewModel is { } usages)
        {
            CommandMenus.Start(() => usages.OpenAsync(row), $"Opening {row.Holder.Caption}");
        }
    }
}
