namespace TT_Lab.Attributes;

/// <summary>
/// What a link field's browser offers (<see cref="EditorParams.BrowseScope"/>)
/// </summary>
public enum LinkScope
{
    /// <summary>
    /// The project's assets of the link's kind that its package can link to, the default
    /// </summary>
    Project,
    /// <summary>
    /// The document's assets
    /// </summary>
    Document,
    /// <summary>
    /// The assets of the chunk the edited asset belongs to (an instance's other instances, positions and paths)
    /// </summary>
    Chunk
}
