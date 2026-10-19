using TT_Lab.Assets;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// The project manager is the core's: a program without TT Lab's UI opens and closes projects through it with nobody to ask anything, and
// what TT Lab follows of it are its events
[Collection(ProjectCollection.Name)]
public sealed class ProjectManagerTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly ProjectManager _manager = new();

    public void Dispose()
    {
        _manager.StopTreeWatcher();
        _project.Dispose();
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var waited = 0; waited < 20000 && !condition(); waited += 20)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    // A plain test, off Avalonia's UI thread and with no dispatcher pumped for it: the core and its headless host alone
    [Fact]
    public async Task AProjectOpensAndClosesWithoutTheUi()
    {
        var beach = _project.Add(new LevelChunk { AdditionalPath = "levels/earth/hub/beach" }, "beach", package: _project.Project.Ps2Package);
        _project.Project.Serialize();
        // The folders alone, without TT Lab's rows following them
        _project.Tree.Dispose();
        var events = new List<string>();
        Folder? built = null;
        IProject? ready = null;
        void OnBuilt(Folder root) => built = root;
        void Tell(string what)
        {
            lock (events)
            {
                events.Add(what);
            }
        }

        _manager.StateChanged += Tell;
        _manager.ProjectReady += project => ready = project;
        _manager.ProjectClosing += () => Tell("Closing");
        ProjectFolders.Built += OnBuilt;
        try
        {
            Assert.True(_manager.OpenProject(_project.Project.ProjectPath));
            await WaitUntil(() => _manager is { WorkableProject: true, IsOpeningProject: false } && ready != null);

            var opened = Assert.IsType<TT_Lab.Project.Project>(_manager.OpenedProject);
            Assert.NotSame(_project.Project, opened);
            Assert.Same(opened, ready);
            Assert.Same(opened, ProjectContext.Current);
            Assert.Same(_manager, ProjectContext.Manager);
            Assert.NotNull(_manager.ProjectReadyAt);
            Assert.Equal(opened.Name, built?.Alias);
            var chunkFolder = opened.AssetManager.GetAsset<LevelChunk>(beach.URI).GetChunkFolder();
            Assert.Equal("beach", chunkFolder.Alias);
            Assert.Contains(beach.URI, chunkFolder.Children);
            lock (events)
            {
                Assert.Equal([nameof(ProjectManager.OpenedProject), nameof(ProjectManager.WorkableProject), nameof(ProjectManager.ProjectOpened)], events);
                events.Clear();
            }

            _manager.CloseProject();

            Assert.Null(_manager.OpenedProject);
            Assert.Null(ProjectContext.Current);
            Assert.Null(_manager.ProjectReadyAt);
            Assert.False(_manager.WorkableProject);
            Assert.Equal(["Closing", nameof(ProjectManager.OpenedProject), nameof(ProjectManager.WorkableProject), nameof(ProjectManager.WorkableProject),
                nameof(ProjectManager.ProjectOpened)], events);
        }
        finally
        {
            ProjectFolders.Built -= OnBuilt;
        }
    }

    // A folder without a project to open is turned down right away (TT Lab takes it out of the recent projects), nothing opens
    [Fact]
    public void AFolderWithoutAProjectIsTurnedDown()
    {
        var empty = Path.Combine(_project.Root, "Empty");
        Directory.CreateDirectory(empty);

        Assert.False(_manager.OpenProject(Path.Combine(_project.Root, "Gone")));
        Assert.False(_manager.OpenProject(empty));
        Assert.False(_manager.IsOpeningProject);
        Assert.Null(_manager.OpenedProject);
    }
}
