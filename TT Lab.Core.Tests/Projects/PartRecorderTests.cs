using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Projects;

// Creation writes the owners of model files in parallel and records the disc's IDs of their parts while it does. A part made anew without
// its ID took the IDs the writes before it had recorded of the same, so unpacking the disc again gave other IDs: it takes every one its
// version recorded once every owner is written, and the same owners give the same IDs whatever order they're written in
[Collection(ProjectCollection.Name)]
public sealed class PartRecorderTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    // Every owner's parts by what they're made of with their IDs in the order of its parts, 0 for a part made again without its ID
    private static readonly (string Owner, (string Key, uint Id)[] Parts)[] Writes =
    [
        ("Crash", [("RigidModel:A", 0x10), ("Model:M", 0x21), ("Skin:S", 0x30)]),
        ("Cortex", [("RigidModel:A", 0x10), ("Model:M", 0)]),
        ("Nina", [("Model:M", 0x22), ("Model:M", 0x20)]),
        ("Rock", [("Model:M", 0), ("Model:N", 0x40)]),
        ("Crate", [("Model:N", 0), ("Model:Q", 0)]),
        ("Wumpa", [("Model:M", 0x23), ("Model:M", 0)]),
    ];

    private Dictionary<string, Mesh> AddOwners() => Writes.ToDictionary(write => write.Owner, write => _project.Add(new Mesh(), write.Owner));

    private static string Text(IAsset owner) => JsonConvert.SerializeObject(owner.RetailPartIds);

    [Fact]
    public void TheSameWritesInAnyOrderGiveTheSameIds()
    {
        var owners = AddOwners();
        var orders = new List<int[]> { Enumerable.Range(0, Writes.Length).ToArray(), Enumerable.Range(0, Writes.Length).Reverse().ToArray() };
        var random = new Random(7);
        for (var i = 0; i < 6; i++)
        {
            orders.Add(Enumerable.Range(0, Writes.Length).OrderBy(_ => random.Next()).ToArray());
        }

        var results = orders.Select(order =>
        {
            var parts = new PartRecorder();
            foreach (var owner in owners.Values)
            {
                owner.RetailPartIds = null;
            }

            // In parallel like creation's writes
            Parallel.ForEach(order, new ParallelOptions { MaxDegreeOfParallelism = 3 }, index => parts.Record(owners[Writes[index].Owner], Writes[index].Parts));
            parts.FinishVersion();
            return Writes.Select(write => Text(owners[write.Owner])).ToList();
        }).ToList();

        Assert.All(results, result => Assert.Equal(results[0], result));
        // The owner's own IDs as its parts had them, then for a part without one every ID the version has of the same in ascending order
        Assert.Equal("""{"RigidModel:A":[16],"Model:M":[33],"Skin:S":[48]}""", Text(owners["Crash"]));
        Assert.Equal("""{"RigidModel:A":[16],"Model:M":[32,33,34,35]}""", Text(owners["Cortex"]));
        Assert.Equal("""{"Model:M":[34,32]}""", Text(owners["Nina"]));
        Assert.Equal("""{"Model:N":[64],"Model:M":[32,33,34,35]}""", Text(owners["Rock"]));
        // Nothing of the version had a Q
        Assert.Equal("""{"Model:N":[64]}""", Text(owners["Crate"]));
        Assert.Equal("""{"Model:M":[35,32,33,34]}""", Text(owners["Wumpa"]));
    }

    // The build gives a part the first of its owner's IDs nothing in the file took, the disc's order of the owner's own parts: sorted, the
    // parts made of the same got each other's IDs
    [Fact]
    public void AnOwnersOwnIdsKeepTheirOrder()
    {
        var owners = AddOwners();
        var parts = new PartRecorder();
        parts.Record(owners["Nina"], [("Model:M", 0x9), ("Model:M", 0x3), ("Model:M", 0x7), ("Model:M", 0)]);
        parts.Record(owners["Rock"], [("Model:M", 0x1)]);

        Assert.Equal([0x9U, 0x3U, 0x7U], owners["Nina"].RetailPartIds!["Model:M"]);
        parts.FinishVersion();

        Assert.Equal([0x9U, 0x3U, 0x7U, 0x1U], owners["Nina"].RetailPartIds!["Model:M"]);
        Assert.Equal([0x1U], owners["Rock"].RetailPartIds!["Model:M"]);
    }

    // The owners are written with the IDs their parts have, the ones that had parts without get the rest into their file once the version
    // is done, and read back with them
    [Fact]
    public void TheIdsGoIntoTheOwnersFiles()
    {
        var owners = AddOwners();
        var parts = new PartRecorder();
        parts.Record(owners["Cortex"], [("RigidModel:A", 0x10), ("Model:M", 0)]);
        parts.Record(owners["Crash"], [("Model:M", 0x21)]);
        owners["Cortex"].Serialize();
        owners["Crash"].Serialize();
        var crashFile = Path.Combine(owners["Crash"].FullPath, "Crash.json");
        var written = File.GetLastWriteTimeUtc(crashFile);
        File.SetLastWriteTimeUtc(crashFile, written.AddDays(-1));

        parts.FinishVersion();

        var json = JObject.Parse(File.ReadAllText(Path.Combine(owners["Cortex"].FullPath, "Cortex.json")));
        Assert.Equal([0x21U], json[nameof(IAsset.RetailPartIds)]!["Model:M"]!.ToObject<List<uint>>());
        var read = new Mesh();
        read.Deserialize(json.ToString());
        Assert.Equal(owners["Cortex"].RetailPartIds, read.RetailPartIds);
        // What had every ID already isn't written again
        Assert.Equal(written.AddDays(-1), File.GetLastWriteTimeUtc(crashFile));
    }

    // Each version of the game is recorded on its own: its parts are other items of other IDs
    [Fact]
    public void AVersionsIdsArentTheNextOnes()
    {
        var owners = AddOwners();
        var parts = new PartRecorder();
        parts.Record(owners["Crash"], [("Model:M", 0x21)]);
        parts.FinishVersion();

        parts.Record(owners["Cortex"], [("Model:M", 0)]);
        parts.FinishVersion();

        Assert.Null(owners["Cortex"].RetailPartIds);
    }
}
