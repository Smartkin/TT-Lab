using System.Collections.Generic;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Resolvers;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;

namespace TT_Lab.Assets.Code.Resolvers.Compiler;

/// <summary>
/// The references a project's script writes as names and strings: the behaviours states run by name within the requester's package and
/// the packages it depends on, or by URI. Objects, collision surfaces and particle systems are numbers until TT Lab looks them up too
/// </summary>
public class LabStateGraphResolver : IReferenceResolver
{
    private readonly IAsset? _requester;
    private readonly List<LabURI> _resolvedGraphs = [];

    public LabStateGraphResolver(IAsset? requester = null)
    {
        _requester = requester;
    }

    public AgentLabReferenceLookup Lookup(AgentLabReferenceKind kind, string text, bool isName)
    {
        if (kind != AgentLabReferenceKind.Behaviour)
        {
            return AgentLabReferenceLookup.NotFound($"TT Lab doesn't look objects, collision surfaces or particle systems up by name yet, write {text}'s number");
        }

        var graph = BehaviourReferences.Find(_requester, text);
        if (graph == null)
        {
            var scope = _requester == null ? "the project" : $"{BehaviourReferences.PackageName(AssetManager.Get(), _requester.Package)} or the packages it depends on";
            return AgentLabReferenceLookup.NotFound($"{text} isn't one behaviour of {scope}");
        }

        lock (_resolvedGraphs)
        {
            _resolvedGraphs.Add(graph.URI);
        }

        return AgentLabReferenceLookup.Found(graph.ID);
    }

    public string? CheckNumber(AgentLabReferenceKind kind, long value)
    {
        return NumbersOnlyReferences.Instance.CheckNumber(kind, value);
    }

    public IReadOnlyList<LabURI> ResolvedGraphs
    {
        get
        {
            lock (_resolvedGraphs)
            {
                return _resolvedGraphs.ToArray();
            }
        }
    }
}
