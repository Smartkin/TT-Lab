using System.Collections.Concurrent;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Pcsx2;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Build;

// Play and Reload read the start chunk's links before they build it: read into the links' asset, the build took them for changed (data loaded
// when a build starts can have unsaved changes) and built the start chunk again on every Play and Reload, 12 s for the beach
[Collection(ProjectCollection.Name)]
public sealed class PlayStartChunkTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    // Which of the chunks Play's build built and didn't keep as the last build left them
    private List<string> Built(List<LevelChunk> chunks)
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
            Pcsx2Service.BuildChunks(_project.Project, chunks);
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        return chunks.Select(chunk => chunk.Alias).Except(kept).ToList();
    }

    [Fact]
    public void PlayingAgainKeepsTheStartChunkAndTheChunksItLinks()
    {
        var chunks = new TestChunks(_project, GamePlatform.PS2);
        var (_, levels) = chunks.Make("beach", "huba");
        var (beach, huba) = (levels["beach"], levels["huba"]);
        var links = beach.ChunkResources.Select(_project.AssetManager.GetAsset).OfType<ChunkLinks>().Single();
        ((IAsset)links).GetData<ChunkLinksData>().Links.Add(new ChunkLink { Path = huba.URI });
        chunks.Saved();

        var played = Pcsx2Service.ChunkWithLinks(beach);
        Assert.Equal([beach, huba], played);
        Assert.False(links.IsLoaded);
        Assert.Equal(["beach", "huba"], Built(played));

        Assert.Empty(Built(Pcsx2Service.ChunkWithLinks(beach)));

        // An editor's loaded links are what Play reads, unsaved changes and all
        ((IAsset)links).GetData<ChunkLinksData>().Links.Clear();
        Assert.Equal([beach], Pcsx2Service.ChunkWithLinks(beach));
        Assert.True(links.IsLoaded);
    }
}
