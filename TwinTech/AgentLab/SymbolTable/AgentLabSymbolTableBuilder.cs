using System;
using System.Collections.Concurrent;
using System.IO;
using Twinsanity.AgentLab.AbstractSyntaxTree;

namespace Twinsanity.AgentLab.SymbolTable;

public class AgentLabSymbolTableBuilder
{
    // Definition files never change while running (registered ones are named by their texts' hash) and parsing them took most
    // of every compile, their trees are only read so they can be shared
    private static readonly ConcurrentDictionary<string, IAgentLabTreeNode> ParsedDefinitions = new();

    private readonly AgentLabSymbolTableNodeVisitor _visitor = new();
    // The conditions go with the commands: registered commands have conditions of their own
    private string _actionDefinitionFile = "";
    private string _conditionDefinitionFile;

    public AgentLabSymbolTableBuilder()
    {
        
    }

    internal AgentLabSymbolTable GetSymbolTable()
    {
        return _visitor.SymbolTable;
    }

    public AgentLabSymbolTableBuilder BuildBuiltInTypes()
    {
        _visitor.SymbolTable.InitBuiltInTypes();
        
        return this;
    }

    /// <summary>
    /// Defines the conditions that go with the commands built before (<see cref="AgentLabDefinitionFiles.ConditionsFor"/>)
    /// </summary>
    public AgentLabSymbolTableBuilder BuildConditions()
    {
        _conditionDefinitionFile = AgentLabDefinitionFiles.ConditionsFor(_actionDefinitionFile);
        _visitor.Visit(GetDefinitions(_conditionDefinitionFile));
        
        return this;
    }

    /// <summary>
    /// Defines the commands of the definitions of the name, embedded or registered (<see cref="AgentLabDefinitionFiles"/>),
    /// none for an empty name. Registered commands have conditions of their own, so their actions are built before the conditions
    /// </summary>
    /// <exception cref="InvalidOperationException">The conditions were built before commands with conditions of their own</exception>
    public AgentLabSymbolTableBuilder BuildActions(string actionDefinitionFile = "")
    {
        if (actionDefinitionFile != "")
        {
            if (_conditionDefinitionFile != null && _conditionDefinitionFile != AgentLabDefinitionFiles.ConditionsFor(actionDefinitionFile))
            {
                throw new InvalidOperationException($"The conditions were built before {actionDefinitionFile}, which has conditions of its own: build the actions first");
            }

            _actionDefinitionFile = actionDefinitionFile;
            _visitor.Visit(GetDefinitions(actionDefinitionFile));
        }

        return this;
    }

    // Registered definitions are parsed when they're registered
    internal static void KeepDefinitions(string definitionFile, IAgentLabTreeNode definitions)
    {
        ParsedDefinitions.TryAdd(definitionFile, definitions);
    }

    private static IAgentLabTreeNode GetDefinitions(string definitionFile)
    {
        return ParsedDefinitions.GetOrAdd(definitionFile, file =>
        {
            using var reader = new StringReader(AgentLabDefinitionFiles.ReadText(file));
            var parser = new AgentLabParser(new AgentLabLexer(reader));
            return parser.Parse();
        });
    }

    /// <summary>
    /// Makes the states' behaviour references get checked against what exists
    /// </summary>
    public AgentLabSymbolTableBuilder CheckBehaviours(Func<string, bool> behaviourExists)
    {
        _visitor.BehaviourExists = behaviourExists;
        return this;
    }

    public AgentLabSymbolTableBuilder BuildFromAst(IAgentLabTreeNode tree)
    {
        _visitor.Visit(tree);

        return this;
    }

    public override String ToString()
    {
        return _visitor.SymbolTable.ToString();
    }
}