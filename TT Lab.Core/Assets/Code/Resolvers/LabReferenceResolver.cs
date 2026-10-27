using System;
using System.Collections.Generic;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;
using Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;

namespace TT_Lab.Assets.Code.Resolvers;

/// <summary>
/// A value a script refers to that nothing has, written as its number when the script was decompiled
/// </summary>
/// <param name="Kind">What it refers to</param>
/// <param name="Value">The value</param>
/// <param name="Owner">The script's asset</param>
internal readonly record struct UnresolvedReference(AgentLabReferenceKind Kind, long Value, IAsset? Owner);

/// <summary>
/// The references of a project's script looked up the project's way for the requester (<see cref="ScriptReferences"/>), compiling and
/// decompiling: what names and strings found (the objects found where the game makes instances of them apart too), and the values
/// decompiled as numbers because nothing has them. Compiles in parallel share it through a cached result, so what it keeps is taken under
/// a lock
/// </summary>
internal sealed class LabReferenceResolver : IReferenceResolver, IReferenceNameResolver
{
    private readonly List<ScriptTarget> _resolved = [];
    private readonly List<ScriptTarget> _spawned = [];
    private readonly List<UnresolvedReference> _unresolved = [];
    private readonly Func<UInt32, LabURI?>? _ownGraphs;

    /// <param name="requester">The script's asset (an object for its command pack), null to look among everything of no variation</param>
    /// <param name="ownGraphs">The graph of each ID the script's chunk has, which a decompiled state's child names before what the requester
    /// finds of the ID (a graph being unpacked)</param>
    public LabReferenceResolver(IAsset? requester = null, Func<UInt32, LabURI?>? ownGraphs = null)
    {
        Requester = requester;
        _ownGraphs = ownGraphs;
    }

    public IAsset? Requester { get; }

    public AgentLabReferenceLookup Lookup(AgentLabReferenceKind kind, string text, bool isName) => Lookup(kind, text, isName, false);

    // The compiler's, which tells the places the game makes an instance of the object in
    public AgentLabReferenceLookup Lookup(AgentLabReferenceSpec spec, string text, bool isName) => Lookup(spec.Kind, text, isName, spec.Spawns);

    private AgentLabReferenceLookup Lookup(AgentLabReferenceKind kind, string text, bool isName, bool spawns)
    {
        var lookup = ScriptReferences.Lookup(Requester, kind, text, isName);
        if (lookup.Target is not { } target)
        {
            return AgentLabReferenceLookup.NotFound(lookup.Error!);
        }

        lock (_resolved)
        {
            _resolved.Add(target);
            if (spawns)
            {
                _spawned.Add(target);
            }
        }

        return AgentLabReferenceLookup.Found(target.Value, lookup.Warning);
    }

    public string? CheckNumber(AgentLabReferenceKind kind, long value) => ScriptReferences.CheckNumber(Requester, kind, value);

    public string? NameOf(AgentLabReferenceKind kind, long value)
    {
        var answer = ScriptReferences.Name(Requester, kind, value, _ownGraphs);
        if (!answer.HasValue)
        {
            lock (_unresolved)
            {
                _unresolved.Add(new UnresolvedReference(kind, value, Requester));
            }
        }

        return answer.Name;
    }

    /// <summary>
    /// What the script's names and strings found, every time one was looked up
    /// </summary>
    public IReadOnlyList<ScriptTarget> Resolved
    {
        get
        {
            lock (_resolved)
            {
                return _resolved.ToArray();
            }
        }
    }

    /// <summary>
    /// What the script's names and strings found, each once, with the objects found where the game makes instances of them
    /// </summary>
    public ScriptReferenceSet ReferenceSet
    {
        get
        {
            lock (_resolved)
            {
                return ScriptReferenceSet.Of(_resolved.ToArray(), _spawned.ToArray());
            }
        }
    }

    /// <summary>
    /// The values the decompiler wrote as numbers because nothing has them, in the order it was asked for them
    /// </summary>
    public IReadOnlyList<UnresolvedReference> Unresolved
    {
        get
        {
            lock (_unresolved)
            {
                return _unresolved.ToArray();
            }
        }
    }
}
