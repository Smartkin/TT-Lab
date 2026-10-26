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
public readonly record struct UnresolvedReference(AgentLabReferenceKind Kind, long Value, IAsset? Owner);

/// <summary>
/// The references of a project's script looked up the project's way for the requester (<see cref="ScriptReferences"/>), compiling and
/// decompiling: what names and strings found, and the values decompiled as numbers because nothing has them. Compiles in parallel share
/// it through a cached result, so what it keeps is taken under a lock
/// </summary>
public sealed class LabReferenceResolver : IReferenceResolver, IReferenceNameResolver
{
    private readonly List<ScriptTarget> _resolved = [];
    private readonly List<UnresolvedReference> _unresolved = [];

    /// <param name="requester">The script's asset (an object for its command pack), null to look among everything of no variation</param>
    public LabReferenceResolver(IAsset? requester = null)
    {
        Requester = requester;
    }

    public IAsset? Requester { get; }

    public AgentLabReferenceLookup Lookup(AgentLabReferenceKind kind, string text, bool isName)
    {
        var lookup = ScriptReferences.Lookup(Requester, kind, text, isName);
        if (lookup.Target is not { } target)
        {
            return AgentLabReferenceLookup.NotFound(lookup.Error!);
        }

        lock (_resolved)
        {
            _resolved.Add(target);
        }

        return AgentLabReferenceLookup.Found(target.Value, lookup.Warning);
    }

    public string? CheckNumber(AgentLabReferenceKind kind, long value) => ScriptReferences.CheckNumber(Requester, kind, value);

    public string? NameOf(AgentLabReferenceKind kind, long value)
    {
        var answer = ScriptReferences.Name(Requester, kind, value);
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
    /// What the script's names and strings found, each once
    /// </summary>
    public ScriptReferenceSet ReferenceSet => ScriptReferenceSet.Of(Resolved);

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
