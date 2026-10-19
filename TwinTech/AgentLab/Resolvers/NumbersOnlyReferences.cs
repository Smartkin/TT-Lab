using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;
using Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;

namespace Twinsanity.AgentLab.Resolvers;

/// <summary>
/// References without a project: numbers compile as they are and decompile as numbers, a name or a URI is an error
/// </summary>
public sealed class NumbersOnlyReferences : IReferenceResolver, IReferenceNameResolver
{
    /// <summary>
    /// The one there is
    /// </summary>
    public static NumbersOnlyReferences Instance { get; } = new();

    private NumbersOnlyReferences()
    {
    }

    /// <summary>
    /// Nothing: a name or a URI can't be resolved without a project
    /// </summary>
    public AgentLabReferenceLookup Lookup(AgentLabReferenceKind kind, string text, bool isName)
    {
        return AgentLabReferenceLookup.NotFound($"{text} can't be resolved without a project");
    }

    /// <summary>
    /// Nothing to say: every number is taken as it is
    /// </summary>
    public string CheckNumber(AgentLabReferenceKind kind, long value)
    {
        return null;
    }

    /// <summary>
    /// No name: the decompiler writes the number
    /// </summary>
    public string NameOf(AgentLabReferenceKind kind, long value)
    {
        return null;
    }
}
