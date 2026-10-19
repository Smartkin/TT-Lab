using Avalonia.Headless.XUnit;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Attributes;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;

namespace TT_Lab.Tests.Editor;

// A link's browse scope is the core's LinkScope: what the link's browser offers of the asset's chunk or of the whole project
[Collection(ProjectCollection.Name)]
public sealed class LinkScopeTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    private ObjectInstance AddInstance(string chunk, string name)
    {
        var instance = _project.Add(new ObjectInstance { Chunk = chunk, LayoutID = 0 }, name);
        instance.SetData(new ObjectInstanceData(instance));
        return instance;
    }

    [AvaloniaFact]
    public void ALinkBrowsesWhatItsScopeHas()
    {
        var own = AddInstance("levels/test", "Own");
        var neighbour = AddInstance("levels/test", "Neighbour");
        var elsewhere = AddInstance("levels/other", "Elsewhere");
        var document = new DocumentViewModel(own);
        document.Initialize();
        document.PropertyGraph.Find("Root.AssetData.Instances")!.AddElement();
        var link = Assert.IsType<UriLinkViewModel>(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find("Root.AssetData.Instances[0]")!).Construct());

        // A dictionary of its own: the editor's is its metadata's
        List<LabURI> CandidatesIn(LinkScope scope)
        {
            link.EditorParameters = new Dictionary<string, object>(link.EditorParameters) { [EditorParams.BrowseScope] = scope };
            link.ReadReplacementKind();
            return link.GetBrowseCandidates();
        }

        var inChunk = CandidatesIn(LinkScope.Chunk);
        Assert.Contains(neighbour.URI, inChunk);
        Assert.DoesNotContain(elsewhere.URI, inChunk);
        var inProject = CandidatesIn(LinkScope.Project);
        Assert.Contains(neighbour.URI, inProject);
        Assert.Contains(elsewhere.URI, inProject);
    }
}
