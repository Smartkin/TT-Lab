using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// The links of the game's assets are what the project's overrides make of them: the metadata's and the data's values they set or add link,
// what they set over doesn't, an override's model file is read in place of the game's. Overrides made, changed and taken away are followed,
// here and while the project was closed
[Collection(ProjectCollection.Name)]
public sealed class LinkIndexOverrideTests : IDisposable
{
    private static readonly LinkIndexOptions Fast = new()
    {
        Debounce = TimeSpan.FromMilliseconds(20),
        MostDelay = TimeSpan.FromMilliseconds(200),
        PersistDelay = TimeSpan.FromMilliseconds(200),
    };

    private readonly TestProject _project = new(legacy: false);
    private LinkIndex? _index;
    private UInt32 _nextId = 0x100;

    public void Dispose()
    {
        _index?.Stop();
        _project.Manager.StopTreeWatcher();
        _project.Dispose();
    }

    private Package Ps2 => _project.Project.Ps2Package;

    private OverrideStore Store => _project.Project.Overrides;

    private async Task<LinkIndex> ReadyIndex()
    {
        _index?.Stop();
        _index = LinkIndex.Start(_project.Manager, _project.Project, Fast);
        await _index.Ready.WaitAsync(TimeSpan.FromSeconds(30));
        return _index;
    }

    // The game's packages are written as unpacking writes them
    private T AddRetail<T>(T asset, string name) where T : SerializableAsset
    {
        _project.Add(asset, name, _nextId++, Ps2);
        using (RetailWrites.AllowAll())
        {
            asset.Serialize();
        }

        return asset;
    }

    // The packages and what was added without being written, Project.Serialize would read every asset's data, which these have none of
    private void WriteRetail(params SerializableAsset[] assets)
    {
        using (RetailWrites.AllowAll())
        {
            foreach (var package in _project.AssetManager.GetAllAssetsOf<Package>())
            {
                package.Serialize();
            }

            foreach (var asset in assets)
            {
                asset.Serialize();
            }
        }
    }

    private static string Link(LabURI uri) => $$"""{"_uri":"{{uri}}"}""";

    private static byte[] ModelFile(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write("TLM\0"u8.ToArray());
            writer.Write(2);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        return stream.ToArray();
    }

    private string OverridePath(LabURI asset) => OverrideStore.PathOf(Store.Layers.Single(layer => layer.IsWritable), asset);

    private string WriteOverride(IAsset asset, OverrideDelta delta, OverrideReplacement? data = null)
    {
        var path = OverridePath(asset.URI);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        new OverrideFile { Asset = asset.URI, Type = TypeKeys.KeyOf(asset.GetType()), Delta = delta, Data = data }.Write(path);
        return path;
    }

    private static OverrideDelta SetData(string property, LabURI link)
    {
        var delta = new OverrideDelta();
        delta.Set[$"{AssetOverrides.DataProperty}.{property}"] = JObject.Parse(Link(link));
        return delta;
    }

    private T Get<T>(IAsset asset) where T : IAsset => (T)_project.AssetManager.GetAsset(asset.URI);

    private async Task<List<string>> HoldersOf(IAsset target) =>
        (await _index!.HoldersOf([target.URI]).WaitAsync(TimeSpan.FromSeconds(30))).Select(link => link.Holder).ToList();

    private async Task<List<LinkUsage>> UsagesOf(IAsset target) => (await _index!.UsagesOf([target.URI]).WaitAsync(TimeSpan.FromSeconds(30))).ToList();

    private static async Task<T> Eventually<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var value = await read();
        for (var waited = 0; waited < 15000 && !done(value); waited += 50)
        {
            await Task.Delay(50);
            value = await read();
        }

        Assert.True(done(value));
        return value;
    }

    // A game's asset links to what its override sets or adds, also where its own file doesn't (its data's values and its chunk's resources
    // added), and not to what the override set over. An override's model file is the asset's
    [Fact]
    public async Task AGamesAssetLinksToWhatItsOverridesMakeOfIt()
    {
        var oldModel = AddRetail(new OGI(), "Old");
        var newModel = AddRetail(new OGI(), "New");
        var kept = AddRetail(new Texture(), "Kept");
        var crate = AddRetail(new GameObject(), "Crate");
        File.WriteAllText(crate.FullDataPath, $$"""{"Model":{{Link(oldModel.URI)}},"Picture":{{Link(kept.URI)}}}""");
        var first = AddRetail(new ObjectInstance { Chunk = "levels/test", AdditionalPath = "levels/test", LayoutID = 0 }, "First");
        var added = AddRetail(new ObjectInstance { Chunk = "levels/test", AdditionalPath = "levels/test", LayoutID = 0 }, "Added");
        var chunk = _project.Add(new LevelChunk { AdditionalPath = "levels/test" }, "test", package: Ps2);
        chunk.ChunkResources.Add(first.URI);
        var materialA = AddRetail(new Material(), "Material A");
        var materialB = AddRetail(new Material(), "Material B");
        var hat = AddRetail(new OGI(), "Hat");
        File.WriteAllBytes(hat.FullDataPath, ModelFile($$"""{"materials":[{"uri":"{{materialA.URI}}"}]}"""));
        WriteRetail(chunk);

        WriteOverride(crate, SetData("Model", newModel.URI));
        var resources = new OverrideDelta();
        resources.Lists[nameof(LevelChunk.ChunkResources)] = new ListDelta { Add = { JObject.Parse(Link(added.URI)) } };
        WriteOverride(chunk, resources);
        var hatOverride = OverridePath(hat.URI);
        var replacement = Path.Combine(Path.GetDirectoryName(hatOverride)!, hat.Data);
        Directory.CreateDirectory(Path.GetDirectoryName(replacement)!);
        File.WriteAllBytes(replacement, ModelFile($$"""{"materials":[{"uri":"{{materialB.URI}}"}]}"""));
        WriteOverride(hat, new OverrideDelta(), new OverrideReplacement(hat.Data, FileListing.Sha256OfFile(hat.FullDataPath)));
        _project.Reopen();
        await ReadyIndex();

        Assert.Equal([crate.URI.ToString()], await HoldersOf(newModel));
        Assert.Empty(await HoldersOf(oldModel));
        Assert.Equal([crate.URI.ToString()], await HoldersOf(kept));
        var usage = Assert.Single(await UsagesOf(newModel));
        Assert.Equal((LinkExtractors.Data, "Model", (Twinsanity.AgentLab.Syntax.TextSpan?)null), (usage.Location.Kind, usage.Location.Path, usage.Location.Span));
        Assert.Equal(LinkHolder.NormalizePath(Path.GetRelativePath(_project.Project.ProjectPath, Get<GameObject>(crate).FullDataPath)), usage.Location.File);

        Assert.Equal([chunk.URI.ToString()], await HoldersOf(added));
        Assert.Equal([chunk.URI.ToString()], await HoldersOf(first));

        Assert.Equal([hat.URI.ToString()], await HoldersOf(materialB));
        Assert.Empty(await HoldersOf(materialA));
        var model = Assert.Single(await UsagesOf(materialB));
        Assert.Equal(LinkHolder.NormalizePath(Path.GetRelativePath(_project.Project.ProjectPath, replacement)), model.Location.File);
    }

    // The store tells the index of the override files it reads again: an override made, changed and taken away while the index runs
    [Fact]
    public async Task OverridesMadeChangedAndTakenAwayAreFollowed()
    {
        var oldModel = AddRetail(new OGI(), "Old");
        var newModel = AddRetail(new OGI(), "New");
        var other = AddRetail(new OGI(), "Other");
        var crate = AddRetail(new GameObject(), "Crate");
        File.WriteAllText(crate.FullDataPath, $$"""{"Model":{{Link(oldModel.URI)}}}""");
        WriteRetail();
        await ReadyIndex();
        Assert.Equal([crate.URI.ToString()], await HoldersOf(oldModel));

        var path = WriteOverride(crate, SetData("Model", newModel.URI));
        Store.Refresh([path]);
        await Eventually(() => HoldersOf(newModel), holders => holders.Count == 1);
        Assert.Empty(await HoldersOf(oldModel));

        WriteOverride(crate, SetData("Model", other.URI));
        Store.Refresh([path]);
        await Eventually(() => HoldersOf(other), holders => holders.Count == 1);
        Assert.Empty(await HoldersOf(newModel));

        File.Delete(path);
        Store.Refresh([path]);
        await Eventually(() => HoldersOf(oldModel), holders => holders.Count == 1);
        Assert.Empty(await HoldersOf(other));
    }

    // The index kept in the build cache reads a game's asset again whose override was made while the project was closed, only that one
    [Fact]
    public async Task AnOverrideMadeWhileTheProjectWasClosedIsRead()
    {
        var oldModel = AddRetail(new OGI(), "Old");
        var newModel = AddRetail(new OGI(), "New");
        var crate = AddRetail(new GameObject(), "Crate");
        File.WriteAllText(crate.FullDataPath, $$"""{"Model":{{Link(oldModel.URI)}}}""");
        var barrel = AddRetail(new GameObject(), "Barrel");
        File.WriteAllText(barrel.FullDataPath, $$"""{"Model":{{Link(oldModel.URI)}}}""");
        WriteRetail();
        var index = await ReadyIndex();
        await index.SaveAsync();
        index.Stop();

        WriteOverride(crate, SetData("Model", newModel.URI));
        _project.Reopen();
        index = await ReadyIndex();

        Assert.Equal(1, index.Extracted);
        Assert.Equal([crate.URI.ToString()], await HoldersOf(newModel));
        Assert.Equal([barrel.URI.ToString()], await HoldersOf(oldModel));
    }

    // An override pulled while the project was closed into a folder of its place named in another case (Startup and startup: the store's scan
    // finds it there) is read again too
    [Fact]
    public async Task AnOverrideInAFolderNamedInAnotherCaseIsRead()
    {
        var oldModel = AddRetail(new OGI(), "Old");
        var newModel = AddRetail(new OGI(), "New");
        var crate = AddRetail(new GameObject(), "Crate");
        File.WriteAllText(crate.FullDataPath, $$"""{"Model":{{Link(oldModel.URI)}}}""");
        WriteRetail();
        var index = await ReadyIndex();
        await index.SaveAsync();
        index.Stop();

        var path = OverridePath(crate.URI);
        var folder = Path.GetDirectoryName(path)!;
        var otherCase = Path.Combine(Path.GetDirectoryName(folder)!, Path.GetFileName(folder).ToLowerInvariant());
        Assert.NotEqual(folder, otherCase);
        Directory.CreateDirectory(otherCase);
        new OverrideFile { Asset = crate.URI, Type = TypeKeys.KeyOf(typeof(GameObject)), Delta = SetData("Model", newModel.URI) }.Write(Path.Combine(otherCase, Path.GetFileName(path)));
        _project.Reopen();
        await ReadyIndex();

        Assert.Equal([crate.URI.ToString()], await HoldersOf(newModel));
        Assert.Empty(await HoldersOf(oldModel));
    }

    // A game's asset's holder has the project's override where the store found it, in a folder named in another case too, and without one
    // the place its URI gives, the file system not asked about the folders on the way there (on Linux a folder of the place named in another
    // case would answer): most of the game's assets have no override, and DirectoryCase looks for a folder that isn't there again every time
    [Fact]
    public void AHoldersOverrideIsTheStoresElseItsPlaceByItsUri()
    {
        var newModel = AddRetail(new OGI(), "New");
        var crate = AddRetail(new GameObject(), "Crate");
        var barrel = AddRetail(new GameObject(), "Barrel");
        WriteRetail();
        var path = OverridePath(crate.URI);
        var folder = Path.GetDirectoryName(path)!;
        var otherCase = Path.Combine(Path.GetDirectoryName(folder)!, Path.GetFileName(folder).ToLowerInvariant());
        Assert.NotEqual(folder, otherCase);
        Directory.CreateDirectory(otherCase);
        var moved = Path.Combine(otherCase, Path.GetFileName(path));
        new OverrideFile { Asset = crate.URI, Type = TypeKeys.KeyOf(typeof(GameObject)), Delta = SetData("Model", newModel.URI) }.Write(moved);
        _project.Reopen();

        var projectPath = _project.Project.ProjectPath;
        Assert.Equal(Path.GetFullPath(moved), Path.GetFullPath(LinkHolder.Of(Get<GameObject>(crate), projectPath, Store).OverrideFile!));
        Assert.Equal(OverridePath(barrel.URI), LinkHolder.Of(Get<GameObject>(barrel), projectPath, Store).OverrideFile);
    }
}
