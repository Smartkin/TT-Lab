using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Twinsanity.AgentLab.SymbolTable;

namespace Twinsanity.AgentLab.Syntax;

// The names edits give and check, and finding what an edit is about
public static partial class BehaviourEdits
{
    // The definitions' symbols by their file, only ever looked up in once built
    private static readonly ConcurrentDictionary<string, AgentLabSymbolTable> Symbols = new();

    /// <summary>
    /// Why a state of the script can't be named so, none when it can: a name is an identifier no keyword or token type is spelled like
    /// (<see cref="AgentLabLexer.IsReservedKeyword"/>) and that nothing else of the behaviour has: another state, a control packet, a
    /// const, the behaviour itself, a command or condition of the definitions (their old names too), an enum's value or anything else
    /// AgentLab has built in, all of which the compiler gives the state a redefinition's error for
    /// </summary>
    /// <param name="script">The script the state is in, null for the names it doesn't decide</param>
    /// <param name="name">The name</param>
    /// <param name="actionDefinitionsFile">The definitions the script compiles with (<see cref="AgentLabDefinitionFiles"/>), null or empty
    /// for none</param>
    /// <param name="renaming">The state being renamed, whose own name it can keep</param>
    public static IReadOnlyList<string> WhyNotStateName(AgentLabScript script, string name, string actionDefinitionsFile, string renaming = null)
    {
        var reasons = new List<string>();
        if (string.IsNullOrEmpty(name))
        {
            reasons.Add("A state needs a name");
            return reasons;
        }

        if (name == renaming)
        {
            return reasons;
        }

        if (!AgentLabLexer.IsIdentifier(name))
        {
            reasons.Add($"{name} isn't a name: a name starts with a letter or _ and has only letters, digits and _");
            return reasons;
        }

        if (AgentLabLexer.IsReservedKeyword(name))
        {
            reasons.Add($"{name} is a word AgentLab keeps for itself");
        }

        if (script?.Behaviour is { } behaviour)
        {
            reasons.AddRange(WhatHasTheName(behaviour, name));
        }

        switch (SymbolsOf(actionDefinitionsFile).Lookup(name))
        {
            case null:
                break;
            case AgentLabActionSymbol { NewName: { } newName }:
                reasons.Add($"{name} is the old name of the command {newName}");
                break;
            case AgentLabActionSymbol:
                reasons.Add($"{name} is a command");
                break;
            case AgentLabConditionSymbol { NewName: { } newName }:
                reasons.Add($"{name} is the old name of the condition {newName}");
                break;
            case AgentLabConditionSymbol:
                reasons.Add($"{name} is a condition");
                break;
            case AgentLabConstSymbol { Type: AgentLabEnumSymbol enumeration }:
                reasons.Add($"{name} is a value of {enumeration.Name}");
                break;
            case AgentLabConstSymbol:
                reasons.Add($"{name} is a built-in constant");
                break;
            default:
                reasons.Add($"{name} is built into AgentLab");
                break;
        }

        return reasons;
    }

    /// <summary>
    /// The name a new state gets: <c>State_N</c> like the decompiler's, N the number of states or the next number that makes a name a
    /// state can have (<see cref="WhyNotStateName"/>)
    /// </summary>
    public static string NewStateName(AgentLabScript script, string actionDefinitionsFile)
    {
        for (var number = script?.Behaviour?.States.Count ?? 0;; number++)
        {
            var name = AgentLabFormat.StateName(number);
            if (WhyNotStateName(script, name, actionDefinitionsFile).Count == 0)
            {
                return name;
            }
        }
    }

    /// <summary>
    /// The name a new control packet of the state gets: <c>ControlPacket_N</c> like the decompiler's, N the state's index or the next
    /// number of a name nothing of the behaviour has
    /// </summary>
    /// <exception cref="AgentLabEditException">The script isn't a behaviour graph's that reads, or has no state of the name or two</exception>
    public static string NewControlPacketName(AgentLabScript script, string state)
    {
        var behaviour = new Editing(script).Behaviour;
        for (var number = StateNamed(behaviour, state).Index;; number++)
        {
            var name = AgentLabFormat.ControlPacketName(number);
            if (!WhatHasTheName(behaviour, name).Any())
            {
                return name;
            }
        }
    }

    private static IEnumerable<string> WhatHasTheName(BehaviourSyntax behaviour, string name)
    {
        if (behaviour.States.Any(state => state.Name == name))
        {
            yield return $"A state is named {name}";
        }

        if (behaviour.ControlPackets.Any(packet => packet.Name == name))
        {
            yield return $"A control packet is named {name}";
        }

        if (behaviour.Consts.Any(constant => constant.Name == name))
        {
            yield return $"A const is named {name}";
        }

        if (behaviour.Name == name)
        {
            yield return $"The behaviour is named {name}";
        }
    }

    // A control packet's name is a name of the behaviour like a state's; the names a script can't have the compiler tells
    private static void CheckPacketName(BehaviourSyntax behaviour, string name)
    {
        if (!AgentLabLexer.IsIdentifier(name) || AgentLabLexer.IsReservedKeyword(name))
        {
            throw new AgentLabEditException($"A control packet can't be named {name}: a name starts with a letter or _, has only letters, digits and _ and isn't a word AgentLab keeps for itself");
        }

        var taken = WhatHasTheName(behaviour, name).ToList();
        if (taken.Count > 0)
        {
            throw new AgentLabEditException($"A control packet can't be named {name}: {string.Join("; ", taken)}");
        }
    }

    private static AgentLabSymbolTable SymbolsOf(string actionDefinitionsFile)
    {
        return Symbols.GetOrAdd(actionDefinitionsFile ?? string.Empty,
            file => new AgentLabSymbolTableBuilder().BuildBuiltInTypes().BuildActions(file).BuildConditions().GetSymbolTable());
    }

    private static StateSyntax StateNamed(BehaviourSyntax behaviour, string name)
    {
        StateSyntax found = null;
        foreach (var state in behaviour.States)
        {
            if (state.Name != name)
            {
                continue;
            }

            if (found != null)
            {
                throw new AgentLabEditException($"Two states are named {name}, rename one in the code");
            }

            found = state;
        }

        return found ?? throw new AgentLabEditException($"The behaviour has no state {name}");
    }

    private static BodySyntax BodyAt(StateSyntax state, int index)
    {
        if (index < 0 || index >= state.Bodies.Count)
        {
            throw new AgentLabEditException($"{state.Name} has no body {index}, it has {state.Bodies.Count}");
        }

        return state.Bodies[index];
    }

    private static CommandSyntax CommandAt(BodySyntax body, string state, int index)
    {
        if (index < 0 || index >= body.Commands.Count)
        {
            throw new AgentLabEditException($"Body {body.Index} of {state} has no command {index}, it has {body.Commands.Count}");
        }

        return body.Commands[index];
    }

    private static ControlPacketSyntax PacketNamed(BehaviourSyntax behaviour, string name)
    {
        var packets = behaviour.ControlPackets.Where(packet => packet.Name == name).ToList();
        return packets.Count switch
        {
            0 => throw new AgentLabEditException($"The behaviour declares no control packet {name}"),
            1 => packets[0],
            _ => throw new AgentLabEditException($"Two control packets are named {name}, rename one in the code")
        };
    }
}
