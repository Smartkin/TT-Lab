using System.Collections.Concurrent;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Mods;
using TT_Lab.Plugins;
using TT_Lab.Project;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Plugins;

// What a project needs of plugins (ProjectPlugins): its file records the plugins of its assets' types and the marked ones, never a version
// lower than it had, and opening it refuses the plugins TT Lab hasn't loaded before any asset file is read, saying of each why
[Collection(PluginCollection.Name)]
public sealed class ProjectPluginsTests(LoadedTestPlugin plugin) : IDisposable
{
    private const string Opening = "Error opening project: ";

    private readonly TestPlugins.Root _root = new();
    private readonly TestProject _project = new();
    private readonly List<ProjectManager> _managers = [];

    public void Dispose()
    {
        foreach (var manager in _managers)
        {
            manager.StopTreeWatcher();
        }

        _project.Dispose();
        _root.Dispose();
    }

    private Type CoreType(string name) => plugin.Core.CoreAssembly!.GetType($"TestPlugin.Core.{name}")!;

    private SerializableAsset AddNote(string name)
    {
        var note = _project.Add((SerializableAsset)Activator.CreateInstance(CoreType("TestNote"))!, name);
        note.SetData((AbstractAssetData)Activator.CreateInstance(CoreType("TestNoteData"), (IAsset)note)!);
        return note;
    }

    private List<ProjectPlugin> Recorded() => JObject.Parse(File.ReadAllText(_project.ProjectFile))["Plugins"]!.ToObject<List<ProjectPlugin>>()!;

    // The project's file as another TT Lab would have written it: writing it here works out what the open project needs again
    private void Record(params ProjectPlugin[] plugins)
    {
        var json = JObject.Parse(File.ReadAllText(_project.ProjectFile));
        json["Plugins"] = JArray.FromObject(plugins);
        File.WriteAllText(_project.ProjectFile, json.ToString());
    }

    // Opens the project's folder the way TT Lab does, with the core's headless host and the catalog given: the error it reported, none when
    // it opened
    private async Task<string?> OpenAsync(PluginCatalog catalog)
    {
        var manager = new ProjectManager { PluginCatalog = catalog };
        _managers.Add(manager);
        var errors = new ConcurrentQueue<string>();
        void Listen(string line, Log.LogType type)
        {
            if (line.Contains(Opening, StringComparison.Ordinal))
            {
                errors.Enqueue(line[(line.IndexOf(Opening, StringComparison.Ordinal) + Opening.Length)..]);
            }
        }

        Log.LineWritten += Listen;
        try
        {
            Assert.True(manager.OpenProject(_project.Project.ProjectPath));
            for (var waited = 0; waited < 20000 && manager.IsOpeningProject; waited += 20)
            {
                await Task.Delay(20);
            }

            Assert.False(manager.IsOpeningProject);
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        return manager.WorkableProject ? null : Assert.Single(errors);
    }

    // The first save of an asset of a plugin's type, the asset saved alone, writes the project's file with the plugin; the next ones leave it
    [Fact]
    public void SavingAPluginsAssetRecordsThePlugin()
    {
        AddNote("Wumpa note").Serialize(SerializationFlags.SaveData);

        Assert.Equal(new ProjectPlugin(TestPlugins.CoreId, "Test plugin", "1.0.0"), Assert.Single(Recorded()));
        File.Delete(_project.ProjectFile);
        AddNote("Crate note").Serialize(SerializationFlags.SaveData);
        Assert.False(File.Exists(_project.ProjectFile));
    }

    // Written again, the project's file has the plugins of the assets the project has and the marked ones: a plugin whose assets are gone goes,
    // a marked one stays while it's marked
    [Fact]
    public void TheProjectsFileFollowsItsAssetsAndMarks()
    {
        var note = AddNote("Wumpa note");
        note.Serialize(SerializationFlags.SaveData);
        _project.AssetManager.RemoveAsset(note);

        _project.Project.WriteProjectFile();
        Assert.Empty(Recorded());
        Assert.Null(ProjectPlugins.WhyNeeded(_project.Project, TestPlugins.CoreId));

        ProjectPlugins.Mark(_project.Project, TestPlugins.CoreId, true);
        Assert.Equal(new ProjectPlugin(TestPlugins.CoreId, "Test plugin", "1.0.0", true), Assert.Single(Recorded()));
        _project.Project.WriteProjectFile();
        Assert.True(Assert.Single(Recorded()).Explicit);
        Assert.Equal("the project marks it as needed", ProjectPlugins.WhyNeeded(_project.Project, TestPlugins.CoreId));

        _project.AssetManager.AddAsset(note);
        ProjectPlugins.Mark(_project.Project, TestPlugins.CoreId, false);
        Assert.Equal(new ProjectPlugin(TestPlugins.CoreId, "Test plugin", "1.0.0"), Assert.Single(Recorded()));
        Assert.Equal("the project has assets of its types", ProjectPlugins.WhyNeeded(_project.Project, TestPlugins.CoreId));
        _project.AssetManager.RemoveAsset(note);
        _project.Project.WriteProjectFile();
        Assert.Empty(Recorded());
    }

    // A version recorded stays while the one loaded is older, a newer one loaded takes its place, even saving an asset of it alone
    [Fact]
    public void ARecordedVersionNeverGoesDown()
    {
        var note = AddNote("Wumpa note");
        _project.Project.Plugins = [new ProjectPlugin(TestPlugins.CoreId, "Test plugin", "1.3.0")];

        _project.Project.WriteProjectFile();
        Assert.Equal("1.3.0", Assert.Single(Recorded()).Version);
        File.Delete(_project.ProjectFile);
        note.Serialize(SerializationFlags.SaveData);
        Assert.False(File.Exists(_project.ProjectFile));

        _project.Project.Plugins = [new ProjectPlugin(TestPlugins.CoreId, "Test plugin", "0.9.0")];
        note.Serialize(SerializationFlags.SaveData);
        Assert.Equal("1.0.0", Assert.Single(Recorded()).Version);

        // Not a version (a file edited by hand): the plugin loaded meets it, and the file gets the loaded one's
        Record(new ProjectPlugin(TestPlugins.CoreId, "Test plugin", "next"));
        Assert.Null(ProjectPlugins.WhyNotOpenable(TT_Lab.Project.Project.ReadProjectFile(_project.ProjectFile), plugin.Catalog));
        _project.Project.Plugins = [new ProjectPlugin(TestPlugins.CoreId, "Test plugin", "next")];
        _project.Project.WriteProjectFile();
        Assert.Equal("1.0.0", Assert.Single(Recorded()).Version);
    }

    // Before any asset file is read (the project has one no type reads), the plugins it needs that TT Lab hasn't loaded refuse it, each named
    // with its ID, the version needed, why it's needed and why it isn't loaded
    [Fact]
    public async Task AProjectNeedingPluginsTtLabHasntLoadedDoesntOpen()
    {
        TestPlugins.StageMadeUp(_root.Path, "tests.projectdisabled", "Disabled plugin");
        TestPlugins.StageMadeUp(_root.Path, "tests.projectnewerapi", "Newer API plugin", pluginApi: PluginApi.Version + 1);
        TestPlugins.Stage(_root.Path, "tests.projectfailing", TestPlugins.Entry("ThrowingCore"));
        PluginsFile.Update(_root.Path, file => file with { Disabled = ["tests.projectdisabled"] });
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        catalog.LoadCores();
        _project.Project.Serialize();
        await File.WriteAllTextAsync(Path.Combine(_project.AssetsPath, _project.Project.Name, "Unreadable.json"), """{"Type": "No.Such.Type"}""");
        Record(new ProjectPlugin("tests.absent", "Absent plugin", "1.0.0"), new ProjectPlugin(TestPlugins.CoreId, "Test plugin", "1.2.0"),
            new ProjectPlugin("tests.projectdisabled", "Disabled plugin", "1.0.0", true), new ProjectPlugin("tests.projectfailing", "Failing plugin", "1.0.0"),
            new ProjectPlugin("tests.projectnewerapi", "Newer API plugin", "1.0.0"));

        var error = await OpenAsync(catalog);

        Assert.NotNull(error);
        Assert.StartsWith("Test needs plugins TT Lab hasn't loaded: ", error);
        Assert.Contains("Absent plugin (tests.absent 1.0.0; the project has assets of its types): it isn't installed", error);
        Assert.Contains("Test plugin (tests.core 1.2.0; the project has assets of its types): 1.0.0 is loaded, older than the project's 1.2.0: update the plugin and restart TT Lab", error);
        Assert.Contains("Disabled plugin (tests.projectdisabled 1.0.0; the project marks it as needed): it's disabled", error);
        Assert.Contains("(tests.projectfailing 1.0.0; the project has assets of its types): it failed to load: its entry point failed", error);
        Assert.Contains("Newer API plugin (tests.projectnewerapi 1.0.0; the project has assets of its types): it isn't loaded: ", error);
        Assert.Contains("update TT Lab", error);
        Assert.EndsWith("Tools > Plugins installs, enables and updates plugins, which load as TT Lab starts", error);
        Assert.DoesNotContain("No.Such.Type", error);
    }

    // A newer version of an older one waits for a restart, which the reason says
    [Fact]
    public async Task AnUpdateInstalledSinceTheStartIsLoadedByARestart()
    {
        Directory.CreateDirectory(Path.Combine(_root.Path, PluginCatalog.PendingFolder, TestPlugins.CoreId));
        _project.Project.Serialize();
        Record(new ProjectPlugin(TestPlugins.CoreId, "Test plugin", "1.2.0"));

        var error = await OpenAsync(TestPlugins.Catalog(_root.Path));

        Assert.Contains("1.0.0 is loaded, older than the project's 1.2.0: restart TT Lab to load the version installed since", error);
    }

    // The loaded plugin meets a need of its major that isn't newer than it
    [Fact]
    public async Task ANewerVersionOfTheMajorOpensTheProject()
    {
        TestPlugins.Stage(_root.Path, "tests.projectminor", Versioned("1.4.0"));
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        catalog.LoadCores();
        _project.Project.Serialize();
        Record(new ProjectPlugin("tests.projectminor", "Minor", "1.1.0"));

        Assert.Null(await OpenAsync(catalog));
    }

    [Fact]
    public async Task AnotherMajorDoesntOpenTheProject()
    {
        TestPlugins.Stage(_root.Path, "tests.projectmajor", Versioned("2.0.0"));
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        catalog.LoadCores();
        _project.Project.Serialize();
        Record(new ProjectPlugin("tests.projectmajor", "Major", "1.0.0"));

        var error = await OpenAsync(catalog);

        Assert.Contains("(tests.projectmajor 1.0.0; the project has assets of its types): 2.0.0 is loaded, a version of another major than the project's 1.0.0", error);
    }

    // The test plugin's quiet core under another version
    private static Action<JObject> Versioned(string version) => manifest =>
    {
        TestPlugins.Entry("QuietCore")(manifest);
        manifest["Version"] = version;
    };

    // A plugin a mod of the project carries is needed whatever the project's file records
    [Fact]
    public async Task APluginAModCarriesIsNeeded()
    {
        var mod = new TestMod(_project, "tests.crab")
        {
            Plugins = [new ModPlugin("tests.carried", "1.0.0", PluginApi.Version, ModPlugin.FolderOf("tests.carried"), new string('d', 64))]
        };
        mod.Install();
        _project.Project.WriteProjectFile();

        var stored = TT_Lab.Project.Project.ReadProjectFile(_project.ProjectFile);
        Assert.Equal(new PluginNeed("tests.carried", "tests.carried", "1.0.0", "the mod Mod tests.crab carries it"), Assert.Single(ProjectPlugins.NeedsOf(stored)));
        var error = await OpenAsync(TestPlugins.Catalog(_root.Path));
        Assert.Contains("tests.carried (tests.carried 1.0.0; the mod Mod tests.crab carries it): it isn't installed", error);
    }

    // An asset file of a type no loaded plugin registered (the project's file doesn't record its plugin) names the plugin TT Lab found that
    // defines it, by its assembly's metadata
    [Fact]
    public async Task AnAssetOfAnUnknownTypeNamesThePluginThatDefinesIt()
    {
        TestPlugins.StageMadeUp(_root.Path, "tests.gadgets", "Gadgets", types: ["Gadgets.Things.Gadget"]);
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        _project.Project.Serialize();
        await File.WriteAllTextAsync(Path.Combine(_project.AssetsPath, _project.Project.Name, "Gadget.json"), """{"Type": "Gadgets.Things.Gadget"}""");

        var error = await OpenAsync(catalog);

        Assert.Contains("Gadget.json couldn't be read: unknown asset type Gadgets.Things.Gadget: the plugin Gadgets (tests.gadgets 1.0.0) defines it, and it isn't loaded (Tools > Plugins)",
            error);
        Assert.Same(catalog.Find("tests.gadgets"), ProjectPlugins.DefinedBy("Gadgets.Things.Gadget", catalog));
        Assert.Null(ProjectPlugins.DefinedBy("Gadgets.Things.Gizmo", catalog));
    }
}
