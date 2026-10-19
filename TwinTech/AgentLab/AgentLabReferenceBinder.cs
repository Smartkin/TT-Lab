using System.Collections.Generic;
using System.Linq;
using Twinsanity.AgentLab.AbstractSyntaxTree;
using Twinsanity.AgentLab.SymbolTable;

namespace Twinsanity.AgentLab;

/// <summary>
/// Puts reference nodes in place of the values a script gives where the definitions say a command or condition reads an object's ID, a
/// collision surface's ID or a particle system's index: whole arguments, the fields of packed ones and conditions' parameters. The parser
/// knows no definitions, so a name there is a const to it. Only what can be a reference is bound (a name, a string, an integer, with a -
/// before it or not); commands and conditions it doesn't know, old names and arguments of another count are left to the symbol pass,
/// which tells what's wrong with them and with a value in a reference's place that isn't one
/// </summary>
internal static class AgentLabReferenceBinder
{
    public static void Bind(IAgentLabTreeNode tree, AgentLabSymbolTable definitions)
    {
        switch (tree)
        {
            case BehaviourNode behaviour:
                foreach (var state in behaviour.Body.States.Children.OfType<StateNode>())
                {
                    foreach (var body in state.Bodies?.Children.OfType<StateBodyNode>() ?? Enumerable.Empty<StateBodyNode>())
                    {
                        BindCondition(body.Condition, definitions);
                        BindActions(body.ActionList, definitions);
                    }
                }

                break;
            case BehaviourLibraryNode library:
                foreach (var linear in library.LinearBehaviours.Children.OfType<LinearBehaviourNode>())
                {
                    BindActions(linear.Actions, definitions);
                }

                BindAction(library.CreationAction, definitions);
                break;
            case ActionListNode actions:
                BindActions(actions, definitions);
                break;
        }
    }

    private static void BindActions(ActionListNode actions, AgentLabSymbolTable definitions)
    {
        if (actions == null)
        {
            return;
        }

        foreach (var action in actions.Children.OfType<ActionNode>())
        {
            BindAction(action, definitions);
        }
    }

    private static void BindAction(ActionNode action, AgentLabSymbolTable definitions)
    {
        if (action?.Parameters == null || definitions.Lookup(action.Name) is not AgentLabActionSymbol { NewName: null, IsDeleted: false } symbol)
        {
            return;
        }

        var parameters = ReadParameters(symbol);
        var given = action.Parameters.Children;
        if (given.Count != parameters.Count)
        {
            return;
        }

        for (var i = 0; i < given.Count; i++)
        {
            if (given[i] is not ParamNode argument)
            {
                continue;
            }

            var parameter = parameters[i];
            if (parameter.Fields == null)
            {
                if (parameter.Reference != null && Wrap(argument.Value, parameter.ReferenceSpec) is { } reference)
                {
                    argument.Value = reference;
                }

                continue;
            }

            if (argument.Value is not FieldGroupNode group)
            {
                continue;
            }

            for (var f = 0; f < group.Fields.Count; f++)
            {
                var (name, value) = group.Fields[f];
                var field = parameter.FindField(name.GetValue<string>());
                if (field?.Reference != null && Wrap(value, AgentLabParamSymbol.SpecOf(field)) is { } reference)
                {
                    group.Fields[f] = (name, reference);
                }
            }
        }
    }

    private static void BindCondition(ConditionNode condition, AgentLabSymbolTable definitions)
    {
        if (condition?.Number == null || definitions.Lookup(condition.Name) is not AgentLabConditionSymbol { NewName: null, IsDeleted: false } symbol)
        {
            return;
        }

        if (symbol.Parameter is { Reference: not null } parameter && Wrap(condition.Number, parameter.ReferenceSpec) is { } reference)
        {
            condition.Number = reference;
        }
    }

    // The parameters scripts give, the ones the game reads
    internal static List<AgentLabParamSymbol> ReadParameters(AgentLabActionSymbol action)
    {
        var parameters = action.Parameters?.GetSymbols<AgentLabParamSymbol>() ?? Enumerable.Empty<AgentLabParamSymbol>();
        return parameters.Where(parameter => !parameter.IsUnread).ToList();
    }

    // What can be a reference: a name (none and any among them), a string, an integer, with a - before it for a whole word's; anything else
    // stays what it is for the symbol pass to refuse
    private static ReferenceNode Wrap(IAgentLabTreeNode value, AgentLabReferenceSpec spec)
    {
        ReferenceNode reference;
        switch (value)
        {
            case ReferenceNode:
                return null;
            case ConstNode name when name is not ArrayNode:
                reference = ReferenceNode.OfWord(name.Token, spec);
                break;
            case StringNode text:
                reference = ReferenceNode.OfString(text.Token, spec);
                break;
            case NumberNode { Token.Type: AgentLabToken.TokenType.Integer } number:
                reference = ReferenceNode.OfNumber(number.Token, false, spec);
                break;
            case UnaryOperationNode { Token.Type: AgentLabToken.TokenType.SubtractOperator, Expression: NumberNode { Token.Type: AgentLabToken.TokenType.Integer } number }:
                reference = ReferenceNode.OfNumber(number.Token, true, spec);
                break;
            default:
                return null;
        }

        // The value covers what it was written with: its parentheses, a number's sign
        var written = (AgentLabTreeNode)value;
        reference.Cover(written.FirstToken, written.LastToken);
        return reference;
    }
}
