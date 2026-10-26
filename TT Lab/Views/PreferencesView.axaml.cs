using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using TT_Lab.ViewModels;

namespace TT_Lab.Views;

internal partial class PreferencesView : BurnBridgeWindow<PreferencesViewModel>
{
    public PreferencesView()
    {
        InitializeComponent();
    }
}