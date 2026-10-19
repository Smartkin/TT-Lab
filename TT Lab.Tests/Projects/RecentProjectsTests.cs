using System.Reflection;
using Avalonia.Headless.XUnit;
using Caliburn.Micro;
using Dock.Serializer;
using Newtonsoft.Json.Linq;
using TT_Lab.Project;
using TT_Lab.Project.Prefabs;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.ResourceTree;

namespace TT_Lab.Tests.Projects;

// The File menu's Open Recent lists the projects opened last, newest first. The settings are the process's, so these run apart from the
// other tests changing them or their file
[Collection(ProjectCollection.Name)]
public sealed class RecentProjectsTests
{
    private static readonly string Projects = Path.Combine(Path.GetTempPath(), "TT Lab Projects");

    private static string Project(int number) => Path.Combine(Projects, $"Project {number}");

    [Fact]
    public void ProjectsOpenedAgainGoBackToTheTop()
    {
        var recents = RecentProjects.WithRecentlyOpened([Project(1), Project(2), Project(3)], Project(2) + Path.DirectorySeparatorChar);

        Assert.Equal([Project(2), Project(1), Project(3)], recents);
    }

    [Fact]
    public void OnlyTheLastTenAreKept()
    {
        var recents = new List<string>();
        for (var i = 0; i < 12; i++)
        {
            recents = RecentProjects.WithRecentlyOpened(recents, Project(i));
        }

        Assert.Equal(Enumerable.Range(2, 10).Reverse().Select(Project), recents);
    }

    // Settings are read into a dictionary of objects, the list stays a JSON array until it's asked for
    [Fact]
    public void TheListIsReadBackFromTheSettingsFile()
    {
        var previous = Preferences.GetPreference<List<string>>(UiPreferences.RecentProjects);
        try
        {
            Preferences.SetPreference(UiPreferences.RecentProjects, new JArray(Project(1), Project(2)));

            Assert.Equal([Project(1), Project(2)], Preferences.GetPreference<List<string>>(UiPreferences.RecentProjects));
        }
        finally
        {
            Preferences.SetPreference(UiPreferences.RecentProjects, previous);
        }
    }

    // A project opened goes to the top, a folder that turned out to have none goes, each change saved right away and told to the menu
    [Fact]
    public void ChangesAreSavedAndTold()
    {
        var previousFile = Preferences.FilePath;
        var previous = Preferences.GetPreference<List<string>>(UiPreferences.RecentProjects);
        var folder = Directory.CreateTempSubdirectory().FullName;
        var told = 0;
        void Tell() => told++;
        RecentProjects.Changed += Tell;
        try
        {
            Preferences.FilePath = Path.Combine(folder, "settings.json");
            Preferences.SetPreference(UiPreferences.RecentProjects, new List<string> { Project(1) });

            RecentProjects.Add(Project(2));
            RecentProjects.Add(Project(2) + Path.DirectorySeparatorChar);
            RecentProjects.Remove(Project(1) + Path.DirectorySeparatorChar);
            RecentProjects.Remove(Project(3));

            Assert.Equal([Project(2)], RecentProjects.Paths);
            Assert.Equal(2, told);
            Assert.Equal([Project(2)], JObject.Parse(File.ReadAllText(Preferences.FilePath))[UiPreferences.RecentProjects]!.ToObject<List<string>>());
        }
        finally
        {
            RecentProjects.Changed -= Tell;
            Preferences.SetPreference(UiPreferences.RecentProjects, previous);
            Preferences.FilePath = previousFile;
            Directory.Delete(folder, true);
        }
    }

    // The shell's menu follows the list while its window shows, the window activating and closing the shell (done here the way it does it).
    // The list is static: a shell it kept listening to lived as long as the process, a test's never shown with its panels and editors, and
    // tests changing the list later changed that shell's menu off the UI thread
    [AvaloniaFact]
    public async Task TheShellsMenuFollowsTheListWhileItsWindowShows()
    {
        var previousFile = Preferences.FilePath;
        var previous = Preferences.GetPreference<List<string>>(UiPreferences.RecentProjects);
        var folder = Directory.CreateTempSubdirectory().FullName;
        using var tree = new ProjectTreeController(new TestProject.NullEventAggregator());
        ShellViewModel? shell = null;
        try
        {
            // Closing the shell saves the settings
            Preferences.FilePath = Path.Combine(folder, "settings.json");
            Preferences.SetPreference(UiPreferences.RecentProjects, new List<string> { Project(1) });
            shell = CreateShell(tree);

            RecentProjects.Add(Project(2));

            Assert.DoesNotContain(ChangedHandlers(), handler => handler.Target == shell);
            Assert.Equal([Project(1)], shell.RecentProjects.Select(entry => entry.Path));

            await ((IActivate)shell).ActivateAsync();
            Assert.Equal([Project(2), Project(1)], shell.RecentProjects.Select(entry => entry.Path));
            RecentProjects.Add(Project(3));
            Assert.Equal([Project(3), Project(2), Project(1)], shell.RecentProjects.Select(entry => entry.Path));

            await ((IDeactivate)shell).DeactivateAsync(true);
            RecentProjects.Remove(Project(3));
            Assert.Equal([Project(3), Project(2), Project(1)], shell.RecentProjects.Select(entry => entry.Path));
            Assert.DoesNotContain(ChangedHandlers(), handler => handler.Target == shell);
        }
        finally
        {
            if (shell is { IsActive: true })
            {
                await ((IDeactivate)shell).DeactivateAsync(true);
            }

            // The shell gives the log its panel
            LogPanel.Attach(null);
            Preferences.SetPreference(UiPreferences.RecentProjects, previous);
            Preferences.FilePath = previousFile;
            Directory.Delete(folder, true);
        }
    }

    private static Delegate[] ChangedHandlers()
    {
        var changed = (Delegate?)typeof(RecentProjects).GetField(nameof(RecentProjects.Changed), BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null);
        return changed?.GetInvocationList() ?? [];
    }

    private static ShellViewModel CreateShell(ProjectTreeController tree)
    {
        var aggregator = new TestProject.NullEventAggregator();
        var manager = new ProjectManager();
        var scenes = new ScenesEditorsViewModel();
        var resources = new ResourcesEditorsViewModel();
        var log = new LogViewModel(aggregator, manager);
        var projectTree = new ProjectTreeViewModel(tree, aggregator, scenes, resources);
        var chunkResources = new ChunkResourcesViewModel(scenes);
        var inspector = new ChunkInspectorViewModel(scenes);
        var history = new HistoryViewModel(scenes, resources);
        var prefabs = new PrefabsViewModel(scenes, aggregator, new PrefabPictures());
        var panels = new Panels([scenes, resources, log, projectTree, chunkResources, inspector, history, prefabs]);
        var factory = new DockFactory(new DockSerializer(panels), scenes, resources, log, projectTree, chunkResources, inspector, history, prefabs);
        return new ShellViewModel(null!, log, new EditorsViewModel(scenes, resources, manager), projectTree, chunkResources, inspector, history, prefabs, factory,
            aggregator, manager);
    }

    private sealed class Panels(object[] panels) : IServiceProvider
    {
        public object? GetService(Type serviceType) => panels.FirstOrDefault(panel => panel.GetType() == serviceType);
    }
}
