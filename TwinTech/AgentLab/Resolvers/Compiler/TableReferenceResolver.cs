using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;

namespace Twinsanity.AgentLab.Resolvers.Compiler;

/// <summary>
/// References looked up in a table of names, values and URIs given to it, for tests and the round trip harness
/// </summary>
public sealed class TableReferenceResolver : IReferenceResolver
{
    private readonly List<(AgentLabReferenceKind Kind, string Name, long Value, string Uri)> _entries = new();

    /// <summary>
    /// Something of the kind with the name and value, and its URI when it has one
    /// </summary>
    /// <returns>The table, to add more</returns>
    public TableReferenceResolver Add(AgentLabReferenceKind kind, string name, long value, string uri = null)
    {
        _entries.Add((kind, name ?? throw new ArgumentNullException(nameof(name)), value, uri));
        return this;
    }

    /// <summary>
    /// The value of the one entry of the kind with the name, or with the URI; an error when there's none or there are several
    /// </summary>
    public AgentLabReferenceLookup Lookup(AgentLabReferenceKind kind, string text, bool isName)
    {
        var found = _entries.Where(entry => entry.Kind == kind && (isName ? entry.Name == text : entry.Uri == text)).Distinct().ToList();
        if (found.Count == 0)
        {
            return AgentLabReferenceLookup.NotFound(isName ? $"{text} isn't {Describe(kind)}" : $"{text} isn't the URI of {Describe(kind)}");
        }

        if (found.Select(entry => entry.Value).Distinct().Count() > 1)
        {
            var which = string.Join(", ", found.Select(entry => entry.Uri ?? entry.Value.ToString(CultureInfo.InvariantCulture)));
            return AgentLabReferenceLookup.NotFound($"{text} names {found.Count} {KindNoun(kind)}s ({which}): write one's URI");
        }

        return AgentLabReferenceLookup.Found(found[0].Value);
    }

    /// <summary>
    /// A warning when nothing of the kind in the table has the value
    /// </summary>
    public string CheckNumber(AgentLabReferenceKind kind, long value)
    {
        return _entries.Any(entry => entry.Kind == kind && entry.Value == value) ? null : $"No {KindNoun(kind)} has the value {value}";
    }

    private static string Describe(AgentLabReferenceKind kind) => kind == AgentLabReferenceKind.Object ? "an object" : "a " + KindNoun(kind);

    private static string KindNoun(AgentLabReferenceKind kind)
    {
        return kind switch
        {
            AgentLabReferenceKind.Object => "object",
            AgentLabReferenceKind.CollisionSurface => "collision surface",
            AgentLabReferenceKind.ParticleSystem => "particle system",
            AgentLabReferenceKind.Cutscene => "cutscene",
            _ => "behaviour"
        };
    }
}
