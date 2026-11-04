using System;
using System.IO;
using System.Reactive.Disposables;
using System.Threading;
using System.Threading.Tasks;
using AvaloniaEdit.Document;
using Caliburn.Micro;
using Dock.Model.ReactiveUI.Controls;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.Project;
using TT_Lab.Project.Messages;
using TT_Lab.Util;

namespace TT_Lab.ViewModels;

internal partial class LogViewModel : Document, IActivatableViewModel, IHandle<ProjectManagerMessage>
{
    private readonly ProjectManager _projectManager;

    [Reactive]
    private TextDocument _text = new();

    [Reactive]
    private int _caretOffset;

    public LogViewModel(IEventAggregator eventAggregator, ProjectManager projectManager)
    {
        _projectManager = projectManager;
        Links = new TextSegmentCollection<SourceLinkSegment>(Text);
        Id = "Logger";
        Title = "Log";
        // The undo history would keep every logged line forever
        this.WhenAnyValue(x => x.Text).WhereNotNull().Subscribe(document => document.UndoStack.SizeLimit = 0);
        this.WhenActivated((CompositeDisposable disposables) => { });
        eventAggregator.SubscribeOnUIThread(this);
    }

    // The located lines' links, which the document moves along with its text
    public TextSegmentCollection<SourceLinkSegment> Links { get; }

    public void Clear()
    {
        Text.Text = "";
        Links.Clear();
    }

    // A link clicked: its file at its line in the code editor, in the open project's engine folder when it's one of its files (the Log
    // panel's links), tests stand in for the editor
    internal static Action<Log.SourceLocation> OpenLocation { get; set; } = location =>
    {
        var engine = Tools.Engine.EngineFolder.OfProject(ProjectContext.Current);
        var inEngine = engine != null && !Path.GetRelativePath(engine.Root, location.File).StartsWith("..", StringComparison.Ordinal) &&
                       !Path.IsPathRooted(Path.GetRelativePath(engine.Root, location.File));
        Tools.Engine.CodeEditorLauncher.OpenFile(location.File, location.Line, location.Column, inEngine ? engine!.Root : null);
    };

    public ViewModelActivator Activator { get; } = new();
    
    // The easter egg's GIF while a project is being made, none otherwise: a GifImage asks the compositor for the next frame for as long as
    // it's in the visual tree, hidden or not, and every frame went over every control TT Lab had (a big blueprint's whole canvas)
    public Stream? SadEasterEgg => Preferences.GetPreference<Boolean>(UiPreferences.SillinessEnabled) && _projectManager.IsCreatingProject
        ? LabResources.Open("Images/SadTransparent.gif")
        : null;
    
    public async Task HandleAsync(ProjectManagerMessage message, CancellationToken cancellationToken)
    {
        if (message.PropertyName != nameof(ProjectManager.IsCreatingProject))
        {
            return;
        }
        
        this.RaisePropertyChanged(nameof(SadEasterEgg));

        await Task.CompletedTask;
    }
}