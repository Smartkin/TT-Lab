using System.Collections.Generic;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;

namespace TT_Lab.Assets.Code.Resolvers.Compiler;

/// <summary>
/// A compile of a project's script: the graph's own ID, and references looked up in the project (behaviours only for now)
/// </summary>
public class LabCompilerResolver : ICompilerResolver
{
    private readonly IGraphResolver _graphResolver;
    private readonly LabStateGraphResolver _references;

    public LabCompilerResolver(IGraphResolver graphResolver, IAsset? requester = null)
    {
        _graphResolver = graphResolver;
        _references = new LabStateGraphResolver(requester);
    }

    public LabCompilerResolver(int graphId = -1, IAsset? requester = null) : this(new LabGraphResolver(graphId), requester)
    {
    }

    public IGraphResolver GetGraphResolver()
    {
        return _graphResolver;
    }

    public IReferenceResolver GetReferenceResolver()
    {
        return _references;
    }

    /// <summary>
    /// The graphs the script's states named as their children, every time one was looked up
    /// </summary>
    public IReadOnlyList<LabURI> ResolvedGraphs => _references.ResolvedGraphs;
}
