namespace Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;

/// <summary>
/// What a script's references to objects, collision surfaces and particle systems compile to: a name or a URI looked up, a number
/// checked
/// </summary>
public interface IReferenceResolver : IResolver
{
    /// <summary>
    /// The value a reference written as a name or a string compiles to
    /// </summary>
    /// <param name="kind">What the place it's written in refers to</param>
    /// <param name="text">The name, or the string without its quotes</param>
    /// <param name="isName">Whether the text is a name (bare, or a string that isn't a URI), else a URI</param>
    /// <returns>The value, or why there's none, and what may be wrong with it</returns>
    AgentLabReferenceLookup Lookup(AgentLabReferenceKind kind, string text, bool isName);

    /// <summary>
    /// What may be wrong with a reference written as a number (nothing has it, an index past the count)
    /// </summary>
    /// <returns>A warning, null for none</returns>
    string CheckNumber(AgentLabReferenceKind kind, long value);
}
