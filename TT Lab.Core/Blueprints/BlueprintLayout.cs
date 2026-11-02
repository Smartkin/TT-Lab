using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using TT_Lab.Attributes;
using TT_Lab.Util;

namespace TT_Lab.Blueprints;

// The top left corner of a node, card, frame or note on a blueprint's canvas, in its pixels, Y going down
internal readonly record struct BlueprintPoint(int X, int Y);

// A frame grouping the cards that lie within it
internal sealed record BlueprintGroup(string Id, string Title, int X, int Y, int Width, int Height);

// A note on the canvas, as tall as its text
internal sealed record BlueprintComment(string Id, string Text, int X, int Y, int Width);

// A command, condition or assigner node wired nowhere (decision 3 of the nodes design): not part of the script, kept with its text (as
// BehaviourEdits.ElementText keeps it) and place until it's wired in or deleted
internal sealed record BlueprintLooseNode(string Id, BlueprintNodeKind Kind, string Text, int X, int Y, bool Unfolded = false)
{
    public BlueprintPoint Place => new(X, Y);
}

// Where a behaviour graph's blueprint has its nodes (the states by their names, the others by their keys' text), the loose nodes, the
// nodes shown unfolded, frames and notes: what its .blab file keeps. The override engine walks its properties for the file's lists (BP0's
// sidecar), so they're named the way the file names them
internal sealed record BlueprintLayout
{
    private static readonly ImmutableSortedDictionary<string, BlueprintPoint> NoPlaces =
        ImmutableSortedDictionary.Create<string, BlueprintPoint>(NaturalStringComparer.Instance);
    private static readonly ImmutableSortedSet<string> NoKeys = ImmutableSortedSet.Create<string>(NaturalStringComparer.Instance);

    private readonly ImmutableSortedDictionary<string, BlueprintPoint> _states = NoPlaces;
    private readonly ImmutableSortedDictionary<string, BlueprintPoint> _nodes = NoPlaces;
    private readonly ImmutableArray<BlueprintLooseNode> _loose = ImmutableArray<BlueprintLooseNode>.Empty;
    private readonly ImmutableSortedSet<string> _unfolded = NoKeys;
    private readonly ImmutableArray<BlueprintGroup> _groups = ImmutableArray<BlueprintGroup>.Empty;
    private readonly ImmutableArray<BlueprintComment> _comments = ImmutableArray<BlueprintComment>.Empty;

    public static BlueprintLayout Empty { get; } = new();

    // In the natural order of the names, the order the file writes them in
    public IReadOnlyDictionary<string, BlueprintPoint> States
    {
        get => _states;
        init => _states = Sorted(value);
    }

    // The other nodes by their keys' text (BlueprintNodeKey), in their natural order
    public IReadOnlyDictionary<string, BlueprintPoint> Nodes
    {
        get => _nodes;
        init => _nodes = Sorted(value);
    }

    // In the order they were made
    [OverrideList(ListOverride.ByKey, Key = nameof(BlueprintLooseNode.Id))]
    public IReadOnlyList<BlueprintLooseNode> Loose
    {
        get => _loose;
        init => _loose = value.ToImmutableArray();
    }

    // The keys' text of the script's nodes shown with every pin (decision 5), in their natural order; a loose node keeps its own
    public IReadOnlyCollection<string> Unfolded
    {
        get => _unfolded;
        init => _unfolded = value is ImmutableSortedSet<string> { KeyComparer: NaturalStringComparer } sorted ? sorted : NoKeys.Union(value);
    }

    // In the order they were made
    [OverrideList(ListOverride.ByKey, Key = nameof(BlueprintGroup.Id))]
    public IReadOnlyList<BlueprintGroup> Groups
    {
        get => _groups;
        init => _groups = value.ToImmutableArray();
    }

    [OverrideList(ListOverride.ByKey, Key = nameof(BlueprintComment.Id))]
    public IReadOnlyList<BlueprintComment> Comments
    {
        get => _comments;
        init => _comments = value.ToImmutableArray();
    }

    public BlueprintPoint? PositionOf(string state)
    {
        return _states.TryGetValue(state, out var position) ? position : null;
    }

    // Where the node is, none when the layout has no place of its own for it
    public BlueprintPoint? PositionOf(BlueprintNodeKey key)
    {
        return key.Kind switch
        {
            BlueprintKeyKind.State => PositionOf(key.Name),
            BlueprintKeyKind.Loose => FindLoose(key.Name)?.Place,
            _ => _nodes.TryGetValue(key.ToString(), out var position) ? position : null
        };
    }

    public BlueprintLayout WithState(string state, BlueprintPoint position)
    {
        return _states.TryGetValue(state, out var current) && current == position ? this : this with { States = _states.SetItem(state, position) };
    }

    public BlueprintLayout WithStates(IEnumerable<KeyValuePair<string, BlueprintPoint>> positions)
    {
        var states = _states.SetItems(positions);
        return states == _states || SameEntries(states, _states) ? this : this with { States = states };
    }

    // The node's place, its own from then on
    public BlueprintLayout WithPosition(BlueprintNodeKey key, BlueprintPoint position)
    {
        switch (key.Kind)
        {
            case BlueprintKeyKind.State:
                return WithState(key.Name, position);
            case BlueprintKeyKind.Loose:
                return FindLoose(key.Name) is { } loose && loose.Place != position ? WithLoose(loose with { X = position.X, Y = position.Y }) : this;
            default:
                var text = key.ToString();
                return _nodes.TryGetValue(text, out var current) && current == position ? this : this with { Nodes = _nodes.SetItem(text, position) };
        }
    }

    public BlueprintLayout WithPositions(IEnumerable<KeyValuePair<BlueprintNodeKey, BlueprintPoint>> positions)
    {
        var layout = this;
        foreach (var (key, position) in positions)
        {
            layout = layout.WithPosition(key, position);
        }

        return layout;
    }

    // Without a place of its own for the node (a loose node goes)
    public BlueprintLayout WithoutPosition(BlueprintNodeKey key)
    {
        switch (key.Kind)
        {
            case BlueprintKeyKind.State:
                return WithoutState(key.Name);
            case BlueprintKeyKind.Loose:
                return WithoutLoose(key.Name);
            default:
                var text = key.ToString();
                return _nodes.ContainsKey(text) ? this with { Nodes = _nodes.Remove(text) } : this;
        }
    }

    public BlueprintLayout WithoutState(string state)
    {
        return _states.ContainsKey(state) ? this with { States = _states.Remove(state) } : this;
    }

    // The entry of a state renamed follows its new name, over one the new name had
    public BlueprintLayout WithRenamedState(string state, string newName)
    {
        if (state == newName || !_states.TryGetValue(state, out var position))
        {
            return this;
        }

        return this with { States = _states.Remove(state).SetItem(newName, position) };
    }

    // Without the entries of states not named
    public BlueprintLayout WithStatesOnly(IEnumerable<string> states)
    {
        var kept = states as ISet<string> ?? new HashSet<string>(states, StringComparer.Ordinal);
        var gone = _states.Keys.Where(name => !kept.Contains(name)).ToList();
        return gone.Count == 0 ? this : this with { States = _states.RemoveRange(gone) };
    }

    // Without the places, and the unfolding, of the script's nodes not kept
    public BlueprintLayout WithNodesOnly(Func<BlueprintNodeKey, bool> isKept)
    {
        bool Gone(string text) => BlueprintNodeKey.Parse(text) is not { } key || !isKept(key);
        var gone = _nodes.Keys.Where(Gone).ToList();
        var folded = _unfolded.Where(Gone).ToList();
        if (gone.Count == 0 && folded.Count == 0)
        {
            return this;
        }

        return this with { Nodes = _nodes.RemoveRange(gone), Unfolded = _unfolded.Except(folded) };
    }

    public BlueprintLooseNode? FindLoose(string id) => _loose.FirstOrDefault(loose => loose.Id == id);

    // The loose node put in, or in place of the one of its ID
    public BlueprintLayout WithLoose(BlueprintLooseNode loose)
    {
        var index = -1;
        for (var i = 0; i < _loose.Length && index < 0; i++)
        {
            index = _loose[i].Id == loose.Id ? i : -1;
        }

        if (index >= 0 && _loose[index] == loose)
        {
            return this;
        }

        return this with { Loose = index >= 0 ? _loose.SetItem(index, loose) : _loose.Add(loose) };
    }

    public BlueprintLayout WithoutLoose(string id)
    {
        return FindLoose(id) is { } loose ? this with { Loose = _loose.Remove(loose) } : this;
    }

    public bool IsUnfolded(BlueprintNodeKey key)
    {
        return key.Kind == BlueprintKeyKind.Loose ? FindLoose(key.Name)?.Unfolded == true : _unfolded.Contains(key.ToString());
    }

    public BlueprintLayout WithUnfolded(BlueprintNodeKey key, bool unfolded)
    {
        if (key.Kind == BlueprintKeyKind.Loose)
        {
            return FindLoose(key.Name) is { } loose && loose.Unfolded != unfolded ? WithLoose(loose with { Unfolded = unfolded }) : this;
        }

        var text = key.ToString();
        if (_unfolded.Contains(text) == unfolded)
        {
            return this;
        }

        return this with { Unfolded = unfolded ? _unfolded.Add(text) : _unfolded.Remove(text) };
    }

    // A frame's, note's or loose node's ID none of the layout's has: 8 hex digits
    public string NewId()
    {
        while (true)
        {
            var id = Guid.NewGuid().ToString("N")[..8];
            if (_groups.All(group => group.Id != id) && _comments.All(comment => comment.Id != id) && _loose.All(loose => loose.Id != id))
            {
                return id;
            }
        }
    }

    public bool Equals(BlueprintLayout? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return other != null && SameEntries(_states, other._states) && SameEntries(_nodes, other._nodes) && _loose.SequenceEqual(other._loose) &&
               _unfolded.SetEquals(other._unfolded) && _groups.SequenceEqual(other._groups) && _comments.SequenceEqual(other._comments);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var places in new[] { _states, _nodes })
        {
            foreach (var (name, position) in places)
            {
                hash.Add(name, StringComparer.Ordinal);
                hash.Add(position);
            }
        }

        foreach (var loose in _loose)
        {
            hash.Add(loose);
        }

        foreach (var key in _unfolded)
        {
            hash.Add(key, StringComparer.Ordinal);
        }

        foreach (var group in _groups)
        {
            hash.Add(group);
        }

        foreach (var comment in _comments)
        {
            hash.Add(comment);
        }

        return hash.ToHashCode();
    }

    public override string ToString()
    {
        return $"Blueprint layout ({_states.Count} states)";
    }

    private static ImmutableSortedDictionary<string, BlueprintPoint> Sorted(IReadOnlyDictionary<string, BlueprintPoint> places)
    {
        return places is ImmutableSortedDictionary<string, BlueprintPoint> { KeyComparer: NaturalStringComparer } sorted ? sorted : NoPlaces.AddRange(places);
    }

    private static bool SameEntries(ImmutableSortedDictionary<string, BlueprintPoint> places, ImmutableSortedDictionary<string, BlueprintPoint> others)
    {
        if (places.Count != others.Count)
        {
            return false;
        }

        foreach (var (name, position) in places)
        {
            if (!others.TryGetValue(name, out var other) || other != position)
            {
                return false;
            }
        }

        return true;
    }
}
