using TT_Lab.AssetData;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces;
using CollisionTriangle = TT_Lab.AssetData.Instance.Collision.CollisionTriangle;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using IndexedFace = TT_Lab.AssetData.Graphics.SubModels.IndexedFace;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Support;

/// <summary>
/// Chunks of a test project that build: a version's default chunk and level chunks under levels/earth of a scenery of one triangle of
/// collision, links and particles without any, files unpacking reads like the game's. <see cref="Saved"/> writes the project like TT Lab
/// saves it
/// </summary>
public sealed class TestChunks(TestProject project, GamePlatform platform)
{
    private CollisionSurface? _surface;

    public Package Global => platform == GamePlatform.PS2 ? project.Project.GlobalPackagePS2 : project.Project.GlobalPackageXbox;

    public Package Package => platform == GamePlatform.PS2 ? project.Project.Ps2Package : project.Project.XboxPackage;

    /// <summary>
    /// The version's default chunk and its level chunks of the names, their folders in the project's tree
    /// </summary>
    public (LevelChunk Default, Dictionary<string, LevelChunk> Levels) Make(params string[] levels)
    {
        Global.Enabled = true;
        Package.Enabled = true;
        project.BuildProjectTree([Path.Combine(Global.Name, "Startup"), ..levels.Select(level => Path.Combine(Package.Name, "levels", "earth", level))]);
        var defaultChunk = project.Add(new LevelChunk { AdditionalPath = "startup/default" }, "default", package: Global);
        project.GetFolder(Global, "Startup").AddChild(defaultChunk);
        defaultChunk.ChunkResources.Add(AddParticles(Global, "startup/default").URI);
        var chunks = new Dictionary<string, LevelChunk>();
        foreach (var name in levels)
        {
            var chunk = MakeLevel($"levels/earth/{name}", Package);
            project.GetFolder(Package, "levels", "earth", name).AddChild(chunk);
            chunks[name] = chunk;
        }

        return (defaultChunk, chunks);
    }

    /// <summary>
    /// A level chunk at the path in the package, named after its last folder: a scenery of one triangle of collision on the surface (the
    /// version's default chunk's floor when none is given), links and particles without any. Not put into the project's tree
    /// </summary>
    internal LevelChunk MakeLevel(string path, Package package, CollisionSurface? surface = null)
    {
        var chunk = project.Add(new LevelChunk { AdditionalPath = path }, path.Split('/')[^1], package: package);
        chunk.ChunkResources.Add(AddScenery(path, package, surface ?? Surface()).URI);
        chunk.ChunkResources.Add(AddLinks(path, package).URI);
        chunk.ChunkResources.Add(AddParticles(package, path).URI);
        return chunk;
    }

    /// <summary>
    /// The project written the way TT Lab saves it, nothing loaded after
    /// </summary>
    public void Saved() => project.Project.Serialize();

    /// <summary>
    /// A file the build wrote, read with the game's reader of it
    /// </summary>
    public static T Read<T>(string path) where T : ITwinSection, new()
    {
        var section = new T();
        using var reader = new BinaryReader(File.OpenRead(path));
        section.Read(reader, (int)reader.BaseStream.Length);
        return section;
    }

    private Particles AddParticles(Package package, string chunk)
    {
        var particles = project.Add(new Particles { Chunk = chunk }, "Particles", Constants.LEVEL_PARTICLES_ITEM, package);
        particles.SetData(new ParticleData(particles));
        return particles;
    }

    // No links, what unpacking needs of a scenery file to read
    private ChunkLinks AddLinks(string chunk, Package package)
    {
        var links = project.Add(new ChunkLinks { Chunk = chunk }, "Chunk Links", Constants.SCENERY_LINK_ITEM, package);
        links.SetData(new ChunkLinksData(links));
        return links;
    }

    private Scenery AddScenery(string chunk, Package package, CollisionSurface surface)
    {
        var scenery = project.Add(new Scenery { Chunk = chunk }, "Scenery", package: package);
        var collision = new Collision { Package = package.URI, Chunk = chunk, InvariantName = "Collision", Alias = "Collision", IsInternal = true, InternalOwner = scenery };
        var collisionData = new CollisionData(collision);
        collisionData.Vertexes.AddRange([new Vector4(0, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(0, 0, 1, 1)]);
        collisionData.Triangles.Add(new CollisionTriangle { Face = new IndexedFace(0, 1, 2), Surface = surface.URI });
        collision.SetData(collisionData);
        project.AssetManager.AddAsset(collision);
        scenery.SetData(new SceneryData(scenery) { Collision = collision.URI });
        return scenery;
    }

    private CollisionSurface Surface()
    {
        if (_surface == null)
        {
            _surface = project.Add(new CollisionSurface { Chunk = "default" }, "Floor", 0, Global);
            _surface.SetData(new CollisionSurfaceData(_surface));
        }

        return _surface;
    }
}
