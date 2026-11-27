using TT_Lab.AssetData.Graphics;
using TT_Lab.AssetData.Graphics.Shaders;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Discs;
using TT_Lab.Mods;
using Twinsanity.TwinsanityInterchange.Common;
using Material = TT_Lab.Assets.Graphics.Material;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Implementations.PS2;
using Twinsanity.TwinsanityInterchange.Implementations.Xbox;
using Twinsanity.TwinsanityInterchange.Interfaces;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Support;

/// <summary>
/// A release's disc of made-up game files TT Lab unpacks and builds (<see cref="FakeDisc"/>): the version's default chunk with its particles
/// and a level, levels/earth/beach, of a scenery of one triangle of collision, as a test project of <see cref="TestChunks"/> builds them, then
/// the startup's level select and a language's text, and the release's record of them. Made with a test project of its own, so no other may
/// be open while it's made. Deleted with it
/// </summary>
public sealed class FakeRelease : IDisposable
{
    public const string LevelSelect = "\"beach\"\t\"\"\t\"levels\\earth\\beach\"\r\n";
    public const string Text = "Hello~World";

    private FakeRelease(FakeDisc disc, ReleaseRecord record)
    {
        Disc = disc;
        Record = record;
    }

    public FakeDisc Disc { get; }

    public string Folder => Disc.Folder;

    public GamePlatform Platform => Disc.Platform;

    internal ReleaseRecord Record { get; }

    internal DetectedRelease Detected => new(Platform, Record.Id, Record.Name, Record.Executable, Record.ExecutableSha256);

    public static FakeRelease Make(GamePlatform platform = GamePlatform.PS2) => Make(platform, ["beach"]);

    /// <param name="levels">The levels under levels/earth, of a scenery of one triangle of collision each</param>
    /// <param name="fill">Puts the game's items into a chunk's resource file before it goes on the disc, by the level's name ("Default" for the
    /// default chunk)</param>
    /// <param name="prepare">Makes assets of the test project before it's built (its levels by their names), whose files go on the disc</param>
    /// <param name="executable">The executable in place of the made-up one (of the PAL release's CRC, Xbox PAL's certificate)</param>
    public static FakeRelease Make(GamePlatform platform, string[] levels, Action<string, ITwinSection>? fill = null,
        Action<TestProject, TestChunks, IReadOnlyDictionary<string, LevelChunk>>? prepare = null, byte[]? executable = null)
    {
        var disc = executable == null
            ? new FakeDisc(platform)
            : new FakeDisc(platform, platform == GamePlatform.Xbox ? DiscRelease.XboxPal : DiscRelease.Ps2Pal101, executable: executable);
        try
        {
            using (var project = new TestProject())
            {
                var chunks = new TestChunks(project, platform);
                var (defaultChunk, made) = chunks.Make(levels);
                UseDefaultParticles(project, chunks.Global, defaultChunk);
                UseDefaultSurfaces(project, defaultChunk);
                prepare?.Invoke(project, chunks, made);
                var files = project.Project.BuildFiles(platform, CancellationToken.None);
                // The startup's files first, like the game's archive: the chunk an item is first found in has its asset
                foreach (var file in Directory.EnumerateFiles(files, "*", SearchOption.AllDirectories)
                             .OrderBy(file => Path.GetRelativePath(files, file).StartsWith("Startup", StringComparison.Ordinal) ? 0 : 1)
                             .ThenBy(file => file, StringComparer.Ordinal))
                {
                    var path = Path.GetRelativePath(files, file).Replace(Path.DirectorySeparatorChar, '\\');
                    if (fill == null || Path.GetExtension(file) is not (".rm2" or ".rmx"))
                    {
                        disc.Add(path, File.ReadAllBytes(file));
                        continue;
                    }

                    var name = Path.GetFileNameWithoutExtension(file);
                    ITwinSection chunk = (platform, name) switch
                    {
                        (GamePlatform.PS2, "Default") => TestChunks.Read<PS2Default>(file),
                        (GamePlatform.PS2, _) => TestChunks.Read<PS2AnyTwinsanityRM2>(file),
                        (_, "Default") => TestChunks.Read<XboxDefault>(file),
                        _ => TestChunks.Read<XboxAnyTwinsanityRMX>(file)
                    };
                    fill(name, chunk);
                    disc.Add(path, chunk);
                }
            }

            disc.AddText("Startup\\LevelSelect.txt", LevelSelect).AddText("Language\\English\\Text.txt", Text);
            using var source = DiscSource.Open(disc.Folder);
            return new FakeRelease(disc, DiscRelease.Record(source));
        }
        catch
        {
            disc.Dispose();
            throw;
        }
    }

    // The default chunk's particles are the game's default particle data, which brings its three texture pages and their materials along
    private static void UseDefaultParticles(TestProject project, Package global, LevelChunk defaultChunk)
    {
        foreach (var particles in defaultChunk.ChunkResources.Select(project.AssetManager.GetAsset).OfType<Particles>().ToList())
        {
            defaultChunk.ChunkResources.Remove(particles.URI);
            project.AssetManager.RemoveAsset(particles);
        }

        var pages = new List<(Texture Texture, Material Material)>();
        for (var page = 0; page < 3; page++)
        {
            var texture = project.Add(new Texture { Chunk = "startup/default" }, $"Page {page}", 0, global);
            texture.SetData(TextureData.CreateSolidColor(texture, 16, 0xFF000000u | (uint)(0x40 * (page + 1))));
            var material = project.Add(new Material { Chunk = "startup/default" }, $"Page {page} material", 0, global);
            material.SetData(new MaterialData(material)
            {
                Name = $"Page {page} material",
                RenderBucket = 22,
                Shaders = [new LabShader { ShaderType = TwinShader.Type.StandardUnlit, TxtMapping = TwinShader.TextureMapping.ON, TextureId = texture.URI }]
            });
            pages.Add((texture, material));
        }

        var defaults = project.Add(new DefaultParticles { Chunk = "startup/default" }, "Default Particles", Constants.LEVEL_PARTICLES_ITEM, global);
        defaults.SetData(new DefaultParticleData(defaults)
        {
            TextureIDs = pages.Select(page => page.Texture.URI).ToList(),
            MaterialIDs = pages.Select(page => page.Material.URI).ToList(),
            DecalTextureID = pages[0].Texture.URI,
            DecalMaterialID = pages[0].Material.URI
        });
        defaultChunk.ChunkResources.Add(defaults.URI);
    }

    // The levels' collision finds its surfaces among the default chunk's (its layout 7, numbered from 0), where unpacking reads them from
    private static void UseDefaultSurfaces(TestProject project, LevelChunk defaultChunk)
    {
        var assets = project.AssetManager;
        foreach (var surface in assets.GetAllAssetsOf<CollisionSurface>().ToList())
        {
            var used = surface.URI;
            assets.RemoveAsset(surface);
            surface.Chunk = defaultChunk.AdditionalPath!;
            surface.LayoutID = 7;
            surface.RegenerateUri();
            assets.AddAsset(surface);
            defaultChunk.ChunkResources.Add(surface.URI);
            foreach (var collision in assets.GetAllAssetsOf<Collision>())
            {
                foreach (var triangle in ((IAsset)collision).GetData<CollisionData>().Triangles.Where(triangle => triangle.Surface == used))
                {
                    triangle.Surface = surface.URI;
                }
            }
        }
    }

    public void Dispose() => Disc.Dispose();
}
