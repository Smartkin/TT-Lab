using System;
using System.Collections.Generic;
using System.Linq;

namespace Twinsanity.AgentLab.SymbolTable;

internal class AgentLabActionSymbol : AgentLabSymbol
{
    public int Id { get; }
    public AgentLabSymbolTable Parameters { get; internal init; }
    /// <summary>
    /// The game has no class for the command's index: scripts calling it get an error
    /// </summary>
    public bool IsDeleted { get; init; }
    /// <summary>
    /// What the command does, for the hover hints
    /// </summary>
    public string Description { get; init; }
    /// <summary>
    /// The command's own name when this is one of its old names, which scripts get an error for; null for the command's own
    /// </summary>
    public string NewName { get; init; }
    
    public AgentLabActionSymbol(string name, int id, AgentLabSymbol type, params AgentLabSymbol[] parameters) : base(name, type)
    {
        Id = id;
        Parameters = new AgentLabSymbolTable(false);
        if (parameters == null)
        {
            return;
        }
        
        foreach (var parameter in parameters)
        {
            Parameters.Define(parameter);
        }
    }

    public override String ToString()
    {
        var resultString = $"<action {Name}(";
        var index = 0;
        if (Parameters != null)
        {
            var paramsAmount = Parameters.GetSymbols<AgentLabParamSymbol>().Count();
            foreach (var parameter in Parameters.GetSymbols<AgentLabParamSymbol>())
            {
                if (index != paramsAmount - 1)
                {
                    resultString += parameter + ", ";
                }
                else
                {
                    resultString += parameter;
                }

                index++;
            }
        }

        resultString += ")>";
        return resultString;
    }
}