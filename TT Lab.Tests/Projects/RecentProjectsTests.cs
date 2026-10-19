using Avalonia.Headless.XUnit;
using Newtonsoft.Json.Linq;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;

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

    // A project opened goes to the top, a folder that turned out to have none goes, each change saved right away and told to the menu, which
    // follows it on the UI thread where TT Lab changes the list
    [AvaloniaFact]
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
}
