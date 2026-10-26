using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using TT_Lab.ViewModels.Editors.Instance;

namespace TT_Lab.Views.Editors.Instance;

internal partial class ObjectInstanceView : BurnBridgeControl<ObjectInstanceViewModel>
{
    public ObjectInstanceView()
    {
        InitializeComponent();
    }
}