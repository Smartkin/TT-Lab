using System.Diagnostics;
using Avalonia.Threading;
using Caliburn.Micro;
using Splat;
using TT_Lab.Project;
using TT_Lab.Services.Hosting;
using TT_Lab.ViewModels.Editors.Instance;
using TT_Lab.ViewModels.ResourceTree;

namespace TT_Lab.Tests.Support;

// TT Lab's part of the test project (its core part is TestSupport/TestProject.cs): the core connected to TT Lab first like the app does, the
// manager in the service locator the UI takes it from, and the project tree's rows, the Project Tree panel's in TT Lab
public sealed partial class TestProject
{
    internal ProjectTreeController Tree { get; private set; } = null!;

    partial void Connecting()
    {
        TestApplication.ThrowWhatTheLastTestLeft();
        CoreWiring.Connect();
    }

    partial void Opening(ProjectManager manager)
    {
        Locator.CurrentMutable.RegisterConstant(manager);
        Tree = new ProjectTreeController(new NullEventAggregator());
        Locator.CurrentMutable.RegisterConstant(Tree);
    }

    // What a save is followed by in the rest of the project goes on in its test's dispatcher (ParticleSystemLinks): a test ending in the middle
    // of it left it never ending, and the next test closing every editor waited for it for good
    partial void Finishing()
    {
        var waiting = Stopwatch.StartNew();
        while (ParticleSystemLinks.IsFollowing)
        {
            if (waiting.Elapsed > TimeSpan.FromSeconds(10))
            {
                throw new TimeoutException("What a save of the default particle systems is followed by didn't end with its test");
            }

            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(1);
        }
    }

    partial void Closing()
    {
        Tree.Dispose();
        Locator.CurrentMutable.UnregisterAll<ProjectManager>();
        Locator.CurrentMutable.UnregisterAll<ProjectTreeController>();
    }

    internal sealed class NullEventAggregator : IEventAggregator
    {
        public bool HandlerExistsFor(Type messageType) => false;
        public void Subscribe(object subscriber, Func<Func<Task>, Task> marshal) { }
        public void Unsubscribe(object subscriber) { }
        public Task PublishAsync(object message, Func<Func<Task>, Task> marshal, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
