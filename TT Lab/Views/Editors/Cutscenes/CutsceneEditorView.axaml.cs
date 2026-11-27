using ReactiveUI.Avalonia;
using TT_Lab.Controls;
using TT_Lab.ViewModels.Editors.Cutscenes;

namespace TT_Lab.Views.Editors.Cutscenes;

internal partial class CutsceneEditorView : ReactiveUserControl<CutsceneEditorViewModel>
{
    public CutsceneEditorView()
    {
        InitializeComponent();
        FocusKeeper.KeepFocusIn(this);
    }
}
