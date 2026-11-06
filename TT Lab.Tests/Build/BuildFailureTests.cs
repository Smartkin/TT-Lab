using Avalonia.Headless.XUnit;
using Splat;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Common;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Build;

// A chunk that couldn't be written stopped the build without a word in debug builds: the build's task threw into nothing and the
// project was never handed back. Failures now name what failed and where (left out chunks never built: DiscArchiveTests)
[Collection(ProjectCollection.Name)]
public sealed class BuildFailureTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private LevelChunk AddChunk(string path)
    {
        return _project.Add(new LevelChunk { AdditionalPath = path }, path.Split('/')[^1]);
    }

    [Fact]
    public void FailuresAreReportedOneLineEach()
    {
        var single = ProjectManager.BuildFailureLines("Error building", new BuildException("Rock of beach", new InvalidOperationException("broken")));
        Assert.Equal(["Error building: Rock of beach: broken"], single);

        var chunks = Enumerable.Range(0, 7).Select(i => (Exception)new BuildException($"AI Navigation Position 0 of chunk{i}", new InvalidDataException("no Radius"))).ToList();
        var lines = ProjectManager.BuildFailureLines("Error building", new AggregateException(chunks));

        Assert.Equal("Error building, 7 chunks failed:", lines[0]);
        Assert.Equal("  AI Navigation Position 0 of chunk0: no Radius", lines[1]);
        Assert.Equal(7, lines.Count);
        Assert.Equal("  and 2 more, all of them are in the session log", lines[^1]);
    }

    [AvaloniaFact]
    public async Task AFailingBuildHandsTheProjectBack()
    {
        var manager = Locator.Current.GetService<ProjectManager>()!;
        manager.WorkableProject = true;
        using var release = new ManualResetEventSlim();

        manager.RunBuild("Error building", _ =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            throw new BuildException("Rock of beach", new InvalidOperationException("broken"));
        });

        Assert.False(manager.WorkableProject);
        release.Set();
        for (var i = 0; i < 250 && !manager.WorkableProject; i++)
        {
            await Task.Delay(20);
        }

        Assert.True(manager.WorkableProject);
    }

    // The AI positions of a project made before their W got named Radius had FloatArg, every chunk with one failed on it
    [Fact]
    public void AChunkThatFailsNamesTheAssetAndItsFile()
    {
        var beach = AddChunk("levels/earth/hub/beach");
        var position = _project.Add(new AiPosition { Chunk = beach.AdditionalPath!, LayoutID = 6 }, "AI Navigation Position 0");
        position.SetData(new AiPositionData(position) { Coords = new Vector3(1, 2, 3), Radius = 1 });
        position.Serialize(SerializationFlags.SaveData);
        File.WriteAllText(position.FullDataPath, File.ReadAllText(position.FullDataPath).Replace("\"Radius\"", "\"FloatArg\""));
        beach.ChunkResources.Add(position.URI);
        var outputs = new[] { Path.Combine(_project.Root, "out", "beach.rm2"), Path.Combine(_project.Root, "out", "beach.sm2") };
        Directory.CreateDirectory(Path.GetDirectoryName(outputs[0])!);
        var cache = BuildCache.Load(_project.Project.ProjectPath, _project.AssetManager);

        var failure = Assert.Throws<BuildException>(() => _project.Project.WriteChunk(new PS2ItemFactory(), cache, beach, outputs, false));

        Assert.Equal("AI Navigation Position 0 of beach", failure.What);
        Assert.Contains($"{TT_Lab.Assets.Chunks.EmbeddedAssets.PlaceOf(position)} in ", failure.Message);
        Assert.Contains("can't be read", failure.Message);
        Assert.Contains("Required property 'Radius' not found", failure.Message);
        Assert.False(File.Exists(outputs[0]));
    }
}
