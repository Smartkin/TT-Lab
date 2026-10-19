using Twinsanity.AgentLab.AbstractSyntaxTree;
using Twinsanity.AgentLab.Resolvers.Interfaces;
using Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;
using Twinsanity.AgentLab.Syntax;

namespace Twinsanity.AgentLab.Resolvers.Decompiler;

// What the decompiler writes references with: the names its resolver gives, through the one writing rule (AgentLabFormat.ReferenceValue)
internal static class ReferenceNames
{
    // A decompile's names: its resolver when it names references, an IGraphResolver's, numbers without either
    public static IReferenceNameResolver Of(IResolver resolver)
    {
        return resolver switch
        {
            IReferenceNameResolver names => names,
            IGraphResolver graph => graph.GetReferenceNames() ?? NumbersOnlyReferences.Instance,
            _ => NumbersOnlyReferences.Instance
        };
    }

    // A value of a place the game reads, the resolver only asked for the name of a value written by name
    public static string Write(IReferenceNameResolver names, AgentLabReferenceSpec spec, long value)
    {
        var name = AgentLabFormat.IsNamed(spec, value) ? names.NameOf(spec.Kind, value) : null;
        return AgentLabFormat.ReferenceValue(spec, value, name);
    }

    // A state's child behaviour, null for none
    public static string Child(IReferenceNameResolver names, short child)
    {
        if (child == AgentLabFormat.NoChild)
        {
            return null;
        }

        var name = AgentLabFormat.IsNamed(ReferenceNode.ChildBehaviour, child) ? names.NameOf(AgentLabReferenceKind.Behaviour, child) : null;
        return AgentLabFormat.ChildReference(child, name);
    }
}
