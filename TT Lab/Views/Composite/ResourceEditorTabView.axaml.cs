using ReactiveUI.Avalonia;
using TT_Lab.Controls;
using TT_Lab.ViewModels.Composite;

namespace TT_Lab.Views.Composite;

internal partial class ResourceEditorTabView : ReactiveUserControl<ResourceEditorTabViewModel>
{
    public ResourceEditorTabView()
    {
        InitializeComponent();
        FocusKeeper.KeepFocusIn(this);
    }
}
