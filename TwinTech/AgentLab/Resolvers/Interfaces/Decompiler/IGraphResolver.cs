namespace Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;

/// <summary>
/// What a behaviour graph is decompiled with: its starter, and the names its references are written by
/// </summary>
public interface IGraphResolver : IResolver
{
    /// <summary>
    /// The graph's starter, the one before it in the game's files
    /// </summary>
    IStarterResolver GetStarterResolver();

    /// <summary>
    /// How the graph's references to behaviours, objects, collision surfaces and particle systems are written: by the names it gives,
    /// <see cref="NumbersOnlyReferences"/> for numbers only
    /// </summary>
    IReferenceNameResolver GetReferenceNames();
}
