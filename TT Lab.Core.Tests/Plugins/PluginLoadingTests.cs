using System.Reflection;
using System.Runtime.Loader;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Importing;
using TT_Lab.Assets.Raw;
using TT_Lab.Plugins;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using TT_Lab.Project.Links;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Plugins;

// Loading the test plugin's core part: its types are TT Lab.Core's own (one IAsset, TT Lab's assemblies shared), its private dependency
// comes from its folder, its asset type is found by its key, and what it registers is its own. The test plugin is loaded once for the
// collection, what else is loaded is staged under IDs of its own
[Collection(PluginCollection.Name)]
public sealed class PluginLoadingTests(LoadedTestPlugin plugin) : IDisposable
{
    private const string NoteKey = "TestPlugin.Core.TestNote";

    private readonly TestPlugins.Root _root = new();

    public void Dispose() => _root.Dispose();

    private PluginEntry Core => plugin.Core;

    private static Type CoreType(PluginEntry entry, string name) => entry.CoreAssembly!.GetType($"TestPlugin.Core.{name}")!;

    private static object? Static(PluginEntry entry, string type, string property) => CoreType(entry, type).GetProperty(property)!.GetValue(null);

    [Fact]
    public void TheCorePartSharesTtLabsAssembliesAndBringsItsOwn()
    {
        var entry = Core;

        Assert.Equal(PluginState.Loaded, entry.State);
        Assert.IsType<PluginLoadContext>(AssemblyLoadContext.GetLoadContext(entry.CoreAssembly!));
        // The plugin's asset type is an IAsset of the core, not of a copy of its own
        Assert.True(typeof(IAsset).IsAssignableFrom(CoreType(entry, "TestNote")));
        var dependency = entry.Context!.LoadFromAssemblyName(new AssemblyName("TestPlugin.Dependency"));
        Assert.Same(entry.Context, AssemblyLoadContext.GetLoadContext(dependency));
        Assert.Equal("1", Static(entry, "GoodCore", "DependencySays"));
        Assert.Same(typeof(IAsset).Assembly, entry.Context.LoadFromAssemblyName(typeof(IAsset).Assembly.GetName()));
    }

    // Two plugins with their own versions of one dependency each get theirs
    [Fact]
    public void PluginsGetTheirOwnVersionsOfADependency()
    {
        var core = Core;
        var other = TestPlugins.Stage(_root.Path, "tests.otherdependency", TestPlugins.Entry("QuietCore"));
        TestPlugins.WriteAssembly(Path.Combine(other, "core", "TestPlugin.Dependency.dll"), "TestPlugin.Dependency", new Version(2, 0, 0, 0));

        var entry = TestPlugins.Load(_root.Path, "tests.otherdependency");

        Assert.Equal(PluginState.Loaded, entry.State);
        var theirs = entry.Context!.LoadFromAssemblyName(new AssemblyName("TestPlugin.Dependency"));
        var ours = core.Context!.LoadFromAssemblyName(new AssemblyName("TestPlugin.Dependency"));
        Assert.Equal(new Version(2, 0, 0, 0), theirs.GetName().Version);
        Assert.Equal(new Version(1, 0, 0, 0), ours.GetName().Version);
        Assert.Same(entry.Context, AssemblyLoadContext.GetLoadContext(theirs));
    }

    [Fact]
    public void ThePluginsAssetTypeIsFoundByItsKeyAndItsDataRoundTrips()
    {
        var core = Core;
        var type = TypeKeys.ResolveAsset(NoteKey);

        Assert.Same(CoreType(core, "TestNote"), type);
        var note = (IAsset)Activator.CreateInstance(type!)!;
        var dataType = TypeKeys.Resolve("TestPlugin.Core.TestNoteData")!;
        var data = (AbstractAssetData)Activator.CreateInstance(dataType, note)!;
        dataType.GetProperty("Text")!.SetValue(data, "Wumpa here");
        dataType.GetProperty("Color")!.SetValue(data, 0x7F00FF);

        var json = JsonConvert.SerializeObject(data);
        var read = JsonConvert.DeserializeObject(json, dataType)!;

        Assert.Equal("Wumpa here", dataType.GetProperty("Text")!.GetValue(read));
        Assert.Equal(0x7F00FF, dataType.GetProperty("Color")!.GetValue(read));
        Assert.Equal(json, JsonConvert.SerializeObject(read));
    }

    // Saved in a project it names its type by its key and is read back as the plugin's asset
    [Fact]
    public async Task APluginsAssetIsSavedAndReadWithTheProject()
    {
        var core = Core;
        using var project = new TestProject();
        var note = project.Add((SerializableAsset)Activator.CreateInstance(CoreType(core, "TestNote"))!, "Wumpa note", 0x10);
        var data = (AbstractAssetData)Activator.CreateInstance(CoreType(core, "TestNoteData"), (IAsset)note)!;
        data.GetType().GetProperty("Text")!.SetValue(data, "Behind the crate");
        note.SetData(data);
        project.Project.Serialize();

        var file = Directory.GetFiles(project.AssetsPath, "Wumpa note.json", SearchOption.AllDirectories).Single();
        Assert.Equal(NoteKey, (string?)JObject.Parse(await File.ReadAllTextAsync(file))["Type"]);
        var reopened = await project.ReopenAsync();
        var read = reopened.AssetManager.GetAsset(note.URI);
        Assert.Same(CoreType(core, "TestNote"), read.GetType());
        var readData = read.GetData<AbstractAssetData>();
        Assert.Equal("Behind the crate", readData.GetType().GetProperty("Text")!.GetValue(readData));
    }

    [Fact]
    public void WhatAPluginRegistersIsItsOwn()
    {
        var core = Core;

        var extensions = ExtensionLedger.Of(core.Info!);

        Assert.Contains(extensions, extension => extension.Registry == nameof(LinkExtractors) && (string)extension.Key == "tests.core/notes");
        Assert.Contains(extensions, extension => extension.Registry == nameof(TypeKeys) && ReferenceEquals(extension.Key, core.CoreAssembly));
        Assert.Same(core.Info, ExtensionLedger.OwnerOfKey(nameof(LinkExtractors), "tests.core/notes"));
        Assert.Null(ExtensionLedger.OwnerOfKey(nameof(LinkExtractors), LinkExtractors.Metadata));
        Assert.Equal(1, core.CoreContext!.Settings.Get<int>("loads"));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(core.Folder)!, PluginCatalog.DataFolder, TestPlugins.CoreId, PluginSettings.FileName)));
    }

    // Its importer and exporter are found by the files' extensions for its asset type, and are its own
    [Fact]
    public async Task APluginsImporterAndExporterAreFoundAndItsOwn()
    {
        var core = Core;
        var noteType = CoreType(core, "TestNote");

        var importer = Assert.Single(AssetImporters.For("note.TXT", noteType));
        Assert.Equal("tests.core/note-text", importer.Id);
        Assert.Same(core.Info, ExtensionLedger.OwnerOfKey(nameof(AssetImporters), importer.Id));
        Assert.Same(core.Info, ExtensionLedger.OwnerOfKey(nameof(AssetExporters), "tests.core/note-text"));
        Assert.Null(ExtensionLedger.OwnerOfKey(nameof(AssetImporters), TextureImporter.ImporterId));
        Assert.DoesNotContain(importer, AssetImporters.For("note.txt", typeof(TT_Lab.Assets.Graphics.Texture)));

        using var project = new TestProject();
        var note = project.Add((SerializableAsset)Activator.CreateInstance(noteType)!, "Imported note");
        var file = Path.Combine(project.Root, "note.txt");
        await File.WriteAllTextAsync(file, "Behind the crate");
        await importer.CreateAsync(new ImportCreation(note, file), CancellationToken.None);
        var exporter = Assert.Single(AssetExporters.For(note));
        var exported = Path.Combine(project.Root, "exported.txt");
        await exporter.ExportAsync(note, exported, CancellationToken.None);
        Assert.Equal("Behind the crate", await File.ReadAllTextAsync(exported));
    }

    [Fact]
    public void AKeyTtLabHasIsRefused()
    {
        TestPlugins.Stage(_root.Path, "tests.ttlabkey", TestPlugins.Entry("RegistersTtLabKey"));

        var entry = TestPlugins.Load(_root.Path, "tests.ttlabkey");

        Assert.Equal(PluginState.Loaded, entry.State);
        Assert.Equal("MetadataLinkExtractor", LinkExtractors.Of(LinkExtractors.Metadata)!.GetType().Name);
        Assert.Null(ExtensionLedger.OwnerOfKey(nameof(LinkExtractors), LinkExtractors.Metadata));
        Assert.Same(entry.Info, ExtensionLedger.OwnerOfKey(nameof(LinkExtractors), "tests.ttlabkey/own"));
    }

    // Plugins load in the order of their IDs, the first to register a key keeps it
    [Fact]
    public void TheFirstPluginByIdKeepsAKey()
    {
        TestPlugins.Stage(_root.Path, "tests.second", TestPlugins.Entry("RegistersSharedKey"));
        TestPlugins.Stage(_root.Path, "tests.first", TestPlugins.Entry("RegistersSharedKey"));
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();

        catalog.LoadCores();

        var first = catalog.Find("tests.first")!;
        var second = catalog.Find("tests.second")!;
        Assert.Equal(PluginState.Loaded, second.State);
        Assert.Same(first.Info, ExtensionLedger.OwnerOfKey(nameof(LinkExtractors), "tests.shared/key"));
        Assert.Same(first.CoreAssembly, LinkExtractors.Of("tests.shared/key")!.GetType().Assembly);
        Assert.DoesNotContain(ExtensionLedger.Of(second.Info!), extension => extension.Registry == nameof(LinkExtractors));
    }

    // A plugin whose entry point throws is Failed, and everything it registered is taken back: its type keys, its registries' entries
    [Fact]
    public void AThrowingEntryPointsRegistrationsAreRevoked()
    {
        TestPlugins.Stage(_root.Path, "tests.throwing", TestPlugins.Entry("ThrowingCore"));

        var entry = TestPlugins.Load(_root.Path, "tests.throwing");

        Assert.Equal(PluginState.Failed, entry.State);
        Assert.Equal("its entry point failed: InvalidOperationException: Not today", entry.Reason);
        Assert.Null(LinkExtractors.Of("tests.throwing/throwing"));
        Assert.Null(AssetImporters.Find("tests.throwing/note-text"));
        Assert.Null(RawItemFormats.Find("tests.throwing/note-text"));
        Assert.False(TypeKeys.IsRegistered(entry.CoreAssembly!));
        Assert.NotSame(CoreType(entry, "TestNote"), TypeKeys.Resolve(NoteKey));
        Assert.Empty(ExtensionLedger.Of(entry.Info!));
        Assert.Null(PluginLoader.Find("tests.throwing"));
    }

    // What the collection's fixture does once it's done: a loaded plugin's registrations taken back like a failed one's
    [Fact]
    public void ALoadedPluginsRegistrationsAreTakenBack()
    {
        TestPlugins.Stage(_root.Path, "tests.unloaded");
        var entry = TestPlugins.Load(_root.Path, "tests.unloaded");
        Assert.NotNull(LinkExtractors.Of("tests.unloaded/notes"));
        Assert.NotNull(AssetImporters.Find("tests.unloaded/note-text"));
        Assert.NotNull(RawItemFormats.Find("tests.unloaded/note-text"));

        TestPlugins.Unload(entry);

        Assert.Null(LinkExtractors.Of("tests.unloaded/notes"));
        Assert.Null(AssetImporters.Find("tests.unloaded/note-text"));
        Assert.Null(AssetExporters.Find("tests.unloaded/note-text"));
        Assert.Null(RawItemFormats.Find("tests.unloaded/note-text"));
        Assert.DoesNotContain(BuildSteps.All, step => step.Id == "tests.unloaded/notes");
        Assert.False(TypeKeys.IsRegistered(entry.CoreAssembly!));
        Assert.Empty(ExtensionLedger.Of(entry.Info!));
        Assert.Null(PluginLoader.Find("tests.unloaded"));
    }

    [Fact]
    public void AnEntryThatIsntOneFails()
    {
        TestPlugins.Stage(_root.Path, "tests.noentry", TestPlugins.Entry("NoSuchEntry"));
        TestPlugins.Stage(_root.Path, "tests.notaplugin", TestPlugins.Entry("TestNote"));

        Assert.Equal("its core part has no type TestPlugin.Core.NoSuchEntry, the entry plugin.json names", TestPlugins.Load(_root.Path, "tests.noentry").Reason);
        Assert.Equal("its core entry TestPlugin.Core.TestNote isn't a public ICorePlugin class made without arguments",
            TestPlugins.Load(_root.Path, "tests.notaplugin").Reason);
    }

    // One copy of an ID per process: another one of a loaded plugin waits for a restart
    [Fact]
    public void AnotherCopyOfALoadedPluginIsSkipped()
    {
        var core = Core;
        TestPlugins.Stage(_root.Path);

        var copy = TestPlugins.Load(_root.Path, TestPlugins.CoreId);

        Assert.Equal(PluginState.Skipped, copy.State);
        Assert.Equal($"another copy of it is loaded, from {core.Folder}", copy.Reason);
        Assert.Same(core, PluginLoader.Find(TestPlugins.CoreId));
    }

    // Its project events come with the manager's: ready once the project's tree is built, closing before anything of it goes
    [Fact]
    public void TheCorePartFollowsTheProjects()
    {
        TestPlugins.Stage(_root.Path, "tests.follows");
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        catalog.LoadCores();
        var entry = catalog.Find("tests.follows")!;
        using var project = new TestProject();
        catalog.FollowProjects(project.Manager);

        typeof(ProjectManager).GetMethod("TellReady", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(project.Manager, null);
        Assert.Equal(1, (int)Static(entry, "GoodCore", "ProjectsOpened")!);
        project.Manager.CloseProject();

        Assert.Equal(1, (int)Static(entry, "GoodCore", "ProjectsClosed")!);
    }
}
