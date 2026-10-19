using System;
using System.Collections.Generic;
using Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler;

namespace Twinsanity.AgentLab.Resolvers.Decompiler;

/// <summary>
/// The names of references from a table of values given to it, for tests and the round trip harness. It keeps the values it was asked
/// for and has no name of, which the decompiler writes as numbers
/// </summary>
public sealed class TableReferenceNames : IReferenceNameResolver
{
    private readonly Dictionary<(AgentLabReferenceKind Kind, long Value), string> _names = new();
    private readonly List<(AgentLabReferenceKind Kind, long Value)> _unresolved = new();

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
    /// The name or URI given for the value, null for a value the table hasn't got, which it keeps in <see cref="Unresolved"/>
    /// </summary>
    public string NameOf(AgentLabReferenceKind kind, long value)
    {
        if (_names.TryGetValue((kind, value), out var name))
        {
            return name;
        }

        lock (_unresolved)
        {
            _unresolved.Add((kind, value));
        }

        return null;
    }

    /// <summary>
    /// The values the table was asked for and has no name of, in the order they were asked: the references written as numbers
    /// </summary>
    public IReadOnlyList<(AgentLabReferenceKind Kind, long Value)> Unresolved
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
