using System;
using System.Collections.Generic;
using System.Linq;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Blueprints;

internal sealed record BlueprintStateShape(string Name, int Width, int Height);

// A body's execute: the state it's in goes to the other one
internal readonly record struct BlueprintLink(string From, string To);

// What laying a behaviour graph's blueprint out needs of it: its states with their cards' sizes in the script's order, where their bodies
// go and the state it starts in
internal sealed class BlueprintGraphShape
{
    private readonly Dictionary<string, BlueprintStateShape> _byName;

    public BlueprintGraphShape(IEnumerable<BlueprintStateShape> states, IEnumerable<BlueprintLink> links, string? startState)
    {
        States = states.ToList();
        Links = links.ToList();
        _byName = new Dictionary<string, BlueprintStateShape>(StringComparer.Ordinal);
        foreach (var state in States)
        {
            if (state.Width <= 0 || state.Height <= 0)
            {
                throw new ArgumentException($"State {state.Name}'s card is {state.Width} by {state.Height}", nameof(states));
            }

            if (!_byName.TryAdd(state.Name, state))
            {
                throw new ArgumentException($"Two states are named {state.Name}", nameof(states));
            }
        }

        foreach (var link in Links)
        {
            if (!_byName.ContainsKey(link.From) || !_byName.ContainsKey(link.To))
            {
                throw new ArgumentException($"A link from {link.From} to {link.To} goes from or to a state there isn't", nameof(links));
            }
        }

        if (startState != null && !_byName.ContainsKey(startState))
        {
            throw new ArgumentException($"The start state {startState} isn't one of the states", nameof(startState));
        }

        StartState = startState ?? (States.Count > 0 ? States[0].Name : null);
    }

    public static BlueprintGraphShape Empty { get; } = new([], [], null);

    public IReadOnlyList<BlueprintStateShape> States { get; }

    // In the script's order, a state's bodies in theirs; a jump to its own state and several from a state to another kept
    public IReadOnlyList<BlueprintLink> Links { get; }

    // The first state when none is given, null only without states
    public string? StartState { get; }

    public BlueprintStateShape? Find(string state) => _byName.GetValueOrDefault(state);

    // The shape of a behaviour script: none of one that doesn't parse or isn't a behaviour's. A layout keeps states by their names, so of
    // two states of a name the first is the card, and the bodies of both go from it; an execute to a state the script doesn't have goes
    // nowhere, and a [StartFrom] naming none starts from the first state
    public static BlueprintGraphShape Of(AgentLabScript script)
    {
        if (script.Behaviour is not { } behaviour || behaviour.States.Count == 0)
        {
            return Empty;
        }

        var states = new List<BlueprintStateShape>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var state in behaviour.States)
        {
            if (names.Add(state.Name))
            {
                states.Add(new BlueprintStateShape(state.Name, BlueprintMetrics.CardWidth, BlueprintMetrics.CardHeight(state)));
            }
        }

        var links = new List<BlueprintLink>();
        foreach (var state in behaviour.States)
        {
            foreach (var body in state.Bodies)
            {
                if (body.Execute is { } execute && names.Contains(execute.Target))
                {
                    links.Add(new BlueprintLink(state.Name, execute.Target));
                }
            }
        }

        return new BlueprintGraphShape(states, links, behaviour.StartState?.Name);
    }
}
