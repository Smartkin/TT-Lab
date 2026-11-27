using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using GlmSharp;
using Splat;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Attributes;
using TT_Lab.ServiceProviders;
using TT_Lab.Services.Implementations;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.ResourceTree;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// What can be made where is a registry TT Lab's own entries fill: the Create Asset dialogue of each kind of folder, a chunk's scene and the
// folders of its resources. A plugin's entries go where they belong and are made by their creators
[Collection(ProjectCollection.Name)]
public sealed class AssetCreationEntriesTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly Package _package;

    public AssetCreationEntriesTests()
    {
        _package = _project.Project.GlobalPackagePS2;
        _project.BuildProjectTree(Path.Combine(_package.Name, "levels"), Path.Combine(_package.Name, "Graphics"),
            Path.Combine(_project.Project.Ps2Package.Name, "levels"));
    }

    public void Dispose()
    {
        AssetCreationEntries.Remove(AssetCreationPlace.ChunkInstances, typeof(Marker));
        AssetCreationEntries.Remove(AssetCreationPlace.Chunk, typeof(Note));
        AssetCreationEntries.Remove(AssetCreationPlace.Normal, typeof(Note));
        _project.Dispose();
    }

    // A plugin's kind of a chunk's instances
    private sealed class Marker : Position
    {
    }

    // A plugin's kind of asset (plugins 4.5: no layout's instance), like the sample's notes a chunk's own resource
    private sealed class Note : SerializableAsset
    {
        public override uint Section => 0;

        public override AbstractAssetData GetData()
        {
            if (!IsLoaded)
            {
                AssetData = new NoteData(this);
            }

            return AssetData!;
        }
    }

    private sealed class NoteData(IAsset owner) : AbstractAssetData(owner)
    {
        [Editable]
        public string Text { get; set; } = "The crate's behind the hut";

        protected override void Dispose(bool disposing)
        {
        }

        public override void Import(LabURI package, string? variant, int? layoutId)
        {
        }

        public override ITwinItem Export(ITwinItemFactory factory) => throw new NotSupportedException();
    }

    private static AssetCreationStatus MakeNote(AssetCreationContext creation)
    {
        creation.Asset.SetData(new NoteData(creation.Asset));
        return AssetCreationStatus.Success;
    }

    private static Folder ProjectAssetsFolder =>
        (Folder)Assert.Single(Locator.Current.GetService<ProjectTreeController>()!.FullProjectTree, element => element.Alias == "assets").Asset;

    private static Folder AddFolder(Folder parent, string name, FolderMark? mark = null)
    {
        var folder = (Folder)AssetFactory.CreateAsset(typeof(Folder), parent, name, string.Empty, TwinIdGeneratorServiceProvider.GetGenerator<Folder>(),
            asset => AssetDataFactory.CreateFolderData(parent, asset))!;
        if (mark != null)
        {
            folder.Mark = mark.Value;
        }

        return folder;
    }

    private static CreateAssetViewModel Dialogue(Folder folder)
    {
        var dialogue = new CreateAssetViewModel(new DataValidatorService(), new ActiveChunkService());
        var row = (FolderElementViewModel)folder.GetResourceTreeElement();
        row.ListAssetsToCreate(dialogue);
        dialogue.AssignFolder(row);
        return dialogue;
    }

    // What the folder's Create Asset dialogue offers
    private static List<string> Offered(Folder folder) => Dialogue(folder).CreatableAssets.Select(model => model.DisplayName).ToList();

    // A level's chunk with its folder, the way the project tree makes one, and Crash for its object instances
    private LevelChunk CreateChunk()
    {
        var crash = _project.Add(new GameObject(), "Crash", 0x0);
        crash.SetData(new GameObjectData(crash) { Name = "Crash" });
        var surface = new CollisionSurface { Chunk = "default" };
        surface.Parameters.Add(CollisionSurface.EditorColorParameter, CollisionSurface.DefaultColors[0]);
        _project.Add(surface, "Surface", 0x0);
        var folder = _project.GetFolder(_project.Project.Ps2Package, "levels");
        return (LevelChunk)AssetFactory.CreateAsset(typeof(LevelChunk), folder, "beach", string.Empty, TwinIdGeneratorServiceProvider.GetGenerator<LevelChunk>(),
            asset => AssetDataFactory.CreateChunkData(folder, asset))!;
    }

    private static (DocumentViewModel Document, ViewportViewModel Viewport) OpenScene(LevelChunk chunk)
    {
        var viewport = new ViewportViewModel();
        var document = new DocumentViewModel(chunk, viewport);
        document.Initialize();
        viewport.Init(document);
        return (document, viewport);
    }

    private static void Pump()
    {
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    // Every kind of folder offers what it did when the lists were written into the folders' rows
    [AvaloniaFact]
    public void EveryKindOfFolderOffersWhatItDid()
    {
        var levels = _project.GetFolder(_package, "levels");
        var graphics = _project.GetFolder(_package, "Graphics");

        Assert.Equal(["Package"], Offered(ProjectAssetsFolder));
        Assert.Equal(["Folder"], Offered(_package.GetPackageFolder()));
        Assert.Equal(["Folder", "Chunk"], Offered(levels));
        Assert.Equal(["Folder", "Chunk"], Offered(AddFolder(levels, "earth")));
        Assert.Equal(["Folder", "Game Object", "Game Model", "Behaviour", "Sound Effect", "Skydome", "Cutscene"], Offered(graphics));
        Assert.Equal(["Folder", "Game Object", "Game Model", "Behaviour", "Sound Effect", "Skydome", "Cutscene"], Offered(AddFolder(graphics, "Props")));
        // Folders only for chunks make them where chunks can be
        Assert.Equal(["Folder", "Chunk"], Offered(AddFolder(levels, "hub", FolderMark.ChunksOnly)));
        Assert.Equal(["Folder"], Offered(AddFolder(graphics, "Chunks", FolderMark.ChunksOnly)));
        // A chunk's folders of its instances, the default chunk's of what only it has
        Assert.Equal(["Folder", "AI Path", "AI Position", "Camera", "Object Instance", "Path", "Position", "Trigger"],
            Offered(AddFolder(graphics, "Layout", FolderMark.InChunk)));
        Assert.Equal(["Folder", "Collision Surface", "Instance Template"], Offered(AddFolder(graphics, "Surfaces", FolderMark.InChunk | FolderMark.DefaultOnly)));
        // A folder of no kind only makes folders
        Assert.Equal(["Folder"], Offered(AddFolder(graphics, "Kept", FolderMark.Locked)));
        // Each one of its kind of asset, previewed with its icon
        var models = Dialogue(graphics).CreatableAssets;
        Assert.Equal([typeof(Folder), typeof(GameObject), typeof(OGI), typeof(BehaviourGraph), typeof(SoundEffect), typeof(Skydome), typeof(TT_Lab.Assets.Cutscenes.Cutscene)], models.Select(model => model.AssetType));
        Assert.NotNull(models[1].IconPath);
    }

    // A chunk's scene makes the kinds it made, in its menu's order, and the folders of the chunk's resources the same kinds
    [AvaloniaFact]
    public void TheSceneMakesWhatItMade()
    {
        Assert.Equal([typeof(ObjectInstance), typeof(Position), typeof(Trigger), typeof(Camera), typeof(AiPosition), typeof(AiPath), typeof(TT_Lab.Assets.Instance.Path),
            typeof(InstanceTemplate), typeof(CollisionSurface)], AssetCreationEntries.ViewportEntries.Select(entry => entry.AssetType));
        Assert.Null(AssetCreationEntries.ViewportEntryOf(typeof(GameObject)));

        var chunk = CreateChunk();
        var (_, viewport) = OpenScene(chunk);
        var menu = viewport.CreationMenu(chunk, canCreate: true);
        Assert.Equal(["Object instance", "Position", "Trigger", "Camera", "AI position", "AI path (select two AI positions first, Shift+click)", "Reverse the selected AI path", "Path"],
            menu.Select(entry => entry.Header));
        Assert.Equal([true, true, true, true, true, false, false, true], menu.Select(entry => entry.IsEnabled));
        // Nothing goes to a cursor that isn't placed, and nothing is selected to join or reverse
        Assert.All(viewport.CreationMenu(chunk, canCreate: false), entry => Assert.False(entry.IsEnabled));

        // What only the default chunk has is made without a place
        var surface = Assert.IsType<CollisionSurface>(viewport.CreateResource(typeof(CollisionSurface), 7));
        Assert.Contains(surface.URI, chunk.ChunkResources);
        Assert.Null(viewport.CreateResource(typeof(GameObject), 0));
        viewport.Close();
    }

    // The same place and kind registered again is the last entry registered, where the first one was, and the dialogue makes the asset
    // through it in the folder it was opened on
    [AvaloniaFact]
    public async Task TheDialogueMakesAnAssetThroughItsEntrysCreator()
    {
        var graphics = _project.GetFolder(_package, "Graphics");
        var original = Assert.Single(AssetCreationEntries.In(AssetCreationPlace.Normal), entry => entry.AssetType == typeof(GameObject));
        AssetCreationContext? made = null;
        try
        {
            AssetCreationEntries.Register(AssetCreationPlace.Normal, "Plugin's Game Object", typeof(GameObject), creation =>
            {
                made = creation;
                return AssetDataFactory.CreateGameObjectData(creation.Asset);
            });
            Assert.Equal(["Folder", "Plugin's Game Object", "Game Model", "Behaviour", "Sound Effect", "Skydome", "Cutscene"], Offered(graphics));

            var dialogue = Dialogue(graphics);
            dialogue.SelectedCreationModel = dialogue.CreatableAssets.Single(model => model.DisplayName == "Plugin's Game Object");
            dialogue.AssetName = "Made";
            await dialogue.CreateAssetButton();

            Assert.NotNull(made);
            Assert.Same(graphics, made.Folder);
            var gameObject = Assert.IsType<GameObject>(made.Asset);
            Assert.Equal("Made", gameObject.Alias);
            Assert.Contains(gameObject.URI, graphics.Children);
            Assert.True(File.Exists(Path.Combine(gameObject.FullPath, $"{gameObject.Name}.json")));
        }
        finally
        {
            AssetCreationEntries.Register(original);
        }

        Assert.Equal(["Folder", "Game Object", "Game Model", "Behaviour", "Sound Effect", "Skydome", "Cutscene"], Offered(graphics));
    }

    // A plugin's kind of a chunk's instances is offered where TT Lab's are: the dialogue of a chunk's folders of instances, the scene's menu
    // at its place in the scene's order, and an empty folder of every level chunk's resources, each making it through its creator in the
    // chunk's folder
    [AvaloniaFact]
    public void ARegisteredKindOfInstanceIsOfferedWhereItBelongsAndMadeByItsCreator()
    {
        var made = new List<AssetCreationContext>();
        AssetCreationEntries.Register(AssetCreationPlace.ChunkInstances, "Marker", typeof(Marker), creation =>
        {
            made.Add(creation);
            creation.Asset.SetData(new PositionData(creation.Asset));
            return AssetCreationStatus.Success;
        }, viewportOrder: 65);

        Assert.Equal("Marker", Offered(AddFolder(_project.GetFolder(_package, "Graphics"), "Layout", FolderMark.InChunk))[^1]);
        Assert.DoesNotContain("Marker", Offered(_project.GetFolder(_package, "Graphics")));
        Assert.Same(AssetCreationEntries.ViewportEntryOf(typeof(Marker)), Assert.Single(AssetCreationEntries.In(AssetCreationPlace.ChunkInstances), entry => entry.AssetType == typeof(Marker)));

        var chunk = CreateChunk();
        var (document, viewport) = OpenScene(chunk);
        var menu = viewport.CreationMenu(chunk, canCreate: true).Select(entry => entry.Header).ToList();
        Assert.Equal(["Reverse the selected AI path", "Marker", "Path"], menu.TakeLast(3));
        viewport.CreationMenu(chunk, canCreate: true).Single(entry => entry.Header == "Marker").Action!();
        var placed = Assert.IsType<Marker>(Assert.Single(made).Asset);
        Assert.Same(chunk.GetChunkFolder(), made[0].Folder);
        Assert.Contains(placed.URI, chunk.ChunkResources);
        Assert.Equal(chunk.AdditionalPath, placed.Chunk);
        document.Undo();
        Assert.DoesNotContain(placed.URI, chunk.ChunkResources);

        // Every level chunk's resources have a folder of it to make the first one in
        var tree = Assert.IsType<ChunkResourcesTreeViewModel>(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find("Root.ChunkResources")!).Construct());
        var window = new Window { Content = new ContentControl { Content = tree }, Width = 400, Height = 700 };
        window.Show();
        Pump();
        var markers = tree.Folders.Single(folder => folder.AssetType == typeof(Marker));
        Assert.Empty(markers.Children);
        var create = Assert.Single(tree.GetMenu(markers));
        Assert.Equal("Create Marker", create.Header);
        var icon = UiUtils.GetLabIcon("Common_Node");
        AssetIcons.Register<Marker>(_ => icon);
        create.Action!();
        Pump();
        Assert.Equal(2, made.Count);
        Assert.Contains(made[1].Asset.URI, chunk.ChunkResources);
        // Shown with its icon
        Assert.Same(icon, Assert.Single(Assert.Single(markers.Children).Children).Icon);
        window.Close();
        viewport.Close();

        // Taken out again, it's offered nowhere
        Assert.True(AssetCreationEntries.Remove(AssetCreationPlace.ChunkInstances, typeof(Marker)));
        Assert.Null(AssetCreationEntries.ViewportEntryOf(typeof(Marker)));
        Assert.DoesNotContain("Marker", viewport.CreationMenu(chunk, canCreate: true).Select(entry => entry.Header));
    }

    // A plugin's kind of a chunk's own resource is made by the chunk's scene and by no folder's dialogue: the scene's menu at its place in
    // the scene's order and an empty folder of every level chunk's resources make it through its creator, which is told the chunk and where
    // it goes, in a folder of its type in the chunk's like the scenery, one step to undo. The folders of the chunk's resources rename it and
    // take it out like an instance
    [AvaloniaFact]
    public void AChunksOwnKindIsMadeByItsScene()
    {
        var made = new List<AssetCreationContext>();
        AssetCreationEntries.Register(AssetCreationPlace.Chunk, "Note", typeof(Note), creation =>
        {
            made.Add(creation);
            return MakeNote(creation);
        }, viewportOrder: 75);

        Assert.DoesNotContain("Note", Offered(_project.GetFolder(_package, "Graphics")));
        Assert.DoesNotContain("Note", Offered(AddFolder(_project.GetFolder(_package, "Graphics"), "Layout", FolderMark.InChunk)));
        Assert.Equal(AssetCreationPlace.Chunk, AssetCreationEntries.ViewportEntryOf(typeof(Note))?.Place);

        var chunk = CreateChunk();
        var (document, viewport) = OpenScene(chunk);
        var menu = viewport.CreationMenu(chunk, canCreate: true);
        Assert.Equal(["Path", "Note"], menu.Select(entry => entry.Header).TakeLast(2));
        menu.Single(entry => entry.Header == "Note").Action!();

        var note = Assert.IsType<Note>(Assert.Single(made).Asset);
        Assert.Same(chunk, made[0].Chunk);
        // In front of the camera without a cursor, the scene of the tests has none
        Assert.Equal(vec3.Zero, made[0].At);
        Assert.Same(chunk.GetChunkFolder(), made[0].Folder);
        Assert.Contains(note.URI, chunk.ChunkResources);
        Assert.Null(note.LayoutID);
        Assert.Equal(chunk.AdditionalPath, note.Chunk);
        Assert.True(note.IsUnsaved);
        Assert.Equal(Path.GetFullPath(Path.Combine(chunk.FullPath, nameof(Note))), Path.GetFullPath(note.FullPath));
        var notes = chunk.GetChunkFolder().Children.Select(_project.AssetManager.GetAsset).OfType<Folder>().Single(folder => folder.Alias == nameof(Note));
        Assert.Contains(note.URI, notes.Children);
        document.Undo();
        Assert.DoesNotContain(note.URI, chunk.ChunkResources);
        Assert.False(document.History.CanUndo);

        var tree = Assert.IsType<ChunkResourcesTreeViewModel>(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find("Root.ChunkResources")!).Construct());
        var window = new Window { Content = new ContentControl { Content = tree }, Width = 400, Height = 700 };
        window.Show();
        Pump();
        var folder = tree.Folders.Single(row => row.AssetType == typeof(Note));
        Assert.Empty(folder.Children);
        var create = Assert.Single(tree.GetMenu(folder));
        Assert.Equal("Create Note", create.Header);
        create.Action!();
        Pump();
        Assert.Equal(2, made.Count);
        Assert.Contains(made[1].Asset.URI, chunk.ChunkResources);
        var row = Assert.Single(folder.Children);
        Assert.Equal(["Inspect", "Show in the scene", "", "Rename (F2)", "Delete (Del)", "", "Find usages", "Replace everywhere..."], tree.GetMenu(row).Select(entry => entry.Header));
        Assert.True(ChunkResourcesTreeViewModel.CanDelete(row));
        tree.Delete(row);
        Pump();
        Assert.DoesNotContain(made[1].Asset.URI, chunk.ChunkResources);
        window.Close();
        viewport.Close();
    }

    // Saved with the chunk, and when its scene closes without the chunk listing it (its placing undone) it leaves the project like an
    // instance would, it was never written
    [AvaloniaFact]
    public async Task AChunksOwnResourcesAreSavedWithItOrLeaveWithItsScene()
    {
        AssetCreationEntries.Register(AssetCreationPlace.Chunk, "Note", typeof(Note), MakeNote, viewportOrder: 75);
        var scenes = new ScenesEditorsViewModel();
        var chunk = CreateChunk();
        scenes.OpenEditor(chunk);
        var tab = scenes.Tabs.Single(tab => tab.EditableResource == chunk.URI);
        await WaitUntil(() => tab.IsLoaded);
        var kept = Assert.IsType<Note>(tab.Viewport!.CreateResource(typeof(Note), 0));
        var undone = Assert.IsType<Note>(tab.Viewport!.CreateResource(typeof(Note), 0));
        tab.Document!.Undo();
        Assert.DoesNotContain(undone.URI, chunk.ChunkResources);

        tab.SaveTab();
        Assert.False(kept.IsUnsaved);
        Assert.True(File.Exists(Path.Combine(kept.FullPath, $"{kept.Name}.json")));
        Assert.True(File.Exists(kept.FullDataPath));
        scenes.TabsFactory.CloseDockable(tab);
        await WaitUntil(() => !scenes.Tabs.Contains(tab));
        Assert.True(_project.AssetManager.DoesAssetExist(kept.URI));
        Assert.False(_project.AssetManager.DoesAssetExist(undone.URI));
    }

    // A registered creator can refuse what it's asked to make (a chunk without what it needs): nothing goes into the chunk, and the scene's
    // history gets no step. Placing what it gave none of opened a step that never ended, every later edit of the chunk went into it
    [AvaloniaFact]
    public void WhatACreatorRefusesIsntPlaced()
    {
        AssetCreationEntries.Register(AssetCreationPlace.ChunkInstances, "Marker", typeof(Marker), _ => AssetCreationStatus.Failed, viewportOrder: 65);
        AssetCreationEntries.Register(AssetCreationPlace.Chunk, "Note", typeof(Note), creation => creation.Chunk == null ? MakeNote(creation) : AssetCreationStatus.Failed,
            viewportOrder: 75);
        var chunk = CreateChunk();
        var (document, viewport) = OpenScene(chunk);
        var resources = chunk.ChunkResources.ToList();

        viewport.CreationMenu(chunk, canCreate: true).Single(entry => entry.Header == "Marker").Action!();
        Assert.Null(viewport.CreateResource(typeof(Marker), 0));
        Assert.Null(viewport.CreateResource(typeof(Note), 0));

        Assert.Equal(resources, chunk.ChunkResources);
        Assert.False(document.History.IsGrouping);
        Assert.False(document.History.CanUndo);
        Assert.Empty(_project.AssetManager.GetAllAssetsOf<Marker>());
        Assert.Empty(_project.AssetManager.GetAllAssetsOf<Note>());
        viewport.Close();
    }

    // A plugin's kind of asset a folder's dialogue makes is numbered like TT Lab's: the lowest ID its kind has free
    [AvaloniaFact]
    public async Task TheDialogueMakesAPluginsKindOfAsset()
    {
        AssetCreationEntries.Register(AssetCreationPlace.Normal, "Note", typeof(Note), MakeNote);
        var graphics = _project.GetFolder(_package, "Graphics");
        Assert.Equal("Note", Offered(graphics)[^1]);
        foreach (var name in new[] { "First", "Second" })
        {
            var dialogue = Dialogue(graphics);
            dialogue.SelectedCreationModel = dialogue.CreatableAssets.Single(model => model.DisplayName == "Note");
            dialogue.AssetName = name;
            await dialogue.CreateAssetButton();
        }

        var notes = _project.AssetManager.GetAllAssetsOf<Note>().OrderBy(note => note.ID).ToList();
        Assert.Equal([1u, 2u], notes.Select(note => note.ID));
        Assert.Equal(["First", "Second"], notes.Select(note => note.Alias));
        Assert.All(notes, note => Assert.True(File.Exists(Path.Combine(note.FullPath, $"{note.Name}.json"))));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 250 && !condition(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    // What the dialogue can't show or the scene can't make is refused
    [Fact]
    public void WhatCantBeMadeIsRefused()
    {
        Assert.Throws<ArgumentException>(() => AssetCreationEntries.Register(AssetCreationPlace.Normal, "Asset", typeof(SerializableAsset), _ => AssetCreationStatus.Success));
        Assert.Throws<ArgumentException>(() => AssetCreationEntries.Register(AssetCreationPlace.Normal, "Text", typeof(string), _ => AssetCreationStatus.Success));
        Assert.Throws<ArgumentException>(() => AssetCreationEntries.Register(AssetCreationPlace.Normal, " ", typeof(GameObject), _ => AssetCreationStatus.Success));
        // A chunk's scene only makes its layouts' instances and its own resources
        Assert.Throws<ArgumentException>(() => AssetCreationEntries.Register(AssetCreationPlace.Normal, "Marker", typeof(Marker), _ => AssetCreationStatus.Success, viewportOrder: 1));
        Assert.Throws<ArgumentException>(() => AssetCreationEntries.Register(AssetCreationPlace.ChunkInstances, "Object", typeof(GameObject), _ => AssetCreationStatus.Success, viewportOrder: 1));
        Assert.DoesNotContain(AssetCreationEntries.In(AssetCreationPlace.Normal), entry => entry.DisplayName is "Asset" or "Text" or " " or "Marker");
        Assert.Equal(["Game Object", "Game Model", "Behaviour", "Sound Effect", "Skydome", "Cutscene"], AssetCreationEntries.In(AssetCreationPlace.Normal).Select(entry => entry.DisplayName));
        // Which only the scene makes, with a viewport order and a creator it doesn't await
        Assert.Throws<ArgumentException>(() => AssetCreationEntries.Register(AssetCreationPlace.Chunk, "Note", typeof(Note), _ => AssetCreationStatus.Success));
        Assert.Throws<ArgumentException>(() => AssetCreationEntries.Register(AssetCreationPlace.Chunk, "Note", typeof(Note), _ => Task.FromResult(AssetCreationStatus.Success)));
        Assert.Empty(AssetCreationEntries.In(AssetCreationPlace.Chunk));
    }
}
