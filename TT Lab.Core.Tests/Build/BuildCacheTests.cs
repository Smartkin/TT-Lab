using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Hosting;
using TT_Lab.Mods.Export;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;

namespace TT_Lab.Tests.Build;

[Collection(ProjectCollection.Name)]
public sealed class BuildCacheTests : IDisposable
{
    private const string Key = "chunk:res://Test/levels/hub";

    private readonly TestProject _project = new();
    private readonly string _output;
    private readonly TextFile _dependency;

    public BuildCacheTests()
    {
        _output = Path.Combine(_project.Project.ProjectPath, "build", "archives", "hub.rm2");
        Directory.CreateDirectory(Path.GetDirectoryName(_output)!);
        File.WriteAllText(_output, "built chunk");
        _dependency = CreateTextFile("Strings", "Hello");
    }

    public void Dispose() => _project.Dispose();

    private TextFile CreateTextFile(string name, string text)
    {
        var textFile = new TextFile(_project.Project.GlobalPackagePS2.URI, false, string.Empty, name, text) { GlobalPath = "Text" };
        textFile.RegenerateUri();
        _project.AssetManager.AddAsset(textFile);
        textFile.Serialize(SerializationFlags.SaveData);
        return textFile;
    }

    private BuildCache Load() => BuildCache.Load(_project.Project.ProjectPath, _project.AssetManager);

    private void RecordAndSave(params IAsset[] dependencies)
    {
        var cache = Load();
        cache.Record(Key, dependencies, [_output]);
        cache.Save();
    }

    // A chunk has its animations by the IDs the build gave them, it's built again once one of them gets another
    [Fact]
    public void ChunksWhoseAnimationsGetOtherIdsAreRebuilt()
    {
        var ids = LoadAnimationIds();
        var dance = ids.KeyOf([1, 2, 3]);
        var cache = Load();
        cache.AnimationIds = ids;
        cache.Record(Key, [_dependency], [_output], animations: new Dictionary<string, UInt32> { [dance] = ids.IdOf(dance, 0x8000, "Dance") });
        cache.Save();
        ids.Save();

        var reloaded = Load();
        reloaded.AnimationIds = LoadAnimationIds();
        Assert.True(reloaded.IsUpToDate(Key, [_output]));
        Assert.Equal([dance], reloaded.RecordedAnimations());

        reloaded.AnimationIds.KeepOnly([]);
        Assert.False(reloaded.IsUpToDate(Key, [_output]));
    }

    private AnimationIds LoadAnimationIds() => AnimationIds.Load(_project.Project.ProjectPath, TT_Lab.Project.Project.GamePlatform.PS2, []);

    [Fact]
    public void NothingIsUpToDateBeforeItWasBuilt()
    {
        Assert.False(Load().IsUpToDate(Key, [_output]));
    }

    [Fact]
    public void UnchangedOutputIsReusedByTheNextBuild()
    {
        RecordAndSave(_dependency);

        Assert.True(Load().IsUpToDate(Key, [_output]));
    }

    [Fact]
    public void ChangedDependencyMakesTheOutputStale()
    {
        RecordAndSave(_dependency);

        File.WriteAllText(_dependency.FullDataPath, "Hello, world");

        Assert.False(Load().IsUpToDate(Key, [_output]));
    }

    [Fact]
    public void ChangedDependencyMetadataMakesTheOutputStale()
    {
        RecordAndSave(_dependency);

        _dependency.Alias = "Renamed";

        Assert.False(Load().IsUpToDate(Key, [_output]));
    }

    [Fact]
    public void DeletedDependencyMakesTheOutputStale()
    {
        RecordAndSave(_dependency);

        _project.AssetManager.RemoveAsset(_dependency);

        Assert.False(Load().IsUpToDate(Key, [_output]));
    }

    // Loaded data can have changes that aren't saved yet
    [Fact]
    public void DependencyLoadedWhenTheBuildStartsIsAlwaysStale()
    {
        RecordAndSave(_dependency);

        _dependency.GetData();

        Assert.False(Load().IsUpToDate(Key, [_output]));
    }

    [Fact]
    public void OutputBuiltFromLoadedDataStaysStaleWhileTheDataIsLoaded()
    {
        _dependency.GetData();
        RecordAndSave(_dependency);

        Assert.False(Load().IsUpToDate(Key, [_output]));
    }

    // Loaded data the open editors show without an unsaved change of it has what its files have (a chunk's scene open for Play loads every
    // resource of the chunk): what was built of it is kept, and so is what was built while they showed it. What an open document changes and
    // doesn't save counts as changed again, so does an asset never saved
    [Fact]
    public void LoadedDataEditorsShowWithoutUnsavedChangesCountsAsItsFiles()
    {
        var editors = new ShowingEditors(_dependency.URI);
        var before = EditorHost.Current;
        EditorHost.Current = editors;
        try
        {
            RecordAndSave(_dependency);
            _dependency.GetData();
            Assert.True(Load().IsUpToDate(Key, [_output]));
            RecordAndSave(_dependency);
            Assert.True(Load().IsUpToDate(Key, [_output]));

            editors.Unsaved = true;
            Assert.False(Load().IsUpToDate(Key, [_output]));
            editors.Unsaved = false;
            Assert.True(Load().IsUpToDate(Key, [_output]));

            // Shown as saved by mistake, an asset of no files is never what its files have
            _dependency.IsUnsaved = true;
            Assert.False(Load().IsUpToDate(Key, [_output]));
        }
        finally
        {
            _dependency.IsUnsaved = false;
            EditorHost.Current = before;
        }
    }

    // Editors showing an asset, with an unsaved change of it or not. They're asked about every loaded asset
    private sealed class ShowingEditors(LabURI shown) : IEditorHost
    {
        public bool Unsaved { get; set; }

        public IReadOnlySet<LabURI> ShownAsSaved(IReadOnlySet<LabURI> loaded) => Unsaved ? new HashSet<LabURI>() : new HashSet<LabURI> { shown };

        public Task<bool> CloseEditorsReferencing(IReadOnlySet<LabURI> assets) => Task.FromResult(true);

        public void ForgetDeletedAssets(IReadOnlySet<LabURI> assets)
        {
        }

        public void FollowMovedAssets(IReadOnlyDictionary<LabURI, LabURI> moved)
        {
        }

        public IReadOnlyList<string> UnsavedEditorsReferencing(IReadOnlySet<LabURI> assets) => [];

        public bool? TryEdit(LabURI asset, string nodePath, Func<object?, object?> change) => null;

        public bool TryAddDependency(LabURI package, LabURI dependency) => false;

        public bool IsShown(LabURI asset) => asset == shown;

        public Task ShowChangedAssets(IReadOnlyCollection<IAsset> assets) => Task.CompletedTask;

        public IReadOnlySet<string> LinksKeptByHistory(IReadOnlySet<string> links) => new HashSet<string>();
    }

    [Fact]
    public void ChangedOrMissingOutputIsRebuilt()
    {
        RecordAndSave(_dependency);

        File.WriteAllText(_output, "tampered chunk");
        Assert.False(Load().IsUpToDate(Key, [_output]));

        RecordAndSave(_dependency);
        File.Delete(_output);
        Assert.False(Load().IsUpToDate(Key, [_output]));
    }

    [Fact]
    public void DifferentOutputsAreRebuilt()
    {
        RecordAndSave(_dependency);

        var otherOutput = Path.Combine(Path.GetDirectoryName(_output)!, "hub.sm2");
        File.WriteAllText(otherOutput, "scenery");

        Assert.False(Load().IsUpToDate(Key, [_output, otherOutput]));
    }

    // Internal assets are recreated from their owner's data so changing the owner changes them
    [Fact]
    public void InternalDependenciesFollowTheirOwner()
    {
        var owner = CreateTextFile("Owner", "Model");
        var internalAsset = new OGI { IsInternal = true, InternalOwner = owner };
        _project.Add(internalAsset, "Internal");
        RecordAndSave(internalAsset);

        Assert.True(Load().IsUpToDate(Key, [_output]));

        File.WriteAllText(owner.FullDataPath, "Changed model");
        Assert.False(Load().IsUpToDate(Key, [_output]));
    }

    // A graphics asset of the project's own is built with the ID of its data as the project's mod has it, its links named after the mod
    // (ModNames): what was built of it is built again once the mod names them otherwise, what was built of the game's isn't
    [Fact]
    public void OutputOfTheProjectsGraphicsIsRebuiltOnceItsModNamesThemOtherwise()
    {
        var own = _project.Project.BasePackage;
        var texture = _project.Add(new Texture(), "Ground", 0, own);
        texture.SetData(TextureData.CreateSolidColor(texture, 16, 0xFF507030u));
        texture.Serialize(SerializationFlags.SaveData);
        var material = AddMaterial("Ground", texture.URI, own);
        var games = AddMaterial("lambert2", LabURI.Empty, _project.Project.GlobalPackagePS2);
        const string game = "chunk:res://Global PS2/levels/beach";
        var unnamed = ((IAsset)material).GetDataHash();
        var cache = Load();
        cache.Record(Key, [material], [_output]);
        cache.Record(game, [games], [_output]);
        cache.Save();

        new ModInfo { Id = "smartkin.ground", Name = "Ground" }.Write(_project.Project.ProjectPath);

        Assert.False(Load().IsUpToDate(Key, [_output]));
        Assert.True(Load().IsUpToDate(game, [_output]));
        Assert.NotEqual(unnamed, ((IAsset)material).GetDataHash());
        // Its file as the mod has it, which links the picture by the mod's URI of it
        Assert.Equal(SerializableAsset.HashOf(File.ReadAllText(material.FullDataPath).Replace("\"res://Test/", "\"res://smartkin.ground/")), ((IAsset)material).GetDataHash());

        RecordAndSave(material);
        Assert.True(Load().IsUpToDate(Key, [_output]));
        new ModInfo { Id = "smartkin.mud", Name = "Ground" }.Write(_project.Project.ProjectPath);
        Assert.False(Load().IsUpToDate(Key, [_output]));
    }

    private Material AddMaterial(string name, LabURI texture, Package package)
    {
        var material = _project.Add(new Material(), name, 0, package);
        material.SetData(new MaterialData(material) { Name = name, RenderBucket = 2, Shaders = [new LabShader { ShaderType = TwinShader.Type.StandardUnlit, TextureId = texture }] });
        material.Serialize(SerializationFlags.SaveData);
        return material;
    }

    [Fact]
    public void CorruptedManifestStartsFromScratch()
    {
        RecordAndSave(_dependency);
        var manifest = Path.Combine(_project.Project.ProjectPath, "build", "cache", "manifest.ttcache");
        File.WriteAllText(manifest, "{ not json");

        var cache = Load();

        Assert.False(cache.IsUpToDate(Key, [_output]));
        cache.Record(Key, [_dependency], [_output]);
        cache.Save();
        Assert.True(Load().IsUpToDate(Key, [_output]));
    }
}
