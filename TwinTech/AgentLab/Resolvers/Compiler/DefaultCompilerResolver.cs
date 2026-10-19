using System.Globalization;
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
    /// Graphs by the resolver given; references by the one given, without one numbers, and a behaviour written as a string of its
    /// digits (<c>state S("12")</c>) is that index, which is how the decompiler writes a child behaviour it has no name of
    /// </summary>
    public DefaultCompilerResolver(IGraphResolver graphResolver, IReferenceResolver references = null)
    {
        _graphResolver = graphResolver;
        _references = references ?? IndexedBehaviours.Instance;
    }

    /// <summary>
    /// The resolver given for the graphs
    /// </summary>
    public IGraphResolver GetGraphResolver()
    {
        return _graphResolver;
    }

    /// <summary>
    /// The references given, numbers only without (and behaviours' indexes written as strings)
    /// </summary>
    public IReferenceResolver GetReferenceResolver()
    {
        return _references;
    }

    // Numbers only, a behaviour's index also written as a string of digits: the decompiler quotes a child it has no name of
    private sealed class IndexedBehaviours : IReferenceResolver
    {
        public static readonly IndexedBehaviours Instance = new();

        public AgentLabReferenceLookup Lookup(AgentLabReferenceKind kind, string text, bool isName)
        {
            if (kind == AgentLabReferenceKind.Behaviour && isName && text.Length > 0 && text.Length <= 5 && IsDigits(text) && short.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
            {
                return AgentLabReferenceLookup.Found(index);
            }

            return NumbersOnlyReferences.Instance.Lookup(kind, text, isName);
        }

        public string CheckNumber(AgentLabReferenceKind kind, long value)
        {
            return NumbersOnlyReferences.Instance.CheckNumber(kind, value);
        }

        private static bool IsDigits(string text)
        {
            foreach (var character in text)
            {
                if (!char.IsAsciiDigit(character))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
