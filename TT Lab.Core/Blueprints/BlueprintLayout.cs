using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using TT_Lab.Attributes;
using TT_Lab.Util;

namespace TT_Lab.Blueprints;

// The top left corner of a card, frame or note on a blueprint's canvas, in its pixels, Y going down
internal readonly record struct BlueprintPoint(int X, int Y);

// A frame grouping the cards that lie within it
internal sealed record BlueprintGroup(string Id, string Title, int X, int Y, int Width, int Height);

// A note on the canvas, as tall as its text
internal sealed record BlueprintComment(string Id, string Text, int X, int Y, int Width);

// Where a behaviour graph's blueprint has its states' cards (by the states' names), frames and notes: what its .blab file keeps. The
// override engine walks its properties for the file's lists (BP0's sidecar), so they're named the way the file names them
internal sealed record BlueprintLayout
{
    private static readonly ImmutableSortedDictionary<string, BlueprintPoint> NoStates =
        ImmutableSortedDictionary.Create<string, BlueprintPoint>(NaturalStringComparer.Instance);

    private readonly ImmutableSortedDictionary<string, BlueprintPoint> _states = NoStates;
    private readonly ImmutableArray<BlueprintGroup> _groups = ImmutableArray<BlueprintGroup>.Empty;
    private readonly ImmutableArray<BlueprintComment> _comments = ImmutableArray<BlueprintComment>.Empty;

    public static BlueprintLayout Empty { get; } = new();

    // In the natural order of the names, the order the file writes them in
    public IReadOnlyDictionary<string, BlueprintPoint> States
    {
        get => _states;
        init => _states = value is ImmutableSortedDictionary<string, BlueprintPoint> { KeyComparer: NaturalStringComparer } sorted ? sorted : NoStates.AddRange(value);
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

    public BlueprintLayout WithState(string state, BlueprintPoint position)
    {
        return _states.TryGetValue(state, out var current) && current == position ? this : this with { States = _states.SetItem(state, position) };
    }

    public BlueprintLayout WithStates(IEnumerable<KeyValuePair<string, BlueprintPoint>> positions)
    {
        var states = _states.SetItems(positions);
        return states == _states || SameStates(states, _states) ? this : this with { States = states };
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

    // A frame's or note's ID none of the layout's has: 8 hex digits
    public string NewId()
    {
        while (true)
        {
            var id = Guid.NewGuid().ToString("N")[..8];
            if (_groups.All(group => group.Id != id) && _comments.All(comment => comment.Id != id))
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

        return other != null && SameStates(_states, other._states) && _groups.SequenceEqual(other._groups) && _comments.SequenceEqual(other._comments);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var (name, position) in _states)
        {
            hash.Add(name, StringComparer.Ordinal);
            hash.Add(position);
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

    private static bool SameStates(ImmutableSortedDictionary<string, BlueprintPoint> states, ImmutableSortedDictionary<string, BlueprintPoint> others)
    {
        if (states.Count != others.Count)
        {
            return false;
        }

        foreach (var (name, position) in states)
        {
            if (!others.TryGetValue(name, out var other) || other != position)
            {
                return false;
            }
        }

        return true;
    }
}
