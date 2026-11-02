using System;
using System.Collections.Generic;
using System.Linq;

namespace TT_Lab.Blueprints;

// What an edit of the script makes of the keys of the nodes it moves: each key to the one it has after the edit, null for a node gone. The
// layout's places and unfolding and the gaps follow them, so a node keeps its place across the edits renumbering it
internal static class BlueprintKeyMaps
{
    public static readonly Func<BlueprintNodeKey, BlueprintNodeKey?> Same = key => key;

    // A command put in at the place: the commands from there a place later
    public static Func<BlueprintNodeKey, BlueprintNodeKey?> InsertedCommand(string state, int body, int at)
    {
        return key => IsCommandOf(key, state, body) && key.Index >= at ? key with { Index = key.Index + 1 } : key;
    }

    // A command taken out: gone, the ones after it a place earlier
    public static Func<BlueprintNodeKey, BlueprintNodeKey?> RemovedCommand(string state, int body, int at)
    {
        return key => !IsCommandOf(key, state, body) || key.Index < at ? key : key.Index == at ? null : key with { Index = key.Index - 1 };
    }

    // A command moved before the command of a place of a body (of the same body or another): taken out, then put in there
    public static Func<BlueprintNodeKey, BlueprintNodeKey?> MovedCommand(string state, int body, int index, string toState, int toBody, int before)
    {
        var moved = BlueprintNodeKey.Command(state, body, index);
        var sameBody = state == toState && body == toBody;
        var at = sameBody && before > index ? before - 1 : before;
        var removed = RemovedCommand(state, body, index);
        var inserted = InsertedCommand(toState, toBody, at);
        return key => key == moved ? BlueprintNodeKey.Command(toState, toBody, at) : removed(key) is { } kept ? inserted(kept) : null;
    }

    public static Func<BlueprintNodeKey, BlueprintNodeKey?> RenamedState(string state, string newName)
    {
        return key => key.IsOfState(state) ? key with { Name = newName } : key;
    }

    public static Func<BlueprintNodeKey, BlueprintNodeKey?> RemovedState(string state)
    {
        return key => key.IsOfState(state) ? null : key;
    }

    // A body put in at the place (a completion body at the first): the bodies from there a place later
    public static Func<BlueprintNodeKey, BlueprintNodeKey?> InsertedBody(string state, int at)
    {
        return key => IsBodyOf(key, state) && key.Body >= at ? key with { Body = key.Body + 1 } : key;
    }

    public static Func<BlueprintNodeKey, BlueprintNodeKey?> RemovedBody(string state, int at)
    {
        return key => !IsBodyOf(key, state) || key.Body < at ? key : key.Body == at ? null : key with { Body = key.Body - 1 };
    }

    public static Func<BlueprintNodeKey, BlueprintNodeKey?> MovedBody(string state, int body, int to)
    {
        return key => IsBodyOf(key, state) ? key with { Body = Moved(key.Body, body, to) } : key;
    }

    // The condition of a body gone, it's an else body's now
    public static Func<BlueprintNodeKey, BlueprintNodeKey?> RemovedCondition(string state, int body)
    {
        return key => key == BlueprintNodeKey.Condition(state, body) ? null : key;
    }

    public static Func<BlueprintNodeKey, BlueprintNodeKey?> InsertedAssigner(int at)
    {
        return key => key.Kind == BlueprintKeyKind.Assigner && key.Index >= at ? key with { Index = key.Index + 1 } : key;
    }

    public static Func<BlueprintNodeKey, BlueprintNodeKey?> RemovedAssigner(int at)
    {
        return key => key.Kind != BlueprintKeyKind.Assigner || key.Index < at ? key : key.Index == at ? null : key with { Index = key.Index - 1 };
    }

    public static Func<BlueprintNodeKey, BlueprintNodeKey?> MovedAssigner(int index, int to)
    {
        return key => key.Kind == BlueprintKeyKind.Assigner ? key with { Index = Moved(key.Index, index, to) } : key;
    }

    public static Func<BlueprintNodeKey, BlueprintNodeKey?> RemovedAssigners()
    {
        return key => key.Kind == BlueprintKeyKind.Assigner ? null : key;
    }

    // A const or packet renamed, or taken out (null)
    public static Func<BlueprintNodeKey, BlueprintNodeKey?> Renamed(BlueprintKeyKind kind, string name, string? newName)
    {
        return key => key.Kind != kind || key.Name != name ? key : newName == null ? null : key with { Name = newName };
    }

    public static Func<BlueprintNodeKey, BlueprintNodeKey?> Then(this Func<BlueprintNodeKey, BlueprintNodeKey?> first, Func<BlueprintNodeKey, BlueprintNodeKey?> next)
    {
        return key => first(key) is { } mapped ? next(mapped) : null;
    }

    // The layout's places and unfolding of the script's nodes under their keys after the edit (two to one key: the later one's), the loose
    // nodes, frames and notes as they are
    public static BlueprintLayout Remap(BlueprintLayout layout, Func<BlueprintNodeKey, BlueprintNodeKey?> map)
    {
        var states = new Dictionary<string, BlueprintPoint>(StringComparer.Ordinal);
        foreach (var (state, place) in layout.States)
        {
            if (map(BlueprintNodeKey.State(state)) is { Kind: BlueprintKeyKind.State } key)
            {
                states[key.Name] = place;
            }
        }

        var nodes = new Dictionary<string, BlueprintPoint>(StringComparer.Ordinal);
        foreach (var (text, place) in layout.Nodes)
        {
            if (BlueprintNodeKey.Parse(text) is { } key && map(key) is { } mapped)
            {
                nodes[mapped.ToString()] = place;
            }
        }

        var unfolded = layout.Unfolded.Select(BlueprintNodeKey.Parse).Where(key => key != null).Select(key => map(key!.Value)).Where(key => key != null)
            .Select(key => key!.Value.ToString()).ToList();
        var remapped = layout with { States = states, Nodes = nodes, Unfolded = unfolded };
        return remapped.Equals(layout) ? layout : remapped;
    }

    // The gaps of the lists the edit renumbers: each before the element it was before (or its place, that element gone), a body's following
    // its state and body, gone with its state or body
    public static IReadOnlyList<BlueprintGap> Remap(IReadOnlyList<BlueprintGap> gaps, Func<BlueprintNodeKey, BlueprintNodeKey?> map)
    {
        var remapped = new List<BlueprintGap>();
        foreach (var gap in gaps)
        {
            if (gap.State == null)
            {
                var before = map(BlueprintNodeKey.Assigner(gap.Before));
                remapped.Add(gap with { Before = before?.Index ?? gap.Before });
            }
            else if (map(BlueprintNodeKey.Command(gap.State, gap.Body, -1)) is { Kind: BlueprintKeyKind.Command } body)
            {
                var before = map(BlueprintNodeKey.Command(gap.State, gap.Body, gap.Before));
                remapped.Add(new BlueprintGap(body.Name, body.Body, before is { } element && element.Name == body.Name && element.Body == body.Body ? element.Index : gap.Before));
            }
        }

        return remapped;
    }

    // An element's place after one moved from a place to another
    private static int Moved(int place, int from, int to)
    {
        if (place == from)
        {
            return to;
        }

        if (from < to && place > from && place <= to)
        {
            return place - 1;
        }

        return to < from && place >= to && place < from ? place + 1 : place;
    }

    private static bool IsCommandOf(BlueprintNodeKey key, string state, int body) => key.Kind == BlueprintKeyKind.Command && key.Name == state && key.Body == body;

    private static bool IsBodyOf(BlueprintNodeKey key, string state) => key.Kind is BlueprintKeyKind.Condition or BlueprintKeyKind.Command && key.Name == state;
}
