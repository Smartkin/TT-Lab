namespace TT_Lab.Attributes;

// What a link's browser offers (EditorParams.BrowseScope)
public enum LinkScope
{
    Project,
    // The document's assets
    Document,
    // The assets of the chunk the edited asset belongs to (an instance's other instances, positions and paths)
    Chunk
}
