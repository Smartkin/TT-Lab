using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.AssetResolvers;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Importing;
using TT_Lab.Assets.Overrides;
using TT_Lab.Assets.Raw;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2;
using Twinsanity.TwinsanityInterchange.Interfaces;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// The items of the game's chunk files TwinTech doesn't read are raw items of their slots, unpacked the same every time and listed in their
// chunks: the build leaves the factory's empty items in their slots until one is written back (its bytes replaced, or its decoded model
// edited), and a game's raw item edited is an override with its bytes next to it, which reverting takes away
[Collection(ProjectCollection.Name)]
public sealed class RawItemTests : IDisposable
{
    private const string Beach = "levels/earth/beach";

    private static readonly ChunkSlot CodeUnused = new(ChunkFile.Resources, [Constants.LEVEL_CODE_SECTION], Constants.CODE_UNUSED_SECTION);
    private static readonly ChunkSlot SceneryUnused1 = ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_1_ITEM);
    private static readonly ChunkSlot DefaultCollision = new(ChunkFile.Resources, [], Constants.LEVEL_COLLISION_ITEM);

    private TestProject _project = new();
    private readonly List<IDisposable> _disposables = [];
    private readonly string _elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        _project.Dispose();
        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, true);
        }
    }

    private TT_Lab.Project.Project Project => _project.Project;

    private static BaseTwinItem Item(UInt32 id, string text)
    {
        var item = new BaseTwinItem(Encoding.UTF8.GetBytes(text));
        item.SetID(id);
        return item;
    }

    // A section of the IDs no reader maps, with one item: a raw section
    private static BaseTwinSection RawSection(UInt32 id, string text)
    {
        var section = new BaseTwinSection();
        section.SetID(id);
        section.AddItem(Item(0, text));
        return section;
    }

    private static void Put(ITwinSection section, ITwinItem item)
    {
        section.RemoveItem<ITwinItem>(item.GetID());
        section.AddItem(item);
    }

    private static T ReadBack<T>(ITwinSection section) where T : ITwinSection, new() => TestGeometry.Deserialize(new T(), TestGeometry.Serialize(section));

    private RawItem AddRaw(Package package, string chunk, ChunkSlot slot, string text, GamePlatform platform = GamePlatform.PS2)
    {
        var item = new RawItem(package.URI, chunk, slot, platform, Encoding.UTF8.GetBytes(text));
        item.RegenerateLinks();
        _project.AssetManager.AddAsset(item);
        return item;
    }

    private static byte[] BytesIn(string file, ChunkSlot slot)
    {
        ITwinSection section = TestChunks.Read<BaseTwinSection>(file);
        foreach (var id in slot.Sections)
        {
            section = TestGeometry.Deserialize(new BaseTwinSection(), TestGeometry.Serialize(section.GetItem<ITwinItem>(id)));
        }

        return TestGeometry.Serialize(section.GetItem<ITwinItem>(slot.Item));
    }

    // Every file under the folder by its path in it with its SHA-256
    private static SortedDictionary<string, string> Files(string folder)
    {
        return new SortedDictionary<string, string>(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/'), file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))),
            StringComparer.Ordinal);
    }

    [Fact]
    public void RawItemsAreTheItemsTwinTechDoesntReadOfEverySectionByTheirSlots()
    {
        var factory = new PS2ItemFactory();
        var rm = factory.GenerateRM();
        Put(rm.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION), Item(Constants.CODE_UNUSED_SECTION, "Unused code"));
        rm.GetItem<ITwinSection>(Constants.LEVEL_GRAPHICS_SECTION).AddItem(Item(0x1F, "Graphics leftovers"));
        var sm = factory.GenerateSM();
        Put(sm, Item(Constants.SCENERY_UNUSED_1_ITEM, "Under the palm"));
        var defaultChunk = factory.GenerateDefault();
        Put(defaultChunk, RawSection(Constants.LEVEL_COLLISION_ITEM, "Default's leftovers"));
        var resources = new RawItemResolver(ChunkFile.Resources);
        var scenery = new RawItemResolver(ChunkFile.Scenery);
        var defaults = new RawItemResolver(ChunkFile.Resources);

        resources.CreateAssetsFromChunk(ReadBack<PS2AnyTwinsanityRM2>(rm), Project.Ps2Package, Beach);
        scenery.CreateAssetsFromChunk(ReadBack<PS2AnyTwinsanitySM2>(sm), Project.Ps2Package, Beach);
        defaults.CreateAssetsFromChunk(ReadBack<PS2Default>(defaultChunk), Project.GlobalPackagePS2, "startup/default");

        // In the file's order
        Assert.Equal(["Graphics_Item_1F", "Code_Unused"], resources.Items.Select(item => item.Name));
        Assert.Equal([new ChunkSlot(ChunkFile.Resources, [Constants.LEVEL_GRAPHICS_SECTION], 0x1F), CodeUnused], resources.Items.Select(item => item.Slot));
        Assert.Equal("Unused code", Encoding.UTF8.GetString(((IAsset)resources.Items[1]).GetData<RawItemData>().GetBytes()));
        // The empty placeholders TT Lab's builds write stay none, the empty section of layout 8 too
        var underThePalm = Assert.Single(scenery.Items);
        Assert.Equal(("Scenery_Unused_1", SceneryUnused1), (underThePalm.Name, underThePalm.Slot));
        Assert.True(underThePalm.IsInScenery);
        var collision = Assert.Single(defaults.Items);
        Assert.Equal(("Collision", DefaultCollision), (collision.Name, collision.Slot));
        // A section is its bytes as TwinTech writes it
        Assert.Equal(TestGeometry.Serialize(RawSection(Constants.LEVEL_COLLISION_ITEM, "Default's leftovers")), ((IAsset)collision).GetData<RawItemData>().GetBytes());
        Assert.All(resources.Items.Concat(scenery.Items).Concat(defaults.Items), item =>
        {
            Assert.False(item.WrittenBack);
            Assert.Equal(GamePlatform.PS2, item.Platform);
            Assert.Equal(RawItem.NoSection, item.Section);
        });
        Assert.Equal(Beach, underThePalm.Chunk);
        Assert.Equal(new LabURI($"res://PS2/{Beach}/RawItem/Scenery_Unused_1"), underThePalm.URI);
        Assert.Equal(new LabURI("res://Global PS2/startup/default/RawItem/Collision"), collision.URI);
    }

    // The game's chunks made of what TT Lab built, with bytes in their unused items: unpacked twice, the same files, the raw items listed
    // after the chunk's other resources, their bytes in their .bin files
    [Fact]
    public void UnpackingTheGamesChunksKeepsTheirRawItemsTheSameEveryTime()
    {
        new TestChunks(_project, GamePlatform.PS2).Make("beach");
        Project.Serialize();
        var files = Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        var rm = TestChunks.Read<PS2AnyTwinsanityRM2>(Path.Combine(files, "Levels", "earth", "beach.rm2"));
        Put(rm.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION), Item(Constants.CODE_UNUSED_SECTION, "Unused code"));
        // No triangles, whose surfaces would be the default chunk's the disc doesn't have
        var collision = new PS2AnyCollisionData { Version = PS2AnyCollisionData.GameVersion };
        collision.SetID(Constants.LEVEL_COLLISION_ITEM);
        Put(rm, collision);
        var sm = TestChunks.Read<PS2AnyTwinsanitySM2>(Path.Combine(files, "Levels", "earth", "beach.sm2"));
        Put(sm, Item(Constants.SCENERY_UNUSED_1_ITEM, "Under the palm"));
        var disc = new FakeDisc(GamePlatform.PS2).Add("Levels\\Earth\\Beach.rm2", rm).Add("Levels\\Earth\\Beach.sm2", sm);
        _disposables.Add(disc);
        var request = (string destination) => new RetailUnpack
        {
            Destination = destination, Versions = [GamePlatform.PS2], DiscFolders = new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = disc.Folder },
        };
        var first = Path.Combine(_elsewhere, "First");
        var second = Path.Combine(_elsewhere, "Second");

        _project.Manager.UnpackRetail(request(first));
        _project.Manager.UnpackRetail(request(second));

        var unpacked = Files(Path.Combine(first, "assets"));
        Assert.Equal(unpacked, Files(Path.Combine(second, "assets")));
        var rawItems = Path.Combine(first, "assets", RetailPackages.Ps2, "levels", "earth", "beach", "RawItem");
        Assert.Equal(["Code_Unused.bin", "Code_Unused.json", "Scenery_Unused_1.bin", "Scenery_Unused_1.json"],
            Directory.GetFiles(rawItems).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("Under the palm", File.ReadAllText(Path.Combine(rawItems, "Scenery_Unused_1.bin")));
        var json = JObject.Parse(File.ReadAllText(Path.Combine(rawItems, "Scenery_Unused_1.json")));
        Assert.Equal("Scenery", (string)json["Slot"]!["File"]!);
        Assert.Equal(1u, (uint)json["Slot"]!["Item"]!);
        Assert.Empty((JArray)json["Slot"]!["Sections"]!);
        Assert.Equal("PS2", (string)json["Platform"]!);
        Assert.False((bool)json["WrittenBack"]!);
        Assert.Equal(TypeKeys.KeyOf(typeof(RawItem)), (string)json["Type"]!);
        var chunk = JObject.Parse(File.ReadAllText(Path.Combine(first, "assets", RetailPackages.Ps2, "levels", "earth", "beach", "beach.json")));
        var listed = ((JArray)chunk["ChunkResources"]!).Select(uri => (string)uri["_uri"]!).ToList();
        Assert.Equal([$"res://PS2/{Beach}/RawItem/Code_Unused", $"res://PS2/{Beach}/RawItem/Scenery_Unused_1"],
            listed.Where(uri => uri.Contains("/RawItem/")).Order(StringComparer.Ordinal));
        // After the scenery's resources, which the scenery's file brings after the resources' file
        Assert.Equal($"res://PS2/{Beach}/RawItem/Scenery_Unused_1", listed[^1]);
    }

    // Raw items not written back leave the factory's empty items in their slots: the chunks built with them are the files built without
    [Fact]
    public void RawItemsNotWrittenBackBuildWhatTheChunkBuiltWithoutThem()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var (defaultChunk, levels) = chunks.Make("beach");
        chunks.Saved();
        var files = Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        var without = Files(files);

        levels["beach"].ChunkResources.Add(AddRaw(chunks.Package, Beach, CodeUnused, "Unused code").URI);
        levels["beach"].ChunkResources.Add(AddRaw(chunks.Package, Beach, SceneryUnused1, "Under the palm").URI);
        defaultChunk.ChunkResources.Add(AddRaw(chunks.Global, "startup/default", DefaultCollision, "Default's leftovers").URI);
        chunks.Saved();
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);

        Assert.Equal(without, Files(files));
    }

    // Written back, its bytes are its slot's, in the placeholder's place: a level's files and the default chunk's
    [Fact]
    public void ARawItemWrittenBackPutsItsBytesInItsSlot()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var (defaultChunk, levels) = chunks.Make("beach");
        var code = AddRaw(chunks.Package, Beach, CodeUnused, "Unused code");
        var palm = AddRaw(chunks.Package, Beach, SceneryUnused1, "Under the palm");
        var leftovers = TestGeometry.Serialize(RawSection(Constants.LEVEL_COLLISION_ITEM, "Default's leftovers"));
        var collision = new RawItem(chunks.Global.URI, "startup/default", DefaultCollision, GamePlatform.PS2, leftovers);
        collision.RegenerateLinks();
        _project.AssetManager.AddAsset(collision);
        levels["beach"].ChunkResources.AddRange([code.URI, palm.URI]);
        defaultChunk.ChunkResources.Add(collision.URI);
        chunks.Saved();
        var files = Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);
        var scenery = Path.Combine(files, "Levels", "earth", "beach.sm2");
        var placeholders = TestChunks.Read<BaseTwinSection>(scenery);

        code.WrittenBack = palm.WrittenBack = collision.WrittenBack = true;
        chunks.Saved();
        Project.BuildFiles(GamePlatform.PS2, CancellationToken.None);

        Assert.Equal("Unused code"u8.ToArray(), BytesIn(Path.Combine(files, "Levels", "earth", "beach.rm2"), CodeUnused));
        Assert.Equal("Under the palm"u8.ToArray(), BytesIn(scenery, SceneryUnused1));
        Assert.Equal(leftovers, BytesIn(Path.Combine(files, "Startup", "Default.rm2"), DefaultCollision));
        var written = TestChunks.Read<BaseTwinSection>(scenery);
        Assert.Equal(IdsOf(placeholders), IdsOf(written));
        // The game's reader takes it as it took the game's
        Assert.Equal("Under the palm", Encoding.UTF8.GetString(TestGeometry.Serialize(TestChunks.Read<PS2AnyTwinsanitySM2>(scenery).GetItem<ITwinItem>(Constants.SCENERY_UNUSED_1_ITEM))));
    }

    private static List<UInt32> IdsOf(BaseTwinSection section) => Enumerable.Range(0, section.GetItemsAmount()).Select(i => section.GetItem(i).GetID()).ToList();

    // Replace from file takes a file's bytes, written back from then on; Export as writes them
    [Fact]
    public async Task ReplacingARawItemsBytesWritesThemBackAndExportingWritesThem()
    {
        var item = AddRaw(Project.Ps2Package, Beach, CodeUnused, "Unused code");
        Project.Serialize();
        var file = Path.Combine(_project.Root, "replacement.bin");
        await File.WriteAllBytesAsync(file, [1, 2, 3]);
        var importer = Assert.Single(AssetImporters.For(file, typeof(RawItem)));
        Assert.Equal(RawItemImporter.ImporterId, importer.Id);
        Assert.True(importer is { CanReplace: true, CanCreate: false });

        await importer.ReplaceAsync(item, file, CancellationToken.None);

        Assert.True(item.WrittenBack);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(item.FullDataPath));
        Assert.True((bool)JObject.Parse(await File.ReadAllTextAsync(Path.Combine(item.FullPath, $"{item.Name}.json")))["WrittenBack"]!);
        var exporter = Assert.Single(AssetExporters.For(item));
        var exported = Path.Combine(_project.Root, "exported.bin");
        await exporter.ExportAsync(item, exported, CancellationToken.None);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(exported));
        await Assert.ThrowsAsync<ImportException>(() => importer.ReplaceAsync(item, Path.Combine(_project.Root, "missing.bin"), CancellationToken.None));
    }

    // Saved again without a change it isn't written back: only bytes other than its file's are
    [Fact]
    public void SavingARawItemOfTheSameBytesDoesntWriteItBack()
    {
        var item = AddRaw(Project.Ps2Package, Beach, CodeUnused, "Unused code");
        Project.Serialize();
        var data = ((IAsset)item).GetData<RawItemData>();

        item.Save();
        Assert.False(item.WrittenBack);

        data.Replace("Unused code"u8.ToArray());
        item.Save();
        Assert.False(item.WrittenBack);

        data.Replace("Used code"u8.ToArray());
        item.Save();
        Assert.True(item.WrittenBack);
        Assert.Equal("Used code", File.ReadAllText(item.FullDataPath));
    }

    // Outside legacy mode a game's raw item edited is an override saying it's written back, its bytes a file next to it; reverting puts the
    // game's bytes back, not written back
    [Fact]
    public async Task AGamesRawItemEditedIsAnOverrideOfItsOwnBytesWhichRevertingTakesAway()
    {
        _project.Dispose();
        _project = new TestProject(legacy: false);
        var item = AddRaw(Project.Ps2Package, Beach, CodeUnused, "Unused code");
        _project.WriteRetail();
        var retailData = Path.Combine(item.FullPath, item.Data);
        var retailHash = FileListing.Sha256OfFile(retailData);
        var file = Path.Combine(_project.Root, "replacement.bin");
        await File.WriteAllTextAsync(file, "Used code");

        await new RawItemImporter().ReplaceAsync(item, file, CancellationToken.None);

        var store = Project.Overrides;
        var overridePath = OverrideStore.PathOf(store.Layers.Single(layer => layer.IsWritable), item.URI);
        var written = OverrideFile.Read(overridePath);
        Assert.Equal(["WrittenBack"], written.Delta.Set.Keys);
        Assert.True((bool)written.Delta.Set["WrittenBack"]!);
        Assert.Equal(new OverrideReplacement("Code_Unused.bin", retailHash), written.Data);
        Assert.Equal("Used code", File.ReadAllText(Path.Combine(Path.GetDirectoryName(overridePath)!, "Code_Unused.bin")));
        Assert.Equal("Unused code", File.ReadAllText(retailData));

        var reopened = _project.Reopen().AssetManager.GetAsset<RawItem>(item.URI);
        Assert.True(reopened.WrittenBack);
        Assert.Equal("Used code", Encoding.UTF8.GetString(((IAsset)reopened).GetData<RawItemData>().GetBytes()));

        Assert.True(await _project.Project.Overrides.RevertAsync(reopened));

        Assert.False(File.Exists(overridePath));
        Assert.False(reopened.WrittenBack);
        Assert.Equal("Unused code", Encoding.UTF8.GetString(((IAsset)reopened).GetData<RawItemData>().GetBytes()));
    }
}
