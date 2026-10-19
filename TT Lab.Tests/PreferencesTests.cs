using System.Reflection;
using Newtonsoft.Json.Linq;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests;

// The settings are one store of the core's for every program using it, each registering its own keys, in one file they share. The store is
// the process's, so these tests run on their own and give the store its file and keys back
[Collection(ProjectCollection.Name)]
public sealed class PreferencesTests : IDisposable
{
    private readonly string _previousFile = Preferences.FilePath;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
    private readonly List<string> _keys = [];

    public PreferencesTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        Preferences.FilePath = _previousFile;
        foreach (var key in _keys)
        {
            Preferences.Forget(key);
        }

        Directory.Delete(_folder, true);
    }

    private string Key(string name)
    {
        var key = $"{nameof(PreferencesTests)}.{name}";
        _keys.Add(key);
        return key;
    }

    private string SettingsFile(JObject settings)
    {
        var file = Path.Combine(_folder, "settings.json");
        File.WriteAllText(file, settings.ToString());
        return file;
    }

    // A program's keys register when they're first read, which can be after the settings were loaded
    [Fact]
    public void ADefaultRegisteredAfterLoadingKeepsTheLoadedValue()
    {
        var loaded = Key("Loaded");
        var notInTheFile = Key("NotInTheFile");
        Preferences.FilePath = SettingsFile(new JObject { [loaded] = "from the file" });

        Preferences.Load();
        Preferences.RegisterDefault(loaded, "default");
        Preferences.RegisterDefault(notInTheFile, "default");

        Assert.Equal("from the file", Preferences.GetPreference<string>(loaded));
        Assert.Equal("default", Preferences.GetPreference<string>(notInTheFile));
    }

    // Two programs sharing the file (or two TT Labs): saving keeps what the other wrote since the file was loaded, but for what changed here
    [Fact]
    public void SavingKeepsWhatAnotherWriterAddedAfterLoading()
    {
        var changedHere = Key("ChangedHere");
        var changedThere = Key("ChangedThere");
        var registeredHere = Key("RegisteredHere");
        var addedThere = Key("AddedThere");
        var file = SettingsFile(new JObject { [changedHere] = "loaded", [changedThere] = "loaded" });
        Preferences.FilePath = file;
        Preferences.Load();
        Preferences.RegisterDefault(changedHere, "default");
        Preferences.RegisterDefault(changedThere, "default");
        Preferences.RegisterDefault(registeredHere, "default");
        Preferences.SetPreference(changedHere, "changed here");

        SettingsFile(new JObject { [changedHere] = "loaded", [changedThere] = "changed there", [addedThere] = "added there" });
        Preferences.Save();

        var saved = JObject.Parse(File.ReadAllText(file));
        Assert.Equal("changed here", (string?)saved[changedHere]);
        Assert.Equal("changed there", (string?)saved[changedThere]);
        Assert.Equal("added there", (string?)saved[addedThere]);
        Assert.Equal("default", (string?)saved[registeredHere]);
    }

    // Another program using the core keeps its settings in a file of its own, TT Lab's next to its executable stays as it is
    [Fact]
    public void TheSettingsGoWhereTheirFileIsSaid()
    {
        var exeSettings = Path.Combine(AppContext.BaseDirectory, "settings.json");
        Assert.Equal(exeSettings, _previousFile);
        var exeSettingsBefore = File.Exists(exeSettings) ? File.ReadAllBytes(exeSettings) : null;
        var key = Key("Saved");
        Preferences.RegisterDefault(key, "default");
        Preferences.SetPreference(key, "saved");

        var file = Path.Combine(_folder, "Other program", "settings.json");
        Preferences.FilePath = file;
        Preferences.Save();

        Assert.Equal("saved", (string?)JObject.Parse(File.ReadAllText(file))[key]);
        Assert.Equal(exeSettingsBefore, File.Exists(exeSettings) ? File.ReadAllBytes(exeSettings) : null);

        Preferences.FilePath = SettingsFile(new JObject { [key] = "loaded" });
        Preferences.Load();

        Assert.Equal("loaded", Preferences.GetPreference<string>(key));
    }

    // The editor's keys are registered as soon as one is read, under the names settings files have them by
    [Fact]
    public void TheEditorsKeysAreRegisteredUnderTheirNames()
    {
        var keys = typeof(UiPreferences).GetFields(BindingFlags.Public | BindingFlags.Static).ToList();

        Assert.NotEmpty(keys);
        Assert.All(keys, field =>
        {
            var key = (string)field.GetValue(null)!;
            Assert.Equal(field.Name, key);
            Assert.NotNull(Preferences.GetPreference<object>(key));
        });
    }
}
