using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using TT_Lab.ViewModels.Composite;

namespace TT_Lab.Views.Composite;

internal partial class BoundingBoxView : BurnBridgeControl<BoundingBoxViewModel>
{
    public BoundingBoxView()
    {
        InitializeComponent();
    }
}