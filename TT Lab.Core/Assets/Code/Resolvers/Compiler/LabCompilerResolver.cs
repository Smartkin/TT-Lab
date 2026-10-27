using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;

namespace TT_Lab.Assets.Code.Resolvers.Compiler;

/// <summary>
/// A compile of a project's script: the graph's own ID, and its references looked up in the project for the requester
/// (<see cref="LabReferenceResolver"/>)
/// </summary>
internal class LabCompilerResolver : ICompilerResolver
{
    private readonly IGraphResolver _graphResolver;

    public LabCompilerResolver(IGraphResolver graphResolver, IAsset? requester = null)
    {
        _graphResolver = graphResolver;
        References = new LabReferenceResolver(requester);
    }

    public LabCompilerResolver(int graphId = -1, IAsset? requester = null) : this(new LabGraphResolver(graphId), requester)
    {
    }

    /// <summary>
    /// What the script's references found while it compiled
    /// </summary>
    public LabReferenceResolver References { get; }

    public IGraphResolver GetGraphResolver()
    {
        return _graphResolver;
    }

    public IReferenceResolver GetReferenceResolver()
    {
        return References;
    }
}
