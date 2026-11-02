using System;
using System.Collections.Generic;
using Twinsanity.AgentLab.AbstractSyntaxTree;
using Twinsanity.AgentLab.AbstractSyntaxTree.Attributes;
using Twinsanity.AgentLab.AbstractSyntaxTree.ControlPacket;

namespace Twinsanity.AgentLab.Syntax;

// Makes the syntax model of what the parser read: the grammar stays the parser's, the model only takes the tree's nodes and their spans
internal sealed class SyntaxModelBuilder
{
    private readonly string _text;
    // The script's tokens with their trivia and its comments by where they start, for the comments above states; none for a fragment
    private readonly AgentLabTokenList _tokens;
    private readonly Dictionary<int, CommentSyntax> _comments = new();
    // The script's references, the arguments' own (AgentLabReferences.SitesOf); none for a fragment
    private readonly IReadOnlyDictionary<ReferenceNode, AgentLabReferenceSite> _sites;

    public SyntaxModelBuilder(string text, AgentLabTokenList tokens = null, IReadOnlyList<CommentSyntax> comments = null,
        IReadOnlyDictionary<ReferenceNode, AgentLabReferenceSite> sites = null)
    {
        _text = text;
        _tokens = tokens;
        _sites = sites;
        if (comments == null)
        {
            return;
        }

        foreach (var comment in comments)
        {
            _comments[comment.Span.Start] = comment;
        }
    }

    // Every comment of the tokens' trivia in the text's order: a token's trailing trivia is what follows it on its line, so its comments
    // trail it, a leading one stands on a line of its own
    public static IReadOnlyList<CommentSyntax> Comments(AgentLabTokenList tokens)
    {
        var comments = new List<CommentSyntax>();
        for (var i = 0; i < tokens.Tokens.Count; i++)
        {
            AddComments(tokens, tokens.LeadingTrivia(i), false, comments);
            AddComments(tokens, tokens.TrailingTrivia(i), true, comments);
        }

        return ReadOnly(comments.ToArray());
    }

    public BehaviourSyntax Behaviour(BehaviourNode node)
    {
        var body = node.Body;
        var states = new StateSyntax[body.States.Children.Count];
        for (var i = 0; i < states.Length; i++)
        {
            states[i] = State((StateNode)body.States.Children[i], i);
        }

        var packets = new ControlPacketSyntax[body.ControlPackets.Children.Count];
        for (var i = 0; i < packets.Length; i++)
        {
            packets[i] = Packet((ControlPacketNode)body.ControlPackets.Children[i], states);
        }

        var consts = new ConstSyntax[body.Consts.Children.Count];
        for (var i = 0; i < consts.Length; i++)
        {
            consts[i] = Const((ConstDeclarationNode)body.Consts.Children[i]);
        }

        return new BehaviourSyntax(node.Name, Of(node.Token), node.Span, Of(node.OpenBrace), Of(node.CloseBrace), Attributes(node.Attributes), ReadOnly(states),
            ReadOnly(packets), ReadOnly(consts), body.Starter == null ? null : Starter(body.Starter));
    }

    public ConditionSyntax Condition(ConditionNode node)
    {
        // No parameter is an empty one before the closing parenthesis
        var parameterSpan = node.Number?.Span ?? new TextSpan(node.RightParen?.Start ?? node.Span.End, 0);
        return new ConditionSyntax(node.Name, Of(node.Token), node.Number == null ? null : TextOf(parameterSpan), parameterSpan, node.Span,
            node.Number == null ? null : Value(node.Number));
    }

    public IReadOnlyList<CommandSyntax> Commands(ActionListNode node)
    {
        if (node == null)
        {
            return Array.Empty<CommandSyntax>();
        }

        var commands = new CommandSyntax[node.Children.Count];
        for (var i = 0; i < commands.Length; i++)
        {
            commands[i] = Command((ActionNode)node.Children[i]);
        }

        return ReadOnly(commands);
    }

    public ArgumentSyntax Value(IAgentLabTreeNode node)
    {
        var reference = node is ReferenceNode referenceNode ? SiteOf(referenceNode) : null;
        var fields = node is FieldGroupNode group ? Fields(group) : Array.Empty<FieldSyntax>();
        return new ArgumentSyntax(KindOf(node), node.Span, TextOf(node.Span), reference, fields);
    }

    // A reference of none (empty parentheses, an empty fragment) is where it would be written: at the token after it. A number is written
    // bare like a name, its text as written
    public static ChildBehaviourSyntax Child(ReferenceNode node, int noneAt, TextSpan? parenSpan)
    {
        return node == null
            ? new ChildBehaviourSyntax(null, false, new TextSpan(noneAt, 0), parenSpan, null)
            : new ChildBehaviourSyntax(node.Text, node.Form != AgentLabReferenceForm.String, node.Span, parenSpan, node.Form);
    }

    private IReadOnlyList<FieldSyntax> Fields(FieldGroupNode group)
    {
        var fields = new FieldSyntax[group.Fields.Count];
        for (var i = 0; i < fields.Length; i++)
        {
            var (name, value) = group.Fields[i];
            fields[i] = new FieldSyntax(name.GetValue<string>(), Of(name), TextSpan.FromBounds(name.Start, value.Span.End), Value(value));
        }

        return ReadOnly(fields);
    }

    // The node's site among the script's references; a node the walk didn't find (none is left out of it) gets one of no command
    private AgentLabReferenceSite SiteOf(ReferenceNode node)
    {
        return _sites != null && _sites.TryGetValue(node, out var site) ? site : new AgentLabReferenceSite(node.Spec, node.Form, node.Text, node.Span, null);
    }

    private StateSyntax State(StateNode node, int index)
    {
        var parens = TextSpan.FromBounds(node.LeftParen.Start, node.RightParen.End);
        var child = Child(node.BehaviourId as ReferenceNode, node.RightParen.Start, parens);
        var bodies = new BodySyntax[node.Bodies?.Children.Count ?? 0];
        for (var i = 0; i < bodies.Length; i++)
        {
            bodies[i] = Body((StateBodyNode)node.Bodies.Children[i], i);
        }

        return new StateSyntax(index, node.Name, Of(node.Token), node.Span, TextSpan.FromBounds(node.StateKeyword.Start, node.RightParen.End), Of(node.OpenBrace),
            Of(node.CloseBrace), Attributes(node.Attributes), child, ReadOnly(bodies), LeadingComments(node.FirstToken));
    }

    private BodySyntax Body(StateBodyNode node, int index)
    {
        var kind = node.Kind switch
        {
            StateBodyKind.If => BodyKind.If,
            StateBodyKind.Else => BodyKind.Else,
            _ => BodyKind.Completion
        };
        // else and completion are their keyword, their made-up condition isn't written
        var isIf = kind == BodyKind.If;
        var head = isIf ? TextSpan.FromBounds(node.Token.Start, node.Threshold.Span.End) : Of(node.Token);
        return new BodySyntax(index, kind, node.Span, head, Of(node.OpenBrace), Of(node.CloseBrace), isIf ? Condition(node.Condition) : null, node.IsNot,
            node.Comparison is { } comparison ? Of(comparison) : null, BodyValue(node.Threshold, node.ThresholdStatement), BodyValue(node.Window, node.WindowStatement),
            BodyValue(node.Weight, node.WeightStatement), BodyValue(node.Restart, node.RestartStatement), Commands(node.ActionList),
            node.StateExecute == null ? null : new ExecuteSyntax(node.StateExecute.StateName, Of(node.StateExecute.Token), node.StateExecute.Span));
    }

    // An if's threshold is in its head, the values written as statements have theirs
    private ValueSyntax BodyValue(IAgentLabTreeNode value, TextSpan? statement)
    {
        return value == null ? null : new ValueSyntax(TextOf(value.Span), value.Span, statement);
    }

    private CommandSyntax Command(ActionNode node)
    {
        var arguments = new ArgumentSyntax[node.Parameters?.Children.Count ?? 0];
        for (var i = 0; i < arguments.Length; i++)
        {
            arguments[i] = Value(((ParamNode)node.Parameters.Children[i]).Value);
        }

        return new CommandSyntax(node.Name, Of(node.Token), node.Span, TextOf(node.Span), ReadOnly(arguments));
    }

    private ControlPacketSyntax Packet(ControlPacketNode node, IReadOnlyList<StateSyntax> states)
    {
        var body = node.Body;
        var settings = new List<PacketValueSyntax>();
        foreach (var setting in body.SettingsNodes ?? Array.Empty<ControlPacketSettingNode>())
        {
            settings.Add(PacketValue(setting.Name, setting.Token, setting.Assign, setting.Span));
        }

        var data = new List<PacketValueSyntax>();
        foreach (var value in body.DataNodes ?? Array.Empty<ControlPacketDataNode>())
        {
            data.Add(PacketValue(value.Name, value.Token, value.Assign, value.Span));
        }

        var usedBy = new List<string>();
        foreach (var state in states)
        {
            if (state.ControlPacket?.Value == node.Name)
            {
                usedBy.Add(state.Name);
            }
        }

        return new ControlPacketSyntax(node.Name, Of(node.Token), node.Span, Of(node.OpenBrace), Of(node.CloseBrace), ReadOnly(settings.ToArray()), ReadOnly(data.ToArray()),
            Braces(body.SettingsOpenBrace, body.SettingsCloseBrace), Braces(body.DataOpenBrace, body.DataCloseBrace), ReadOnly(usedBy.ToArray()));
    }

    private PacketValueSyntax PacketValue(string name, AgentLabToken nameToken, AssignNode assign, TextSpan span)
    {
        return new PacketValueSyntax(name, Of(nameToken), TextOf(assign.Right.Span), span, assign.Right.Span);
    }

    private StarterSyntax Starter(StarterNode node)
    {
        var assigners = new AssignerSyntax[node.Body.Children.Count];
        for (var i = 0; i < assigners.Length; i++)
        {
            var assigner = (StarterAssignerNode)node.Body.Children[i];
            var fields = new AssignerFieldSyntax[assigner.Children.Count];
            for (var f = 0; f < fields.Length; f++)
            {
                var field = (StarterAssignNode)assigner.Children[f];
                var value = field.Assign.Right.Span;
                fields[f] = new AssignerFieldSyntax(field.Token.GetValue<string>(), Of(field.Token), TextOf(value), value, field.Span);
            }

            assigners[i] = new AssignerSyntax(i, assigner.Span, Of(assigner.OpenBrace), Of(assigner.CloseBrace), ReadOnly(fields), TextOf(assigner.Span));
        }

        return new StarterSyntax(node.Span, Of(node.OpenBrace), Of(node.CloseBrace), ReadOnly(assigners));
    }

    private ConstSyntax Const(ConstDeclarationNode node)
    {
        var name = (ConstNode)node.Assign.Left;
        return new ConstSyntax(name.Name, Of(name.Token), node.Span, TextOf(node.Assign.Right.Span), node.Assign.Right.Span);
    }

    private IReadOnlyList<AttributeSyntax> Attributes(AttributeListNode list)
    {
        if (list == null)
        {
            return Array.Empty<AttributeSyntax>();
        }

        var attributes = new AttributeSyntax[list.Children.Count];
        for (var i = 0; i < attributes.Length; i++)
        {
            attributes[i] = Attribute(list.Children[i]);
        }

        return ReadOnly(attributes);
    }

    private AttributeSyntax Attribute(IAgentLabTreeNode node)
    {
        return node switch
        {
            StartFromAttributeNode startFrom => Attribute(AttributeKind.StartFrom, node, Of(startFrom.Token)),
            PriorityAttributeNode priority => Attribute(AttributeKind.Priority, node, priority.Priority.Span),
            GraphPriorityAttributeNode graphPriority => Attribute(AttributeKind.GraphPriority, node, graphPriority.Priority.Span),
            ControlPacketAttributeNode packet => Attribute(AttributeKind.ControlPacket, node, Of(packet.Token)),
            UseObjectSlotAttributeNode slot => Attribute(AttributeKind.UseObjectSlot, node, slot.SlotName.Span),
            InterruptingAttributeNode => Attribute(AttributeKind.Interrupting, node, null),
            GlobalIndexAttributeNode globalIndex => Attribute(AttributeKind.GlobalIndex, node, globalIndex.Index.Span),
            InstanceTypeAttributeNode instanceType => Attribute(AttributeKind.InstanceType, node, instanceType.Key.Span),
            _ => throw new InvalidOperationException($"The syntax model has no attribute of {node.GetType().Name}")
        };
    }

    private AttributeSyntax Attribute(AttributeKind kind, IAgentLabTreeNode node, TextSpan? valueSpan)
    {
        return new AttributeSyntax(kind, node.Span, valueSpan is { } span ? TextOf(span) : null, valueSpan);
    }

    // The comments of the lines right above the token, each on its line alone, up to a line without one. The token's leading trivia
    // is whole lines (the token before it took the rest of its own line) and then the token's indent
    private IReadOnlyList<CommentSyntax> LeadingComments(AgentLabToken first)
    {
        var index = _tokens == null || first.Line == 0 ? -1 : IndexOfToken(first.Start);
        if (index < 0)
        {
            return Array.Empty<CommentSyntax>();
        }

        var trivia = _tokens.LeadingTrivia(index);
        var comments = new List<CommentSyntax>();
        // The end of the line above the token's, none when the token doesn't start its line
        var lineEnd = LastEndOfLine(trivia, trivia.Length);
        while (lineEnd >= 0)
        {
            var lineStart = LastEndOfLine(trivia, lineEnd) + 1;
            CommentSyntax comment = null;
            for (var i = lineStart; i < lineEnd; i++)
            {
                if (trivia[i].Kind == AgentLabTrivia.TriviaKind.Comment)
                {
                    comment = _comments[trivia[i].Start];
                }
            }

            if (comment == null)
            {
                break;
            }

            comments.Add(comment);
            lineEnd = lineStart - 1;
        }

        comments.Reverse();
        return ReadOnly(comments.ToArray());
    }

    private static int LastEndOfLine(ReadOnlySpan<AgentLabTrivia> trivia, int before)
    {
        for (var i = before - 1; i >= 0; i--)
        {
            if (trivia[i].Kind == AgentLabTrivia.TriviaKind.EndOfLine)
            {
                return i;
            }
        }

        return -1;
    }

    private int IndexOfToken(int start)
    {
        var tokens = _tokens.Tokens;
        var low = 0;
        var high = tokens.Count - 1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var at = tokens[middle].Start;
            if (at == start)
            {
                return middle;
            }

            if (at < start)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return -1;
    }

    private static void AddComments(AgentLabTokenList tokens, ReadOnlySpan<AgentLabTrivia> trivia, bool trailing, List<CommentSyntax> comments)
    {
        foreach (var piece in trivia)
        {
            if (piece.Kind == AgentLabTrivia.TriviaKind.Comment)
            {
                comments.Add(new CommentSyntax(new TextSpan(piece.Start, piece.Length), tokens.GetText(piece), trailing));
            }
        }
    }

    // A value is a number with any signs in front of it, a name a const's, operations and array elements expressions; what the binder
    // made a reference one whatever it's written as
    private static ArgumentKind KindOf(IAgentLabTreeNode node)
    {
        switch (node)
        {
            case ReferenceNode:
                return ArgumentKind.Reference;
            case NumberNode:
                return ArgumentKind.Number;
            case UnaryOperationNode unary:
                var operand = unary.Expression;
                while (operand is UnaryOperationNode inner)
                {
                    operand = inner.Expression;
                }

                return operand is NumberNode ? ArgumentKind.Number : ArgumentKind.Expression;
            case BooleanNode:
                return ArgumentKind.Bool;
            case StringNode:
                return ArgumentKind.String;
            case TaggedLiteralNode:
                return ArgumentKind.Tagged;
            case FieldGroupNode:
                return ArgumentKind.Fields;
            case ArrayNode:
                return ArgumentKind.Expression;
            case ConstNode:
                return ArgumentKind.Const;
            default:
                return ArgumentKind.Expression;
        }
    }

    private static TextSpan? Braces(AgentLabToken? open, AgentLabToken? close)
    {
        return open is { } from && close is { } to ? TextSpan.FromBounds(from.Start, to.End) : null;
    }

    private static TextSpan Of(AgentLabToken token)
    {
        return new TextSpan(token.Start, token.Length);
    }

    private string TextOf(TextSpan span)
    {
        return _text.Substring(span.Start, span.Length);
    }

    private static IReadOnlyList<T> ReadOnly<T>(T[] elements)
    {
        return elements.Length == 0 ? Array.Empty<T>() : Array.AsReadOnly(elements);
    }
}
