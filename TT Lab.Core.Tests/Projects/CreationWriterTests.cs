using System.Text.Json.Nodes;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using Twinsanity.PS2Hardware;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.Graphics;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code;
using Twinsanity.TwinsanityInterchange.Interfaces;
using static TT_Lab.Tests.Support.TestGeometry;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Projects;

// Creating a project writes every asset as soon as it's imported and lets go of its data, internal assets once no write uses them
[Collection(ProjectCollection.Name)]
public sealed class CreationWriterTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    // Resolvers make a model internal and give it the game's item, like creating a project does
    private Model AddInternalModel(UInt32 id)
    {
        var original = new PS2AnyModel { SubModels = [RigidSubModel(new Random(31), TwinVifPadding.QuadWord, [12], false)] };
        original.Compile();
        var item = Deserialize(new PS2AnyModel(), Serialize(original));
        var model = new Model(_project.Project.Ps2Package.URI, false, string.Empty, id, $"Model {id:X}", item) { IsInternal = true };
        _project.AssetManager.AddAsset(model);
        return model;
    }

    private RigidModel AddRigidModel(string name, UInt32 id, UInt32 model)
    {
        var rigidModel = new RigidModel(_project.Project.Ps2Package.URI, false, string.Empty, id, name, new PS2AnyRigidModel { Model = model, Materials = [] });
        _project.AssetManager.AddAsset(rigidModel);
        return rigidModel;
    }

    private Mesh AddInternalMesh(UInt32 id, UInt32 model)
    {
        var mesh = new Mesh(_project.Project.Ps2Package.URI, false, string.Empty, id, $"Mesh {id:X}", new PS2AnyMesh { Model = model, Materials = [] }) { IsInternal = true };
        _project.AssetManager.AddAsset(mesh);
        return mesh;
    }

    private Skydome AddSky(string name, UInt32 id, params UInt32[] meshes)
    {
        var sky = new Skydome(_project.Project.Ps2Package.URI, false, string.Empty, id, name, new PS2AnySkydome { Meshes = [..meshes] });
        _project.AssetManager.AddAsset(sky);
        return sky;
    }

    // The IDs of every kind of part in the order the asset has them
    private static string PartIds(IAsset asset) => JsonConvert.SerializeObject(asset.RetailPartIds?.Values);

    private static string WrittenPartIds(IAsset asset) =>
        JObject.Parse(File.ReadAllText(Path.Combine(asset.FullPath, $"{asset.Name}.json")))[nameof(IAsset.RetailPartIds)]?.ToString(Formatting.None) ?? "null";

    private static int WrittenVertexCount(IAsset asset)
    {
        var file = TlmFile.Load(asset.FullDataPath);
        return TlmMeshes.ReadMesh(file, file.Root![TlmNodes.MeshKey] as JsonObject, false).Sum(part => part.Part.Vertexes.Count);
    }

    // A gate that never has room: one piece of work runs at a time, the rest wait at it
    private sealed class NoRoom : MemoryGate.IProbe
    {
        public long WorkingSet => 1L << 40;

        public long Milliseconds => 0;

        public void Collect()
        {
        }
    }

    private static MemoryGate GateWithoutRoom() => new(1L << 30, 0.6, new NoRoom(), false);

    // An asset whose import waits until it's let go of: the first one through the gate keeps its one place
    private sealed class Held(ManualResetEventSlim release, ManualResetEventSlim importing) : SerializableAsset
    {
        public override UInt32 Section => 0;

        public override AbstractAssetData GetData() => new HeldData(this);

        internal override void Import()
        {
            importing.Set();
            release.Wait();
        }

        public override void Serialize(SerializationFlags serializationFlags = SerializationFlags.None)
        {
        }
    }

    private sealed class HeldData(IAsset owner) : AbstractAssetData(owner)
    {
        protected override void Dispose(bool disposing)
        {
        }

        public override void Import(LabURI package, string? variant, int? layoutId)
        {
        }

        public override ITwinItem Export(ITwinItemFactory factory) => throw new NotSupportedException();
    }

    // Creating a project reads the disc's chunks for their starters and writes its assets in parallel, every piece waiting at the memory gate
    // while there's no room. Unbounded, the pool took the work waiting for starved and added a thread every half a second, and a PS2+Xbox
    // creation stalled for good with 1,730 threads: however many threads the pool has to spare, the work waiting stays below the cores' count
    [Fact]
    public async Task CreationsWorkWaitingAtAGateWithNoRoomStaysBelowTheCoresCount()
    {
        var cores = Environment.ProcessorCount;
        ThreadPool.GetMinThreads(out var workers, out var completion);
        // Threads to spare right away: unbounded, every read and write would take one and wait
        ThreadPool.SetMinThreads(Math.Max(workers, 4 * cores), completion);
        using var release = new ManualResetEventSlim();
        using var importing = new ManualResetEventSlim();
        try
        {
            using var disc = new FakeDisc(GamePlatform.PS2);
            for (var i = 0; i < 4 * cores; i++)
            {
                var crate = new PS2AnyObject { Name = $"CRATE_{i}", IntProperties = [0, 255] };
                crate.SetID((UInt32)(0x100 + i));
                disc.AddChunk($"Levels\\Earth\\Level{i}.rm2", crate);
            }

            _project.Project.DiscContentPathPS2 = disc.Folder;
            Directory.SetCurrentDirectory(_project.AssetsPath);
            using (var reads = GateWithoutRoom())
            using (RetailWrites.AllowAll())
            {
                _project.Project.UnpackAssetsPS2(reads);
                // The chunks read for their starters, and the few read ahead of resolving them
                Assert.InRange(reads.MostWaiting, 0, Math.Max(cores - 1, 1));
            }

            for (var i = 0; i < 2 * cores; i++)
            {
                _project.Add(new Held(release, importing), $"Held {i}", (UInt32)i);
            }

            using var writes = GateWithoutRoom();
            var writer = new CreationWriter(_project.AssetManager, writes);
            var writing = Task.Run(() =>
            {
                using (RetailWrites.AllowAll())
                {
                    writer.ImportAndWrite();
                }
            });
            // A held import keeps the gate's one place, the other writes wait at it
            Assert.True(importing.Wait(TimeSpan.FromSeconds(30)));
            for (var tries = 0; tries < 1000 && writes.MostWaiting < cores - 1; tries++)
            {
                await Task.Delay(10);
            }

            // Time for more to come and wait, which they would without a bound
            await Task.Delay(300);
            release.Set();
            await writing.WaitAsync(TimeSpan.FromMinutes(1));
            Assert.Equal(cores - 1, writes.MostWaiting);
        }
        finally
        {
            release.Set();
            ThreadPool.SetMinThreads(workers, completion);
        }
    }

    // One write at a time, the second one needs the model after the first let go of it
    [Fact]
    public void InternalAssetsUsedByTwoWritesComeBackForTheSecond()
    {
        var model = AddInternalModel(0x20);
        var first = AddRigidModel("First", 0x10, 0x20);
        var second = AddRigidModel("Second", 0x11, 0x20);
        using var gate = new MemoryGate(1);
        var writer = new CreationWriter(_project.AssetManager, gate);

        writer.ImportAndWrite();

        Assert.True(writer.IsWritten(first));
        Assert.True(writer.IsWritten(second));
        Assert.False(writer.IsWritten(model));
        Assert.True(WrittenVertexCount(first) > 0);
        Assert.Equal(WrittenVertexCount(first), WrittenVertexCount(second));
        Assert.True(File.Exists(model.FullDataPath), "The model wasn't kept for the second write");

        writer.RemoveInternalAssets();

        Assert.False(_project.AssetManager.DoesAssetExist(model.URI));
        Assert.False(File.Exists(model.FullDataPath));
        Assert.True(File.Exists(first.FullDataPath));
    }

    // Two skies share a mesh: the second one's write reads it again from the file kept for it, which makes its model anew without its ID.
    // The model is what the first write recorded, whichever sky came first, and not another model made of the same under another ID
    [Fact]
    public void APartTwoOwnersShareHasTheSameIdsInBoth()
    {
        AddInternalModel(0x20);
        AddInternalMesh(0x30, 0x20);
        var first = AddSky("First", 0x40, 0x30);
        var second = AddSky("Second", 0x41, 0x30);
        // A model made of the same under an ID of its own
        AddInternalModel(0x10);
        var rock = AddRigidModel("Rock", 0x50, 0x10);
        using var gate = new MemoryGate(1);
        var writer = new CreationWriter(_project.AssetManager, gate);

        writer.ImportAndWrite();
        writer.FinishVersion();

        Assert.Equal("[[48],[32]]", PartIds(first));
        Assert.Equal(first.RetailPartIds, second.RetailPartIds);
        Assert.Equal("[[16]]", PartIds(rock));
        Assert.Equal(WrittenPartIds(first), WrittenPartIds(second));
        writer.RemoveInternalAssets();
    }

    // A version's writes are recorded on their own, the next version's parts are other items: a part without its ID takes the ones its own
    // version has of the same, into the owner's file too
    [Fact]
    public void EveryVersionHasARecorderOfItsOwn()
    {
        AddInternalModel(0x20);
        var first = AddRigidModel("First", 0x11, 0x20);
        using var gate = new MemoryGate(1);
        var writer = new CreationWriter(_project.AssetManager, gate);
        writer.ImportAndWrite();
        writer.FinishVersion();
        writer.RemoveInternalAssets();

        // The next version: a model made without its ID, and the same under another one
        AddInternalModel(0);
        var second = AddRigidModel("Second", 0x12, 0);
        AddInternalModel(0x30);
        var third = AddRigidModel("Third", 0x13, 0x30);
        writer.ImportAndWrite();
        Assert.Null(second.RetailPartIds);
        writer.FinishVersion();
        writer.RemoveInternalAssets();

        Assert.Equal("[[32]]", PartIds(first));
        Assert.Equal("[[48]]", PartIds(second));
        Assert.Equal(third.RetailPartIds, second.RetailPartIds);
        Assert.Equal(WrittenPartIds(third), WrittenPartIds(second));
    }
}
