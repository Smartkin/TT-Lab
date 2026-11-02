using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Assets;

// What the project's override of a game's asset has of its own, what the project tree marks: values, a data file of other bytes than the
// game's (an identical one isn't the project's own), a chunk's own values
[Collection(ProjectCollection.Name)]
public sealed class OverrideMarksTests : IDisposable
{
    private readonly TestProject _project = new(legacy: false);

    public void Dispose() => _project.Dispose();

    [Fact]
    public void TheMarksAreWhatTheOverrideHasOfItsOwn()
    {
        var graph = _project.Add(new BehaviourGraph(), "COM_CRAB", 0x11);
        graph.SetData(new BehaviourGraphData(graph) { Graph = "behaviour COM_CRAB {}" });
        var crab = _project.Add(new GameObject(), "Crab", 0x10);
        crab.SetData(new GameObjectData(crab) { Name = "CRAB", ExitPointCount = 2 });
        var beach = _project.Add(new LevelChunk { AdditionalPath = "levels/earth/hub/beach" }, "beach", 0, _project.Project.Ps2Package);
        _project.WriteRetail();
        Assert.Equal(OverrideKinds.None, OverrideMarks.Of(graph));

        ((IAsset)graph).GetData<BehaviourGraphData>().Graph = "behaviour COM_CRAB { state Walk {} }";
        graph.Save();
        Assert.Equal(OverrideKinds.DataFile, OverrideMarks.Of(graph));

        // The game's bytes again: the data file stays for Blender to edit, it's nothing of the project's own
        ((IAsset)graph).GetData<BehaviourGraphData>().Graph = "behaviour COM_CRAB {}";
        graph.Save();
        Assert.NotNull(_project.Project.Overrides.ReplacementPath(graph));
        Assert.Equal(OverrideKinds.None, OverrideMarks.Of(graph));
        graph.Alias = "Crab's behaviour";
        graph.Save();
        Assert.Equal(OverrideKinds.Values, OverrideMarks.Of(graph));

        beach.Overrides.Add(new AssetOverride { Asset = crab.URI, Values = new SortedDictionary<string, JToken>(StringComparer.Ordinal) { ["AssetData.ExitPointCount"] = 4 } });
        beach.Serialize();
        Assert.Equal(OverrideKinds.ChunkValues, OverrideMarks.Of(beach));
        beach.Alias = "Beach";
        beach.Serialize();
        Assert.Equal(OverrideKinds.Values | OverrideKinds.ChunkValues, OverrideMarks.Of(beach));
        Assert.Equal("values and chunk's own values", OverrideMarks.Describe(OverrideMarks.Of(beach)));
        Assert.Equal("values, data file and chunk's own values", OverrideMarks.Describe(OverrideKinds.Values | OverrideKinds.DataFile | OverrideKinds.ChunkValues));
    }

    // Without reading big data files (the project tree's listing) a data file of another length than the game's is the project's own, one of
    // its length whose bytes weren't compared yet is read when it's small and taken for the game's when it's big, like the copy of a model
    // Blender edits, unread (IsUnread) until something compares it; what the writer wrote it compared
    [Fact]
    public void TheMarksWithoutReadingBigFilesReadOnlySmallOnes()
    {
        var small = AddGraph("COM_SMALL", 0x11, 0);
        var big = AddGraph("COM_BIG", 0x12, 300 * 1024);
        _project.WriteRetail();
        foreach (var graph in new[] { small, big })
        {
            var data = ((IAsset)graph).GetData<BehaviourGraphData>();
            data.Graph = data.Graph.Replace("// a", "// b");
            graph.Save();
            Assert.Equal(OverrideKinds.DataFile, OverrideMarks.Of(graph, readsBigFiles: false));
            // Written again outside TT Lab, nothing compared it
            var replacement = _project.Project.Overrides.ReplacementPath(graph)!;
            File.SetLastWriteTimeUtc(replacement, File.GetLastWriteTimeUtc(replacement).AddMinutes(1));
        }

        Assert.Equal(OverrideKinds.DataFile, OverrideMarks.Of(small, readsBigFiles: false));
        Assert.False(OverrideMarks.IsUnread(small));
        Assert.Equal(OverrideKinds.None, OverrideMarks.Of(big, readsBigFiles: false));
        // Taken for the game's unread, which comparing it settles
        Assert.True(OverrideMarks.IsUnread(big));
        Assert.Equal(OverrideKinds.DataFile, OverrideMarks.Of(big));
        Assert.False(OverrideMarks.IsUnread(big));
        Assert.Equal(OverrideKinds.DataFile, OverrideMarks.Of(big, readsBigFiles: false));

        var bigReplacement = _project.Project.Overrides.ReplacementPath(big)!;
        File.WriteAllText(bigReplacement, File.ReadAllText(bigReplacement).Replace("// b", "// a").TrimEnd());
        Assert.Equal(OverrideKinds.DataFile, OverrideMarks.Of(big, readsBigFiles: false));
    }

    private BehaviourGraph AddGraph(string name, UInt32 id, int padding)
    {
        var graph = _project.Add(new BehaviourGraph(), name, id);
        graph.SetData(new BehaviourGraphData(graph) { Graph = $"behaviour {name} {{}}\n// a{new string(' ', padding)}" });
        return graph;
    }
}
