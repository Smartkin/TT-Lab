using System;
using System.Collections.Generic;
using System.Linq;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Blueprints;

// What a layout makes of a script's text changing under it
internal static class BlueprintContinuity
{
    // A state renamed in the code keeps its card's place: when the new script has one name the old one hasn't and lacks one it had, or
    // their states differ only by names at the same places, each old name's entry goes to the new name (one the new name has already
    // stays). What still names the old one is the checker's to report. Scripts that don't parse change nothing
    public static BlueprintLayout Carry(AgentLabScript oldScript, AgentLabScript newScript, BlueprintLayout layout)
    {
        if (oldScript.Behaviour is not { } before || newScript.Behaviour is not { } after)
        {
            return layout;
        }

        return Carry(before.States.Select(state => state.Name).ToList(), after.States.Select(state => state.Name).ToList(), layout);
    }

    // The same of the states' names in their scripts' order, two of a name kept
    public static BlueprintLayout Carry(IReadOnlyList<string> oldStates, IReadOnlyList<string> newStates, BlueprintLayout layout)
    {
        foreach (var (from, to) in Renames(oldStates, newStates))
        {
            if (!layout.States.ContainsKey(to))
            {
                layout = layout.WithRenamedState(from, to);
            }
        }

        return layout;
    }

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

    // Without the entries of states the script doesn't have; a script that doesn't parse keeps them all
    public static BlueprintLayout Prune(AgentLabScript script, BlueprintLayout layout)
    {
        return script.Behaviour is { } behaviour ? layout.WithStatesOnly(behaviour.States.Select(state => state.Name)) : layout;
    }
}
