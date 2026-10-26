using ReactiveUI;
using ReactiveUI.Avalonia;

namespace TtLab.Samples.Notes;

public partial class NotesPanelView : ReactiveUserControl<NotesPanelViewModel>
{
    public NotesPanelView()
    {
        InitializeComponent();
        NoteList.DoubleTapped += (_, _) =>
        {
            if (NoteList.SelectedItem is NoteRow row)
            {
                ViewModel?.Open(row);
            }
        };
        // Shown, it lists the notes as they are now
        this.WhenActivated(_ => ViewModel?.Refresh());
    }
}
