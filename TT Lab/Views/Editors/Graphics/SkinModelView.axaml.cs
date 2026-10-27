using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using TT_Lab.ViewModels.Editors.Graphics;

namespace TT_Lab.Views.Editors.Graphics;

internal partial class SkinModelView : BurnBridgeControl<SkinModelViewModel>
{
    public SkinModelView()
    {
        InitializeComponent();
    }
}