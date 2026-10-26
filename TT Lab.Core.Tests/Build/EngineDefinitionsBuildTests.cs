using System.Collections.Concurrent;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Engine;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using CollisionTriangle = TT_Lab.AssetData.Instance.Collision.CollisionTriangle;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using IndexedFace = TT_Lab.AssetData.Graphics.SubModels.IndexedFace;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Build;

// A PS2 chunk's file keeps the AgentLab definitions its scripts compiled with (the build cache's agentlab:PS2): it's built again once the
// engine's additions change what scripts compile to, not when only their descriptions change, an Xbox chunk never is
[Collection(ProjectCollection.Name)]
public sealed class EngineDefinitionsBuildTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly Dictionary<LabURI, CollisionSurface> _surfaces = new();

    public void Dispose()
    {
        _project.Project.AgentLab.Dispose();
        _project.Dispose();
    }

    private TT_Lab.Project.Project Project => _project.Project;

    private string AdditionsPath => Path.Combine(Project.ProjectPath, EngineFolder.FolderName, EngineFolder.AgentLabFile);

    // A level chunk of the version of a scenery of a triangle of collision and its particles
    private LevelChunk MakeChunk(GamePlatform platform, string name)
    {
        var (global, package) = platform == GamePlatform.PS2 ? (Project.GlobalPackagePS2, Project.Ps2Package) : (Project.GlobalPackageXbox, Project.XboxPackage);
        global.Enabled = true;
        package.Enabled = true;
        var path = $"levels/earth/{name}";
        var chunk = _project.Add(new LevelChunk { AdditionalPath = path }, name, package: package);
        _project.GetFolder(package, "levels", "earth", name).AddChild(chunk);

        var scenery = _project.Add(new Scenery { Chunk = path }, "Scenery", package: package);
        var collision = new Collision { Package = package.URI, Chunk = path, InvariantName = "Collision", Alias = "Collision", IsInternal = true, InternalOwner = scenery };
        var collisionData = new CollisionData(collision);
        collisionData.Vertexes.AddRange([new Vector4(0, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(0, 0, 1, 1)]);
        collisionData.Triangles.Add(new CollisionTriangle { Face = new IndexedFace(0, 1, 2), Surface = SurfaceOf(global).URI });
        collision.SetData(collisionData);
        _project.AssetManager.AddAsset(collision);
        scenery.SetData(new SceneryData(scenery) { Collision = collision.URI });
        chunk.ChunkResources.Add(scenery.URI);
        var particles = _project.Add(new Particles { Chunk = path }, "Particles", Constants.LEVEL_PARTICLES_ITEM, package);
        particles.SetData(new ParticleData(particles));
        chunk.ChunkResources.Add(particles.URI);
        return chunk;
    }

    private CollisionSurface SurfaceOf(Package global)
    {
        if (!_surfaces.TryGetValue(global.URI, out var surface))
        {
            _surfaces[global.URI] = surface = _project.Add(new CollisionSurface { Chunk = "default" }, "Floor", 0, global);
            surface.SetData(new CollisionSurfaceData(surface));
        }

        return surface;
    }

    // Which of the chunks were built and not kept as the last build left them
    private List<string> Build(params LevelChunk[] chunks)
    {
        var kept = new ConcurrentQueue<string>();
        void Listen(string line, Log.LogType type)
        {
            foreach (var chunk in chunks.Where(chunk => line.EndsWith($"{chunk.Alias} didn't change since the last build, keeping it", StringComparison.Ordinal)))
            {
                kept.Enqueue(chunk.Alias);
            }
        }

        Log.LineWritten += Listen;
        try
        {
            foreach (var chunk in chunks)
            {
                Project.PackChunk(chunk.URI);
            }
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        return chunks.Select(chunk => chunk.Alias).Except(kept).ToList();
    }

    [Fact]
    public void ThePs2ChunksAreBuiltAgainOnceTheEnginesAdditionsChangeAndTheXboxOnesArent()
    {
        _project.BuildProjectTree(Path.Combine(Project.Ps2Package.Name, "levels", "earth", "ps2beach"), Path.Combine(Project.XboxPackage.Name, "levels", "earth", "xboxbeach"));
        var ps2 = MakeChunk(GamePlatform.PS2, "ps2beach");
        var xbox = MakeChunk(GamePlatform.Xbox, "xboxbeach");
        // Written like a project that was saved, nothing loaded: loaded assets count as changed
        Project.Serialize();

        Assert.Equal(["ps2beach", "xboxbeach"], Build(ps2, xbox));
        Assert.Empty(Build(ps2, xbox));

        Directory.CreateDirectory(Path.GetDirectoryName(AdditionsPath)!);
        File.WriteAllText(AdditionsPath, FakeEngine.AgentLabAdditions);
        Assert.Equal(["ps2beach"], Build(ps2, xbox));
        Assert.Empty(Build(ps2, xbox));

        // A description only shows in hovers: every PS2 chunk was built again for one (the engine check: 135 chunks, 680 s)
        File.WriteAllText(AdditionsPath, FakeEngine.AgentLabAdditions.Replace("Spawns moon rocks", "Spawns rocks of the moon"));
        Assert.Empty(Build(ps2, xbox));
        File.WriteAllText(AdditionsPath, FakeEngine.AgentLabAdditions.Replace("SetMoonGravity", "SetLunarGravity"));
        Assert.Equal(["ps2beach"], Build(ps2, xbox));

        // Additions that don't merge are the game's definitions, which the chunk was first built with
        File.WriteAllText(AdditionsPath, "{ \"CommandMap\": { \"645\": { \"Name\": \"TakeOver\" } } }");
        Assert.Equal(["ps2beach"], Build(ps2, xbox));
        File.Delete(AdditionsPath);
        Assert.Empty(Build(ps2, xbox));
    }
}
