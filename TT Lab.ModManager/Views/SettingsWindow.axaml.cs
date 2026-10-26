using Avalonia.Controls;
using Avalonia.Interactivity;
using TT_Lab.ModManager.ViewModels;

namespace TT_Lab.ModManager.Views;

// Closes with true once the settings are taken
internal partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel settings && settings.Apply())
        {
            Close(true);
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
}
