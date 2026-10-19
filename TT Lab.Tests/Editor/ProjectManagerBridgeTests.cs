using System.Reflection;
using Caliburn.Micro;
using Microsoft.Extensions.DependencyInjection;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Messages;
using TT_Lab.Project.Prefabs;
using TT_Lab.Services.Hosting;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;

namespace TT_Lab.Tests.Editor;

// TT Lab's panels and window follow the core's project manager through the bridge, by the messages the manager published itself before.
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

    // TT Lab's services make the manager with TT Lab's dialogues and the bridge on it: without the host the manager would ask nobody, and
    // older projects and ones without the game's packages wouldn't open, saying so only in the log
    [Fact]
    public void TtLabsServicesMakeTheManagerAskWithItsDialoguesAndTheBridgeFollowIt()
    {
        using var provider = new ServiceCollection().AddLabServices().BuildServiceProvider();

        var bridge = provider.GetRequiredService<ProjectManagerBridge>();
        var manager = provider.GetRequiredService<ProjectManager>();
        var host = Assert.IsType<AvaloniaProjectHost>(provider.GetRequiredService<IProjectHost>());
        Assert.Equal(new Func<string, Task<bool>>(host.AskToMigrateAsync), manager.AskToMigrate);
        Assert.Equal(new Func<RetailDiscsRequest, Task<IReadOnlyDictionary<TT_Lab.Project.Project.GamePlatform, string>?>>(host.AskForRetailDiscsAsync),
            manager.AskForRetailDiscs);
        Assert.Equal(new Action<string>(host.TellMigrated), manager.TellMigrated);
        var stateChanged = (Delegate?)typeof(ProjectManager).GetField(nameof(ProjectManager.StateChanged), BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(manager);
        Assert.Contains(stateChanged!.GetInvocationList(), handler => handler.Target == bridge);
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
}
