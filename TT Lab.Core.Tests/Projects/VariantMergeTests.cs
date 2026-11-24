using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Projects;

// Unpacking turns the variants a disc's later chunks made into the chunks' overrides of the first chunk's assets. A variant's values are worked
// out once every variant's asset is known, with every link to a merged variant pointing at its asset, so the order they're merged in doesn't
// matter: merged by their URIs, the levels' extra life crates came before the levels' own health they link to, and their overrides kept a
// link to it once it was merged away (the PAL disc's build failed in ten levels). Nothing the unpack writes links to an asset it doesn't have
[Collection(ProjectCollection.Name)]
public sealed class VariantMergeTests : IDisposable
{
    private const UInt16 LinkingId = 0x10;
    private const UInt16 LinkedId = 0x20;

    private readonly TestProject _project = new();
    private readonly List<IDisposable> _disposables = [];
    private readonly string _elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, true);
        }

        _project.Dispose();
    }

    private static PS2AnyObject Object(string name, UInt16 id, Single mass, params UInt16[] slots)
    {
        var gameObject = new PS2AnyObject { Name = name, FloatProperties = [mass], IntProperties = [0, 255], ObjectSlots = [..slots] };
        gameObject.SetID(id);
        return gameObject;
    }

    // The beach's objects are the assets, the hub's of another mass their variants, and the hub's object linking to the other links to the
    // hub's version of it. The game's packages unpacked into a folder of their own, its assets folder
    private string Unpack(string linking, string linked, bool linksBack, string destination = "Fresh")
    {
        UInt16[] back = linksBack ? [LinkingId] : [];
        var disc = new FakeDisc(GamePlatform.PS2)
            .Add("Startup\\Crash.ico", SaveIconTlm.ToBytes(TestAssets.MakeSaveIcon()))
            .AddText("Startup\\LevelSelect.txt", "\"beach\"\t\"\"\t\"levels\\earth\\hub\\beach\"\r\n")
            .AddChunk("Levels\\Earth\\Hub\\Beach.rm2", Object(linking, LinkingId, 1, LinkedId), Object(linked, LinkedId, 1, back))
            .AddChunk("Levels\\Earth\\Hub\\Hubd.rm2", Object(linking, LinkingId, 2, LinkedId), Object(linked, LinkedId, 2, back))
            .AddText("Language\\English\\Text.txt", "Hello~World");
        _disposables.Add(disc);
        _project.Manager.UnpackRetail(new RetailUnpack
        {
            Destination = Path.Combine(_elsewhere, destination), Versions = [GamePlatform.PS2],
            DiscFolders = new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = disc.Folder }
        });
        return Path.Combine(_elsewhere, destination, "assets");
    }

    private static JObject ReadJson(string file) => JObject.Parse(File.ReadAllText(file));

    // Every file under the folder by its path in it
    private static SortedDictionary<string, byte[]> Files(string folder)
    {
        return new SortedDictionary<string, byte[]>(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/'), File.ReadAllBytes), StringComparer.Ordinal);
    }

    // The chunk's own values of each asset by the asset's URI, as written
    private static Dictionary<string, JObject> OverridesOf(string assets, string chunk)
    {
        var file = Directory.EnumerateFiles(assets, $"{chunk}.json", SearchOption.AllDirectories).Single();
        return ((JArray)ReadJson(file)[nameof(LevelChunk.Overrides)]!).Cast<JObject>()
            .ToDictionary(entry => (string)entry[nameof(AssetOverride.Asset)]!["_uri"]!, entry => (JObject)entry[nameof(AssetOverride.Values)]!);
    }

    private static string UriOf(string name, UInt16 id) => $"res://{RetailPackages.Ps2}/GameObject/{name}_{id:X}";

    [Theory]
    // The linking object's variant has the URI that sorts first
    [InlineData("CRATE", "HEALTH", false)]
    [InlineData("WUMPA", "HEALTH", false)]
    // Each links to the other, one of them is merged first in any order
    [InlineData("CRATE", "HEALTH", true)]
    public void VariantsLinkingToOtherVariantsHaveNoValuesOfTheLinks(string linking, string linked, bool linksBack)
    {
        var assets = Unpack(linking, linked, linksBack);

        AssertEveryLinkLeadsToAnAsset(assets);
        // The hub's versions differ in their mass alone once their links lead to the merged variants' assets
        var hub = OverridesOf(assets, "hubd");
        Assert.Equal(new[] { UriOf(linked, LinkedId), UriOf(linking, LinkingId) }.Order(StringComparer.Ordinal), hub.Keys.Order(StringComparer.Ordinal));
        foreach (var (asset, values) in hub)
        {
            Assert.True(values.Properties().Select(property => property.Name).SequenceEqual(["AssetData.FloatProperties[0]"]), $"The hub's values of {asset}: {values}");
        }

        Assert.Empty(OverridesOf(assets, "beach"));
        var linkingData = ReadJson(Directory.EnumerateFiles(assets, $"{linking}_{LinkingId:X}.data", SearchOption.AllDirectories).Single());
        Assert.Equal(UriOf(linked, LinkedId), (string)linkingData[nameof(GameObjectData.ObjectSlots)]![0]!["_uri"]!);
        Assert.DoesNotContain(Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories), file => file.Contains("levels_earth_hub_hubd"));
    }

    // Unpacking the same disc twice gives the same files, of variants linking to each other too
    [Fact]
    public void TheMergeOfVariantsLinkingToEachOtherIsTheSameEveryTime()
    {
        var first = Files(Unpack("CRATE", "HEALTH", true, "First"));
        var second = Files(Unpack("CRATE", "HEALTH", true, "Second"));

        Assert.Equal(first.Keys, second.Keys);
        foreach (var (path, bytes) in first)
        {
            Assert.True(bytes.AsSpan().SequenceEqual(second[path]), $"{path} differs");
        }
    }

    // Every link of the asset files, chunks' overrides included, leads to an asset of the files or is no asset (the empty link, TT Lab's
    // built-in ones). The assets are the metadata files' URIs; their references and data are the links, model files' material URIs too
    private static void AssertEveryLinkLeadsToAnAsset(string assets)
    {
        var uris = new HashSet<string>(StringComparer.Ordinal);
        var links = new List<(string File, string Path, string Uri)>();
        foreach (var file in Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories))
        {
            switch (Path.GetExtension(file))
            {
                case ".json":
                {
                    var metadata = ReadJson(file);
                    if (metadata["URI"]?["_uri"] is JValue { Type: JTokenType.String } uri)
                    {
                        uris.Add((string)uri!);
                        metadata.Remove("URI");
                    }

                    links.AddRange(LinksIn(metadata).Select(link => (file, link.Path, link.Uri)));
                    break;
                }
                case ".data":
                    links.AddRange(LinksIn(JToken.Parse(File.ReadAllText(file))).Select(link => (file, link.Path, link.Uri)));
                    break;
                case ".tlm":
                {
                    var header = TT_Lab.AssetData.Graphics.TlModel.TlmFile.ReadJson(file);
                    links.AddRange(JObject.Parse(header.ToJsonString()).Descendants().OfType<JValue>()
                        .Where(value => value.Type == JTokenType.String && ((string)value!).StartsWith("res://", StringComparison.Ordinal))
                        .Select(value => (file, value.Path, (string)value!)));
                    break;
                }
            }
        }

        Assert.NotEmpty(links);
        var dangling = links.Where(link => !uris.Contains(link.Uri) && link.Uri != LabURI.Empty.ToString() && !link.Uri.StartsWith("res://__GLOBAL__/", StringComparison.Ordinal))
            .Select(link => $"{Path.GetRelativePath(assets, link.File)} {link.Path}: {link.Uri}").ToList();
        Assert.True(dangling.Count == 0, $"Links to assets the unpack doesn't have:\n{string.Join("\n", dangling)}");
    }

    private static IEnumerable<(string Path, string Uri)> LinksIn(JToken token)
    {
        var tokens = token is JContainer container ? container.DescendantsAndSelf() : [token];
        return tokens.OfType<JObject>().Where(link => link.Count == 1 && link["_uri"] is JValue { Type: JTokenType.String })
            .Select(link => (link.Path, (string)link["_uri"]!));
    }

    // Values chunks already have of an asset that link to a variant the merge takes away link to the variant's asset, and a value that then
    // is the asset's own is no value of the chunk's: a chunk without values of an asset has no override of it
    [Fact]
    public void ChunksValuesLinkingToMergedVariantsLinkToTheirAssets()
    {
        var hub = new LevelChunk(_project.Project.Ps2Package.URI, "hubb") { AdditionalPath = "levels/earth/hub/hubb" };
        hub.RegenerateUri();
        _project.AssetManager.AddAsset(hub);
        var bird = AddObject("Bird", 0x10, string.Empty);
        var variant = AddObject("Bird", 0x10, "levels_earth_hub_hubb", data => data.TaggedProperties[0] = new(7));
        hub.ItemVersions.Add(variant.URI);
        var spawner = AddObject("Spawner", 0x12, string.Empty, data => data.ObjectSlots.AddRange([bird.URI, LabURI.Empty]));
        var nest = AddObject("Nest", 0x13, string.Empty, data => data.ObjectSlots.Add(bird.URI));
        hub.Overrides.Add(new AssetOverride
        {
            Asset = spawner.URI, Values = { ["AssetData.ObjectSlots[0]"] = Link(variant.URI), ["AssetData.ObjectSlots[1]"] = Link(variant.URI) }
        });
        hub.Overrides.Add(new AssetOverride { Asset = nest.URI, Values = { ["AssetData.ObjectSlots[0]"] = Link(variant.URI) } });

        Assert.Equal(1, new VariantMerger(_project.AssetManager, _project.AssetsPath).Merge());

        Assert.False(_project.AssetManager.DoesAssetExist(variant.URI));
        Assert.Equal([bird.URI, spawner.URI], hub.Overrides.Select(entry => entry.Asset).Order());
        Assert.Equal(["AssetData.TaggedProperties[0]"], hub.GetOverride(bird.URI)!.Values.Keys);
        // The spawner's empty slot is the bird in the hub, its first slot is the asset's
        var (path, value) = Assert.Single(hub.GetOverride(spawner.URI)!.Values);
        Assert.Equal("AssetData.ObjectSlots[1]", path);
        Assert.Equal(bird.URI.ToString(), (string)value["_uri"]!);
        // As written
        var written = ReadJson(Path.Combine(hub.FullPath, $"{hub.Name}.json")).ToString();
        Assert.DoesNotContain(variant.URI.ToString(), written);
        Assert.Contains(spawner.URI.ToString(), written);
        Assert.DoesNotContain(nest.URI.ToString(), written);
    }

    // A chunk's own picture of a texture is linked on the materials the chunk shares, not where a material of its own draws another texture
    // (merging the other version's variants afterwards goes over this one's again)
    [Fact]
    public void AMaterialOfTheChunksOwnKeepsItsTextures()
    {
        var hub = new LevelChunk(_project.Project.Ps2Package.URI, "hubb") { AdditionalPath = "levels/earth/hub/hubb" };
        hub.RegenerateUri();
        _project.AssetManager.AddAsset(hub);
        var shared = AddTexture("Grass", 0x30, string.Empty, 32);
        var own = AddTexture("Grass", 0x30, "levels_earth_hub_hubb", 16);
        var other = AddTexture("Rock", 0x31, string.Empty, 32);
        var materials = Enumerable.Range(0, 3).Select(i => AddMaterial($"Material {i}", 0x40u + (UInt32)i, shared)).ToList();
        var shaders = new JArray(new JObject { ["TextureId"] = Link(other.URI) }, new JObject { ["TextureId"] = Link(other.URI) });
        hub.Overrides.Add(new AssetOverride { Asset = materials[0].URI, Values = { ["AssetData.RenderBucket"] = 3, ["AssetData.Shaders[0].TextureId"] = Link(other.URI) } });
        hub.Overrides.Add(new AssetOverride { Asset = materials[1].URI, Values = { ["AssetData.Shaders"] = shaders } });

        new VariantMerger(_project.AssetManager, _project.AssetsPath).Merge();

        Assert.Equal(["AssetData.RenderBucket", "AssetData.Shaders[0].TextureId"], hub.GetOverride(materials[0].URI)!.Values.Keys);
        Assert.Equal(other.URI.ToString(), (string)hub.GetOverride(materials[0].URI)!.Values["AssetData.Shaders[0].TextureId"]["_uri"]!);
        Assert.Equal(["AssetData.Shaders"], hub.GetOverride(materials[1].URI)!.Values.Keys);
        Assert.Equal(own.URI.ToString(), (string)Assert.Single(hub.GetOverride(materials[2].URI)!.Values).Value["_uri"]!);
    }

    private Texture AddTexture(string name, UInt32 id, string variation, int size)
    {
        var texture = _project.Add(new Texture { Variation = variation }, name, id, _project.Project.Ps2Package);
        texture.SetData(TextureData.CreateSolidColor(texture, size, 0xFF808080));
        texture.Serialize(SerializationFlags.SaveData);
        return texture;
    }

    private Material AddMaterial(string name, UInt32 id, Texture texture)
    {
        var material = _project.Add(new Material(), name, id, _project.Project.Ps2Package);
        var data = new MaterialData(material);
        data.Shaders[0].TextureId = texture.URI;
        material.SetData(data);
        material.Serialize(SerializationFlags.SaveData);
        material.References = [texture.URI];
        return material;
    }

    private static JObject Link(LabURI uri) => new() { ["_uri"] = uri.ToString() };

    private GameObject AddObject(string name, UInt32 id, string variation, Action<GameObjectData>? edit = null)
    {
        var gameObject = new GameObject { Variation = variation };
        _project.Add(gameObject, name, id, _project.Project.Ps2Package);
        var data = new GameObjectData(gameObject) { Name = "|Hub|act_BIRD", BehaviourPack = "SetObject(0x60050000, 0x000000C0);\n" };
        data.TaggedProperties.AddRange([new(1), new(2), new(3)]);
        edit?.Invoke(data);
        gameObject.SetData(data);
        gameObject.Serialize(SerializationFlags.SaveData);
        return gameObject;
    }
}
