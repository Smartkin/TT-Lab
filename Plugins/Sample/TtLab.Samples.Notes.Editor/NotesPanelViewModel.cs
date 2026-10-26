using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reactive;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Dock.Model.ReactiveUI.Controls;
using ReactiveUI;
using TT_Lab.Project;
using TT_Lab.Plugins;

namespace TtLab.Samples.Notes;

// The Notes panel (Window > Notes, Tools > Notes): the open project's notes, where each is, read again when a project opens or closes (the
// plugin's project events) and when asked to; a double click opens a note where it's edited (a chunk's note in its chunk's scene). A panel is
// a Dock document of the plugin's (DockPanels), a singleton of TT Lab's container made with the plugin's context (NotesEditor registers it
// with a factory), shown by its view (NotesPanelView)
public sealed class NotesPanelViewModel : Document
{
    private readonly EditorPluginContext _context;
    private string _status = string.Empty;

    public NotesPanelViewModel(EditorPluginContext context)
    {
        _context = context;
        Id = NotesEditor.PanelId;
        Title = "Notes";
        RefreshCommand = ReactiveCommand.Create(Refresh);
        // A project opens on a thread of its own; while one closes it's still the open one
        context.ProjectOpened += _ => Dispatcher.UIThread.Post(Refresh);
        context.ProjectClosing += _ => Dispatcher.UIThread.Post(Clear);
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
        _context.OpenEditor(row.Note);
    }
}

public sealed record NoteRow(Note Note, string Where, string FirstLine, UInt32 Color)
{
    public string Name => Note.Alias;

    public IBrush Brush { get; } = new ImmutableSolidColorBrush(NoteColorFieldViewModel.ToShown(Color));
}
