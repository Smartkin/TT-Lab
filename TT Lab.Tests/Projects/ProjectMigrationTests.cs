using System.IO.Compression;
using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using Splat;
using TT_Lab.Project;
using TT_Lab.Project.Migration;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// TT Lab 2.0.0 doesn't migrate 1.x projects: they're refused and created again. The framework stays for 2.x, tested with a step of the
// tests' own
[Collection(ProjectCollection.Name)]
public sealed class ProjectMigrationTests : IDisposable
{
    private const string OlderVersion = "1.9.0";

    private readonly TestProject _project = new();

    public void Dispose()
    {
        ProjectMigration.Steps = [];
        _project.Dispose();
    }

    private string ProjectFile => Path.Combine(_project.Project.ProjectPath, "Test.tson");

    private string MarkerFile => Path.Combine(_project.Project.ProjectPath, "marker.txt");

    private void WriteVersion(string version)
    {
        var json = JsonNode.Parse(File.ReadAllText(ProjectFile))!;
        json["Version"] = version;
        File.WriteAllText(ProjectFile, json.ToJsonString());
    }

    // A step from the older version that changes one file of the project
    private void GiveAStep()
    {
        File.WriteAllText(MarkerFile, "before");
        ProjectMigration.Steps =
        [
            (OlderVersion, TT_Lab.Project.Project.CURRENT_VERSION, context =>
            {
                context.WriteAllText(MarkerFile, "after");
                context.Note("Something left to the user");
            }),
        ];
    }

    [Theory]
    [InlineData("1.0.0")]
    [InlineData("1.1.0")]
    public void ProjectsOfTtLabOneAreRefused(string version)
    {
        _project.Project.Serialize();
        WriteVersion(version);

        Assert.False(ProjectMigration.CanMigrate(version));
        var error = Assert.Throws<ProjectException>(() => TT_Lab.Project.Project.Deserialize(ProjectFile));
        Assert.Contains(version, error.Message);
        Assert.Contains("Create the project again", error.Message);
    }

    // The whole project: its file gets the version, the step's file its change, both kept in the backup as they were
    [Fact]
    public void AMigratedProjectKeepsWhatItChangedInItsBackup()
    {
        _project.Project.Serialize();
        GiveAStep();
        WriteVersion(OlderVersion);
        var oldProjectFile = File.ReadAllBytes(ProjectFile);
        Assert.True(ProjectMigration.CanMigrate(OlderVersion));

        var (from, changed, backup, notes) = ProjectMigration.Migrate(ProjectFile);

        Assert.Equal((OlderVersion, 2), (from, changed));
        Assert.Equal("Something left to the user", Assert.Single(notes));
        Assert.Equal(TT_Lab.Project.Project.CURRENT_VERSION, ProjectMigration.ReadVersion(ProjectFile));
        Assert.False(ProjectMigration.CanMigrate(TT_Lab.Project.Project.CURRENT_VERSION));
        Assert.Equal("after", File.ReadAllText(MarkerFile));
        using var archive = ZipFile.OpenRead(backup!);
        Assert.Equal(oldProjectFile, Read(archive, "Test.tson"));
        Assert.Equal("before"u8.ToArray(), Read(archive, "marker.txt"));
    }

    // Opening an older project asks first, a project not migrated stays as it is and doesn't open
    [AvaloniaFact]
    public async Task OpeningAnOlderProjectAsksBeforeMigrating()
    {
        _project.Project.Serialize();
        GiveAStep();
        WriteVersion(OlderVersion);
        var before = File.ReadAllBytes(ProjectFile);
        var projectManager = Locator.Current.GetService<ProjectManager>()!;
        // Opened with a log panel like the app's, opening clears it
        LogPanel.Attach(new LogViewModel(new TestProject.NullEventAggregator(), projectManager));
        var asked = new List<string>();
        projectManager.AskToMigrate = question =>
        {
            asked.Add(question);
            return Task.FromResult(false);
        };

        projectManager.OpenProject(_project.Project.ProjectPath);
        await WaitUntil(() => asked.Count == 1);
        await Task.Delay(200);

        Assert.Contains(OlderVersion, Assert.Single(asked));
        Assert.Null(projectManager.OpenedProject);
        Assert.Equal(before, File.ReadAllBytes(ProjectFile));
        Assert.Empty(Directory.GetFiles(_project.Project.ProjectPath, "migration_backup_*"));

        projectManager.AskToMigrate = _ => Task.FromResult(true);
        var told = new List<string>();
        projectManager.TellMigrated = told.Add;
        projectManager.OpenProject(_project.Project.ProjectPath);
        await WaitUntil(() => projectManager.WorkableProject);

        // What it did and left to the user is told once it's done
        var summary = Assert.Single(told);
        Assert.Contains($"from TT Lab {OlderVersion}", summary);
        Assert.Contains("Something left to the user", summary);

        Assert.Equal(TT_Lab.Project.Project.CURRENT_VERSION, projectManager.OpenedProject!.Version);
        Assert.Single(Directory.GetFiles(_project.Project.ProjectPath, "migration_backup_*"));
        LogPanel.Attach(null);
    }

    private static byte[] Read(ZipArchive archive, string name)
    {
        using var stream = archive.GetEntry(name)!.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var waited = 0; waited < 20000 && !condition(); waited += 20)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }
}
