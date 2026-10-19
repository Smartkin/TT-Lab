using System.Reflection;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Caliburn.Micro;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Controls;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Messages;
using TT_Lab.Project.Prefabs;
using TT_Lab.Services.Hosting;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;
using Scenery = TT_Lab.Assets.Instance.Scenery;

namespace TT_Lab.Tests.Editor;

// TT Lab follows the core's project manager through the bridge: its panels and window by the messages the manager published itself
// before, the recent projects by the projects created and the prefabs' pictures by the project being ready and closing.
// Closing a project sets the opened project, hence the collection
[Collection(ProjectCollection.Name)]
public sealed class ProjectManagerBridgeTests : IDisposable
{
    public void Dispose() => ProjectContext.Reset();

    // The window's title went out with ProjectOpened
    [Fact]
    public void TheManagersStateGoesOutAsItsMessages()
    {
        var manager = new ProjectManager();
        var messages = new RecordingAggregator();
        _ = new ProjectManagerBridge(manager, messages, new PrefabPictures());

        manager.IsCreatingProject = true;
        manager.WorkableProject = true;
        manager.CloseProject();

        Assert.Equal([nameof(ProjectManager.IsCreatingProject), nameof(ProjectManager.WorkableProject), nameof(ProjectManager.OpenedProject),
            nameof(ProjectManager.WorkableProject), nameof(ProjectManager.WorkableProject), nameof(ProjectManager.ProjectOpened), ProjectManagerBridge.ProjectTitle], messages.Names);
    }

    // A project created goes to the top of the recent projects: the thread creating it hands it to the UI thread, where the menu follows
    // the list. Creating a project needs the game's files, so the manager's event is raised the way creating raises it, off the UI thread
    [AvaloniaFact]
    public async Task AProjectCreatedGoesToTheTopOfTheRecentProjects()
    {
        var manager = new ProjectManager();
        _ = new ProjectManagerBridge(manager, new TestProject.NullEventAggregator(), new PrefabPictures());
        var previousFile = Preferences.FilePath;
        var previous = Preferences.GetPreference<List<string>>(UiPreferences.RecentProjects);
        var folder = Directory.CreateTempSubdirectory().FullName;
        var opened = Path.Combine(folder, "Opened");
        var created = Path.Combine(folder, "Created");
        var toldOnTheUiThread = new List<bool>();
        void Tell() => toldOnTheUiThread.Add(Dispatcher.UIThread.CheckAccess());
        RecentProjects.Changed += Tell;
        try
        {
            Preferences.FilePath = Path.Combine(folder, "settings.json");
            Preferences.SetPreference(UiPreferences.RecentProjects, new List<string> { opened });

            await Task.Run(() => HandlersOf(manager, nameof(ProjectManager.ProjectCreated))?.DynamicInvoke(created));

            Assert.Equal([created, opened], RecentProjects.Paths);
            Assert.Equal([true], toldOnTheUiThread);
        }
        finally
        {
            RecentProjects.Changed -= Tell;
            Preferences.SetPreference(UiPreferences.RecentProjects, previous);
            Preferences.FilePath = previousFile;
            Directory.Delete(folder, true);
        }
    }

    // The prefabs' pictures are taken once a project is ready to work on and stop when it closes, the picture being taken then isn't
    // saved. Opened through the manager the way TT Lab opens one, with the pictures taken by a fake (the tests have no GL)
    [Fact]
    public async Task ThePrefabsPicturesAreTakenWhileTheProjectIsOpen()
    {
        using var project = new TestProject();
        var prefab = new Prefab
        {
            Name = "Mesh 1", Kind = PrefabKind.Scenery, Platform = "PS2", Package = project.Project.GlobalPackagePS2.URI, AssetType = typeof(Scenery).FullName!,
            Data = new JObject { ["Count"] = 1 }, Model = [1, 2, 3], Folder = "levels/beach/Meshes"
        };
        new PrefabLibrary(project.Project).Save(prefab);
        var picture = Path.ChangeExtension(prefab.FilePath!, ".png");
        project.Project.Serialize();
        // The folders alone, without TT Lab's rows following them
        project.Tree.Dispose();
        var taker = new GatedTaker();
        var pictures = new PrefabPictures { StartTaker = () => Task.FromResult<IPrefabPictureTaker?>(taker) };
        var manager = new ProjectManager();
        _ = new ProjectManagerBridge(manager, new TestProject.NullEventAggregator(), pictures);
        try
        {
            Assert.True(manager.OpenProject(project.Project.ProjectPath));
            await taker.Asked.Task.WaitAsync(TimeSpan.FromSeconds(20));

            manager.CloseProject();
            taker.Gate.SetResult();
            await pictures.WhenDone().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.False(File.Exists(picture));

            // Opened again, the picture is taken
            Assert.True(manager.OpenProject(project.Project.ProjectPath));
            for (var waited = 0; waited < 20000 && !(manager is { WorkableProject: true, IsOpeningProject: false }); waited += 20)
            {
                await Task.Delay(20);
            }

            await pictures.WhenDone().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(File.Exists(picture));
        }
        finally
        {
            taker.Gate.TrySetResult();
            manager.CloseProject();
        }
    }

    // TT Lab's services make the manager with TT Lab's dialogues and the bridge on it, with the pictures the Prefabs panel shows: without
    // the host the manager would ask nobody, and older projects and ones without the game's packages wouldn't open, saying so only in the log
    [Fact]
    public void TtLabsServicesMakeTheManagerAskWithItsDialoguesAndTheBridgeFollowIt()
    {
        using var provider = new ServiceCollection().AddLabServices().BuildServiceProvider();

        var bridge = provider.GetRequiredService<ProjectManagerBridge>();
        var manager = provider.GetRequiredService<ProjectManager>();
        var host = Assert.IsType<AvaloniaProjectHost>(provider.GetRequiredService<IProjectHost>());
        Assert.Equal(new Func<string, Task<bool>>(host.AskToMigrateAsync), manager.AskToMigrate);
        Assert.Equal(new Func<RetailDiscsRequest, Task<IReadOnlyDictionary<GamePlatform, string>?>>(host.AskForRetailDiscsAsync), manager.AskForRetailDiscs);
        Assert.Equal(new Action<string>(host.TellMigrated), manager.TellMigrated);
        Assert.Equal(new Func<string, Task<bool>>(MigrationDialogue.Ask), host.ShowMigrationQuestion);
        Assert.Equal(new Func<RetailDiscsRequest, Task<IReadOnlyDictionary<GamePlatform, string>?>>(RetailDiscsDialogue.Ask), host.ShowRetailDiscsQuestion);
        Assert.Equal(new Func<string, string, Task>(AvaloniaProjectHost.ShowMessageDialogue), host.ShowMessage);
        foreach (var name in new[] { nameof(ProjectManager.StateChanged), nameof(ProjectManager.ProjectCreated), nameof(ProjectManager.ProjectReady) })
        {
            Assert.Contains(HandlersOf(manager, name)!.GetInvocationList(),
                handler => handler.Target == bridge || handler.Target == null && handler.Method.DeclaringType == typeof(ProjectManagerBridge));
        }

        Assert.Contains(HandlersOf(manager, nameof(ProjectManager.ProjectClosing))!.GetInvocationList(),
            handler => handler.Target == provider.GetRequiredService<PrefabPictures>());
    }

    // What the manager calls when it raises one of its events
    private static Delegate? HandlersOf(ProjectManager manager, string name)
    {
        return (Delegate?)typeof(ProjectManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(manager);
    }

    private sealed class RecordingAggregator : IEventAggregator
    {
        public List<string> Names { get; } = [];

        public bool HandlerExistsFor(Type messageType) => false;

        public void Subscribe(object subscriber, Func<Func<Task>, Task> marshal)
        {
        }

        public void Unsubscribe(object subscriber)
        {
        }

        public Task PublishAsync(object message, Func<Func<Task>, Task> marshal, CancellationToken cancellationToken = default)
        {
            Names.Add(((ProjectManagerMessage)message).PropertyName);
            return Task.CompletedTask;
        }
    }

    // What the picture is doesn't matter here, only whether it's saved
    private sealed class GatedTaker : IPrefabPictureTaker
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<byte[]?> TakeAsync(LabURI model) => Task.FromResult<byte[]?>([1, 2, 3]);

        public async Task<byte[]?[]> TakeSceneryAsync(IReadOnlyList<(LabURI Package, byte[] Model)> models)
        {
            Asked.TrySetResult();
            await Gate.Task;
            return models.Select(_ => (byte[]?)[1, 2, 3]).ToArray();
        }

        public void Dispose()
        {
        }
    }
}
