using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using TT_Lab.ViewModels.Composite;

namespace TT_Lab.Views.Composite;

internal partial class InstanceStateFlagsView : BurnBridgeControl<InstanceStateFlagsViewModel>
{
    public InstanceStateFlagsView()
    {
        InitializeComponent();
    }
}