using Avalonia.Headless.XUnit;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Pcsx2;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Build;

// Play starts from the chunk's open scene, whose document loads every resource of the chunk: loaded data counted as changed, and Play built
// the start chunk again every time (12 s for the beach). What open editors show counts as its files while it has no edit they don't
[Collection(ProjectCollection.Name)]
public sealed class PlayFromAnOpenSceneTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly TestEditors _editors = new(showsPanel: false);

    // Open the way TT Lab has a project, whose editors let go of the data they no longer show once they close
    public PlayFromAnOpenSceneTests() => _project.Manager.WorkableProject = true;

    public void Dispose()
    {
        _editors.Dispose();
        _project.Dispose();
    }

    // Which of the chunks didn't keep the last build's files as Play built the start chunk, its links and the version's default chunk
    private List<string> Played(LevelChunk start, params LevelChunk[] chunks) => BuiltChunks.Playing(_project.Project, Pcsx2Service.ChunkWithLinks(start), chunks);

    // Kept with its scene open and unchanged, built again while the scene has an edit, undone or not, until it's saved, once more then (what
    // was built before counts as changed) and kept again
    [AvaloniaFact]
    public async Task ThePlayedChunkIsKeptWithItsSceneOpenUntilTheSceneEditsIt()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var beach = chunks.Make("beach").Levels["beach"];
        chunks.Saved();
        Assert.Equal(["beach"], Played(beach, beach));
        Assert.Empty(Played(beach, beach));

        var scenes = _editors.Editors.ScenesEditorsViewModel;
        scenes.OpenEditor(beach);
        var tab = scenes.Tabs.Single(tab => tab.EditableResource == beach.URI);
        await TestEditors.WaitUntil(() => tab.IsLoaded);
        Assert.True(tab.IsLoaded);
        Assert.All(beach.ChunkResources.Select(_project.AssetManager.GetAsset), resource => Assert.True(resource.IsLoaded, resource.Name));
        Assert.Empty(Played(beach, beach));

        var document = tab.Document!;
        var particles = beach.ChunkResources.Select(_project.AssetManager.GetAsset).OfType<Particles>().Single();
        var systems = document.PropertyGraph.Find($"Root.ChunkResources[{beach.ChunkResources.IndexOf(particles.URI)}][data].AssetData.ParticleSystems")!;
        systems.InsertElement(0, new ParticleSystem { Name = "SPARK" });
        Assert.True(document.IsDirty);
        Assert.Equal(["beach"], Played(beach, beach));

        // Undone, the scene is where it was saved, but another editor sharing the data can have saved the edit before (the next test)
        document.Undo();
        Assert.False(document.IsDirty);
        Assert.Equal(["beach"], Played(beach, beach));
        tab.SaveTab();
        Assert.Equal(["beach"], Played(beach, beach));
        Assert.Empty(Played(beach, beach));

        scenes.TabsFactory.CloseDockable(tab);
        await TestEditors.WaitUntil(() => !scenes.Tabs.Contains(tab));
    }

    // The default chunk's scene and its particles' own editor share the particles' data. Edited in the scene, saved by the particles' editor
    // and undone in the scene, both are where they were saved while the data isn't what its file has: the default chunk is built of the data
    // as changed, and once both editors close of the file, which has the edit, then kept. Recorded by the file's fingerprint, it was kept
    // without the edit
    [AvaloniaFact]
    public async Task AnEditSavedByAnotherEditorAndUndoneCountsAsChanged()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var (defaultChunk, levels) = chunks.Make("beach");
        var beach = levels["beach"];
        chunks.Saved();
        Assert.Equal(["default", "beach"], Played(beach, defaultChunk, beach));
        Assert.Empty(Played(beach, defaultChunk, beach));

        var scenes = _editors.Editors.ScenesEditorsViewModel;
        scenes.OpenEditor(defaultChunk);
        var scene = scenes.Tabs.Single(tab => tab.EditableResource == defaultChunk.URI);
        await TestEditors.WaitUntil(() => scene.IsLoaded);
        Assert.True(scene.IsLoaded);
        var particles = defaultChunk.ChunkResources.Select(_project.AssetManager.GetAsset).OfType<Particles>().Single();
        var own = await _editors.Open(particles);
        Assert.Empty(Played(beach, defaultChunk, beach));

        var systems = scene.Document!.PropertyGraph.Find($"Root.ChunkResources[{defaultChunk.ChunkResources.IndexOf(particles.URI)}][data].AssetData.ParticleSystems")!;
        systems.InsertElement(0, new ParticleSystem { Name = "SPARK" });
        own.SaveTab();
        scene.Document.Undo();
        Assert.False(scene.Document.IsDirty);
        Assert.False(own.Document!.IsDirty);
        Assert.Equal(["default"], Played(beach, defaultChunk, beach));
        Assert.Equal(["default"], Played(beach, defaultChunk, beach));

        var resources = _editors.Editors.ResourcesEditorsViewModel;
        scenes.TabsFactory.CloseDockable(scene);
        resources.TabsFactory.CloseDockable(own);
        await TestEditors.WaitUntil(() => !scenes.Tabs.Contains(scene) && !resources.Tabs.Contains(own) && !particles.IsLoaded);
        Assert.False(particles.IsLoaded);
        Assert.Equal(["SPARK"], ((IAsset)particles).GetData<ParticleData>().ParticleSystems.Select(system => system.Name));
        particles.UnloadData();
        Assert.Equal(["default"], Played(beach, defaultChunk, beach));
        Assert.Empty(Played(beach, defaultChunk, beach));
    }
}
