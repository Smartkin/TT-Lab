using System;
using System.Threading.Tasks;
using Avalonia.Threading;
using Caliburn.Micro;
using TT_Lab.Project;
using TT_Lab.Project.Messages;
using TT_Lab.Project.Prefabs;

namespace TT_Lab.ViewModels;

// TT Lab following the project manager: what changes of it goes out as ProjectManagerMessages, a project created goes to the top of the
// recent projects and the prefabs' pictures start and stop with the project. A singleton App makes as soon as there are services, before
// anything can open a project
internal sealed class ProjectManagerBridge
{
    // The window's title, which goes out with ProjectOpened: they always changed together
    public const string ProjectTitle = "ProjectTitle";

    private readonly IEventAggregator _eventAggregator;
    private readonly PrefabPictures _pictures;
    private readonly ProjectManager _manager;

    public ProjectManagerBridge(ProjectManager manager, IEventAggregator eventAggregator, PrefabPictures pictures)
    {
        _manager = manager;
        _eventAggregator = eventAggregator;
        _pictures = pictures;
        manager.StateChanged += Publish;
        manager.ProjectCreated += Created;
        manager.ProjectReady += Ready;
        manager.ProjectClosing += pictures.Stop;
    }

    private void Publish(string state)
    {
        _eventAggregator.PublishOnUIThreadAsync(new ProjectManagerMessage(state));
        if (state == nameof(ProjectManager.ProjectOpened))
        {
            _eventAggregator.PublishOnUIThreadAsync(new ProjectManagerMessage(ProjectTitle));
        }
    }

    // On the creating thread, which waits for the UI thread to have it
    private static void Created(string path)
    {
        Dispatcher.UIThread.Invoke(() => RecentProjects.Add(path), DispatcherPriority.Background);
    }

    private void Ready(IProject project)
    {
        if (project is TT_Lab.Project.Project opened)
        {
            _pictures.TakeMissing(opened);
        }

        // Once, in the background: the game's files another program changed while TT Lab wasn't running
        _ = Task.Run(async () =>
        {
            try
            {
                await RetailState.TellIfChangedAsync(_manager, project);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Log.WriteLine($"Couldn't tell whether the game's packages are still the game's: {exception.Message}", Log.LogType.Warning);
            }
        });
    }
}
