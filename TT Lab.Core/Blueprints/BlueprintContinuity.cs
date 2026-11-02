using System;
using System.Collections.Generic;
using System.Linq;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Blueprints;

// What a layout makes of a script's text changing under it
internal static class BlueprintContinuity
{
    // The places a change of the text keeps (MapOf): a state renamed in the code keeps its node's place, and so does every node it renumbered
    // (a body's condition and commands, an assigner), a const or packet renamed. What the new script hasn't got any more keeps its place
    // while it's of a name (a state with its nodes, a const, a packet), so a state cut and pasted back comes back where it was: pruning
    // drops them. What still names an old name is the checker's to report. Scripts that don't parse change nothing
    public static BlueprintLayout Carry(AgentLabScript oldScript, AgentLabScript newScript, BlueprintLayout layout)
    {
        if (oldScript.Behaviour == null || newScript.Behaviour == null)
        {
            return layout;
        }

        return BlueprintKeyMaps.Remap(layout, MapOf(oldScript, newScript, layout, true));
    }

    // What a change of the text makes of the nodes' keys, each to its key after it, null for one gone: states renamed (Renames, but to a
    // new name the layout has a place for, which keeps it), within each state kept or renamed its bodies aligned by their texts and within
    // each body its commands (BlueprintAlignment, a body's text changed in place keeping its nodes), the starter's assigners the same, a
    // const or packet renamed like a state; a command key of index -1 stands for its body (BlueprintKeyMaps' gaps). Of a script that
    // doesn't parse, every key the same
    public static Func<BlueprintNodeKey, BlueprintNodeKey?> MapOf(AgentLabScript oldScript, AgentLabScript newScript, BlueprintLayout? layout = null) =>
        MapOf(oldScript, newScript, layout, false);

    private static Func<BlueprintNodeKey, BlueprintNodeKey?> MapOf(AgentLabScript oldScript, AgentLabScript newScript, BlueprintLayout? layout, bool keepNamed)
    {
        if (oldScript.Behaviour is not { } before || newScript.Behaviour is not { } after)
        {
            return BlueprintKeyMaps.Same;
        }

        var states = Names(before.States.Select(state => state.Name).ToList(), after.States.Select(state => state.Name).ToList(),
            layout == null ? null : (Func<string, bool>)layout.States.ContainsKey);
        var consts = Names(before.Consts.Select(constant => constant.Name).ToList(), after.Consts.Select(constant => constant.Name).ToList(), null);
        var packets = Names(before.ControlPackets.Select(packet => packet.Name).ToList(), after.ControlPackets.Select(packet => packet.Name).ToList(), null);
        var bodies = new Dictionary<(string, int), (string State, int Body, bool HasCondition)>();
        var commands = new Dictionary<(string, int, int), BlueprintNodeKey>();
        foreach (var (from, to) in states)
        {
            if (to == null || before.FindState(from) is not { } old || after.FindState(to) is not { } current)
            {
                continue;
            }

            var bodyAlignment = BlueprintAlignment.Align(old.Bodies.Select(body => TextOf(oldScript, body.Span)).ToList(),
                current.Bodies.Select(body => TextOf(newScript, body.Span)).ToList());
            for (var j = 0; j < current.Bodies.Count; j++)
            {
                var i = bodyAlignment.Before[j];
                if (i < 0)
                {
                    continue;
                }

                bodies[(from, i)] = (to, j, current.Bodies[j].Condition != null);
                var commandAlignment = BlueprintAlignment.Align(old.Bodies[i].Commands.Select(command => command.Text).ToList(),
                    current.Bodies[j].Commands.Select(command => command.Text).ToList());
                for (var k = 0; k < commandAlignment.Before.Length; k++)
                {
                    if (commandAlignment.Before[k] >= 0)
                    {
                        commands[(from, i, commandAlignment.Before[k])] = BlueprintNodeKey.Command(to, j, k);
                    }
                }
            }
        }

        var assigners = BlueprintAlignment.Align(before.Starter?.Assigners.Select(assigner => assigner.Text).ToList() ?? [],
            after.Starter?.Assigners.Select(assigner => assigner.Text).ToList() ?? []).Before;
        return key =>
        {
            switch (key.Kind)
            {
                case BlueprintKeyKind.State:
                    return Named(states, key, keepNamed);
                case BlueprintKeyKind.Condition or BlueprintKeyKind.Command when states.TryGetValue(key.Name, out var state):
                    if (state == null)
                    {
                        return keepNamed ? key : null;
                    }

                    if (!bodies.TryGetValue((key.Name, key.Body), out var body))
                    {
                        return null;
                    }

                    if (key.Kind == BlueprintKeyKind.Condition)
                    {
                        return body.HasCondition ? BlueprintNodeKey.Condition(body.State, body.Body) : null;
                    }

                    return key.Index < 0 ? BlueprintNodeKey.Command(body.State, body.Body, -1) : commands.TryGetValue((key.Name, key.Body, key.Index), out var command) ? command : null;
                case BlueprintKeyKind.Const:
                    return Named(consts, key, keepNamed);
                case BlueprintKeyKind.Packet:
                    return Named(packets, key, keepNamed);
                case BlueprintKeyKind.Assigner:
                    var at = Array.IndexOf(assigners, key.Index);
                    return at >= 0 ? BlueprintNodeKey.Assigner(at) : key.Index < 0 || key.Index >= (before.Starter?.Assigners.Count ?? 0) ? key : null;
                default:
                    return key;
            }
        };
    }

    // Each name of the old script to its name in the new one (renamed, or the same), null for one gone; a rename to a name the layout has a
    // place for already isn't one
    private static Dictionary<string, string?> Names(IReadOnlyList<string> oldNames, IReadOnlyList<string> newNames, Func<string, bool>? hasPlace)
    {
        var renames = Renames(oldNames, newNames);
        var kept = newNames.ToHashSet(StringComparer.Ordinal);
        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var name in oldNames)
        {
            names.TryAdd(name, renames.TryGetValue(name, out var to) && hasPlace?.Invoke(to) != true ? to : kept.Contains(name) ? name : null);
        }

        return names;
    }

    // A name's key after the change: what's not of the old script stays (the layout's own), what's gone stays while it's kept
    private static BlueprintNodeKey? Named(Dictionary<string, string?> names, BlueprintNodeKey key, bool keepNamed)
    {
        if (!names.TryGetValue(key.Name, out var name))
        {
            return key;
        }

        return name != null ? key with { Name = name } : keepNamed ? key : null;
    }

    private static string TextOf(AgentLabScript script, TextSpan span) => script.Text.Substring(span.Start, span.Length);

    // The states a change of the text renamed, their old names to their new ones (what Carry moves the entries of): none when either
    // script doesn't parse
    public static IReadOnlyDictionary<string, string> Renames(AgentLabScript oldScript, AgentLabScript newScript)
    {
        if (oldScript.Behaviour is not { } before || newScript.Behaviour is not { } after)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        return Renames(before.States.Select(state => state.Name).ToList(), after.States.Select(state => state.Name).ToList());
    }

    // One name gone and one come, or states differing only by names at the same places, each old name to the new one there; none
    // otherwise, a name in both having moved, which no rename does
    public static IReadOnlyDictionary<string, string> Renames(IReadOnlyList<string> oldStates, IReadOnlyList<string> newStates)
    {
        var renames = new Dictionary<string, string>(StringComparer.Ordinal);
        var oldNames = oldStates.ToHashSet(StringComparer.Ordinal);
        var newNames = newStates.ToHashSet(StringComparer.Ordinal);
        var gone = oldStates.Where(name => !newNames.Contains(name)).Distinct().ToList();
        var come = newStates.Where(name => !oldNames.Contains(name)).Distinct().ToList();
        if (gone.Count == 0 || come.Count == 0)
        {
            return renames;
        }

        if (gone.Count == 1 && come.Count == 1)
        {
            renames[gone[0]] = come[0];
            return renames;
        }

        if (oldStates.Count != newStates.Count)
        {
            return renames;
        }

        for (var i = 0; i < oldStates.Count; i++)
        {
            if (oldStates[i] == newStates[i])
            {
                continue;
            }

            if (newNames.Contains(oldStates[i]) || oldNames.Contains(newStates[i]))
            {
                return new Dictionary<string, string>(StringComparer.Ordinal);
            }

            renames.TryAdd(oldStates[i], newStates[i]);
        }

        return renames;
    }

    // Without the places and unfolding of the nodes the script doesn't have (states, their bodies' conditions and commands, consts, packets,
    // assigners); a script that doesn't parse keeps them all
    public static BlueprintLayout Prune(AgentLabScript script, BlueprintLayout layout)
    {
        if (script.Behaviour is not { } behaviour)
        {
            return layout;
        }

        var keys = KeysOf(behaviour);
        return layout.WithStatesOnly(behaviour.States.Select(state => state.Name)).WithNodesOnly(keys.Contains);
    }

    // The keys of the nodes a behaviour's script has
    public static HashSet<BlueprintNodeKey> KeysOf(BehaviourSyntax behaviour)
    {
        var keys = new HashSet<BlueprintNodeKey> { BlueprintNodeKey.Behaviour };
        keys.UnionWith(behaviour.Consts.Select(constant => BlueprintNodeKey.Const(constant.Name)));
        keys.UnionWith(behaviour.ControlPackets.Select(packet => BlueprintNodeKey.Packet(packet.Name)));
        keys.UnionWith(behaviour.Starter?.Assigners.Select(assigner => BlueprintNodeKey.Assigner(assigner.Index)) ?? []);
        foreach (var state in behaviour.States)
        {
            keys.Add(BlueprintNodeKey.State(state.Name));
            foreach (var body in state.Bodies)
            {
                if (body.Condition != null)
                {
                    keys.Add(BlueprintNodeKey.Condition(state.Name, body.Index));
                }

                keys.UnionWith(body.Commands.Select((_, index) => BlueprintNodeKey.Command(state.Name, body.Index, index)));
            }
        }

        return keys;
    }
}
