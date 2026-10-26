using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using TT_Lab.ViewModels.Editors.Instance;

namespace TT_Lab.Views.Editors.Instance;

internal partial class PathView : BurnBridgeControl<PathViewModel>
{
    public PathView()
    {
        InitializeComponent();
    }
}