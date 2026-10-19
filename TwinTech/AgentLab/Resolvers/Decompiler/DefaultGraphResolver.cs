using Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;

namespace Twinsanity.AgentLab.Resolvers.Decompiler;

/// <summary>
/// A graph decompiled with the starter given and the references named by the names given, numbers without
/// </summary>
public class DefaultGraphResolver : IGraphResolver
{
    private readonly IStarterResolver _starterResolver;
    private readonly IReferenceNameResolver _referenceNames;

    /// <param name="starterResolver">The graph's starter</param>
    /// <param name="referenceNames">The names references are written by, numbers only without (<see cref="NumbersOnlyReferences"/>)</param>
    public DefaultGraphResolver(IStarterResolver starterResolver, IReferenceNameResolver referenceNames = null)
    {
        _starterResolver = starterResolver;
        _referenceNames = referenceNames;
    }

    /// <summary>
    /// The starter given
    /// </summary>
    public IStarterResolver GetStarterResolver()
    {
        return _starterResolver;
    }

    /// <summary>
    /// The names given, numbers only without
    /// </summary>
    public IReferenceNameResolver GetReferenceNames()
    {
        return _referenceNames ?? NumbersOnlyReferences.Instance;
    }
}
