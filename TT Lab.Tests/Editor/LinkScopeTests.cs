using Avalonia.Headless.XUnit;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Attributes;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;

namespace TT_Lab.Tests.Editor;

// A link's browse scope is the core's LinkScope, the data that still gives the link editor's own Scope browses the same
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

    // The old scope is cast to LinkScope
    [Fact]
    public void TheOldScopeHasLinkScopesMembersInItsOrder()
    {
        Assert.Equal(Enum.GetNames<LinkScope>(), Enum.GetNames<UriLinkViewModel.Scope>());
        Assert.Equal(Enum.GetValues<LinkScope>().Select(scope => (int)scope), Enum.GetValues<UriLinkViewModel.Scope>().Select(scope => (int)scope));
    }

    [AvaloniaFact]
    public void ABrowseScopeIsALinkScopeOrTheOldScope()
    {
        var own = AddInstance("levels/test", "Own");
        var neighbour = AddInstance("levels/test", "Neighbour");
        var elsewhere = AddInstance("levels/other", "Elsewhere");
        var document = new DocumentViewModel(own);
        document.Initialize();
        document.PropertyGraph.Find("Root.AssetData.Instances")!.AddElement();
        var link = Assert.IsType<UriLinkViewModel>(EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find("Root.AssetData.Instances[0]")!).Construct());

        // A dictionary of its own: the editor's is its metadata's
        List<LabURI> CandidatesIn(object scope)
        {
            link.EditorParameters = new Dictionary<string, object>(link.EditorParameters) { [EditorParams.BrowseScope] = scope };
            link.ReadReplacementKind();
            return link.GetBrowseCandidates();
        }

        var inChunk = CandidatesIn(LinkScope.Chunk);
        Assert.Contains(neighbour.URI, inChunk);
        Assert.DoesNotContain(elsewhere.URI, inChunk);
        Assert.Equal(inChunk, CandidatesIn(UriLinkViewModel.Scope.Chunk));
        var inProject = CandidatesIn(LinkScope.Project);
        Assert.Contains(elsewhere.URI, inProject);
        Assert.Equal(inProject, CandidatesIn(UriLinkViewModel.Scope.Project));
    }
}
