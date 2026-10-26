using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using TT_Lab.ViewModels.Editors.Instance.Cameras;

namespace TT_Lab.Views.Editors.Instance.Cameras;

internal partial class CameraPoint2View : BurnBridgeControl<CameraPoint2ViewModel>
{
    public CameraPoint2View()
    {
        InitializeComponent();
    }
}