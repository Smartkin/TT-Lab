using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Splat;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Util;
using TT_Lab.ViewModels;
using TT_Lab.Views;
using Twinsanity.TwinsanityInterchange.Common;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// A chunk's JSON file and its override keep many assets: another program writing either changes those, through the project's watcher like in
// TT Lab. What's new in them comes into the project and what they lost leaves it
[Collection(ProjectCollection.Name)]
public sealed class ChunkExternalChangeTests : IDisposable
{
    private const string Beach = "levels/earth/hub/beach";

    private readonly TestProject _project = new(legacy: false);

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private EditorsViewModel _editors = null!;

    private Window ShowEditors()
    {
        _editors = new EditorsViewModel(new ScenesEditorsViewModel(), new ResourcesEditorsViewModel(), Locator.Current.GetService<ProjectManager>()!);
        var window = new Window { Content = new TextBlock(), Width = 200, Height = 100 };
        window.Show();
        return window;
    }

    private (LevelChunk Chunk, Position Position) AddChunk(Package package)
    {
        var position = _project.Add(new Position { Chunk = Beach, AdditionalPath = Beach, LayoutID = 0 }, "Position 0", 0, package);
        position.SetData(new PositionData(position) { Coords = new Vector3(1, 0, 0) });
        var chunk = _project.Add(new LevelChunk { AdditionalPath = Beach, ChunkResources = [position.URI] }, "beach", 0, package);
        return (chunk, position);
    }

    // A chunk of the project's package, its files read the way opening a project reads them
    private (LevelChunk Chunk, Position Position) OwnChunk()
    {
        var (chunk, position) = AddChunk(Project.BasePackage);
        _project.WriteRetail();
        var opened = Reopen();
        return (opened.AssetManager.GetAsset<LevelChunk>(chunk.URI), opened.AssetManager.GetAsset<Position>(position.URI));
    }

    // The game's chunk as unpacking writes it, the project's override of its position
    private (LevelChunk Chunk, Position Position, string Override) GameChunk()
    {
        var (chunk, position) = AddChunk(Project.Ps2Package);
        _project.WriteRetail();
        ((IAsset)position).GetData<PositionData>().Coords = new Vector3(5, 0, 0);
        position.Serialize(SerializationFlags.SaveData);
        var opened = Reopen();
        var read = opened.AssetManager.GetAsset<LevelChunk>(chunk.URI);
        return (read, opened.AssetManager.GetAsset<Position>(position.URI), OverrideStore.PathOf(opened.Overrides.Layers.Single(layer => layer.IsWritable), read));
    }

    // Opened with the watcher running, the way TT Lab opens projects
    private TT_Lab.Project.Project Reopen()
    {
        var opened = _project.Reopen();
        _project.Manager.BuildProjectTree();
        Locator.Current.GetService<ProjectManager>()!.WorkableProject = true;
        return opened;
    }

    private static async Task WaitUntil(Func<bool> condition, int milliseconds = 5000)
    {
        for (var waited = 0; waited < milliseconds && !condition(); waited += 20)
        {
            await Task.Delay(20);
        }
    }

    private static Single XOf(IAsset position) => position.GetData<PositionData>().Coords.X;

    [AvaloniaFact]
    public async Task AnInstanceEditedInItsChunksFileIsReadAgain()
    {
        var (chunk, position) = await Task.Run(OwnChunk);
        var window = ShowEditors();
        Assert.Equal(1f, XOf(position));

        var text = await File.ReadAllTextAsync(chunk.MetadataFile);
        Assert.Contains("\"X\": 1.0", text);
        await File.WriteAllTextAsync(chunk.MetadataFile, text.Replace("\"X\": 1.0", "\"X\": 7.0"));
        await WaitUntil(() => !position.IsLoaded);

        Assert.False(position.IsLoaded);
        Assert.Equal(7f, XOf(position));
        window.Close();
    }

    // What TT Lab changed outside the editors of a chunk they're told to show again: a chunk has no data file, its file is what's looked at
    [AvaloniaFact]
    public async Task EditorsToldAChunkChangedReadItsFile()
    {
        var (chunk, _) = await Task.Run(OwnChunk);
        var window = ShowEditors();
        // Shown by no tab here, the tests have no scenes: what counts as an editor's is what's loaded
        chunk.SetData(new DummyData(chunk));
        Assert.True(chunk.IsLoaded);
        var file = chunk.MetadataFile;
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"Alias\": \"beach\"", "\"Alias\": \"The beach\""));
        AssetFileStamps.Record(file);

        await _editors.ShowChangedAssets([chunk]);

        Assert.Equal("The beach", chunk.Alias);
        Assert.False(chunk.IsLoaded);
        window.Close();
    }

    [AvaloniaFact]
    public async Task WhatTheChunksFileGotOrLostComesAndGoes()
    {
        var (chunk, position) = await Task.Run(OwnChunk);
        var window = ShowEditors();
        var assets = Project.AssetManager;
        var added = new LabURI($"{chunk.URI.ToString()[..chunk.URI.ToString().LastIndexOf('/')]}/Position/Layout_0/Position 1");

        var file = JObject.Parse(await File.ReadAllTextAsync(chunk.MetadataFile));
        var positions = (JArray)file["Layouts"]![0]!["Position"]!;
        var copy = (JObject)positions[0].DeepClone();
        copy["Name"] = "Position 1";
        copy["ID"] = 1;
        positions.Add(copy);
        await File.WriteAllTextAsync(chunk.MetadataFile, file.ToString(Formatting.Indented));
        await WaitUntil(() => assets.DoesAssetExist(added));

        Assert.True(assets.DoesAssetExist(added));
        Assert.Equal(1U, assets.GetAsset(added).ID);

        positions.RemoveAt(1);
        await File.WriteAllTextAsync(chunk.MetadataFile, file.ToString(Formatting.Indented));
        await WaitUntil(() => !assets.DoesAssetExist(added));

        Assert.False(assets.DoesAssetExist(added));
        Assert.True(assets.DoesAssetExist(position.URI));
        window.Close();
    }

    [AvaloniaFact]
    public async Task AnEntryEditedInTheChunksOverrideIsReadAgain()
    {
        var (_, position, path) = await Task.Run(GameChunk);
        var window = ShowEditors();
        Assert.Equal(5f, XOf(position));

        var text = await File.ReadAllTextAsync(path);
        Assert.Contains("5.0", text);
        await File.WriteAllTextAsync(path, text.Replace("5.0", "6.0"));
        await WaitUntil(() => !position.IsLoaded);

        Assert.Equal(6f, XOf(position));

        File.Delete(path);
        await WaitUntil(() => !position.IsLoaded);

        Assert.Equal(1f, XOf(position));
        window.Close();
    }

    [AvaloniaFact]
    public async Task WhatTheChunksOverrideGotOrLostComesAndGoes()
    {
        var (chunk, position, path) = await Task.Run(GameChunk);
        var window = ShowEditors();
        var assets = Project.AssetManager;
        var uri = new LabURI($"res://Test/PS2/{Beach}/Position/Layout_0/Position 1");
        var file = OverrideFile.Read(path);
        file.Added.Add(new AddedElement
        {
            Kind = nameof(Position), Layout = 0, Name = "Position 1", Id = 1, Uri = uri, Package = Project.BasePackage.URI, Extends = Project.Ps2Package.URI,
            Data = JObject.Parse(JsonConvert.SerializeObject(new PositionData(position) { Coords = new Vector3(9, 0, 0) }))
        });
        file.Write(path);
        await WaitUntil(() => assets.DoesAssetExist(uri));

        Assert.True(assets.DoesAssetExist(uri));
        Assert.Equal(9f, XOf(assets.GetAsset(uri)));
        Assert.Equal(Project.Ps2Package.URI, assets.GetAsset(uri).Extends);

        file.Added.Clear();
        file.Write(path);
        await WaitUntil(() => !assets.DoesAssetExist(uri));

        Assert.False(assets.DoesAssetExist(uri));
        _ = chunk;
        window.Close();
    }
}
