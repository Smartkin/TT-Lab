using System.IO.Compression;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Pc.Packaging;
using TT_Lab.Tests.Support;

namespace TT_Lab.Pc.Tests;

// A whole package: its file, its index and that the same project makes the same one
[Collection(ProjectCollection.Name)]
public sealed class PackageTests : IDisposable
{
    private readonly PackagedProject _project = new("beach");
    private readonly GameObject _crab;
    private readonly BehaviourGraph _graph;
    private readonly Texture _texture;

    public PackageTests()
    {
        _texture = _project.AddTexture("Shell", 0x1234, 0xFFFF0000);
        var model = _project.AddOgi("Crab Model", 0x5, _project.AddMaterial("Shell", 0x4321, _texture.URI).URI);
        _graph = _project.AddGraph("COM_CRAB", 0x11);
        _crab = _project.AddObject("CRAB", 0x10, data =>
        {
            data.BehaviourSlots.Add(_graph.URI);
            data.BehaviourPack = "ClearTrail();";
            data.ModelSlots.Add(new ModelSlot { Ogi = model.URI });
        });
        _project.Place(_project.Levels["beach"], _crab);
    }

    public void Dispose() => _project.Dispose();

    [Fact]
    public void TheSameProjectMakesTheSamePackage()
    {
        var first = _project.Saved();
        var second = _project.Make();
        Assert.Equal(first.IndexContent, second.IndexContent);
        Assert.Equal(File.ReadAllBytes(_project.Written(first)), File.ReadAllBytes(_project.Written(second)));
        Assert.Equal(first.Levels.OrderBy(level => level.Key).Select(level => level.Value.Hash), second.Levels.OrderBy(level => level.Key).Select(level => level.Value.Hash));
    }

    [Fact]
    public void ThePackagesFileHasEveryEntry()
    {
        var package = _project.Saved(tables: new JObject { ["Fog"] = new JArray(), ["Languages"] = new JArray("English") });
        using var zip = ZipFile.OpenRead(_project.Written(package));
        Assert.Equal(package.Entries.Keys.Order(StringComparer.Ordinal), zip.Entries.Select(entry => entry.FullName));
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            Assert.Equal(package.Bytes(entry.FullName), bytes.ToArray());
            // Pictures and sounds can be read in place
            Assert.Equal(entry.FullName.EndsWith(".png") || entry.FullName.EndsWith(".wav"), entry.CompressedLength == entry.Length && entry.Length > 100);
        }

        Assert.Equal(["English"], package.Json(PcFormat.TablesEntry)["Languages"]!.Texts());
    }

    [Fact]
    public void TheIndexTellsEveryEntry()
    {
        var package = _project.Saved();
        var index = package.Json(PcFormat.IndexEntry);
        Assert.Equal((PcFormat.Number, "ps2-pal-1.01"), ((int)index["Format"]!, (string)index["Release"]!));
        var entries = (JObject)index["Entries"]!;
        Assert.Equal(package.Entries.Keys.Except([PcFormat.IndexEntry]).Order(StringComparer.Ordinal), entries.Properties().Select(entry => entry.Name));
        foreach (var entry in entries.Properties())
        {
            var content = ContentStore.ContentOf(package.Bytes(entry.Name));
            Assert.Equal((content.Hash, content.Size), ((string)entry.Value["Hash"]!, (long)entry.Value["Size"]!));
        }

        var crab = entries["GameObject/CRAB.json"]!;
        Assert.Equal("GameObject", (string?)crab["Kind"]);
        Assert.Equal([16u], crab["IDs"]!.Values<uint>());
        Assert.Equal([_crab.URI.ToString()], ((JObject)crab["Uris"]!).Properties().Select(uri => uri.Name));
        Assert.Equal(["earth/beach"], crab["Levels"]!.Texts());
        // A starter is in the index as its graph's
        Assert.Equal([_graph.URI.ToString()], ((JObject)entries["BehaviourGraph/COM_CRAB.starter.bin"]!["Uris"]!).Properties().Select(uri => uri.Name));
        Assert.Equal(["earth/beach"], entries[(string)package.Json("GameObject/CRAB.json")["CommandPack"]!]!["Levels"]!.Texts());
        Assert.Equal(["earth/beach"], entries["Texture/Shell.png"]!["Levels"]!.Texts());
        var level = index["Levels"]!["earth/beach"]!;
        Assert.Equal(_project.Levels["beach"].URI.ToString(), (string?)level["Uri"]);
        Assert.Equal(package.Levels["earth/beach"].Hash, (string?)level["Hash"]);
    }

    // What's read of an index is what was written
    [Fact]
    public void AnIndexReadsBack()
    {
        var package = _project.Saved();
        var json = package.Json(PcFormat.IndexEntry);
        Assert.True(JToken.DeepEquals(json, PackageIndex.Parse(json).ToJson()));
    }

    // Every link of every entry and level leads somewhere
    [Fact]
    public void EveryLinkLeadsSomewhere()
    {
        var package = _project.Saved();
        var paths = package.Entries.Keys.Concat(package.Levels.Keys.Select(level => $"Levels/{level}.json")).ToHashSet();
        foreach (var json in package.Entries.Keys.Where(path => path.EndsWith(".json") && path != PcFormat.IndexEntry).Select(package.Json).Concat(package.Levels.Keys.Select(package.Level)))
        {
            // A level's own
            json.Remove("Path");
            foreach (var link in json.Descendants().OfType<JValue>().Where(value => value.Type == JTokenType.String).Select(value => (string)value.Value!).Where(text => text.Contains('/')))
            {
                Assert.Contains(link, paths);
            }
        }
    }

    [Fact]
    public void ThePathsAreTheSameWhateverTheCase()
    {
        // In a folder of its own: Windows has one file of both names
        _project.AddTexture("shell", 0x2, 0xFF00FF00, folder: "Sea");
        var paths = _project.Saved().Entries.Keys.ToList();
        Assert.Equal(paths.Count, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(2, paths.Count(path => path.StartsWith("Texture/", StringComparison.Ordinal)));
    }
}
