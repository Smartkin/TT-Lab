using TT_Lab.AssetData.Instance;
using TT_Lab.Attributes;

namespace TT_Lab.ViewModels.Editors.PropertyGraph.Fields;

// A link's object matrix is its chunk matrix's inverse
internal sealed class ChunkLinkFields : LinkedFieldSet<ChunkLink>
{
    public ChunkLinkFields()
    {
        Link(nameof(ChunkLink.ObjectMatrix), nameof(ChunkLink.ChunkMatrix), new InverseMatrixChange());
    }
}
