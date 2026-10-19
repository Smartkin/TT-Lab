using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Discs;
using TT_Lab.Project.Build;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.Base;
using Twinsanity.TwinsanityInterchange.Interfaces;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Build;

// What puts items into a chunk's files besides TT Lab's own (a plugin's assets, build steps): a slot's placeholder taken in its place, one
// writer a slot, never TT Lab's own items, whichever came first while the chunk's resources resolved
[Collection(ProjectCollection.Name)]
public sealed class ChunkSlotsTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly PS2ItemFactory _factory = new();

    public void Dispose() => _project.Dispose();

    private ChunkBuild Level()
    {
        var chunk = _project.Add(new LevelChunk { AdditionalPath = "levels/earth/beach" }, "beach");
        return new ChunkBuild(chunk, false, GamePlatform.PS2, _factory.GenerateRM(), _factory.GenerateSM(), _factory);
    }

    private TextFile Owner(string name) => _project.Add(new TextFile { GlobalPath = "Text" }, name);

    private static BaseTwinItem Item(string text) => new(System.Text.Encoding.UTF8.GetBytes(text));

    private static List<UInt32> IdsOf(ITwinSection section)
    {
        var items = (BaseTwinSection)section;
        return Enumerable.Range(0, items.GetItemsAmount()).Select(i => items.GetItem(i).GetID()).ToList();
    }

    [Fact]
    public void APlaceholderIsTakenInItsPlaceOnceTheResourcesResolved()
    {
        var chunk = Level();
        var before = IdsOf(chunk.Scenery!);
        var note = Item("Under the palm");

        ChunkSlots.Put(chunk, Owner("Note"), ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_2_ITEM), note);

        Assert.Equal(0, chunk.Scenery!.GetItem<ITwinItem>(Constants.SCENERY_UNUSED_2_ITEM).GetLength());
        ChunkSlots.Apply(chunk);
        Assert.Same(note, chunk.Scenery.GetItem<ITwinItem>(Constants.SCENERY_UNUSED_2_ITEM));
        Assert.Same(chunk.Scenery, note.GetParent());
        Assert.Equal(before, IdsOf(chunk.Scenery));
    }

    // A slot no item has is added to its section, through the sections it names
    [Fact]
    public void AnItemOfNoPlaceholderIsAddedToItsSection()
    {
        var chunk = Level();
        ChunkSlots.Apply(chunk);
        var note = Item("Wumpa");

        ChunkSlots.Put(chunk, Owner("Note"), new ChunkSlot(ChunkFile.Resources, [Constants.LEVEL_CODE_SECTION], 0x7F), note);

        var code = chunk.Resources.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION);
        Assert.Same(note, code.GetItem<ITwinItem>(0x7F));
        Assert.Equal(0x7Fu, IdsOf(code)[^1]);
        Assert.Same(chunk.Resources, note.GetRoot());
    }

    [Fact]
    public void ASecondWriterOfASlotIsRefusedNamingBoth()
    {
        var chunk = Level();
        ChunkSlots.Put(chunk, Owner("First note"), ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_3_ITEM), Item("First"));

        var refused = Assert.Throws<BuildException>(() => ChunkSlots.Put(chunk, Owner("Second note"), ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_3_ITEM), Item("Second")));

        Assert.Equal("Second note of beach", refused.What);
        Assert.Equal("First note puts Scenery item 3 already, a slot has one writer", refused.InnerException!.Message);
    }

    // The resources resolve in any order: an item TT Lab adds after the slot was taken (a scenery resolving after a plugin's asset) refuses it
    // once they all have, its resolution doesn't put its own item into a section with one of its ID
    [Fact]
    public void AnIdOfTtLabsItemsIsRefusedWhicheverCameFirst()
    {
        var chunk = Level();
        var refused = Assert.Throws<BuildException>(() =>
        {
            ChunkSlots.Put(chunk, Owner("Graphics note"), new ChunkSlot(ChunkFile.Resources, [], Constants.LEVEL_GRAPHICS_SECTION), Item("Graphics"));
            ChunkSlots.Apply(chunk);
        });
        Assert.Equal("Graphics note of beach", refused.What);
        Assert.Equal($"Resources item {Constants.LEVEL_GRAPHICS_SECTION:X} is TT Lab's own PS2AnyGraphicsSection", refused.InnerException!.Message);

        chunk = Level();
        ChunkSlots.Put(chunk, Owner("Scenery note"), ChunkSlot.SceneryUnused(Constants.SCENERY_SCENERY_ITEM), Item("Scenery"));
        var scenery = Item("TT Lab's scenery");
        scenery.SetID(Constants.SCENERY_SCENERY_ITEM);
        ((BaseTwinSection)chunk.Scenery!).AddItem(scenery);
        Assert.Contains("is TT Lab's own BaseTwinItem", Assert.Throws<BuildException>(() => ChunkSlots.Apply(chunk)).InnerException!.Message);
    }

    [Fact]
    public void WhatTheChunksFilesDontHaveIsRefused()
    {
        var chunk = _project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default");
        var @default = new ChunkBuild(chunk, true, GamePlatform.PS2, _factory.GenerateDefault(), null, _factory);
        Assert.Equal("the default chunk has no scenery file for Scenery item 3",
            Assert.Throws<BuildException>(() => ChunkSlots.Put(@default, Owner("Note"), ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_3_ITEM), Item("Note"))).InnerException!.Message);

        var level = Level();
        ChunkSlots.Apply(level);
        Assert.Equal("Resources item 66/1 goes into section 66, which its file hasn't",
            Assert.Throws<BuildException>(() => ChunkSlots.Put(level, Owner("Lost note"), new ChunkSlot(ChunkFile.Resources, [0x66], 1), Item("Lost"))).InnerException!.Message);
    }

    // Images are made of folders of hard links of the disc's files: what a step puts there is a file of its own, the disc's stays as it was
    [Fact]
    public void AStepsFilesInAnImagesTreeLeaveTheDiscsAlone()
    {
        var disc = Path.Combine(_project.Root, "disc");
        var staging = Path.Combine(_project.Root, "staging");
        Directory.CreateDirectory(Path.Combine(disc, "Crash6"));
        File.WriteAllBytes(Path.Combine(disc, "SYSTEM.CNF"), [1]);
        File.WriteAllBytes(Path.Combine(disc, "Crash6", "Crash.BD"), [2]);
        DiscStaging.Sync(disc, staging, [], CancellationToken.None);
        var source = Path.Combine(_project.Root, "replacement");
        File.WriteAllBytes(source, [3]);
        var run = new ImageRun(_project.Project, GamePlatform.PS2, staging);

        run.ReplaceFile("system.cnf", source);
        run.WriteFile("crash6/CRASH.BD", stream => stream.WriteByte(4));

        Assert.Equal([3], File.ReadAllBytes(Path.Combine(staging, "SYSTEM.CNF")));
        Assert.Equal([4], File.ReadAllBytes(Path.Combine(staging, "Crash6", "Crash.BD")));
        Assert.Equal([1], File.ReadAllBytes(Path.Combine(disc, "SYSTEM.CNF")));
        Assert.Equal([2], File.ReadAllBytes(Path.Combine(disc, "Crash6", "Crash.BD")));
        Assert.Equal([3], File.ReadAllBytes(source));
    }
}
