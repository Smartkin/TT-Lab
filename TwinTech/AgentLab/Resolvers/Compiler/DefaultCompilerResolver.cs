using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;

namespace Twinsanity.AgentLab.Resolvers.Compiler;

public class DefaultCompilerResolver : ICompilerResolver
{

    private IGraphResolver _graphResolver;
    private IGlobalObjectIdResolver _globalObjectIdResolver;
    private IStateGraphResolver _stateGraphResolver;
    private IReferenceResolver _references;
    
    public DefaultCompilerResolver(IGraphResolver graphResolver, IGlobalObjectIdResolver objectIdResolver)
    {
        _graphResolver = graphResolver;
        _globalObjectIdResolver = objectIdResolver;
        _stateGraphResolver = new DefaultStateGraphResolver();
        _references = NumbersOnlyReferences.Instance;
    }

    /// <summary>
    /// Graphs by the resolver given, references by the one given or by number only
    /// </summary>
    public DefaultCompilerResolver(IGraphResolver graphResolver, IReferenceResolver references = null) : this(graphResolver, new DefaultGlobalObjectIdResolver())
    {
        _references = references ?? NumbersOnlyReferences.Instance;
    }
    
    public IGraphResolver GetGraphResolver()
    {
        return _graphResolver;
    }

    public IStateGraphResolver GetStateGraphResolver()
    {
        return _stateGraphResolver;
    }

    public IGlobalObjectIdResolver GetObjectIdResolver()
    {
        return _globalObjectIdResolver;
    }

    /// <summary>
    /// The references given, numbers only without
    /// </summary>
    public IReferenceResolver GetReferenceResolver()
    {
        return _references;
    }
}
