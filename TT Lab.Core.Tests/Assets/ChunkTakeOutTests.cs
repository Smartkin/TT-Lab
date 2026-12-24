using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// What's added to the game's chunks while their packages are read-only is the project's (an addition, IAsset.Extends), filed under the
// chunk's path in the project's package and listed by the chunk's override; what's deleted of them is taken out of the chunk, the links to it
// fixed the way deleting fixes them, as overrides of the assets that hold them, and can be put back
[Collection(ProjectCollection.Name)]
public sealed class ChunkTakeOutTests : IDisposable
{
    private const string Beach = "levels/earth/hub/beach";

    private readonly TestProject _project = new(legacy: false);

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private OverrideStore Store => Project.Overrides;

    private string OverridePath(IAsset asset) => OverrideStore.PathOf(Store.Layers.Single(layer => layer.IsWritable), asset);

    private T AddInstance<T>(string name, UInt32 id, Func<IAsset, AbstractAssetData> data, string chunk = Beach, int layout = 0, Package? package = null)
        where T : SerializableInstance, new()
    {
        var instance = _project.Add(new T { Chunk = chunk, AdditionalPath = chunk, LayoutID = layout }, name, id, package ?? Project.Ps2Package);
        instance.SetData(data(instance));
        return instance;
    }

    private ObjectInstance AddCrab(string name, UInt32 id, params IAsset[] linked)
    {
        return AddInstance<ObjectInstance>(name, id, asset => new ObjectInstanceData(asset) { Instances = [..linked.Select(other => other.URI)] });
    }

    private LevelChunk AddChunk(string path, string name, Package package, params IAsset[] resources)
    {
        var chunk = _project.Add(new LevelChunk { AdditionalPath = path, ChunkResources = [..resources.Select(resource => resource.URI)] }, name, 0, package);
        return chunk;
    }

    // The game's files written the way unpacking writes them (and the empty folders made after), and the project's folders read like
    // opening it reads them
    private void WriteRetail(params string[] folders)
    {
        _project.WriteRetail();
        foreach (var folder in folders)
        {
            Directory.CreateDirectory(Path.Combine(_project.AssetsPath, folder));
        }

        _project.Manager.BuildProjectTree(follows: false);
    }

    private Dictionary<string, string> RetailFiles()
    {
        return RetailPackages.Names.Select(name => Path.Combine(_project.AssetsPath, name)).Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            .ToDictionary(Path.GetFullPath, FileListing.Sha256OfFile);
    }

    private ObjectInstance MakeIn(LevelChunk chunk, string name)
    {
        return (ObjectInstance)AssetFactory.CreateAsset(typeof(ObjectInstance), chunk.GetChunkFolder(), name, string.Empty,
            TwinIdGeneratorServiceProvider.GetGeneratorForChunk(typeof(ObjectInstance), chunk, Enums.Layouts.LAYER_1), asset =>
            {
                var instance = (ObjectInstance)asset;
                instance.Chunk = chunk.AdditionalPath!;
                instance.AdditionalPath = chunk.AdditionalPath;
                instance.RegenerateLinks();
                asset.SetData(new ObjectInstanceData(asset));
                return AssetCreationStatus.Success;
            }, Enums.Layouts.LAYER_1)!;
    }

    // Made in a game's chunk, an instance is the project's, under the game's package's name and the chunk's path in the project's package,
    // numbered with the chunk's instances; the chunk's override lists it and the game's files stay as they are
    [Fact]
    public void AnInstanceMadeInAGamesChunkIsTheProjectsAddition()
    {
        var first = AddCrab("Crab 0", 0);
        var second = AddCrab("Crab 1", 1);
        var beach = AddChunk(Beach, "beach", Project.Ps2Package, first, second);
        WriteRetail();
        var retail = RetailFiles();

        var added = MakeIn(beach, "Crab 2");
        Assert.Equal(Project.BasePackage.URI, added.Package);
        Assert.Equal(Project.Ps2Package.URI, added.Extends);
        Assert.Equal($"res://Test/PS2/{Beach}/ObjectInstance/Layout_0/Crab 2", added.URI.ToString());
        Assert.Equal(2U, added.ID);
        Assert.True(added.IsUnsaved);
        Assert.Same(beach, LevelChunk.Owning(added));
        // Chunks list their resources, no folder does
        Assert.DoesNotContain(_project.AssetManager.GetAllAssetsOf<Folder>(), folder => folder.Children.Contains(added.URI));

        beach.ChunkResources.Add(added.URI);
        beach.Save();

        Assert.Equal(retail, RetailFiles());
        Assert.False(Directory.Exists(Path.Combine(_project.AssetsPath, "Test", "PS2", Beach, "ObjectInstance")));
        var chunkOverride = OverrideFile.Read(OverridePath(beach));
        Assert.Equal([added.URI], chunkOverride.Delta.Lists[nameof(LevelChunk.ChunkResources)].Add.Select(element => new LabURI((string)element["_uri"]!)));
        Assert.Equal([added.URI], chunkOverride.Added.Select(element => element.Uri));

        var opened = _project.Reopen();
        var reopened = opened.AssetManager.GetAsset<ObjectInstance>(added.URI);
        Assert.Equal(Project.Ps2Package.URI, reopened.Extends);
        Assert.Equal([first.URI, second.URI, added.URI], opened.AssetManager.GetAsset<LevelChunk>(beach.URI).ChunkResources);
        Assert.Equal(TT_Lab.Project.Project.GamePlatform.PS2, opened.VersionOf(reopened));
    }

    // What's made anywhere else in a read-only package is refused, saying where it goes instead
    [Fact]
    public void NothingIsMadeInTheGamesOtherFolders()
    {
        WriteRetail(Path.Combine(RetailPackages.GlobalPs2, "GameObject"));
        var objects = _project.GetFolder(Project.GlobalPackagePS2, "GameObject");

        Assert.Contains("make it in one of your packages", AssetPlacement.WhyNotIn(objects));
        var refused = Assert.Throws<ReadOnlyPackageException>(() => AssetFactory.CreateAsset(typeof(GameObject), objects, "Crab", string.Empty,
            TwinIdGeneratorServiceProvider.GetGenerator<GameObject>(), AssetDataFactory.CreateGameObjectData));
        Assert.Contains("make it in one of your packages", refused.Message);
        Assert.DoesNotContain(_project.AssetManager.GetAllAssetsOf<GameObject>(), asset => asset.Name == "Crab");

        // In legacy mode the game's packages take what's made in them
        Project.LegacyMode = true;
        Assert.Null(AssetPlacement.WhyNotIn(objects));
        Assert.Equal(Project.GlobalPackagePS2.URI, AssetFactory.CreateAsset(typeof(GameObject), objects, "Crab", string.Empty,
            TwinIdGeneratorServiceProvider.GetGenerator<GameObject>(), AssetDataFactory.CreateGameObjectData)!.Package);
    }

    // An addition named like one of the game's assets of its place would take the files of the project's override of it
    [Fact]
    public void AnAdditionCantTakeTheNameOfTheGamesAssetThere()
    {
        var crab = AddCrab("Crab", 0);
        var beach = AddChunk(Beach, "beach", Project.Ps2Package, crab);
        WriteRetail();

        Assert.Throws<ProjectException>(() => MakeIn(beach, "Crab"));
        Assert.DoesNotContain(_project.AssetManager.GetAllAssetsOf<ObjectInstance>(), instance => instance.Package == Project.BasePackage.URI);
    }

    // Deleting a game's instance takes it out of its chunk: the chunk's override and the overrides of the trigger and the instance linking
    // to it don't have it, the game's files stay as they are, and its ID stays taken
    [Fact]
    public async Task DeletingAGamesInstanceTakesItOutOfItsChunk()
    {
        var crab = AddCrab("Crab 0", 0);
        var other = AddCrab("Crab 1", 1, crab);
        var box = AddInstance<Trigger>("Box", 0, asset => new TriggerData(asset) { Instances = [crab.URI, other.URI] });
        var beach = AddChunk(Beach, "beach", Project.Ps2Package, crab, other, box);
        WriteRetail();
        var retail = RetailFiles();

        Assert.True(ChunkTakeOut.TakesOut(crab));
        Assert.True(await AssetDeletion.DeleteAsync(crab));

        Assert.Equal(retail, RetailFiles());
        Assert.True(_project.AssetManager.DoesAssetExist(crab.URI));
        Assert.True(ChunkTakeOut.IsTakenOut(crab));
        Assert.Equal([crab], ChunkTakeOut.TakenOutOf(beach));
        Assert.Equal([other.URI, box.URI], beach.ChunkResources);
        var chunkOverride = OverrideFile.Read(OverridePath(beach));
        Assert.Equal([crab.URI.ToString()], chunkOverride.Delta.Lists[nameof(LevelChunk.ChunkResources)].Remove);
        Assert.Equal([crab.URI.ToString()], chunkOverride.Resources[box.URI.ToString()].Delta.Lists[$"{AssetOverrides.DataProperty}.{nameof(TriggerData.Instances)}"].Remove);
        Assert.Equal([crab.URI.ToString()], chunkOverride.Resources[other.URI.ToString()].Delta.Lists[$"{AssetOverrides.DataProperty}.{nameof(ObjectInstanceData.Instances)}"].Remove);
        // Taken out, it keeps its ID
        Assert.Equal(2U, TwinIdGeneratorServiceProvider.GetGeneratorForChunk<ObjectInstance>(beach, Enums.Layouts.LAYER_1).GenerateTwinId());

        var opened = _project.Reopen();
        // In the order the chunk's file keeps them
        Assert.Equal([box.URI, other.URI], opened.AssetManager.GetAsset<LevelChunk>(beach.URI).ChunkResources);
        Assert.Equal([other.URI], ((IAsset)opened.AssetManager.GetAsset<Trigger>(box.URI)).GetData<TriggerData>().Instances);
        Assert.Empty(((IAsset)opened.AssetManager.GetAsset<ObjectInstance>(other.URI)).GetData<ObjectInstanceData>().Instances);
        Assert.True(ChunkTakeOut.IsTakenOut(opened.AssetManager.GetAsset(crab.URI)));
    }

    // The game finds the default chunk's surfaces by their IDs, without gaps
    [Fact]
    public async Task TheDefaultChunksSurfacesStay()
    {
        var surface = AddInstance<CollisionSurface>("Wood", 0, asset => new CollisionSurfaceData(asset), "startup", ChunkLayouts.CollisionSurfaces, Project.GlobalPackagePS2);
        var defaultChunk = AddChunk("startup", "default", Project.GlobalPackagePS2, surface);
        WriteRetail();
        var retail = RetailFiles();

        Assert.Contains("default chunk's collision surfaces", ChunkTakeOut.WhyNotTakenOut(surface));
        Assert.False(await AssetDeletion.DeleteAsync(surface));
        Assert.Equal([surface.URI], defaultChunk.ChunkResources);
        Assert.Equal(retail, RetailFiles());
    }

    // Put back, a game's instance goes where the game's chunk has it and the chunk's override has nothing left of it
    [Fact]
    public async Task ATakenOutInstanceIsPutBackWhereTheGameHasIt()
    {
        var first = AddCrab("Crab 0", 0);
        var second = AddCrab("Crab 1", 1);
        var third = AddCrab("Crab 2", 2);
        var beach = AddChunk(Beach, "beach", Project.Ps2Package, first, second, third);
        WriteRetail();
        Assert.True(await ChunkTakeOut.TakeOutAsync([second]));
        var added = MakeIn(beach, "Crab 3");
        beach.ChunkResources.Add(added.URI);
        beach.Save();

        Assert.True(await ChunkTakeOut.PutBackAsync(second));

        Assert.Equal([first.URI, second.URI, third.URI, added.URI], beach.ChunkResources);
        Assert.False(ChunkTakeOut.IsTakenOut(second));
        var chunkOverride = OverrideFile.Read(OverridePath(beach)).Delta.Lists[nameof(LevelChunk.ChunkResources)];
        Assert.Empty(chunkOverride.Remove);
        Assert.Single(chunkOverride.Add);
        Assert.False(await ChunkTakeOut.PutBackAsync(second));

        // An addition taken out goes back at the end
        beach.ChunkResources.Remove(added.URI);
        beach.Save();
        Assert.True(ChunkTakeOut.IsTakenOut(added));
        Assert.True(await ChunkTakeOut.PutBackAsync(added));
        Assert.Equal([first.URI, second.URI, third.URI, added.URI], beach.ChunkResources);
    }

    // The game's last instance put back after the project added others goes ahead of them, after the game's one before it: the chunk's
    // override stays the game's list with additions appended, not the whole list
    [Fact]
    public async Task TheGamesLastInstanceIsPutBackAheadOfWhatWasAdded()
    {
        var first = AddCrab("Crab 0", 0);
        var second = AddCrab("Crab 1", 1);
        var beach = AddChunk(Beach, "beach", Project.Ps2Package, first, second);
        WriteRetail();
        Assert.True(await ChunkTakeOut.TakeOutAsync([second]));
        var added = MakeIn(beach, "Crab 2");
        beach.ChunkResources.Add(added.URI);
        beach.Save();

        Assert.True(await ChunkTakeOut.PutBackAsync(second));

        Assert.Equal([first.URI, second.URI, added.URI], beach.ChunkResources);
        var resources = OverrideFile.Read(OverridePath(beach)).Delta;
        Assert.DoesNotContain(nameof(LevelChunk.ChunkResources), resources.Set.Keys);
        var list = resources.Lists[nameof(LevelChunk.ChunkResources)];
        Assert.Empty(list.Remove);
        Assert.Equal([added.URI], list.Add.Select(element => new LabURI((string)element["_uri"]!)));

        // With none of the game's left before it either it goes first
        Assert.True(await ChunkTakeOut.TakeOutAsync([first, second]));
        Assert.True(await ChunkTakeOut.PutBackAsync(second));
        Assert.Equal([second.URI, added.URI], beach.ChunkResources);
    }

    // A placeholder a game's holder links to in place of what's deleted is the project's, under the game's package's name
    [Fact]
    public async Task AGamesHolderGetsTheProjectsPlaceholder()
    {
        var mine = new Package("Mine");
        mine.RegenerateLinks();
        mine.AddDependency(Project.Ps2Package.URI);
        _project.AssetManager.AddAsset(mine);
        Project.BasePackage.AddDependency(mine.URI);
        var crabObject = _project.Add(new GameObject(), "CRAB", 0x10, mine);
        crabObject.SetData(new GameObjectData(crabObject) { Name = "CRAB" });
        var crab = AddCrab("Crab 0", 0);
        AddChunk(Beach, "beach", Project.Ps2Package, crab);
        WriteRetail();
        var retail = RetailFiles();
        ((IAsset)crab).GetData<ObjectInstanceData>().ObjectId = crabObject.URI;
        crab.Save();

        Assert.True(await AssetDeletion.DeleteAsync(crabObject));

        Assert.Equal(retail, RetailFiles());
        var placeholder = ((IAsset)crab).GetData<ObjectInstanceData>().ObjectId;
        Assert.Equal($"res://Test/PS2/GameObject/{PlaceholderAssets.PlaceholderName}", placeholder.ToString());
        var made = _project.AssetManager.GetAsset<GameObject>(placeholder);
        Assert.Equal(Project.Ps2Package.URI, made.Extends);
        Assert.Equal(placeholder, new LabURI((string)OverrideFile.Read(OverridePath(crab)).Resources[crab.URI.ToString()].Delta.Set[$"{AssetOverrides.DataProperty}.{nameof(ObjectInstanceData.ObjectId)}"]!["_uri"]!));
    }
}
