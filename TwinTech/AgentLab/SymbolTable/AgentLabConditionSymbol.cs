using System;

namespace Twinsanity.AgentLab.SymbolTable;

internal class AgentLabConditionSymbol : AgentLabSymbol
{
    public AgentLabSymbol ReturnType { get; }
    public AgentLabSymbol ParameterType { get; }
    public int Id { get; }
    /// <summary>
    /// The game has no class for the condition's index: scripts using it get an error
    /// </summary>
    public bool IsDeleted { get; init; }
    /// <summary>
    /// What the condition does, for the hover hints
    /// </summary>
    public string Description { get; init; }
    /// <summary>
    /// The condition's own name when this is one of its old names, which scripts get an error for; null for the condition's own
    /// </summary>
    public string NewName { get; init; }
    /// <summary>
    /// The parameter its check reads, null for a condition that reads none (scripts give it none, it's written as 0)
    /// </summary>
    public AgentLabParamSymbol Parameter => ParameterType as AgentLabParamSymbol;
    
    public AgentLabConditionSymbol(string name, int id, AgentLabSymbol type, AgentLabSymbol returnType, AgentLabSymbol parameterType = null) : base(name, type)
    {
        ParameterType = parameterType;
        ReturnType = returnType;
        Id = id;
    }

    public override String ToString() => $"<condition {Name}:{Type}({ParameterType})>";
}