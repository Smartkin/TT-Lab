using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using ReactiveUI;
using TT_Lab.Views.Editors;

namespace TtLab.Samples.Notes;

public partial class NoteColorFieldView : DocumentBaseView<NoteColorFieldViewModel>
{
    public NoteColorFieldView()
    {
        InitializeComponent();
    }

    // The picker would hand the color it showed to the next note's view model
    protected override bool RebindsOnRecycle => true;

    protected override void HandleActivation(CompositeDisposable disposables)
    {
        this.Bind(ViewModel, viewModel => viewModel.ShownColor, view => view.Picker.Color).DisposeWith(disposables);
    }
}
