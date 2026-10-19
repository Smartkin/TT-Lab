using System;
using System.Collections.Concurrent;
using Twinsanity.AgentLab.SymbolTable;

namespace Twinsanity.AgentLab;

// The symbol table of each definitions name (its commands, its conditions and the built-in types), made once: the binder, completion and
// hover only read it, so it's shared by every thread. A name that doesn't read isn't kept, it may be registered later
internal static class AgentLabDefinitionTables
{
    private static readonly ConcurrentDictionary<string, AgentLabSymbolTable> Tables = new();

    public static AgentLabSymbolTable Of(string actionDefinitionsFile)
    {
        return Tables.GetOrAdd(actionDefinitionsFile ?? string.Empty,
            file => new AgentLabSymbolTableBuilder().BuildBuiltInTypes().BuildActions(file).BuildConditions().GetSymbolTable());
    }

    // Null for no name and for definitions that don't read
    public static AgentLabSymbolTable TryOf(string actionDefinitionsFile)
    {
        if (actionDefinitionsFile == null)
        {
            return null;
        }

        try
        {
            return Of(actionDefinitionsFile);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
