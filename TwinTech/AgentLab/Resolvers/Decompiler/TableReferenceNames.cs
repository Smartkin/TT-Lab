using System;
using System.Collections.Generic;
using Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;

namespace Twinsanity.AgentLab.Resolvers.Decompiler;

/// <summary>
/// The names of references from a table of values given to it, for tests and the round trip harness
/// </summary>
public sealed class TableReferenceNames : IReferenceNameResolver
{
    private readonly Dictionary<(AgentLabReferenceKind Kind, long Value), string> _names = new();

    /// <summary>
    /// The name or URI written for a value of the kind, in place of what it had before
    /// </summary>
    /// <returns>The table, to add more</returns>
    public TableReferenceNames Add(AgentLabReferenceKind kind, long value, string nameOrUri)
    {
        _names[(kind, value)] = nameOrUri ?? throw new ArgumentNullException(nameof(nameOrUri));
        return this;
    }

    /// <summary>
    /// The name or URI given for the value, null for a value the table hasn't got
    /// </summary>
    public string NameOf(AgentLabReferenceKind kind, long value)
    {
        return _names.TryGetValue((kind, value), out var name) ? name : null;
    }
}
