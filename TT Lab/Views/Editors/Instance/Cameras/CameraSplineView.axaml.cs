using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using TT_Lab.ViewModels.Editors.Instance.Cameras;

namespace TT_Lab.Views.Editors.Instance.Cameras;

internal partial class CameraSplineView : BurnBridgeControl<CameraSplineViewModel>
{
    public CameraSplineView()
    {
        InitializeComponent();
    }
}