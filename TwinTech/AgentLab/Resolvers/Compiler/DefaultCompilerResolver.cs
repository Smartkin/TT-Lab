using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;

namespace Twinsanity.AgentLab.Resolvers.Compiler;

/// <summary>
/// A compile without a project: the graphs' IDs by the resolver given, references by the one given or by number only
/// </summary>
public class DefaultCompilerResolver : ICompilerResolver
{
    private readonly IGraphResolver _graphResolver;
    private readonly IReferenceResolver _references;

    /// <summary>
    /// Graphs by the resolver given; references by the one given, numbers only without (<see cref="NumbersOnlyReferences"/>)
    /// </summary>
    public DefaultCompilerResolver(IGraphResolver graphResolver, IReferenceResolver references = null)
    {
        _graphResolver = graphResolver;
        _references = references ?? NumbersOnlyReferences.Instance;
    }

    /// <summary>
    /// The resolver given for the graphs
    /// </summary>
    public IGraphResolver GetGraphResolver()
    {
        return _graphResolver;
    }

    /// <summary>
    /// The references given, numbers only without
    /// </summary>
    public IReferenceResolver GetReferenceResolver()
    {
        return _references;
    }
}
