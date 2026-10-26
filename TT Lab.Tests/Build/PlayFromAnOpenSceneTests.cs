using Avalonia.Headless.XUnit;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Pcsx2;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Build;

// Play starts from the chunk's open scene, whose document loads every resource of the chunk: loaded data counted as changed, and Play built
// the start chunk again every time (12 s for the beach). What open editors show without an unsaved change of it counts as its files
[Collection(ProjectCollection.Name)]
public sealed class PlayFromAnOpenSceneTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly TestEditors _editors = new(showsPanel: false);

    public void Dispose()
    {
        _editors.Dispose();
        _project.Dispose();
    }

    // Which of the chunks Play builds didn't keep the last build's files
    private List<string> Played(LevelChunk chunk) => BuiltChunks.Playing(_project.Project, Pcsx2Service.ChunkWithLinks(chunk));

    // Kept with its scene open and unchanged, built again once the scene has an unsaved change, then once more after it's undone (that build
    // had the change) and kept again
    [AvaloniaFact]
    public async Task ThePlayedChunkIsKeptWithItsSceneOpenUntilTheSceneHasAnUnsavedChange()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var beach = chunks.Make("beach").Levels["beach"];
        chunks.Saved();
        Assert.Equal(["beach"], Played(beach));
        Assert.Empty(Played(beach));

        var scenes = _editors.Editors.ScenesEditorsViewModel;
        scenes.OpenEditor(beach);
        var tab = scenes.Tabs.Single(tab => tab.EditableResource == beach.URI);
        await TestEditors.WaitUntil(() => tab.IsLoaded);
        Assert.True(tab.IsLoaded);
        Assert.All(beach.ChunkResources.Select(_project.AssetManager.GetAsset), resource => Assert.True(resource.IsLoaded, resource.Name));
        Assert.Empty(Played(beach));

        var document = tab.Document!;
        var particles = beach.ChunkResources.Select(_project.AssetManager.GetAsset).OfType<Particles>().Single();
        var systems = document.PropertyGraph.Find($"Root.ChunkResources[{beach.ChunkResources.IndexOf(particles.URI)}][data].AssetData.ParticleSystems")!;
        systems.InsertElement(0, new ParticleSystem { Name = "SPARK" });
        Assert.True(document.IsDirty);
        Assert.Equal(["beach"], Played(beach));

        document.Undo();
        Assert.False(document.IsDirty);
        Assert.Equal(["beach"], Played(beach));
        Assert.Empty(Played(beach));

        scenes.TabsFactory.CloseDockable(tab);
        await TestEditors.WaitUntil(() => !scenes.Tabs.Contains(tab));
    }
}
