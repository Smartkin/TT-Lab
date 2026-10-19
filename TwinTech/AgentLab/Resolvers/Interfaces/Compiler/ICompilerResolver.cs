namespace Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;

public interface ICompilerResolver : IResolver
{
    IGraphResolver GetGraphResolver();
    IStateGraphResolver GetStateGraphResolver();
    IGlobalObjectIdResolver GetObjectIdResolver();

    /// <summary>
    /// What the script's references to objects, collision surfaces and particle systems compile to: numbers only, names and URIs
    /// refused, unless the resolver gives its own
    /// </summary>
    IReferenceResolver GetReferenceResolver() => NumbersOnlyReferences.Instance;
}
