namespace Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;

public interface IGraphResolver : IResolver
{
    IStarterResolver GetStarterResolver();
    IStateResolversList GetStateResolvers();

    /// <summary>
    /// How the graph's references to objects, collision surfaces, particle systems and behaviours are written: as numbers, unless
    /// the resolver gives names
    /// </summary>
    IReferenceNameResolver GetReferenceNames() => NumbersOnlyReferences.Instance;
}
