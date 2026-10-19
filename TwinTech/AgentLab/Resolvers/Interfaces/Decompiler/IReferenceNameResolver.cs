namespace Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;

/// <summary>
/// How a script's references to objects, collision surfaces, particle systems and behaviours are written when it's decompiled
/// </summary>
public interface IReferenceNameResolver : IResolver
{
    /// <summary>
    /// The name or URI of what has the value, which the decompiler writes by the writing rule (bare when it's an identifier,
    /// quoted otherwise)
    /// </summary>
    /// <param name="kind">What the value refers to</param>
    /// <param name="value">The ID or index</param>
    /// <returns>A name or a URI, null when nothing has the value: the decompiler writes the number</returns>
    string NameOf(AgentLabReferenceKind kind, long value);
}
