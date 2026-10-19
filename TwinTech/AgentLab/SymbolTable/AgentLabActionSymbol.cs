using System;
using System.Collections.Generic;
using System.Linq;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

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

    // Whether the game reads the reference of a parameter or of its field, AgentLabCommandDef.ReadsReference on a script's values: one that
    // isn't a slot of a list always; a slot of a list while its place among the list's slots (the command's references counted by the same
    // parameter, in the order of the parameters and their fields) is below the count; a slot of RequestFocus's hanging list also while its
    // place in that list is below that list's count, as long as the list's count isn't 0. A count whose value countOf can't tell (null)
    // takes the slot for read
    public bool ReadsReference(AgentLabParamSymbol parameter, AgentLabArgumentField field, Func<string, long?> countOf)
    {
        var reference = field == null ? parameter.Reference : field.Reference;
        if (reference == null || string.IsNullOrEmpty(reference.CountedBy))
        {
            return true;
        }

        var count = countOf(reference.CountedBy);
        if (count == null)
        {
            return true;
        }

        if (count == 0)
        {
            return false;
        }

        if (PlaceOf(parameter, field, other => other.CountedBy == reference.CountedBy) < count)
        {
            return true;
        }

        if (string.IsNullOrEmpty(reference.Hanging))
        {
            return false;
        }

        var hanging = countOf(reference.Hanging);
        return hanging == null || PlaceOf(parameter, field, other => other.Hanging == reference.Hanging) < hanging;
    }

    // The place of a reference among the command's references a test picks, in the order of the parameters and their fields
    private int PlaceOf(AgentLabParamSymbol parameter, AgentLabArgumentField field, Predicate<AgentLabReferenceDef> isOfTheList)
    {
        var place = 0;
        foreach (var other in Parameters.GetSymbols<AgentLabParamSymbol>())
        {
            if (other.Fields == null)
            {
                if (other.Reference != null && isOfTheList(other.Reference))
                {
                    if (other == parameter && field == null)
                    {
                        return place;
                    }

                    place++;
                }

                continue;
            }

            foreach (var otherField in other.Fields)
            {
                if (otherField.Reference == null || !isOfTheList(otherField.Reference))
                {
                    continue;
                }

                if (other == parameter && field != null && otherField.Name == field.Name)
                {
                    return place;
                }

                place++;
            }
        }

        return place;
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