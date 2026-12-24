using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;

namespace TT_Lab.Tests.Support;

// The core reaches the opened project through ProjectContext and works relative to the current directory, so tests using a project can't
// run in parallel with each other. Each test assembly compiling this has a collection of its own, they run in processes of their own
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProjectCollection
{
    public const string Name = "Project";
}

// The core's part: the project opened through the core's own manager, which asks nobody anything (its HeadlessProjectHost). TT Lab's tests
// add theirs (TT Lab.Tests/Support/TestProject.Ui.cs): the core connected to TT Lab like the app does, the manager in the service locator and
// the project tree's rows
/// <summary>
/// Empty project with the base packages in a temporary directory, opened for as long as it lives
/// </summary>
public sealed partial class TestProject : IDisposable
{
    private readonly string _previousDirectory = Directory.GetCurrentDirectory();
    private readonly ProjectManager _projectManager;

    /// <param name="legacy">Whether the game's packages are written in place (legacy mode), what tests written before they were read-only
    /// expect, rather than read-only</param>
    public TestProject(bool legacy = true)
    {
        Connecting();
        Root = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
        _projectManager = new ProjectManager();
        Opening(_projectManager);
        Project = new TT_Lab.Project.Project("Test", Root, string.Empty, string.Empty) { LegacyMode = legacy };
        _projectManager.OpenedProject = Project;
        Project.CreateProjectStructure();
        Project.CreateBasePackages();
    }

    public string Root { get; }

    /// <summary>
    /// Whether the project's tree and editors follow the file system like the app's, for tests of what other programs write. What a test
    /// makes has no file until it's saved: the watcher's look at the files, which comes half a second after they changed and so in the
    /// middle of a test on a busy machine, takes it for deleted
    /// </summary>
    public bool FollowsFiles { get; init; }

    /// <summary>
    /// The open project, the one read again once it's reopened (<see cref="Reopen"/>)
    /// </summary>
    public TT_Lab.Project.Project Project { get; private set; }

    public string ProjectFile => Path.Combine(Project.ProjectPath, $"{Project.Name}.tson");
    public AssetManager AssetManager => Project.AssetManager;
    public string AssetsPath => Path.Combine(Project.ProjectPath, "assets");

    /// <summary>
    /// The manager the project is opened with, the context's (<see cref="ProjectContext.Manager"/>)
    /// </summary>
    internal ProjectManager Manager => _projectManager;

    partial void Connecting();

    partial void Opening(ProjectManager manager);

    partial void Finishing();

    partial void Closing();

    /// <summary>
    /// Registers an asset in the Global PS2 package
    /// </summary>
    public T Add<T>(T asset, string name, UInt32 id = 0, Package? package = null) where T : SerializableAsset
    {
        asset.Package = (package ?? Project.GlobalPackagePS2).URI;
        asset.InvariantName = name;
        asset.Alias = name;
        asset.Variation ??= string.Empty;
        asset.ID = id;
        asset.RegenerateUri();
        AssetManager.AddAsset(asset);
        return asset;
    }

    /// <summary>
    /// Writes the project the way unpacking the game does: every asset in place, the game's packages' whatever the mode, nothing recorded
    /// as legacy mode's writes. The data is let go of, what reads it next reads the files
    /// </summary>
    public void WriteRetail()
    {
        using (RetailWrites.AllowAll())
        {
            Project.Serialize();
        }
    }

    /// <summary>
    /// Writes the project's file and reads the project again the way opening it does (its overrides before its assets), the open project
    /// from then on. Off the UI thread: opening waits for tasks started on the thread's scheduler (<see cref="ReopenAsync"/> from a test on
    /// it)
    /// </summary>
    public TT_Lab.Project.Project Reopen()
    {
        Project.WriteProjectFile();
        TT_Lab.Project.Project.Deserialize(ProjectFile, _projectManager);
        Project = (TT_Lab.Project.Project)_projectManager.OpenedProject!;
        return Project;
    }

    public Task<TT_Lab.Project.Project> ReopenAsync() => Task.Run(Reopen);

    /// <summary>
    /// Saves the project and builds its tree the way opening it does, every directory under a package becomes a folder
    /// </summary>
    public void BuildProjectTree(params string[] directories)
    {
        Project.Serialize();
        foreach (var directory in directories)
        {
            Directory.CreateDirectory(Path.Combine(AssetsPath, directory));
        }

        _projectManager.BuildProjectTree(FollowsFiles);
    }

    public Folder GetFolder(Package package, params string[] path)
    {
        var folder = package.GetPackageFolder();
        foreach (var name in path)
        {
            folder = AssetManager.GetAsset<Folder>(folder.FindChild<Folder>(name));
        }

        return folder;
    }

    public void Dispose()
    {
        Finishing();
        // What legacy mode recorded is written before the project goes, never into a later test's
        LegacyWrites.Flush();
        Directory.SetCurrentDirectory(_previousDirectory);
        _projectManager.StopTreeWatcher();
        Closing();
        ProjectContext.Reset();
        try
        {
            Directory.Delete(Root, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A file still held open only leaves some garbage in the temporary directory
        }
    }
}
