namespace Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;

/// <summary>
/// What a compile resolves: the IDs of the behaviours a script declares, and what its references compile to
/// </summary>
public interface ICompilerResolver : IResolver
{
    /// <summary>
    /// The IDs of the graph and the linear behaviours the script declares
    /// </summary>
    IGraphResolver GetGraphResolver();

    /// <summary>
    /// What the script's references written as names and strings compile to (states' child behaviours, the objects, collision surfaces
    /// and particle systems of commands and conditions): <see cref="NumbersOnlyReferences"/> for a resolver without a project
    /// </summary>
    IReferenceResolver GetReferenceResolver();
}
