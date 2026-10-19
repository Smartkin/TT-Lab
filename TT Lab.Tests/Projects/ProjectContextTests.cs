using Splat;
using TT_Lab.Assets;
using TT_Lab.Project;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Projects;

// The core reaches the open project and the manager that opened it through ProjectContext, which the manager's opened project sets: the
// UI takes the manager from the service locator, the same one
[Collection(ProjectCollection.Name)]
public sealed class ProjectContextTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private string ProjectFile => Path.Combine(_project.Project.ProjectPath, "Test.tson");

    [Fact]
    public void TheOpenedProjectIsTheContexts()
    {
        var manager = Locator.Current.GetService<ProjectManager>()!;

        Assert.Same(_project.Project, ProjectContext.Current);
        Assert.Same(manager, ProjectContext.Manager);
        Assert.Same(_project.AssetManager, AssetManager.Get());

        // Closed, the manager is still the one that opened the last project
        manager.OpenedProject = null;

        Assert.Null(ProjectContext.Current);
        Assert.Same(manager, ProjectContext.Manager);
    }

    // A project read goes to the manager reading it, else to the one that opened the last project
    [Fact]
    public void AProjectReadIsItsManagersOpenedProject()
    {
        _project.Project.Serialize();
        var manager = Locator.Current.GetService<ProjectManager>()!;

        TT_Lab.Project.Project.Deserialize(ProjectFile);

        Assert.NotSame(_project.Project, manager.OpenedProject);
        Assert.Same(manager.OpenedProject, ProjectContext.Current);

        var reading = new ProjectManager(new TestProject.NullEventAggregator());
        TT_Lab.Project.Project.Deserialize(ProjectFile, reading);

        Assert.NotNull(reading.OpenedProject);
        Assert.Same(reading.OpenedProject, ProjectContext.Current);
        Assert.Same(reading, ProjectContext.Manager);
    }

    // A program without the editor's manager reads a project into the context alone
    [Fact]
    public void AProjectReadWithoutAManagerIsTheContextsAlone()
    {
        _project.Project.Serialize();
        ProjectContext.Reset();
        Assert.Null(ProjectContext.Current);

        TT_Lab.Project.Project.Deserialize(ProjectFile);

        var opened = Assert.IsType<TT_Lab.Project.Project>(ProjectContext.Current);
        Assert.NotSame(_project.Project, opened);
        Assert.Equal(_project.Project.UUID, opened.UUID);
        Assert.Null(ProjectContext.Manager);
        Assert.Same(opened.AssetManager, AssetManager.Get());
    }
}
