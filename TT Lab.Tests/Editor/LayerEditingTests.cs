using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Tests.Commands;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.Views.Editors;
using Twinsanity.TwinsanityInterchange.Common;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// The game's assets edited while their packages are read-only: what the project's overrides have of their own is blue like a chunk's own
// values, says what the game has, and goes back to the game's through the document, a step of its history
[Collection(ProjectCollection.Name)]
public sealed class LayerEditingTests : IDisposable
{
    private const string Beach = "levels/earth/hub/beach";
    private const string RevertValue = "Revert to retail";
    // The beach's crab instance's object, which the beach shares with the other chunks
    private const string CrabView = "Root.ChunkResources[0][data].AssetData.ObjectId[data].AssetData";

    private readonly TestProject _project = new(legacy: false);

    public void Dispose() => _project.Dispose();

    private OverrideStore Store => _project.Project.Overrides;

    private string OverridePath(LabURI asset) => OverrideStore.PathOf(Store.Layers.Single(layer => layer.IsWritable), asset);

    private string[] ProjectOverrides()
    {
        var folder = Path.Combine(_project.AssetsPath, _project.Project.Name);
        return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.override", SearchOption.AllDirectories) : [];
    }

    private GameObject AddCrab()
    {
        var crab = _project.Add(new GameObject(), "Crab", 0x10);
        crab.SetData(new GameObjectData(crab) { Name = "CRAB", ExitPointCount = 2, JointIdCount = 1 });
        return crab;
    }

    private Position AddPosition(string name, UInt32 id, Vector3 coords, Package? package = null)
    {
        var position = _project.Add(new Position { Chunk = Beach, LayoutID = 0 }, name, id, package ?? _project.Project.Ps2Package);
        position.SetData(new PositionData(position) { Coords = coords });
        return position;
    }

    private ObjectInstance AddInstanceOf(GameObject gameObject)
    {
        var instance = _project.Add(new ObjectInstance { Chunk = Beach, LayoutID = 0 }, "Instance 0", 0, _project.Project.Ps2Package);
        instance.SetData(new ObjectInstanceData(instance) { ObjectId = gameObject.URI });
        return instance;
    }

    private LevelChunk AddBeach(params IAsset[] resources)
    {
        var chunk = new LevelChunk(_project.Project.Ps2Package.URI, "beach") { AdditionalPath = Beach, ChunkResources = [..resources.Select(resource => resource.URI)] };
        chunk.RegenerateUri();
        _project.AssetManager.AddAsset(chunk);
        return chunk;
    }

    // Like a tab: the asset's data loaded first
    private static DocumentViewModel Open(IAsset asset)
    {
        asset.GetData<AbstractAssetData>();
        var document = new DocumentViewModel(asset);
        document.Initialize();
        return document;
    }

    private static DocumentNodeViewModel Show(DocumentViewModel document, string path)
    {
        return Activated(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find(path)!).Construct());
    }

    private static T Activated<T>(T editor) where T : DocumentNodeViewModel
    {
        editor.Activator.Activate();
        return editor;
    }

    // The editors work out what's the project's own once the edits in a row are done
    private static void Settle()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static MenuItem MenuItemOf(DocumentNodeViewModel editor, string header)
    {
        return PropertyMenu.Items(editor, null).OfType<MenuItem>().Single(item => MenuLines.Of(item).StartsWith(header));
    }

    private static bool IsEnabled(MenuItem item) => !MenuLines.Of(item).EndsWith(" disabled");

    private static async Task Run(MenuItem item, Func<bool> done)
    {
        item.Command!.Execute(item.CommandParameter);
        for (var i = 0; i < 250 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        Assert.True(done());
    }

    [AvaloniaFact]
    public void TheProjectsValuesOfAGamesAssetAreBlueBeforeAndAfterSaving()
    {
        var crab = AddCrab();
        _project.WriteRetail();
        var document = Open(crab);
        var exits = Show(document, "Root.AssetData.ExitPointCount");
        var joints = Show(document, "Root.AssetData.JointIdCount");
        var top = Activated(document.Root);
        Assert.False(exits.IsOverridden);
        Assert.False(top.IsOverridden);

        document.PropertyGraph.Find("Root.AssetData.ExitPointCount")!.SetValue((Byte)3);
        Settle();

        Assert.True(exits.IsOverridden);
        Assert.Contains("Overridden in Test; retail: 2", exits.Hint);
        Assert.False(joints.IsOverridden);
        Assert.True(top.IsOverridden);

        document.Save();
        Settle();
        Assert.True(File.Exists(OverridePath(crab.URI)));
        Assert.True(exits.IsOverridden);
        Assert.True(top.IsOverridden);

        // Read again from the game's file and the project's override
        crab.UnloadData();
        var reopened = Open(crab);
        Assert.True(Show(reopened, "Root.AssetData.ExitPointCount").IsOverridden);
        Assert.False(Show(reopened, "Root.AssetData.JointIdCount").IsOverridden);
    }

    // A game's asset under a link of another (a chunk's position) shows its own values where it's linked, its top in the inspector
    [AvaloniaFact]
    public async Task ALinkedGamesAssetsValuesAreBlueWhereItsLinked()
    {
        var first = AddPosition("Position 0", 0, new Vector3(1, 2, 3));
        var second = AddPosition("Position 1", 1, new Vector3(4, 5, 6));
        var chunk = AddBeach(first, second);
        _project.WriteRetail();
        _project.BuildProjectTree();
        var document = Open(chunk);
        var moved = Show(document, "Root.ChunkResources[0][data].AssetData.Coords");
        var kept = Show(document, "Root.ChunkResources[1][data].AssetData.Coords");
        var link = Show(document, "Root.ChunkResources[0]");

        document.PropertyGraph.Find("Root.ChunkResources[0][data].AssetData.Coords")!.SetValue(new Vector3(7, 8, 9));
        Settle();

        Assert.True(moved.IsOverridden);
        Assert.False(kept.IsOverridden);
        // The link is the chunk's, which links the same position
        Assert.False(link.IsOverridden);

        document.OpenInspector(document.PropertyGraph.Find("Root.ChunkResources[0][data]"));
        var top = Activated(document.Inspector!);
        Assert.True(top.IsOverridden);
        Assert.Same(first, top.LayeredAsset);
        var revert = MenuItemOf(top, "Revert Position 0 to retail");
        Assert.True(IsEnabled(revert));

        await Run(revert, () => ((IAsset)first).GetData<PositionData>().Coords.X == 1);
        Settle();
        Assert.False(moved.IsOverridden);
        Assert.False(top.IsOverridden);
        Assert.Equal("Reverted Position 0 to retail", document.History.Current.Description);
    }

    [AvaloniaFact]
    public async Task RevertingAValueIsOneStepAndLeavesNoOverrideOnceSaved()
    {
        var crab = AddCrab();
        _project.WriteRetail();
        var document = Open(crab);
        var exits = document.PropertyGraph.Find("Root.AssetData.ExitPointCount")!;
        exits.SetValue((Byte)3);
        document.Save();
        Assert.True(File.Exists(OverridePath(crab.URI)));
        var exitsEditor = Show(document, "Root.AssetData.ExitPointCount");
        // What's the game's has nothing to go back to
        Assert.False(IsEnabled(MenuItemOf(Show(document, "Root.AssetData.JointIdCount"), RevertValue)));
        var revert = MenuItemOf(exitsEditor, RevertValue);
        Assert.True(IsEnabled(revert));

        await Run(revert, () => Equals(exits.GetValue(), (Byte)2));
        Settle();
        Assert.False(exitsEditor.IsOverridden);
        Assert.Equal("Reverted Crab › ExitPointCount to retail", document.History.Current.Description);
        document.Undo();
        Assert.Equal((Byte)3, exits.GetValue());
        document.Redo();
        Assert.Equal((Byte)2, exits.GetValue());

        document.Save();
        Assert.Empty(ProjectOverrides());
    }

    [AvaloniaFact]
    public void RevertingAnAssetPutsBackEveryValueInOneStep()
    {
        var crab = AddCrab();
        _project.WriteRetail();
        var document = Open(crab);
        document.PropertyGraph.Find("Root.AssetData.ExitPointCount")!.SetValue((Byte)3);
        document.PropertyGraph.Find("Root.AssetData.JointIdCount")!.SetValue((Byte)4);
        document.PropertyGraph.Find("Root.Alias")!.SetValue("Big Crab");
        var top = Activated(document.Root);
        Settle();
        Assert.True(IsEnabled(MenuItemOf(top, "Revert Big Crab to retail")));

        top.RevertAssetToRetail();

        var data = ((IAsset)crab).GetData<GameObjectData>();
        Assert.Equal(((Byte)2, (Byte)1, "Crab"), (data.ExitPointCount, data.JointIdCount, crab.Alias));
        document.Undo();
        Assert.Equal(((Byte)3, (Byte)4, "Big Crab"), (data.ExitPointCount, data.JointIdCount, crab.Alias));
        document.Redo();
        document.Save();
        Assert.Empty(ProjectOverrides());
    }

    // A keyed list's elements line up by key: the one taken out marks the list, the one put in at its end doesn't make the other the project's
    [AvaloniaFact]
    public void AnElementPutIntoAGamesListIsTheOnlyOneShownAsTheProjects()
    {
        var first = AddPosition("Position 0", 0, new Vector3(1, 2, 3));
        var second = AddPosition("Position 1", 1, new Vector3(4, 5, 6));
        var chunk = AddBeach(first, second);
        _project.WriteRetail();
        _project.BuildProjectTree();
        var added = AddPosition("Position 2", 2, new Vector3(0, 0, 0), _project.Project.BasePackage);
        var document = Open(chunk);
        var resources = document.PropertyGraph.Find("Root.ChunkResources")!;

        resources.RemoveElement(resources.Children[0]);
        resources.InsertElement(1, added.URI);
        Settle();

        Assert.True(Show(document, "Root.ChunkResources").IsOverridden);
        Assert.False(Show(document, "Root.ChunkResources[0]").IsOverridden);
        var addedLink = Show(document, "Root.ChunkResources[1]");
        Assert.True(addedLink.IsOverridden);
        Assert.Contains("Added in Test", addedLink.Hint);
        // It goes by taking it out
        var revert = MenuItemOf(addedLink, RevertValue);
        Assert.Contains("Added in Test, remove it to revert", MenuLines.Of(revert));
        Assert.False(IsEnabled(revert));

        // The list goes back as a whole
        Show(document, "Root.ChunkResources").RevertToRetail();
        Assert.Equal([first.URI, second.URI], chunk.ChunkResources);
        document.Undo();
        Assert.Equal([second.URI, added.URI], chunk.ChunkResources);
    }

    [AvaloniaFact]
    public void AnElementTakenOutOfAGamesListMarksTheListAlone()
    {
        var first = AddPosition("Position 0", 0, new Vector3(1, 2, 3));
        var second = AddPosition("Position 1", 1, new Vector3(4, 5, 6));
        var chunk = AddBeach(first, second);
        _project.WriteRetail();
        _project.BuildProjectTree();
        var document = Open(chunk);
        var resources = document.PropertyGraph.Find("Root.ChunkResources")!;

        resources.RemoveElement(resources.Children[0]);
        Settle();

        var list = Show(document, "Root.ChunkResources");
        Assert.True(list.IsOverridden);
        Assert.False(Show(document, "Root.ChunkResources[0]").IsOverridden);

        // The list goes back as a whole
        list.RevertToRetail();
        Assert.Equal([first.URI, second.URI], chunk.ChunkResources);
        document.Undo();
        Assert.Equal([second.URI], chunk.ChunkResources);
        document.Redo();
        document.Save();
        Assert.Empty(ProjectOverrides());
    }

    // The game's beach has a value of its own of the crab it shares, which a chunk's view of it goes back to
    [AvaloniaFact]
    public void AChunksViewGoesBackToTheGamesChunksValue()
    {
        var crab = AddCrab();
        var chunk = AddBeach(AddInstanceOf(crab));
        chunk.Overrides = [new AssetOverride { Asset = crab.URI, Values = { ["AssetData.ExitPointCount"] = 3 } }];
        _project.WriteRetail();
        _project.BuildProjectTree();
        var document = Open(chunk);
        var exits = document.PropertyGraph.Find($"{CrabView}.ExitPointCount")!;
        var editor = Show(document, $"{CrabView}.ExitPointCount");
        Assert.Equal((Byte)3, exits.GetValue());
        Assert.True(editor.IsOverridden);
        Assert.Equal(string.Empty, editor.WhyNotRevertToRetail());

        exits.SetValue((Byte)4);
        Assert.Null(editor.WhyNotRevertToRetail());
        editor.RevertToRetail();

        Assert.Equal((Byte)3, exits.GetValue());
        document.Save();
        Assert.Empty(ProjectOverrides());
    }

    // The project changed the crab every chunk shares: the game's beach plays the game's, which its view goes back to as its own value
    [AvaloniaFact]
    public void AChunksViewGoesBackToTheGamesValueOfWhatTheProjectChanged()
    {
        var crab = AddCrab();
        var chunk = AddBeach(AddInstanceOf(crab));
        _project.WriteRetail();
        _project.BuildProjectTree();
        ((IAsset)crab).GetData<GameObjectData>().ExitPointCount = 5;
        crab.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        var document = Open(chunk);
        var exits = document.PropertyGraph.Find($"{CrabView}.ExitPointCount")!;
        var editor = Show(document, $"{CrabView}.ExitPointCount");
        Assert.Equal((Byte)5, exits.GetValue());
        Assert.False(editor.IsOverridden);
        Assert.Null(editor.WhyNotRevertToRetail());

        editor.RevertToRetail();

        Assert.Equal((Byte)2, exits.GetValue());
        Assert.True(editor.IsOverridden);
        document.Save();
        var overrides = Assert.Single(OverrideFile.Read(OverridePath(chunk.URI)).Delta.Lists);
        Assert.Equal(nameof(LevelChunk.Overrides), overrides.Key);
        var entry = Assert.Single(overrides.Value.Add);
        Assert.Equal(crab.URI.ToString(), (string)entry[nameof(AssetOverride.Asset)]!["_uri"]!);
        Assert.Equal(2, (int)entry[nameof(AssetOverride.Values)]!["AssetData.ExitPointCount"]!);
        Assert.Equal((Byte)5, ((IAsset)crab).GetData<GameObjectData>().ExitPointCount);
    }

    [AvaloniaFact]
    public void PuttingBackTheSharedValueOfAGamesChunkValueIsATombstone()
    {
        var crab = AddCrab();
        var chunk = AddBeach(AddInstanceOf(crab));
        chunk.Overrides = [new AssetOverride { Asset = crab.URI, Values = { ["AssetData.ExitPointCount"] = 3, ["AssetData.JointIdCount"] = 2 } }];
        _project.WriteRetail();
        _project.BuildProjectTree();
        var document = Open(chunk);
        var joints = Show(document, $"{CrabView}.JointIdCount");
        Assert.True(joints.IsOverridden);

        joints.RevertOverride();
        Assert.Equal((Byte)1, document.PropertyGraph.Find($"{CrabView}.JointIdCount")!.GetValue());
        document.Save();

        var overrides = Assert.Single(OverrideFile.Read(OverridePath(chunk.URI)).Delta.Lists);
        var change = Assert.Single(overrides.Value.Change);
        Assert.Equal(crab.URI.ToString(), change.Key);
        Assert.Empty(change.Value.Set);
        Assert.Equal(["Values['AssetData.JointIdCount']"], change.Value.Unset);
    }

    // What writes a game's asset's override past the document (a move's links, Blender, another chunk's emitters renamed) reaches the
    // open documents showing it
    [AvaloniaFact]
    public void WhatTheCoreWritesOfAGamesAssetReachesTheOpenChunks()
    {
        var first = AddPosition("Position 0", 0, new Vector3(1, 2, 3));
        var chunk = AddBeach(first);
        _project.WriteRetail();
        _project.BuildProjectTree();
        var document = Open(chunk);
        var coords = Show(document, "Root.ChunkResources[0][data].AssetData.Coords");
        Assert.False(coords.IsOverridden);

        ((IAsset)first).GetData<PositionData>().Coords = new Vector3(7, 8, 9);
        first.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        Assert.True(File.Exists(OverridePath(chunk.URI)));
        Settle();

        Assert.True(coords.IsOverridden);
    }

    // A game's asset's links are kept in the project's override of it: the sign of a missing dependency names the project's package, never
    // the game's read-only one
    [AvaloniaFact]
    public void AGamesAssetsLinkToAPackageTheProjectDoesntDependOnAsksForTheProjectsPackage()
    {
        var mod = new Package("Mod");
        mod.RegenerateLinks();
        mod.AddDependency(_project.Project.Ps2Package.URI);
        _project.AssetManager.AddAsset(mod);
        var shell = _project.Add(new GameObject(), "Shell", 0x40, mod);
        shell.SetData(new GameObjectData(shell) { Name = "SHELL" });
        var crab = AddCrab();
        var instance = AddInstanceOf(crab);
        AddBeach(instance);
        _project.WriteRetail();
        var document = Open(instance);
        var link = Assert.IsType<UriLinkViewModel>(Show(document, "Root.AssetData.ObjectId"));
        Assert.False(link.IsMissingDependency);

        document.PropertyGraph.Find("Root.AssetData.ObjectId")!.SetValue(shell.URI);

        Assert.True(link.IsMissingDependency);
        Assert.True(link.CanAddDependency);
        Assert.StartsWith("Makes Test depend on Mod", link.AddDependencyHint);
    }

    // In legacy mode the game's files are written in place: only the assets the project has overrides of show what's the project's own
    [AvaloniaFact]
    public void LegacyModeShowsWhatsTheProjectsOwnOfTheAssetsItOverrides()
    {
        var crab = AddCrab();
        var shell = _project.Add(new GameObject(), "Shell", 0x11);
        shell.SetData(new GameObjectData(shell) { Name = "SHELL", ExitPointCount = 2 });
        _project.WriteRetail();
        ((IAsset)crab).GetData<GameObjectData>().ExitPointCount = 3;
        crab.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        _project.Project.LegacyMode = true;

        var crabs = Show(Open(crab), "Root.AssetData.ExitPointCount");
        Assert.True(crabs.IsOverridden);
        Assert.True(IsEnabled(MenuItemOf(crabs, RevertValue)));

        var document = Open(shell);
        var shells = Show(document, "Root.AssetData.ExitPointCount");
        document.PropertyGraph.Find("Root.AssetData.ExitPointCount")!.SetValue((Byte)3);
        Settle();
        Assert.False(shells.IsOverridden);
        Assert.False(shells.CanRevertToRetail);
        Assert.DoesNotContain(PropertyMenu.Items(shells, null).OfType<MenuItem>(), item => MenuLines.Of(item).StartsWith(RevertValue));
    }
}
