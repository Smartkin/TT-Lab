using Newtonsoft.Json.Linq;
using TT_Lab.Util;

namespace TT_Lab.ModManager.Tests;

// The ModManager keeps its settings in a file of its own, never TT Lab's settings.json next to an executable, and logs into TT Lab's logs
// folder under a prefix of its own
[Collection(ModManagerCollection.Name)]
public sealed class SettingsAndLogTests : IDisposable
{
    private readonly TestEnvironment _environment = new();

    public void Dispose() => _environment.Dispose();

    [Fact]
    public void TheSettingsGoToTheModManagersFile()
    {
        Assert.Equal(UserFolders.ModManagerSettingsFile, Preferences.FilePath);
        Assert.StartsWith(_environment.Root, Preferences.FilePath);

        Preferences.SetPreference(ModManagerSettings.EnabledMods, new List<string> { "a.one" });
        Preferences.SetPreference(Preferences.Pcsx2Arguments, "-portable");
        ModManagerSettings.Save();

        var saved = JObject.Parse(File.ReadAllText(UserFolders.ModManagerSettingsFile));
        Assert.Equal(["a.one"], saved[ModManagerSettings.EnabledMods]!.ToObject<List<string>>());
        Assert.Equal("-portable", (string?)saved[Preferences.Pcsx2Arguments]);
        Assert.Equal(_environment.Library, (string?)saved[ModManagerSettings.LibraryFolder]);
    }

    // TT Lab's settings.json, which the core takes by default (next to the executable: the ModManager can be put in TT Lab's folder), is
    // neither read nor written
    [Fact]
    public void TheSettingsSurviveTtLabsFileNextToTheExecutable()
    {
        var ttLabs = Path.Combine(AppContext.BaseDirectory, "settings.json");
        var text = "{\n  \"LibraryFolder\": \"/tt-lab/wrong\",\n  \"SillinessEnabled\": false\n}";
        File.WriteAllText(ttLabs, text);
        try
        {
            Preferences.SetPreference(ModManagerSettings.LibraryFolder, "/mods/library");
            ModManagerSettings.Save();
            Preferences.SetPreference(ModManagerSettings.LibraryFolder, "/changed/in/memory");

            ModManagerSettings.Load();

            Assert.Equal("/mods/library", Preferences.GetPreference<string>(ModManagerSettings.LibraryFolder));
            Assert.Equal(text, File.ReadAllText(ttLabs));
            Assert.NotEqual(Path.GetFullPath(ttLabs), Path.GetFullPath(Preferences.FilePath));
        }
        finally
        {
            File.Delete(ttLabs);
        }
    }

    // A file edited by hand with something else under a key starts the ModManager all the same
    [Fact]
    public void SettingsOfAnotherShapeAreTakenForEmptyOnes()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(UserFolders.ModManagerSettingsFile)!);
        File.WriteAllText(UserFolders.ModManagerSettingsFile, "{\"EnabledMods\": \"a.one\", \"PinnedVersions\": [1, 2]}");

        ModManagerSettings.Load();

        Assert.Empty(ModManagerSettings.List(ModManagerSettings.EnabledMods));
        Assert.Empty(ModManagerSettings.Map(ModManagerSettings.PinnedVersions));
        Assert.Empty(new ModManagerModel(_environment.Library).Enabled);
    }

    [Fact]
    public void TheSettingsWindowTakesOnlySettingsThatDo()
    {
        var settings = new ViewModels.SettingsViewModel(new LibraryTests.Dialogs());
        Assert.Equal(_environment.Library, settings.LibraryFolder);
        Assert.Equal(UserFolders.ModManagerData, settings.DataFolderShown);

        settings.LibraryFolder = " ";
        Assert.Equal("The library folder can't be empty", settings.Problem);
        Assert.False(settings.Apply());
        settings.LibraryFolder = "/mods";
        settings.MemoryBudget = "a lot";
        Assert.False(settings.CanApply);
        settings.MemoryBudget = "4096";
        settings.Pcsx2Arguments = "-portable";
        settings.DataFolder = "/data/modmanager";

        Assert.True(settings.Apply());
        Assert.Equal("/mods", Preferences.GetPreference<string>(ModManagerSettings.LibraryFolder));
        Assert.Equal(4096.0, Preferences.GetPreference<double>(Preferences.BuildMemoryBudget));
        Assert.Equal("/data/modmanager", ModManagerSettings.DataFolderPath);
        Assert.Equal("-portable", (string?)JObject.Parse(File.ReadAllText(UserFolders.ModManagerSettingsFile))[Preferences.Pcsx2Arguments]);
        Preferences.SetPreference(Preferences.BuildMemoryBudget, 2048.0);
    }

    [Fact]
    public void TheLogIsAModManagerSessionAndTtLabsAreKept()
    {
        var logs = UserFolders.Logs;
        Directory.CreateDirectory(logs);
        for (var day = 1; day <= 6; day++)
        {
            File.WriteAllText(Path.Combine(logs, $"session_2026-10-0{day}_12-00-00_1.log"), "TT Lab");
            File.WriteAllText(Path.Combine(logs, $"modmanager_2026-10-0{day}_12-00-00_1.log"), "ModManager");
        }

        Program.StartLog();
        Log.WriteLine("The ModManager's own line");

        Assert.Equal(6, Directory.GetFiles(logs, "session_*.log").Length);
        var sessions = Directory.GetFiles(logs, "modmanager_*.log").Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(5, sessions.Count);
        Assert.Equal(Log.SessionLogPath, Path.Combine(logs, sessions[^1]!));
        // The session still has it open for writing, which Windows only lets readers sharing that read
        using var reader = new StreamReader(new FileStream(Log.SessionLogPath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        Assert.Contains("The ModManager's own line", reader.ReadToEnd());
    }
}
