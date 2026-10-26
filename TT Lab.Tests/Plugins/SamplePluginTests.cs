using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Splat;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Raw;
using TT_Lab.Plugins;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.ViewModels.ResourceTree;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;
using Twinsanity.TwinsanityInterchange.Interfaces;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Plugins;

// The sample plugin (Plugins/Sample) as the SDK's MSBuild files lay it out and TT Lab loads it: plugin.json written the way TT Lab writes
// manifests, its own two assemblies and nothing of TT Lab's, registered through the registries TT Lab's own entries use, and a note made in a
// chunk's scene, saved and built into the chunk's scenery's unused item 3, which the sample's format reads back, and into its build step's
// build/notes.txt
[Collection(PluginCollection.Name)]
public sealed class SamplePluginTests(LoadedSamplePlugin sample) : IClassFixture<LoadedSamplePlugin>
{
    private static readonly ChunkSlot NotesSlot = ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_3_ITEM);

    [Fact]
    public void TheSdkLaysTheSampleOutTheWayTtLabLoadsIt()
    {
        var folder = TestPlugins.Built(LoadedSamplePlugin.Project);
        var file = Path.Combine(folder, PluginManifest.FileName);
        var manifest = PluginManifest.Parse(File.ReadAllText(file));

        Assert.Null(manifest.WhyInvalid());
        Assert.Equal(manifest.ToBytes(), File.ReadAllBytes(file));
        Assert.Equal((LoadedSamplePlugin.Id, "Notes", "1.0.0", PluginApi.Version), (manifest.Id, manifest.Name, manifest.Version, manifest.PluginApi));
        Assert.Equal(["Smartkin"], manifest.Authors);
        Assert.Equal(new PluginPart("core/TtLab.Samples.Notes.Core.dll", "TtLab.Samples.Notes.NotesCore"), manifest.Core);
        Assert.Equal(new PluginPart("editor/TtLab.Samples.Notes.Editor.dll", "TtLab.Samples.Notes.NotesEditor"), manifest.Editor);
        // Its symbols aside, the plugin is its own assemblies: TT Lab's, Avalonia's and the rest TT Lab has are TT Lab's
        var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(folder, path).Replace('\\', '/'))
            .Where(path => Path.GetExtension(path) != ".pdb").Order(StringComparer.Ordinal);
        Assert.Equal(["core/TtLab.Samples.Notes.Core.dll", "editor/TtLab.Samples.Notes.Editor.dll", "plugin.json"], files);
    }

    [Fact]
    public void TheSampleRegistersThroughTtLabsRegistries()
    {
        Assert.Equal(PluginState.Loaded, sample.Entry.State);
        Assert.Null(sample.Entry.EditorReason);
        var registries = ExtensionLedger.Of(sample.Entry.Info!).Select(extension => extension.Registry).ToHashSet();

        Assert.Superset(new HashSet<string>
        {
            "TypeKeys", "BuildSteps", "RawItemFormats", "AssetImporters", "AssetExporters", "ResourceTreeRows", "AssetIcons", "AssetCreationEntries", "EditorKeys",
            "ShellMenus", "AssetCommands", "DockPanels", "ViewportObjectProviders",
        }, registries);
        Assert.Same(sample.CoreType("NotesTextFormat"), RawItemFormats.Find("smartkin.notes/notes-text")!.GetType());
    }

    // The note's color is edited with the sample's editor (the key NoteData.Color names) and its view, a picked color one step to undo; the
    // Notes panel lists the project's notes with their chunks
    [AvaloniaFact]
    public void ANotesColorHasTheSamplesEditorAndThePanelListsTheNotes()
    {
        using var project = new TestProject();
        var (_, levels) = new TestChunks(project, GamePlatform.PS2).Make("beach");
        var note = (SerializableAsset)Activator.CreateInstance(sample.CoreType("Note"))!;
        note.Chunk = levels["beach"].AdditionalPath!;
        project.Add(note, "Palm note", package: project.Project.Ps2Package);
        var data = (AbstractAssetData)Activator.CreateInstance(sample.CoreType("NoteData"), (IAsset)note)!;
        data.GetType().GetProperty("Text")!.SetValue(data, "Under the palm\nand the crab");
        note.SetData(data);
        levels["beach"].ChunkResources.Add(note.URI);
        var document = new DocumentViewModel(note);
        document.Initialize();
        var color = document.PropertyGraph.Find("Root.AssetData.Color")!;
        var field = EditorDescRegistry.GetDesc(document, color).Construct();
        var window = new Window { Content = new ContentControl { Content = field }, Width = 400, Height = 300 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Same(sample.EditorType("NoteColorFieldViewModel"), field.GetType());
            var picker = window.GetVisualDescendants().OfType<ColorPicker>().Single();
            Assert.Equal(Color.FromRgb(0xF7, 0xD3, 0x54), picker.Color);

            picker.Color = Color.FromRgb(0x12, 0x34, 0x56);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0x123456u, color.GetValue());
            document.Undo();
            Assert.Equal(0xF7D354u, color.GetValue());
        }
        finally
        {
            window.Close();
            document.Close();
        }

        var panel = sample.Panel();
        var row = Assert.Single(((System.Collections.IEnumerable)panel.GetType().GetProperty("Notes")!.GetValue(panel)!).Cast<object>());
        Assert.Equal(("Palm note", "levels/earth/beach", "Under the palm"),
            ((string)Property(row, "Name"), (string)Property(row, "Where"), (string)Property(row, "FirstLine")));
        Assert.Equal("1 note", Property(panel, "Status"));
    }

    private static object Property(object owner, string name) => owner.GetType().GetProperty(name)!.GetValue(owner)!;

    [AvaloniaFact]
    public async Task ANoteMadeInAChunksSceneIsBuiltIntoItsScenery()
    {
        using var project = new TestProject();
        var (defaultChunk, levels) = new TestChunks(project, GamePlatform.PS2).Make("beach");
        var beach = levels["beach"];
        project.Project.Serialize();
        var noteType = sample.CoreType("Note");

        var note = MakeNote(beach, "Under the palm");
        var files = await Task.Run(() => project.Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));

        var scenery = TestChunks.Read<PS2AnyTwinsanitySM2>(Path.Combine(files, "Levels", "earth", "beach.sm2"));
        var notes = BytesOf(scenery.GetItem<ITwinItem>(Constants.SCENERY_UNUSED_3_ITEM));
        Assert.Equal($"# {note.Alias}\nUnder the palm\n", Encoding.UTF8.GetString(notes));
        var format = RawItemFormats.Find("smartkin.notes/notes-text")!;
        Assert.True(format.Reads(NotesSlot, GamePlatform.PS2));
        var decoded = format.Decode(notes, GamePlatform.PS2);
        Assert.Equal(Encoding.UTF8.GetString(notes), decoded.GetType().GetProperty("Text")!.GetValue(decoded));
        Assert.Equal(notes, format.Encode(decoded, GamePlatform.PS2));
        var list = await File.ReadAllTextAsync(Path.Combine(project.Project.ProjectPath, "build", "notes.txt"));
        Assert.StartsWith($"levels/earth/beach (PS2)\n  {note.Alias} at (", list);
        Assert.EndsWith("): Under the palm\n", list);

        // The default chunk has no scenery file to keep notes in: the sample's creation entry refuses it
        var entry = AssetCreationEntries.ViewportEntryOf(noteType)!;
        Assert.Equal(AssetCreationPlace.Chunk, entry.Place);
        var refused = (IAsset)Activator.CreateInstance(noteType)!;
        Assert.Equal(AssetCreationStatus.Failed, entry.Creator!(new AssetCreationContext(refused, project.GetFolder(project.Project.GlobalPackagePS2, "Startup")) { Chunk = defaultChunk }));
    }

    // A build lists the notes of its version's chunks: an Xbox chunk's note isn't in the PS2 build's list (the build step asks the project
    // the version of each chunk)
    [AvaloniaFact]
    public async Task TheNotesListIsOfTheVersionBuilt()
    {
        using var project = new TestProject();
        var (_, levels) = new TestChunks(project, GamePlatform.PS2).Make("beach");
        project.Project.XboxPackage.Enabled = true;
        var hub = new TestChunks(project, GamePlatform.Xbox).MakeLevel("levels/earth/hub", project.Project.XboxPackage);
        project.Project.Serialize();
        var beachNote = MakeNote(levels["beach"], "On the sand");
        // The Xbox chunk isn't in the project's tree, its note is put in by hand
        var hubNote = (SerializableAsset)Activator.CreateInstance(sample.CoreType("Note"))!;
        hubNote.Chunk = hub.AdditionalPath!;
        project.Add(hubNote, "Hub note", package: project.Project.XboxPackage);
        var data = (AbstractAssetData)Activator.CreateInstance(sample.CoreType("NoteData"), (IAsset)hubNote)!;
        data.GetType().GetProperty("Text")!.SetValue(data, "In the hub");
        hubNote.SetData(data);
        hub.ChunkResources.Add(hubNote.URI);

        await Task.Run(() => project.Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));

        Assert.Equal(GamePlatform.Xbox, project.Project.VersionOf(hubNote));
        var list = await File.ReadAllTextAsync(Path.Combine(project.Project.ProjectPath, "build", "notes.txt"));
        Assert.Contains(beachNote.Alias, list);
        Assert.DoesNotContain(hubNote.Alias, list);
        Assert.DoesNotContain("levels/earth/hub", list);
    }

    // The Notes panel follows the projects through the plugin's project events: listed as one is ready, cleared as it closes
    [AvaloniaFact]
    public void TheNotesPanelFollowsTheProjects()
    {
        using var project = new TestProject();
        var (_, levels) = new TestChunks(project, GamePlatform.PS2).Make("beach");
        project.Project.Serialize();
        var panel = sample.Panel();
        PluginHost.FollowProjects(project.Manager);
        MakeNote(levels["beach"], "Under the palm");

        typeof(TT_Lab.Project.ProjectManager).GetMethod("TellReady", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(project.Manager, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("1 note", Property(panel, "Status"));
        project.Manager.CloseProject();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("No project is open", Property(panel, "Status"));
    }

    // A note made in the global package's Startup folder (its Create Asset, the game's packages written in place in legacy mode) is no file of
    // the game: the build writes none of it. Its export wrote nothing, and the build failed recording the file it hadn't written
    [AvaloniaFact]
    public async Task ANoteInAGlobalFolderIsNoFileOfTheGame()
    {
        using var project = new TestProject();
        new TestChunks(project, GamePlatform.PS2).Make("beach");
        var noteType = sample.CoreType("Note");
        var startup = project.GetFolder(project.Project.GlobalPackagePS2, "Startup");
        var entry = Assert.Single(AssetCreationEntries.For(startup), offered => offered.AssetType == noteType);
        var note = AssetFactory.CreateAsset(noteType, startup, "Startup note", string.Empty, TwinIdGeneratorServiceProvider.GetGenerator(noteType),
            asset => entry.Creator!(new AssetCreationContext(asset, startup)))!;
        project.Project.Serialize();

        var files = await Task.Run(() => project.Project.BuildFiles(GamePlatform.PS2, CancellationToken.None));

        Assert.True(File.Exists(Path.Combine(files, "Levels", "earth", "beach.rm2")));
        Assert.False(File.Exists(Path.Combine(files, "Startup", note.ExportFileName)));
    }

    // A chunk's note double clicked in the Notes panel opens its chunk's scene like the chunk's instances do (the shell goes by the chunk owning
    // it, a plugin's kind of a chunk's own resource as well): it got a tab of its own, which saved it apart from its chunk
    [AvaloniaFact]
    public async Task TheNotesPanelOpensAChunksNoteInItsScene()
    {
        using var project = new TestProject();
        var (_, levels) = new TestChunks(project, GamePlatform.PS2).Make("beach");
        var beach = levels["beach"];
        project.Project.Serialize();
        var note = MakeNote(beach, "Under the palm");
        using var shell = new TestShell(project.Manager, project.Tree);
        Locator.CurrentMutable.RegisterConstant<ILabManager>(shell.Shell);
        try
        {
            var panel = sample.Panel();
            var row = Assert.Single(((System.Collections.IEnumerable)Property(panel, "Notes")).Cast<object>());
            panel.GetType().GetMethod("Open")!.Invoke(panel, [row]);

            Assert.Empty(shell.Resources.Tabs);
            var tab = Assert.Single(shell.Scenes.Tabs);
            Assert.Equal(beach.URI, tab.EditableResource);
            Assert.Same(beach, LevelChunk.Owning(note));
            await TestEditors.WaitUntil(() => tab.IsLoaded);
            Assert.True(tab.IsLoaded);
            Assert.NotNull(tab.Document!.FindChunkResource(note.URI));
            shell.Scenes.TabsFactory.CloseDockable(tab);
            await TestEditors.WaitUntil(() => !shell.Scenes.Tabs.Contains(tab));
            Assert.DoesNotContain(tab, shell.Scenes.Tabs);
        }
        finally
        {
            Locator.CurrentMutable.UnregisterAll<ILabManager>();
        }
    }

    // The scene's menu makes a note of the chunk at the cursor (the sample's creation entry), its text is edited in the chunk's document and
    // saved with it
    private static IAsset MakeNote(LevelChunk chunk, string text)
    {
        var document = new DocumentViewModel(chunk);
        document.Initialize();
        var viewport = new ViewportViewModel();
        viewport.Init(document);
        try
        {
            var resources = chunk.ChunkResources.ToList();
            viewport.CreateMenuEntries(chunk, true).Single(entry => entry.Header == "Note").Action!();
            var note = AssetManager.Get().GetAsset(Assert.Single(chunk.ChunkResources.Except(resources)));
            document.PropertyGraph.Find($"Root.ChunkResources[{chunk.ChunkResources.IndexOf(note.URI)}][data].AssetData.Text")!.SetValue(text);
            document.Save();
            return note;
        }
        finally
        {
            viewport.Close();
            document.Close();
        }
    }

    private static byte[] BytesOf(ITwinItem item)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        item.Write(writer);
        return stream.ToArray();
    }
}

// The sample plugin of both parts, staged from its build and loaded once for the class the way TT Lab loads a plugin as it starts, and taken
// back after it
public sealed class LoadedSamplePlugin : IDisposable
{
    public const string Project = "TtLab.Samples.Notes.Editor";
    public const string Id = "smartkin.notes";

    private readonly TestPlugins.Root _root = new();

    public LoadedSamplePlugin()
    {
        TestPlugins.Stage(_root.Path, project: Project);
        var catalog = TestPlugins.Catalog(_root.Path);
        catalog.Discover();
        catalog.LoadCores();
        Entry = catalog.Find(Id)!;
        if (Entry.State != PluginState.Loaded || !PluginHost.LoadEditor(Entry, Services, catalog.Root))
        {
            throw new InvalidOperationException($"The sample plugin didn't load: {Entry.Reason}");
        }
    }

    internal PluginEntry Entry { get; }

    // What its editor part added to TT Lab's container
    public ServiceCollection Services { get; } = new();

    // The Notes panel as TT Lab's container makes it, with the plugin's context, a new one each time
    public object Panel() => Services.BuildServiceProvider().GetRequiredService(EditorType("NotesPanelViewModel"));

    public Type CoreType(string name) => Entry.CoreAssembly!.GetType($"TtLab.Samples.Notes.{name}")!;

    public Type EditorType(string name) => Entry.EditorAssembly!.GetType($"TtLab.Samples.Notes.{name}")!;

    public void Dispose()
    {
        TestPlugins.Unload(Entry);
        _root.Dispose();
    }
}
