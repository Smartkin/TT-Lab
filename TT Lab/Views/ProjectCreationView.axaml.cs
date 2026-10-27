using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using TT_Lab.ViewModels;

namespace TT_Lab.Views;

internal partial class ProjectCreationView : BurnBridgeWindow<ProjectCreationViewModel>
{
    public ProjectCreationView()
    {
        InitializeComponent();
    }
}