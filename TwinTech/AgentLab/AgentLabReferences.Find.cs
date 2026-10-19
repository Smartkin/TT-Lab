using System;
using System.Collections.Generic;
using System.Linq;
using Twinsanity.AgentLab.AbstractSyntaxTree;
using Twinsanity.AgentLab.SymbolTable;
using Twinsanity.AgentLab.Syntax;

namespace Twinsanity.AgentLab;

/// <summary>
/// The references a script writes, found the way the compiler finds them
/// </summary>
public static partial class AgentLabReferences
{
    /// <summary>
    /// Every reference of a script that parses, in the order they're written: the states' child behaviours and, with definitions, the
    /// objects, collision surfaces and particle systems its commands, their packed arguments' fields and its conditions refer to. They're
    /// bound like the compiler binds them (<see cref="AgentLabCompiler.Check"/>), so a command or condition the definitions don't have,
    /// an old name, a deleted one and a command given another count of arguments have none, and a value that can't be a reference (an
    /// expression, a float, a bool, a tagged literal) isn't one; a name is one whatever it names, a script's const too, which the check
    /// refuses. Never throws: a script that doesn't parse has none, nor definitions that don't read
    /// </summary>
    /// <param name="script">AgentLab code</param>
    /// <param name="actionDefinitionsFile">Name of the AgentLab file that contains action definitions, null for the child behaviours alone</param>
    /// <param name="commandsOnly">Whether the script can only be a list of commands, like an object's command pack</param>
    public static IReadOnlyList<AgentLabReferenceSite> Find(string script, string actionDefinitionsFile, bool commandsOnly = false)
    {
        return Find(script, actionDefinitionsFile, commandsOnly, out _);
    }

    /// <summary>
    /// Every reference of a script that parses like <see cref="Find(string, string, bool)"/>, telling where and why one that doesn't parse
    /// stopped
    /// </summary>
    /// <param name="script">AgentLab code</param>
    /// <param name="actionDefinitionsFile">Name of the AgentLab file that contains action definitions, null for the child behaviours alone</param>
    /// <param name="commandsOnly">Whether the script can only be a list of commands, like an object's command pack</param>
    /// <param name="error">The error the script's parse stopped at, null when it parsed: the one <see cref="AgentLabScript.Error"/> has, or
    /// for a list of commands (<paramref name="commandsOnly"/>, which refuses anything else) the one
    /// <see cref="AgentLabCompiler.DiagnoseCommands"/> gives as its <see cref="AgentLabDiagnostics.SyntaxError"/></param>
    public static IReadOnlyList<AgentLabReferenceSite> Find(string script, string actionDefinitionsFile, bool commandsOnly, out AgentLabSyntaxError error)
    {
        script ??= string.Empty;
        error = null;
        IAgentLabTreeNode tree;
        try
        {
            var parser = new AgentLabParser(new AgentLabLexer(script));
            tree = commandsOnly ? parser.ParseCommands() : parser.Parse();
        }
        catch (Exception exception)
        {
            error = AgentLabScript.ErrorOf(exception, script, AgentLabScript.LineStarts(script));
            return Array.Empty<AgentLabReferenceSite>();
        }

        if (tree == null)
        {
            return Array.Empty<AgentLabReferenceSite>();
        }

        try
        {
            var definitions = AgentLabDefinitionTables.TryOf(actionDefinitionsFile);
            if (definitions != null)
            {
                AgentLabReferenceBinder.Bind(tree, definitions);
            }

            var sites = SitesOf(tree, definitions);
            return sites.Count == 0 ? Array.Empty<AgentLabReferenceSite>() : Array.AsReadOnly(sites.Select(site => site.Site).ToArray());
        }
        catch (Exception)
        {
            // a tree the binder or the walk can't take (a bug) has nothing to say of its references
            return Array.Empty<AgentLabReferenceSite>();
        }
    }

    // Every reference node of a tree the binder bound (the states' children are the parser's), with where it is and what it's an argument of,
    // in the text's order. The definitions name the commands' and conditions' parameters, the ones the binder bound with
    internal static List<(ReferenceNode Node, AgentLabReferenceSite Site)> SitesOf(IAgentLabTreeNode tree, AgentLabSymbolTable definitions)
    {
        var sites = new List<(ReferenceNode Node, AgentLabReferenceSite Site)>();
        switch (tree)
        {
            case BehaviourNode behaviour:
                foreach (var state in behaviour.Body.States.Children.OfType<StateNode>())
                {
                    if (state.BehaviourId is ReferenceNode child)
                    {
                        sites.Add((child, SiteOf(child, state.Name, null, null)));
                    }

                    foreach (var body in state.Bodies?.Children.OfType<StateBodyNode>() ?? Enumerable.Empty<StateBodyNode>())
                    {
                        AddCondition(body.Condition, definitions, sites);
                        AddActions(body.ActionList, definitions, sites);
                    }
                }

                break;
            case BehaviourLibraryNode library:
                foreach (var linear in library.LinearBehaviours.Children.OfType<LinearBehaviourNode>())
                {
                    AddActions(linear.Actions, definitions, sites);
                }

                AddAction(library.CreationAction, definitions, sites);
                break;
            case ActionListNode actions:
                AddActions(actions, definitions, sites);
                break;
        }

        // OrderBy keeps the order of references starting together, there are none
        return sites.OrderBy(site => site.Site.Span.Start).ToList();
    }

    private static void AddCondition(ConditionNode condition, AgentLabSymbolTable definitions, List<(ReferenceNode Node, AgentLabReferenceSite Site)> sites)
    {
        if (condition?.Number is ReferenceNode reference)
        {
            var parameter = (definitions?.Lookup(condition.Name) as AgentLabConditionSymbol)?.Parameter;
            sites.Add((reference, SiteOf(reference, condition.Name, parameter?.Name, null)));
        }
    }

    private static void AddActions(ActionListNode actions, AgentLabSymbolTable definitions, List<(ReferenceNode Node, AgentLabReferenceSite Site)> sites)
    {
        foreach (var action in actions?.Children.OfType<ActionNode>() ?? Enumerable.Empty<ActionNode>())
        {
            AddAction(action, definitions, sites);
        }
    }

    private static void AddAction(ActionNode action, AgentLabSymbolTable definitions, List<(ReferenceNode Node, AgentLabReferenceSite Site)> sites)
    {
        if (action?.Parameters == null)
        {
            return;
        }

        // The binder only binds a command given as many arguments as it has parameters scripts write, in their order
        var parameters = definitions?.Lookup(action.Name) is AgentLabActionSymbol symbol ? AgentLabReferenceBinder.ReadParameters(symbol) : null;
        var arguments = action.Parameters.Children;
        for (var i = 0; i < arguments.Count; i++)
        {
            var parameter = parameters != null && i < parameters.Count ? parameters[i].Name : null;
            switch ((arguments[i] as ParamNode)?.Value)
            {
                case ReferenceNode reference:
                    sites.Add((reference, SiteOf(reference, action.Name, parameter, null)));
                    break;
                case FieldGroupNode group:
                    foreach (var (name, value) in group.Fields)
                    {
                        if (value is ReferenceNode field)
                        {
                            sites.Add((field, SiteOf(field, action.Name, parameter, name.GetValue<string>())));
                        }
                    }

                    break;
            }
        }
    }

    private static AgentLabReferenceSite SiteOf(ReferenceNode node, string owner, string parameter, string field)
    {
        return new AgentLabReferenceSite(node.Spec, node.Form, node.Text, node.Span, owner, parameter, field);
    }
}
