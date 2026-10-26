using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Dock.Model.ReactiveUI.Controls;
using ReactiveUI;
using Splat;
using TT_Lab.Project;
using TT_Lab.ViewModels.Interfaces;

namespace TtLab.Samples.Notes;

// The Notes panel (Window > Notes, Tools > Notes): the open project's notes, where each is, read again when a project opens or closes and when
// asked to; a double click opens a note where it's edited (a chunk's note in its chunk's scene). A panel is a Dock document of the plugin's
// (DockPanels), a singleton of TT Lab's container, shown by its view (NotesPanelView)
public sealed class NotesPanelViewModel : Document
{
    private ProjectManager? _followed;
    private string _status = string.Empty;

    public NotesPanelViewModel()
    {
        Id = NotesEditor.PanelId;
        Title = "Notes";
        RefreshCommand = ReactiveCommand.Create(Refresh);
        Refresh();
    }

    public ObservableCollection<NoteRow> Notes { get; } = [];

    public string Status
    {
        get => _status;
        private set => this.RaiseAndSetIfChanged(ref _status, value);
    }

    public ReactiveCommand<Unit, Unit> RefreshCommand { get; }

    public void Refresh()
    {
        Follow();
        if (ProjectContext.Current is not { } project)
        {
            Clear();
            return;
        }

        Notes.Clear();
        foreach (var note in project.AssetManager.GetAllAssetsOf<Note>().OrderBy(note => note.Chunk, StringComparer.Ordinal).ThenBy(note => note.Alias, StringComparer.Ordinal))
        {
            var data = (NoteData)note.GetData();
            Notes.Add(new NoteRow(note, string.IsNullOrEmpty(note.Chunk) ? "In the project" : note.Chunk.Replace('\\', '/'), data.Text.Split('\n')[0].TrimEnd('\r'), data.Color));
        }

        Status = Notes.Count == 1 ? "1 note" : $"{Notes.Count} notes";
    }

    private void Clear()
    {
        Notes.Clear();
        Status = "No project is open";
    }

    public void Open(NoteRow row)
    {
        Locator.Current.GetService<ILabManager>()?.OpenEditor(row.Note);
    }

    // The projects the manager opens and closes, once there's a manager
    private void Follow()
    {
        if (_followed != null || ProjectContext.Manager is not { } manager)
        {
            return;
        }

        _followed = manager;
        manager.ProjectReady += _ => Dispatcher.UIThread.Post(Refresh);
        // The project is still the open one while it closes
        manager.ProjectClosing += () => Dispatcher.UIThread.Post(Clear);
    }
}

public sealed record NoteRow(Note Note, string Where, string FirstLine, UInt32 Color)
{
    public string Name => Note.Alias;

    public IBrush Brush { get; } = new ImmutableSolidColorBrush(NoteColorFieldViewModel.ToShown(Color));
}
