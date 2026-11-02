using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Twinsanity.AgentLab.AbstractSyntaxTree;
using Twinsanity.AgentLab.AbstractSyntaxTree.Attributes;
using Twinsanity.AgentLab.AbstractSyntaxTree.ControlPacket;
using Twinsanity.AgentLab.Analyzers;
using Twinsanity.AgentLab.Resolvers.Interfaces.Compiler;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace Twinsanity.AgentLab.SymbolTable;

internal class AgentLabSymbolTableNodeVisitor : NodeVisitor
{
    private Func<int> stateIdGenerator;
    private Func<int, int> actionIdGenerator;
    private Func<int, int> conditionIdGenerator;
    
    public AgentLabSymbolTable SymbolTable { get; private set; }

    // The names TT Lab 1.x gave what it had no name of, AUnknown_N commands and Unknown_N conditions (with _DELETED or _NOT_FOUND
    // after the ones it knew the game had no class for)
    private static readonly Regex IndexName = new(@"^(A?)Unknown_(\d+)(?:_[A-Z_]+)?$");

    /// <summary>
    /// Looks the references written as names and strings up (a state's child behaviour, the objects, collision surfaces and particle
    /// systems of commands and conditions) and tells what's wrong with numbers; null leaves names and strings unchecked
    /// </summary>
    public IReferenceResolver References { get; set; }

    /// <summary>
    /// Set while a script's tree is diagnosed: every statement's error goes here and the check goes on past it, the warnings too.
    /// Without it the first error is thrown and warnings are left out
    /// </summary>
    public List<AgentLabDiagnostic> Diagnostics { get; set; }

    // The const declarations whose name was taken, their values aren't worked out: their name's error is theirs
    private readonly HashSet<ConstDeclarationNode> _constsNotDefined = new();
    // The names of the consts, states and packets the script declares that were taken before (by a built-in name, a command, ...): what
    // names one means the script's own, so it gets no error of its own, the declaration's stands for it (one error, not one per use)
    private readonly HashSet<string> _constNamesNotDefined = new();
    private readonly HashSet<string> _stateNamesNotDefined = new();
    private readonly HashSet<string> _packetNamesNotDefined = new();
    // The script's consts: the built-in consts (a packet's data and settings, an assigner's RefListIndex) have no value, they're only set
    private readonly HashSet<AgentLabSymbol> _scriptConsts = new();
    // The value of the control packet's data being checked, the one place the game reads an instance's floats
    private IAgentLabTreeNode _packetDataValue;
    // The values of the script's consts worked out, and of its operations, which the compiler works out the same way: what's checked
    // against a field's or parameter's range is the value it compiles to, an expression's too
    private readonly Dictionary<string, object> _constValues = new();
    private readonly Dictionary<IAgentLabTreeNode, object> _operationValues = new(ReferenceEqualityComparer.Instance);

    public AgentLabSymbolTableNodeVisitor()
    {
        stateIdGenerator = GetIdGenerator();
        actionIdGenerator = GetEditableIdGenerator();
        conditionIdGenerator = GetEditableIdGenerator();
        
        SymbolTable = new AgentLabSymbolTable();
        Visitors.Add(typeof(ConstNode), VisitConst);
        Visitors.Add(typeof(ArrayNode), VisitArrayNode);
        Visitors.Add(typeof(BehaviourNode), VisitBehaviour);
        Visitors.Add(typeof(BehaviourBodyNode), VisitBehaviourBody);
        Visitors.Add(typeof(StarterNode), VisitStarterNode);
        Visitors.Add(typeof(StarterBodyNode), VisitStarterBodyNode);
        Visitors.Add(typeof(StarterAssignerNode), VisitStarterAssignerNode);
        Visitors.Add(typeof(StarterAssignNode), VisitStarterAssignNode);
        Visitors.Add(typeof(ConstDeclarationListNode), VisitConstList);
        Visitors.Add(typeof(AssignNode), VisitAssign);
        Visitors.Add(typeof(ConstDeclarationNode), VisitConstDeclaration);
        Visitors.Add(typeof(UnaryOperationNode), VisitUnaryOperationNode);
        Visitors.Add(typeof(BinaryOperationNode), VisitBinaryOperation);
        Visitors.Add(typeof(NumberNode), VisitNumber);
        Visitors.Add(typeof(StringNode), VisitString);
        Visitors.Add(typeof(BooleanNode), VisitBoolean);
        Visitors.Add(typeof(StateListNode), VisitStateList);
        Visitors.Add(typeof(StateNode), VisitState);
        Visitors.Add(typeof(StateBodyNode), VisitStateBodyNode);
        Visitors.Add(typeof(StateBodyListNode), VisitStateBodyListNode);
        Visitors.Add(typeof(ActionListNode), VisitActionListNode);
        Visitors.Add(typeof(ActionNode), VisitActionNode);
        Visitors.Add(typeof(ParamListNode), VisitParamListNode);
        Visitors.Add(typeof(ParamNode), VisitParamNode);
        Visitors.Add(typeof(ConditionNode), VisitConditionNode);
        Visitors.Add(typeof(AttributeListNode), VisitAttributeListNode);
        Visitors.Add(typeof(PriorityAttributeNode), VisitPriorityAttributeNode);
        Visitors.Add(typeof(GraphPriorityAttributeNode), VisitGraphPriorityAttributeNode);
        Visitors.Add(typeof(StartFromAttributeNode), VisitStartFromAttributeNode);
        Visitors.Add(typeof(UseObjectSlotAttributeNode), VisitUseObjectSlotAttribute);
        Visitors.Add(typeof(ObjectSlotNameNode), VisitObjectSlotName);
        Visitors.Add(typeof(ControlPacketAttributeNode), VisitControlPacketAttribute);
        Visitors.Add(typeof(InterruptingAttributeNode), VisitNoop);
        Visitors.Add(typeof(TaggedLiteralNode), VisitTaggedLiteral);
        Visitors.Add(typeof(StateExecuteNode), VisitStateExecute);
        Visitors.Add(typeof(ControlPacketListNode), VisitControlPacketList);
        Visitors.Add(typeof(ControlPacketNode), VisitControlPacket);
        Visitors.Add(typeof(ControlPacketBodyNode), VisitControlPacketBodyNode);
        Visitors.Add(typeof(ControlPacketDataNode), VisitControlPacketDataNode);
        Visitors.Add(typeof(ControlPacketSettingNode), VisitControlPacketSettingNode);
        Visitors.Add(typeof(BehaviourLibraryNode), VisitBehaviourLibraryNode);
        Visitors.Add(typeof(GlobalIndexAttributeNode), VisitGlobalIndexAttributeNode);
        Visitors.Add(typeof(InstanceTypeAttributeNode), VisitInstanceTypeAttributeNode);
        Visitors.Add(typeof(LinearBehaviourListNode), VisitLinearBehaviourListNode);
        Visitors.Add(typeof(LinearBehaviourNode), VisitLinearBehaviourNode);
        Visitors.Add(typeof(ParamDefinitionNode), VisitParamDefinitionNode);
        Visitors.Add(typeof(FieldGroupNode), VisitFieldGroupNode);
        Visitors.Add(typeof(ParamDefinitionListNode), VisitParamDefinitionListNode);
        Visitors.Add(typeof(ActionDefinitionListNode), VisitActionDefinitionListNode);
        Visitors.Add(typeof(ActionDefinitionNode), VisitActionDefinitionNode);
        Visitors.Add(typeof(ConditionDefinitionListNode), VisitConditionDefinitionListNode);
        Visitors.Add(typeof(ConditionDefinitionNode), VisitConditionDefinitionNode);
        Visitors.Add(typeof(AliasNode), VisitAlias);
        Visitors.Add(typeof(ReferenceNode), VisitReferenceNode);
    }

    private Func<int, int> GetEditableIdGenerator()
    {
        var id = 0;
        return (newId) =>
        {
            if (newId == -1)
            {
                return id++;
            }
            
            id = newId;
            return id;

        };
    }

    private Func<int> GetIdGenerator()
    {
        var id = 0;
        return () => id++;
    }

    // A statement checked on its own: while diagnosing, its error is recorded and the check goes on past it, otherwise it's thrown.
    // Visit gives an error of no place the place of the node it was visiting, an error of a check done here gets the node's
    private bool Check(IAgentLabTreeNode node, Action check)
    {
        if (Diagnostics == null)
        {
            check();
            return true;
        }

        try
        {
            check();
            return true;
        }
        catch (Exception e)
        {
            if (e is not AgentLabSyntaxException && node is AgentLabTreeNode { CoversTokens: true } spanned)
            {
                e = new AgentLabSyntaxException(e.Message, spanned.ErrorTokens.First, spanned.ErrorTokens.Last, e);
            }

            Diagnostics.Add(AgentLabDiagnostic.Of(e));
            return false;
        }
    }

    private void VisitChecked(IAgentLabTreeNode node)
    {
        if (node != null)
        {
            Check(node, () => Visit(node));
        }
    }

    // Only a diagnosis gives warnings, they don't stop a script from compiling
    private void Warn(string message, IAgentLabTreeNode node)
    {
        if (Diagnostics != null && node is AgentLabTreeNode { CoversTokens: true } spanned)
        {
            Diagnostics.Add(AgentLabDiagnostic.Warning(message, spanned.FirstToken, spanned.LastToken));
        }
    }

    // An error about all of a node (a value, a call) where it covers tokens of the script, else at the token given
    private static AgentLabSyntaxException ErrorAt(string message, IAgentLabTreeNode node, AgentLabToken fallback)
    {
        return node is AgentLabTreeNode { CoversTokens: true } spanned
            ? new AgentLabSyntaxException(message, spanned.FirstToken, spanned.LastToken)
            : new AgentLabSyntaxException(message, fallback);
    }

    // The type of a value whose error is already told (a const whose value has one): what's done with it gets no error of its own,
    // which would be the same error again. Only diagnosing gets there, a check stops at the first error
    private static bool IsUnknown(AgentLabSymbol type)
    {
        return type == null || type.Name == nameof(AgentLabToken.TokenType.Undefined);
    }

    private AgentLabSymbol UnknownType => SymbolTable.Lookup(nameof(AgentLabToken.TokenType.Undefined));

    // Types go by their names: every behaviour's table defines the primitives again, and the built-in names' types are the definitions'
    private static bool IsType(AgentLabSymbol type, string name)
    {
        return type?.Name == name;
    }

    private static bool IsNumber(AgentLabSymbol type)
    {
        return IsType(type, nameof(AgentLabToken.TokenType.IntegerType)) || IsType(type, nameof(AgentLabToken.TokenType.FloatType));
    }

    // What a type's value is, said in the errors of a value given where another kind goes. The edits say it of a value kind
    // (BehaviourEdits.Described) and the canvas of a pin type (BlueprintGraph.Describe) in the same words, so a const refused anywhere reads
    // alike; they aren't one, each has kinds the others don't (the compiler's types no hex words or angles, the pins the structure's)
    private static string Described(AgentLabSymbol type)
    {
        if (type is AgentLabEnumSymbol)
        {
            return $"a value of {type.Name}";
        }

        return type.Name switch
        {
            nameof(AgentLabToken.TokenType.IntegerType) => "an integer",
            nameof(AgentLabToken.TokenType.FloatType) => "a float",
            nameof(AgentLabToken.TokenType.BooleanType) => "true or false",
            nameof(AgentLabToken.TokenType.StringType) => "a string",
            AgentLabSymbolTable.TaggedLiteralTypeName => "a tagged literal",
            _ => type.Name
        };
    }

    // An enum's value given where a number goes (written there, or a const of one): its error names its enum and the place, at the value
    private static void CheckNoEnumValue(IAgentLabTreeNode value, AgentLabSymbol type, string place, string takes, AgentLabToken fallback)
    {
        if (EnumValueGiven(value, type, place, takes) is { } message)
        {
            throw ErrorAt(message, value, fallback);
        }
    }

    private static string EnumValueGiven(IAgentLabTreeNode value, AgentLabSymbol type, string place, string takes)
    {
        return type is AgentLabEnumSymbol && value is ConstNode name ? $"{name.Name} is {Described(type)}, {place} takes {takes}" : null;
    }

    private Object VisitStartFromAttributeNode(IAgentLabTreeNode node)
    {
        var startFromAttribute = (StartFromAttributeNode)node;
        CheckIsState(startFromAttribute.StateName, startFromAttribute.Token);
        return null;
    }

    private void CheckIsState(string name, AgentLabToken token)
    {
        var symbol = SymbolTable.Lookup(name);
        if (symbol == null)
        {
            throw new AgentLabSyntaxException($"Undefined state {name}", token);
        }

        if (symbol.Type?.Name != nameof(AgentLabToken.TokenType.State) && !_stateNamesNotDefined.Contains(name))
        {
            throw new AgentLabSyntaxException($"{name} isn't a state", token);
        }
    }

    private Object VisitPriorityAttributeNode(IAgentLabTreeNode node)
    {
        var priority = (PriorityAttributeNode)node;
        CheckInteger("Priority", priority.Priority);
        return null;
    }

    private Object VisitGraphPriorityAttributeNode(IAgentLabTreeNode node)
    {
        var priority = (GraphPriorityAttributeNode)node;
        CheckInteger("GraphPriority", priority.Priority);
        return null;
    }

    private void CheckInteger(string attribute, NumberNode number)
    {
        var type = Visit(number) as AgentLabSymbol;
        if (!IsUnknown(type) && type.Name != nameof(AgentLabToken.TokenType.IntegerType))
        {
            throw ErrorAt($"[{attribute}] takes an integer, not {NumberText(number)}", number, number.Token);
        }
    }

    // A number the way a script writes it, whatever the culture: a float keeps its point (20.0, not 20)
    private static string NumberText(NumberNode number)
    {
        return number.Value switch
        {
            float value => TaggedValue.FloatLiteral(value) ?? value.ToString("R", CultureInfo.InvariantCulture),
            IFormattable value => value.ToString(null, CultureInfo.InvariantCulture),
            var value => value?.ToString()
        };
    }

    private Object VisitAttributeListNode(IAgentLabTreeNode node)
    {
        var attributes = (AttributeListNode)node;
        foreach (var attribute in attributes.Children)
        {
            VisitChecked(attribute);
        }
        return null;
    }

    // A state has a control packet, an object slot, and its child behaviour when it runs no slot: the compiler takes the last
    // [ControlPacket] and [UseObjectSlot] given, the rest are left out
    private void WarnAboutStateAttributes(StateNode state)
    {
        var attributes = state.Attributes.Children;
        for (var i = 0; i < attributes.Count; i++)
        {
            var attribute = attributes[i];
            if (attribute is not (InterruptingAttributeNode or UseObjectSlotAttributeNode or ControlPacketAttributeNode))
            {
                Warn($"A state takes no {AttributeName(attribute)}, it's left out", attribute);
            }
            else if (attributes.Skip(i + 1).Any(later => later.GetType() == attribute.GetType()))
            {
                Warn($"{AttributeName(attribute)} is given again later, only the last one counts", attribute);
            }
        }

        if (state.BehaviourId is ReferenceNode reference && attributes.Any(attribute => attribute is UseObjectSlotAttributeNode))
        {
            Warn($"The state runs the object's behaviour slot of its [UseObjectSlot], its child behaviour {reference} is left out", reference);
        }
    }

    // A behaviour and a library take the first of each of their attributes, the rest are left out
    private void WarnAboutAttributes(AttributeListNode attributes, string owner, params Type[] kinds)
    {
        if (attributes == null)
        {
            return;
        }

        var given = new HashSet<Type>();
        foreach (var attribute in attributes.Children)
        {
            if (!kinds.Contains(attribute.GetType()))
            {
                Warn($"A {owner} takes no {AttributeName(attribute)}, it's left out", attribute);
            }
            else if (!given.Add(attribute.GetType()))
            {
                Warn($"{AttributeName(attribute)} was given before, only the first one counts", attribute);
            }
        }
    }

    private static string AttributeName(IAgentLabTreeNode attribute)
    {
        const string suffix = "AttributeNode";
        var name = attribute.GetType().Name;
        return $"[{(name.EndsWith(suffix) ? name[..^suffix.Length] : name)}]";
    }

    private Object VisitStateBodyListNode(IAgentLabTreeNode node)
    {
        var stateBodyList = (StateBodyListNode)node;

        for (var i = 0; i < stateBodyList.Children.Count; i++)
        {
            var body = (StateBodyNode)stateBodyList.Children[i];
            if (body.Kind == StateBodyKind.Completion && i != 0)
            {
                Check(body, () => throw new AgentLabSyntaxException("The completion block has to be the first body of its state", body.Token));
            }

            Visit(body);
        }

        return null;
    }

    private Object VisitTaggedLiteral(IAgentLabTreeNode node)
    {
        var literal = (TaggedLiteralNode)node;
        var valueType = Visit(literal.Value) as AgentLabSymbol;
        if (!IsUnknown(valueType) && !IsNumber(valueType))
        {
            throw new AgentLabSyntaxException($"{literal.Name}() takes a number", literal.Token);
        }

        if (literal.Name is "Prop" or "Raw" or "Int" && IsType(valueType, nameof(AgentLabToken.TokenType.FloatType)))
        {
            throw new AgentLabSyntaxException($"{literal.Name}() takes an integer", literal.Token);
        }

        return SymbolTable.Lookup(AgentLabSymbolTable.TaggedLiteralTypeName);
    }

    private Object VisitAlias(IAgentLabTreeNode node)
    {
        var alias = (AliasNode)node;
        return alias.Name;
    }

    private Object VisitConditionDefinitionNode(IAgentLabTreeNode node)
    {
        var condDef = (ConditionDefinitionNode)node;

        if (SymbolTable.Lookup(condDef.Name) != null)
        {
            // TODO: Raise redefinition error instead of throwing an exception
            throw new Exception($"Condition {condDef.Name} redefinition!");
        }

        int conditionIndex;
        if (condDef.Index != null && condDef.Index is not NoOpNode)
        {
            var numberNode = (NumberNode)condDef.Index;
            var numType = Visit(condDef.Index) as AgentLabSymbol;
            AssertType(SymbolTable.Lookup(nameof(AgentLabToken.TokenType.IntegerType)), numType, condDef.Index, condDef.Token);
            
            conditionIndex = conditionIdGenerator((int)numberNode.Value);
        }
        else
        {
            conditionIndex = conditionIdGenerator(-1);
        }
        
        var conditionSymbol = new AgentLabConditionSymbol(condDef.Name, conditionIndex, SymbolTable.Lookup(nameof(AgentLabToken.TokenType.Condition)),
            SymbolTable.Lookup(nameof(AgentLabToken.TokenType.FloatType)), Visit(condDef.Parameter) as AgentLabSymbol)
        {
            IsDeleted = condDef.Deleted,
            Description = condDef.Description
        };
        SymbolTable.Define(conditionSymbol);

        AddOldNamesOfCondition(conditionSymbol, condDef.OldNames as IAgentLabListNode);
        
        return null;
    }

    // The names a condition went by before are known so scripts using them get an error naming its own
    private void AddOldNamesOfCondition(AgentLabConditionSymbol condition, IAgentLabListNode oldNames)
    {
        if (oldNames == null)
        {
            return;
        }
        
        foreach (var oldNameNode in oldNames.Children)
        {
            var oldName = (string)Visit(oldNameNode);
            if (SymbolTable.Lookup(oldName) != null)
            {
                // TODO: Raise redefinition error instead of throwing an exception
                throw new Exception($"Old name already defined {oldName}");
            }
            
            SymbolTable.Define(new AgentLabConditionSymbol(oldName, condition.Id, SymbolTable.Lookup(nameof(AgentLabToken.TokenType.Condition)), SymbolTable.Lookup(nameof(AgentLabToken.TokenType.FloatType)), condition.ParameterType)
            {
                IsDeleted = condition.IsDeleted,
                Description = condition.Description,
                NewName = condition.IsDeleted ? null : condition.Name
            });
        }
    }

    private Object VisitConditionDefinitionListNode(IAgentLabTreeNode node)
    {
        var condDefList = (ConditionDefinitionListNode)node;

        foreach (var condDef in condDefList.Children)
        {
            Visit(condDef);
        }
        
        return null;
    }

    private Object VisitParamDefinitionNode(IAgentLabTreeNode node)
    {
        var paramDef = (ParamDefinitionNode)node;
        var oldFields = paramDef.OldFields == null ? null : FieldLayout(paramDef.Name, paramDef.OldFields);
        if (paramDef.Fields == null)
        {
            return new AgentLabParamSymbol(paramDef.Name, SymbolTable.Lookup(paramDef.Type.Type.ToString()))
            {
                IsUnread = paramDef.Unread,
                OldFields = oldFields,
                Reference = paramDef.Reference
            };
        }

        return new AgentLabParamSymbol(paramDef.Name, SymbolTable.Lookup(nameof(AgentLabToken.TokenType.PackedType)), FieldLayout(paramDef.Name, paramDef.Fields))
        {
            IsUnread = paramDef.Unread,
            OldFields = oldFields
        };
    }

    // The fields follow each other from bit 0 and have to fill the dword, so every value of the game's scripts has a form
    private static List<AgentLabArgumentField> FieldLayout(string parameter, List<FieldDefinitionNode> definitions)
    {
        var fields = new List<AgentLabArgumentField>();
        var bit = 0;
        foreach (var field in definitions)
        {
            if (fields.Any(other => other.Name == field.Name))
            {
                throw new AgentLabSyntaxException($"Field {field.Name} of {parameter} is defined twice", field.Token.Line, field.Token.Column);
            }

            fields.Add(new AgentLabArgumentField
            {
                Name = field.Name,
                Bit = bit,
                Width = field.Width,
                Type = field.Type switch
                {
                    AgentLabToken.TokenType.BooleanType => AgentLabArgumentField.BoolType,
                    AgentLabToken.TokenType.SignedIntegerType => AgentLabArgumentField.SignedIntType,
                    _ => AgentLabArgumentField.IntType
                },
                Unread = field.Unread,
                Reference = field.Reference
            });
            bit += field.Width;
        }

        if (bit != 32)
        {
            var token = definitions[^1].Token;
            throw new AgentLabSyntaxException($"The fields of {parameter} take {bit} bits, they have to take 32", token.Line, token.Column);
        }

        return fields;
    }

    private Object VisitFieldGroupNode(IAgentLabTreeNode node)
    {
        var group = (FieldGroupNode)node;
        foreach (var (_, value) in group.Fields)
        {
            Visit(value);
        }

        return SymbolTable.Lookup(AgentLabSymbolTable.FieldGroupTypeName);
    }

    // The names and types of a {name = value, ...} argument against the parameter's fields the game reads
    private void CheckFieldGroup(FieldGroupNode group, AgentLabParamSymbol parameter, string actionName, Func<AgentLabArgumentField, bool> readsReference)
    {
        if (parameter.Fields == null)
        {
            var now = parameter.OldFields != null ? " now" : "";
            throw ErrorAt($"Parameter {parameter.Name} of {actionName} is a value{now}, not fields", group, group.Token);
        }

        var seen = new HashSet<string>();
        foreach (var (name, value) in group.Fields)
        {
            var fieldName = name.GetValue<string>();
            var field = parameter.FindField(fieldName);
            if (field == null)
            {
                throw new AgentLabSyntaxException(parameter.WhyNoField(fieldName, actionName), name);
            }

            if (!seen.Add(fieldName))
            {
                throw new AgentLabSyntaxException($"Field {fieldName} is given twice", name);
            }

            if (field.Reference != null)
            {
                CheckReference(value, AgentLabReferenceSlot.OfField(field, parameter.Name, actionName), name, readsReference(field));
                continue;
            }

            var type = Visit(value) as AgentLabSymbol;
            if (IsUnknown(type))
            {
                continue;
            }

            var valueType = type.Name;
            var ok = field.IsBool ? valueType is nameof(AgentLabToken.TokenType.BooleanType) or nameof(AgentLabToken.TokenType.IntegerType) : valueType == nameof(AgentLabToken.TokenType.IntegerType);
            // At the field's name, like its other errors
            if (!ok && EnumValueGiven(value, type, $"field {fieldName}", field.IsBool ? "true or false" : "an integer") is { } enumValue)
            {
                throw new AgentLabSyntaxException(enumValue, name);
            }

            if (!ok)
            {
                throw new AgentLabSyntaxException($"Field {fieldName} takes {(field.IsBool ? "a bool" : "an integer")}, not {valueType}", name);
            }

            // what the value compiles to is checked against the field's range, a const's and an operation's too, as the compiler checks it
            if (TryIntegerValue(value, out var integer) && !field.Fits(integer))
            {
                var range = field.IsBool ? "true or false"
                    : field.IsSigned ? FormattableString.Invariant($"{-(1L << (field.Width - 1))} to {(1L << (field.Width - 1)) - 1}")
                    : FormattableString.Invariant($"0 to {(field.Width >= 32 ? uint.MaxValue : (1L << field.Width) - 1)}");
                throw new AgentLabSyntaxException(FormattableString.Invariant($"Field {fieldName} takes {range}, not {integer}"), name);
            }
        }
    }

    // A value where a parameter, field or condition's parameter refers to an object, a collision surface or a particle system, or a
    // state's child behaviour: its form, its range and, with a resolver, what it names. The value worked out is kept for the compiler.
    // A slot of a list past the list's count holds a leftover the game never reads, a number there is asked nothing about
    private void CheckReference(IAgentLabTreeNode value, AgentLabReferenceSlot slot, AgentLabToken fallback, bool isRead = true)
    {
        if (value is not ReferenceNode reference)
        {
            throw ErrorAt($"{slot.PlaceStarting} takes {slot.Takes}", value, fallback);
        }

        if (reference.Form == AgentLabReferenceForm.Name)
        {
            // A const declared with a name something had already has its declaration's error, none of its own here
            if (_constNamesNotDefined.Contains(reference.Text))
            {
                return;
            }

            if (SymbolTable.Lookup(reference.Text) is { } symbol && _scriptConsts.Contains(symbol))
            {
                throw ErrorAt($"{slot.PlaceStarting} takes {slot.Takes}, not the const {reference.Text}", reference, fallback);
            }
        }

        reference.Value = slot.Encode(reference, References, Diagnostics == null ? null : warning => Warn(warning, reference), isRead);
    }

    private object VisitReferenceNode(IAgentLabTreeNode node)
    {
        return SymbolTable.Lookup(AgentLabSymbolTable.ReferenceTypeName);
    }

    // The value of a script's literal, its const or an operation on them, the way the compiler works it out; false for what has no value
    // here (a built-in name, an instance's float, a tagged literal) or one whose error is told elsewhere
    private bool TryValue(IAgentLabTreeNode node, out object value)
    {
        switch (node)
        {
            case NumberNode number:
                value = number.Value;
                return value is int or float;
            case BooleanNode boolean:
                value = boolean.Value;
                return true;
            case StringNode text:
                value = text.Value;
                return true;
            case ArrayNode:
                value = null;
                return false;
            case ConstNode name:
                return _constValues.TryGetValue(name.Name, out value);
            case UnaryOperationNode unary when TryValue(unary.Expression, out var operand):
                value = AgentLabValues.Sign(unary.Token, operand);
                return value != null;
            case BinaryOperationNode binary:
                if (!_operationValues.TryGetValue(binary, out value))
                {
                    value = TryValue(binary.Left, out var left) && TryValue(binary.Right, out var right) ? AgentLabValues.Apply(binary, left, right) : null;
                    _operationValues[binary] = value;
                }

                return value != null;
            default:
                value = null;
                return false;
        }
    }

    private bool TryIntegerValue(IAgentLabTreeNode node, out long value)
    {
        TryValue(node, out var worked);
        switch (worked)
        {
            case int integer:
                value = integer;
                return true;
            case bool boolean:
                value = boolean ? 1 : 0;
                return true;
            default:
                value = 0;
                return false;
        }
    }

    private static bool TryLiteral(IAgentLabTreeNode node, out long value)
    {
        switch (node)
        {
            case NumberNode { Value: int i }:
                value = i;
                return true;
            case BooleanNode b:
                value = b.Value ? 1 : 0;
                return true;
            case UnaryOperationNode { Token.Type: AgentLabToken.TokenType.SubtractOperator } negative when TryLiteral(negative.Expression, out var inner):
                value = -inner;
                return true;
            default:
                value = 0;
                return false;
        }
    }

    private Object VisitParamDefinitionListNode(IAgentLabTreeNode node)
    {
        var paramDefinitions = (ParamDefinitionListNode)node;

        return paramDefinitions.Children.Select(param => (AgentLabSymbol)Visit(param)).ToArray();
    }
    
    // The names a command went by before are known so scripts using them get an error naming its own
    private void AddOldNamesOfAction(AgentLabActionSymbol action, IAgentLabListNode oldNames)
    {
        if (oldNames == null)
        {
            return;
        }
        
        foreach (var oldNameNode in oldNames.Children)
        {
            var oldName = (string)Visit(oldNameNode);
            if (SymbolTable.Lookup(oldName) != null)
            {
                // TODO: Raise redefinition error instead of throwing an exception
                throw new Exception($"Old name already defined {oldName} for this or another action");
            }
            
            SymbolTable.Define(new AgentLabActionSymbol(oldName, action.Id, SymbolTable.Lookup(nameof(AgentLabToken.TokenType.Action)))
            {
                Parameters = action.Parameters,
                IsDeleted = action.IsDeleted,
                Description = action.Description,
                NewName = action.IsDeleted ? null : action.Name
            });
        }
    }

    private Object VisitActionDefinitionNode(IAgentLabTreeNode node)
    {
        var actionDef = (ActionDefinitionNode)node;
        if (SymbolTable.Lookup(actionDef.Name) != null)
        {
            // TODO: Raise redefinition error instead of throwing an exception
            throw new Exception($"Action {actionDef.Name} redefinition!");
        }
        
        int actionIndex;
        if (actionDef.Index != null)
        {
            var numberNode = (NumberNode)actionDef.Index;
            var numType = Visit(actionDef.Index) as AgentLabSymbol;
            AssertType(SymbolTable.Lookup(nameof(AgentLabToken.TokenType.IntegerType)), numType, actionDef.Index, actionDef.Token);
            
            actionIndex = actionIdGenerator((int)numberNode.Value);
        }
        else
        {
            actionIndex = actionIdGenerator(-1);
        }
        
        var parameters = Visit(actionDef.Parameters) as AgentLabSymbol[];
        CheckReferenceCounts(actionDef);
        var actionSymbol = new AgentLabActionSymbol(actionDef.Name, actionIndex, SymbolTable.Lookup(nameof(AgentLabToken.TokenType.Action)), parameters)
        {
            IsDeleted = actionDef.Deleted,
            Description = actionDef.Description
        };
        SymbolTable.Define(actionSymbol);

        AddOldNamesOfAction(actionSymbol, actionDef.OldNames as IAgentLabListNode);
        
        return null;
    }

    // A slot of a list names its count by a parameter of the command, or a field of one: an int the game reads that isn't a slot.
    // Every compile builds the definitions' symbols, so what refers to nothing costs nothing
    private static void CheckReferenceCounts(ActionDefinitionNode action)
    {
        if (action.Parameters is not ParamDefinitionListNode parameters)
        {
            return;
        }

        foreach (var child in parameters.Children)
        {
            if (child is not ParamDefinitionNode parameter)
            {
                continue;
            }

            if (parameter.Fields == null)
            {
                CheckReferenceCount(action, parameters, parameter.Reference, parameter.Token, parameter.Name);
                continue;
            }

            foreach (var field in parameter.Fields)
            {
                if (field.Reference != null)
                {
                    CheckReferenceCount(action, parameters, field.Reference, field.Token, $"{field.Name} of {parameter.Name}");
                }
            }
        }
    }

    private static void CheckReferenceCount(ActionDefinitionNode action, ParamDefinitionListNode parameters, AgentLabReferenceDef reference, AgentLabToken token, string name)
    {
        if (reference == null)
        {
            return;
        }

        foreach (var count in new[] { reference.CountedBy, reference.Hanging })
        {
            if (count != null && WhyNoCount(parameters, count) is { } problem)
            {
                throw new AgentLabSyntaxException($"{name} of {action.Name} is counted by {count}, {problem}", token);
            }
        }
    }

    private static string WhyNoCount(ParamDefinitionListNode parameters, string count)
    {
        var dot = count.IndexOf('.');
        var parameter = parameters.Children.OfType<ParamDefinitionNode>().FirstOrDefault(candidate => candidate.Name == (dot < 0 ? count : count[..dot]));
        if (parameter == null)
        {
            return "which the command doesn't have";
        }

        if (dot < 0)
        {
            if (parameter.Fields != null)
            {
                return "which is packed: name its field";
            }

            return parameter.Unread || parameter.Type.Type != AgentLabToken.TokenType.IntegerType || parameter.Reference != null
                ? "which isn't an int the game reads"
                : null;
        }

        var field = parameter.Fields?.FirstOrDefault(candidate => candidate.Name == count[(dot + 1)..]);
        if (field == null)
        {
            return "which the command doesn't have";
        }

        return field.Unread || field.Type == AgentLabToken.TokenType.BooleanType || field.Reference != null ? "which isn't an int the game reads" : null;
    }

    private Object VisitActionDefinitionListNode(IAgentLabTreeNode node)
    {
        var actionDefList = (ActionDefinitionListNode)node;
        foreach (var actionDef in actionDefList.Children)
        {
            Visit(actionDef);
        }
        
        return null;
    }

    private Object VisitParamNode(IAgentLabTreeNode node)
    {
        var param = (ParamNode)node;
        var symbolType = Visit(param.Value) as AgentLabSymbol;
        
        return symbolType;
    }

    private Object VisitParamListNode(IAgentLabTreeNode node)
    {
        var paramList = (ParamListNode)node;

        return paramList.Children.Select(param => Visit(param) as AgentLabSymbol).ToList();
    }

    private Object VisitConditionNode(IAgentLabTreeNode node)
    {
        var condition = (ConditionNode)node;
        var symbol = SymbolTable.Lookup(condition.Name);
        if (symbol == null)
        {
            throw new AgentLabSyntaxException(UnknownNameError(condition.Name, false) ?? $"Undefined condition call {condition.Name}", condition.Token);
        }

        if (symbol is not AgentLabConditionSymbol conditionSymbol)
        {
            throw new AgentLabSyntaxException($"{condition.Name} isn't a condition", condition.Token);
        }

        if (conditionSymbol.NewName != null)
        {
            throw new AgentLabSyntaxException($"{condition.Name} was renamed to {conditionSymbol.NewName}", condition.Token);
        }

        if (conditionSymbol.IsDeleted)
        {
            throw new AgentLabSyntaxException($"The game has no condition {condition.Name}", condition.Token);
        }

        if (condition.Number == null && conditionSymbol.Parameter != null)
        {
            throw new AgentLabSyntaxException($"{condition.Name} takes its parameter {conditionSymbol.Parameter.Name}", condition.Token);
        }

        if (condition.Number != null && conditionSymbol.Parameter == null)
        {
            throw ErrorAt($"{condition.Name} takes no parameter, the game never reads one", condition.Number, condition.Token);
        }

        if (condition.Number == null)
        {
            return null;
        }

        var parameter = conditionSymbol.Parameter;
        if (parameter.Reference != null)
        {
            CheckReference(condition.Number, AgentLabReferenceSlot.OfCondition(parameter, condition.Name), condition.Token);
            return null;
        }

        // The game reads the parameter as an integer of 15 bits, the high bits of the condition's word
        var type = Visit(condition.Number) as AgentLabSymbol;
        if (!IsUnknown(type) && !AgentLabSymbolTable.IsAssignable(parameter.Type.Name, type.Name))
        {
            CheckNoEnumValue(condition.Number, type, $"parameter {parameter.Name} of {condition.Name}", "an integer", condition.Token);
            throw ErrorAt($"Expected {parameter.Type.Name} but got {type.Name} for parameter {parameter.Name} of {condition.Name}", condition.Number, condition.Token);
        }

        if (TryIntegerValue(condition.Number, out var value) && (value < 0 || value > AgentLabReferenceSlot.ConditionParameterMost))
        {
            throw ErrorAt(FormattableString.Invariant($"Parameter {parameter.Name} of {condition.Name} takes 0 to {AgentLabReferenceSlot.ConditionParameterMost}, not {value}"), condition.Number, condition.Token);
        }

        return null;
    }

    // An error saying what a name TT Lab 1.x made up for an index is now, null for any other name
    private string UnknownNameError(string name, bool isAction)
    {
        var kind = isAction ? "command" : "condition";
        var match = IndexName.Match(name);
        if (match.Success && (match.Groups[1].Length == 1) == isAction)
        {
            var index = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            var current = isAction
                ? Root.GetSymbols<AgentLabActionSymbol>().FirstOrDefault(symbol => symbol.Id == index && symbol.NewName == null && !symbol.IsDeleted)?.Name
                : Root.GetSymbols<AgentLabConditionSymbol>().FirstOrDefault(symbol => symbol.Id == index && symbol.NewName == null && !symbol.IsDeleted)?.Name;
            return current == null ? $"The game has no {kind} {index}" : $"{name} is {current} now{(isAction ? ", check its arguments" : "")}";
        }

        const string deletedMark = "_DELETED";
        if (name.EndsWith(deletedMark) && Root.Lookup(name[..^deletedMark.Length]) is { } deleted
            && (isAction ? deleted is AgentLabActionSymbol { IsDeleted: true } : deleted is AgentLabConditionSymbol { IsDeleted: true }))
        {
            return $"The game has no {kind} {deleted.Name}";
        }

        return null;
    }

    // The definitions' table, the behaviours' tables are under it
    private AgentLabSymbolTable Root
    {
        get
        {
            var table = SymbolTable;
            while (table.Parent != null)
            {
                table = table.Parent;
            }

            return table;
        }
    }

    private Object VisitActionNode(IAgentLabTreeNode node)
    {
        var action = (ActionNode)node;
        var symbol = SymbolTable.Lookup(action.Name);
        if (symbol == null)
        {
            throw new AgentLabSyntaxException(UnknownNameError(action.Name, true) ?? $"Undefined action call {action.Name}", action.Token);
        }

        if (symbol is not AgentLabActionSymbol actionSymbol)
        {
            throw new AgentLabSyntaxException($"{action.Name} isn't a command", action.Token);
        }

        if (actionSymbol.NewName != null)
        {
            throw new AgentLabSyntaxException($"{action.Name} was renamed to {actionSymbol.NewName}, check its arguments", action.Token);
        }

        if (actionSymbol.IsDeleted)
        {
            throw new AgentLabSyntaxException($"The game has no command {action.Name}", action.Token);
        }

        // Scripts don't have the parameters the game never reads
        var parameters = actionSymbol.Parameters?.GetSymbols<AgentLabParamSymbol>().ToList() ?? new List<AgentLabParamSymbol>();
        var expectedSymbols = parameters.Where(parameter => !parameter.IsUnread).ToList();
        var argumentsProvided = action.Parameters == null ? 0 : action.Parameters.Children.Count;
        if (argumentsProvided != expectedSymbols.Count)
        {
            var message = $"Expected {expectedSymbols.Count} parameters for {action.Name} but got {argumentsProvided}";
            if (argumentsProvided == parameters.Count)
            {
                message += $", the ones the game never reads aren't written any more ({string.Join(", ", parameters.Where(parameter => parameter.IsUnread).Select(parameter => parameter.Name))})";
            }

            throw new AgentLabSyntaxException(message, action.Token);
        }

        // Every value's type first, but where something is referred to: a reference is checked as one, whatever it's written as
        var parameterTypes = new List<AgentLabSymbol>();
        for (var i = 0; i < argumentsProvided; i++)
        {
            parameterTypes.Add(TypeOfArgument(((ParamNode)action.Parameters!.Children[i]).Value, expectedSymbols[i]));
        }

        bool Reads(AgentLabParamSymbol parameter, AgentLabArgumentField field) =>
            actionSymbol.ReadsReference(parameter, field, count => CountOf(count, action, expectedSymbols));

        for (var i = 0; i < argumentsProvided; i++)
        {
            var value = ((ParamNode)action.Parameters!.Children[i]).Value;
            var expectedArgument = expectedSymbols[i];
            if (value is FieldGroupNode group)
            {
                CheckFieldGroup(group, expectedArgument, action.Name, field => Reads(expectedArgument, field));
                continue;
            }

            if (expectedArgument.Fields != null)
            {
                // A whole dword for a packed parameter is how scripts were written before its fields were known
                var meaning = TryLiteral(value, out var literal) ? $", {LiteralText(value, literal)} is {expectedArgument.AsFields(unchecked((uint)literal))}" : "";
                throw ErrorAt($"Parameter {expectedArgument.Name} of {action.Name} takes its fields, {{name = value, ...}}{meaning}", value, action.Token);
            }

            if (expectedArgument.Reference != null)
            {
                CheckReference(value, AgentLabReferenceSlot.OfWord(expectedArgument, action.Name), action.Token, Reads(expectedArgument, null));
                continue;
            }

            // Older scripts had a property reference's bits printed as the float they make, a denormal no value of a tagged parameter is
            if (IsTagged(expectedArgument) && TryFloatLiteral(value, out var tiny) && float.IsSubnormal(tiny))
            {
                throw ErrorAt($"{tiny.ToString("R", CultureInfo.InvariantCulture)} is the bits of an instance property written as a float, write Prop(n) (or Raw(0x...) for the bits as they are)", value, action.Token);
            }

            if (!IsUnknown(parameterTypes![i]) && !AgentLabSymbolTable.IsAssignable(expectedArgument.Type.Name, parameterTypes[i].Name))
            {
                CheckNoEnumValue(value, parameterTypes[i], $"parameter {expectedArgument.Name} of {action.Name}", "a number", action.Token);
                throw ErrorAt($"Expected {expectedArgument.Type.Name} but got {parameterTypes[i].Name} for parameter {expectedArgument.Name} of {action.Name}", value, action.Token);
            }
        }

        return null;
    }

    private AgentLabSymbol TypeOfArgument(IAgentLabTreeNode value, AgentLabParamSymbol parameter)
    {
        if (value is FieldGroupNode group && parameter.Fields != null)
        {
            foreach (var (name, fieldValue) in group.Fields)
            {
                if (parameter.FindField(name.GetValue<string>())?.Reference == null)
                {
                    Visit(fieldValue);
                }
            }

            return SymbolTable.Lookup(AgentLabSymbolTable.FieldGroupTypeName);
        }

        return parameter.Reference != null && value is not FieldGroupNode ? null : Visit(value) as AgentLabSymbol;
    }

    // The value a script gives a count of the command's references (a parameter, or parameter.field of a packed one), null when it can't be
    // told; a field left out is 0, like any plain field. A whole word is its 32 bits, the way the game reads them
    private long? CountOf(string path, ActionNode action, List<AgentLabParamSymbol> parameters)
    {
        var dot = path.IndexOf('.');
        var index = parameters.FindIndex(parameter => parameter.Name == (dot < 0 ? path : path[..dot]));
        if (index < 0 || action.Parameters?.Children[index] is not ParamNode given)
        {
            return null;
        }

        if (dot < 0)
        {
            return given.Value is not FieldGroupNode && TryIntegerValue(given.Value, out var word) ? unchecked((uint)word) : null;
        }

        if (given.Value is not FieldGroupNode group)
        {
            return null;
        }

        var name = path[(dot + 1)..];
        foreach (var (fieldName, value) in group.Fields)
        {
            if (fieldName.GetValue<string>() == name)
            {
                return TryIntegerValue(value, out var count) ? count : null;
            }
        }

        return 0;
    }

    private static bool IsTagged(AgentLabParamSymbol parameter)
    {
        return parameter.Type?.Name is nameof(AgentLabToken.TokenType.TaggedFloatType) or nameof(AgentLabToken.TokenType.TaggedIntType) or nameof(AgentLabToken.TokenType.TaggedAngleType);
    }

    private static string LiteralText(IAgentLabTreeNode node, long value)
    {
        return node is NumberNode { Token.IsHexLiteral: true } ? $"0x{unchecked((uint)value):X}" : value.ToString(CultureInfo.InvariantCulture);
    }

    private static bool TryFloatLiteral(IAgentLabTreeNode node, out float value)
    {
        switch (node)
        {
            case NumberNode { Value: float f }:
                value = f;
                return true;
            case UnaryOperationNode { Token.Type: AgentLabToken.TokenType.SubtractOperator } negative when TryFloatLiteral(negative.Expression, out var inner):
                value = -inner;
                return true;
            default:
                value = 0;
                return false;
        }
    }

    private Object VisitActionListNode(IAgentLabTreeNode node)
    {
        var actionList = (ActionListNode)node;
        foreach (var action in actionList.Children)
        {
            VisitChecked(action);
        }

        return null;
    }

    private Object VisitStateBodyNode(IAgentLabTreeNode node)
    {
        var stateBody = (StateBodyNode)node;
        foreach (var (value, name) in new[] { (stateBody.Window, "window"), (stateBody.Threshold, "threshold"), (stateBody.Weight, "weight") })
        {
            if (value == null)
            {
                continue;
            }

            Check(value, () =>
            {
                var type = Visit(value) as AgentLabSymbol;
                if (!IsUnknown(type) && !IsNumber(type))
                {
                    CheckNoEnumValue(value, type, name, "a number", stateBody.Token);
                    throw ErrorAt($"{name} has to be a number", value, stateBody.Token);
                }
            });
        }

        VisitChecked(stateBody.Restart);
        VisitChecked(stateBody.Condition);
        Visit(stateBody.ActionList);
        VisitChecked(stateBody.StateExecute);

        return null;
    }

    private Object VisitInstanceTypeAttributeNode(IAgentLabTreeNode node)
    {
        var instanceTypeAttrib = (InstanceTypeAttributeNode)node;
        var instanceTypesEnumTable = ((AgentLabEnumSymbol)SymbolTable.Lookup("InstanceType")).Enums;
        var symbol = instanceTypesEnumTable.Lookup(instanceTypeAttrib.Key.Name);
        if (symbol == null)
        {
            throw new AgentLabSyntaxException($"Undefined instance type {instanceTypeAttrib.Key.Name}", instanceTypeAttrib.Key.Token);
        }

        return null;
    }

    private Object VisitGlobalIndexAttributeNode(IAgentLabTreeNode node)
    {
        var globalIndexAttrib = (GlobalIndexAttributeNode)node;
        CheckInteger("GlobalIndex", globalIndexAttrib.Index);
        return null;
    }

    private Object VisitLinearBehaviourListNode(IAgentLabTreeNode node)
    {
        var linearBehaviourList = (LinearBehaviourListNode)node;
        foreach (var linearBehaviour in linearBehaviourList.Children)
        {
            Visit(linearBehaviour);
        }

        return null;
    }

    private Object VisitBehaviourLibraryNode(IAgentLabTreeNode node)
    {
        var behaviourLibrary = (BehaviourLibraryNode)node;
        Check(behaviourLibrary, () =>
        {
            if (SymbolTable.Lookup(behaviourLibrary.Name) != null)
            {
                throw new AgentLabSyntaxException($"Behaviour library {behaviourLibrary.Name} redefinition!", behaviourLibrary.Token);
            }
        });

        var librarySymbol = new AgentLabBehaviourLibrarySymbol(behaviourLibrary.Name, SymbolTable);
        var oldSymbolTable = SymbolTable;
        SymbolTable = librarySymbol.BehaviourLibrarySymbolTable;
        VisitChecked(behaviourLibrary.GlobalIndex);
        VisitChecked(behaviourLibrary.InstanceType);
        Visit(behaviourLibrary.LinearBehaviours);
        VisitChecked(behaviourLibrary.CreationAction);
        WarnAboutAttributes(behaviourLibrary.Attributes, "library", typeof(GlobalIndexAttributeNode), typeof(InstanceTypeAttributeNode));
        SymbolTable = oldSymbolTable;
        
        return null;
    }

    private Object VisitLinearBehaviourNode(IAgentLabTreeNode node)
    {
        var linearBehaviour = (LinearBehaviourNode)node;
        Check(linearBehaviour, () =>
        {
            if (SymbolTable.Lookup(linearBehaviour.Name) != null)
            {
                throw new AgentLabSyntaxException($"Behaviour {linearBehaviour.Name} redefinition!", linearBehaviour.Token);
            }

            SymbolTable.Define(new AgentLabLinearBehaviourSymbol(linearBehaviour.Name));
        });

        Visit(linearBehaviour.Actions);
        
        return null;
    }

    private Object VisitBoolean(IAgentLabTreeNode node)
    {
        return SymbolTable.Lookup(nameof(AgentLabToken.TokenType.BooleanType));
    }

    private Object VisitString(IAgentLabTreeNode node)
    {
        return SymbolTable.Lookup(nameof(AgentLabToken.TokenType.StringType));
    }

    private Object VisitControlPacketAttribute(IAgentLabTreeNode node)
    {
        var controlPacketAttribute = (ControlPacketAttributeNode)node;
        var name = controlPacketAttribute.Token.GetValue<string>();
        var controlPacketSymbol = SymbolTable.Lookup(name);
        if (controlPacketSymbol == null)
        {
            throw new AgentLabSyntaxException($"Undefined ControlPacket {name}", controlPacketAttribute.Token);
        }

        // The compiler takes the packet of the name, a state's or a const's has none
        if (controlPacketSymbol is not AgentLabControlPacketSymbol && !_packetNamesNotDefined.Contains(name))
        {
            throw new AgentLabSyntaxException($"{name} isn't a control packet", controlPacketAttribute.Token);
        }
        
        return null;
    }

    private Object VisitObjectSlotName(IAgentLabTreeNode node)
    {
        var objectSlotName = (ObjectSlotNameNode)node;
        var slotsEnumTable = ((AgentLabEnumSymbol)SymbolTable.Lookup("ObjectBehaviourSlot")).Enums;
        if (ObjectSlotNames.OldNames.TryGetValue(objectSlotName.SlotName, out var slot))
        {
            throw new AgentLabSyntaxException($"Object slot {objectSlotName.SlotName} was renamed to {slot}", objectSlotName.Token);
        }

        if (slotsEnumTable.Lookup(objectSlotName.SlotName) == null)
        {
            throw new AgentLabSyntaxException($"Undefined object slot name {objectSlotName.SlotName}", objectSlotName.Token);
        }
        
        return null;
    }

    private Object VisitUseObjectSlotAttribute(IAgentLabTreeNode node)
    {
        var useObjectSlotAttribute = (UseObjectSlotAttributeNode)node;
        Visit(useObjectSlotAttribute.SlotName);
        return null;
    }

    private Object VisitNoop(IAgentLabTreeNode node)
    {
        return null;
    }
    
    // Tumble, Spin and Twist were the data's names here, which the compiler had no data of
    private static readonly Dictionary<string, string> OldPacketDataNames = new()
    {
        ["Tumble"] = nameof(TwinBehaviourControlPacket.ControlPacketData.TumbleData),
        ["Spin"] = nameof(TwinBehaviourControlPacket.ControlPacketData.SpinData),
        ["Twist"] = nameof(TwinBehaviourControlPacket.ControlPacketData.TwistData)
    };

    private Object VisitControlPacketSettingNode(IAgentLabTreeNode node)
    {
        var settingNode = (ControlPacketSettingNode)node;
        // An array's element on the left gets the array's own error
        if (settingNode.Assign.Left is not ArrayNode && !AgentLabSymbolTable.PacketSettingNames.Contains(settingNode.Name))
        {
            var dataOfTheName = AgentLabSymbolTable.PacketDataNames.Contains(settingNode.Name) ? $", {settingNode.Name} is a control packet's data" : "";
            throw new AgentLabSyntaxException($"Undefined control packet setting {settingNode.Name}{dataOfTheName}", settingNode.Token);
        }

        Visit(settingNode.Assign);
        
        return null;
    }
    
    private Object VisitControlPacketDataNode(IAgentLabTreeNode node)
    {
        var dataNode = (ControlPacketDataNode)node;
        if (dataNode.Assign.Left is not ArrayNode && !AgentLabSymbolTable.PacketDataNames.Contains(dataNode.Name))
        {
            var instead = OldPacketDataNames.TryGetValue(dataNode.Name, out var name) ? $", the data is {name}"
                : AgentLabSymbolTable.PacketSettingNames.Contains(dataNode.Name) ? $", {dataNode.Name} is a control packet's setting" : "";
            throw new AgentLabSyntaxException($"Undefined control packet data {dataNode.Name}{instead}", dataNode.Token);
        }

        _packetDataValue = dataNode.Assign.Right;
        try
        {
            Visit(dataNode.Assign);
        }
        finally
        {
            _packetDataValue = null;
        }

        return null;
    }
    
    private Object VisitControlPacketBodyNode(IAgentLabTreeNode node)
    {
        var packetBody = (ControlPacketBodyNode)node;
        foreach (var dataNode in packetBody.DataNodes)
        {
            VisitChecked(dataNode);
        }

        foreach (var settingNode in packetBody.SettingsNodes)
        {
            VisitChecked(settingNode);
        }
        
        return null;
    }

    private Object VisitControlPacket(IAgentLabTreeNode node)
    {
        var controlPacket = (ControlPacketNode)node;
        Check(controlPacket, () =>
        {
            if (SymbolTable.Lookup(controlPacket.Name) != null)
            {
                _packetNamesNotDefined.Add(controlPacket.Name);
                throw new AgentLabSyntaxException($"Control packet {controlPacket.Name} redefinition!", controlPacket.Token);
            }

            SymbolTable.Define(new AgentLabControlPacketSymbol(controlPacket.Name)
            {
                Type = SymbolTable.Lookup(nameof(AgentLabToken.TokenType.ControlPacket))
            });
        });

        Visit(controlPacket.Body);
        return null;
    }

    private Object VisitControlPacketList(IAgentLabTreeNode node)
    {
        var controlPackets = (ControlPacketListNode)node;
        foreach (var controlPacket in controlPackets.Children)
        {
            Visit(controlPacket);
        }
        return null;
    }

    private Object VisitStateExecute(IAgentLabTreeNode node)
    {
        var executeNode = (StateExecuteNode)node;
        CheckIsState(executeNode.StateName, executeNode.Token);
        return null;
    }

    // A state's head (its name and child behaviour) is checked on its own, its attributes and bodies once every state is known
    private Object VisitState(IAgentLabTreeNode node)
    {
        var state = (StateNode)node;
        Check(state, () =>
        {
            if (SymbolTable.Lookup(state.Name) != null)
            {
                _stateNamesNotDefined.Add(state.Name);
                throw new AgentLabSyntaxException($"State {state.Name} redefinition!", state.Token);
            }

            var symbol = new AgentLabStateSymbol(state.Name, stateIdGenerator())
            {
                Type = SymbolTable.Lookup(nameof(AgentLabToken.TokenType.State))
            };
            SymbolTable.Define(symbol);
            if (state.BehaviourId is ReferenceNode child)
            {
                // A state running one of the object's slots leaves its child out, nothing looks it up
                var slot = AgentLabReferenceSlot.OfChild(state.Name);
                if (state.Attributes.Children.Any(attribute => attribute is UseObjectSlotAttributeNode))
                {
                    child.Value = slot.Encode(child, null, null);
                }
                else
                {
                    CheckReference(child, slot, child.Token);
                }
            }
        });

        DeferredVisit(state.Bodies);
        DeferredVisit(state.Attributes);
        WarnAboutStateAttributes(state);
        return null;
    }

    private Object VisitStateList(IAgentLabTreeNode node)
    {
        var states = (StateListNode)node;
        foreach (var state in states.Children)
        {
            Visit(state);
        }
        
        DoDeferredVisits();
        
        return null;
    }

    private Object VisitNumber(IAgentLabTreeNode node)
    {
        var numberNode = (NumberNode)node;
        return numberNode.Token.Type switch
        {
            AgentLabToken.TokenType.Integer => SymbolTable.Lookup(nameof(AgentLabToken.TokenType.IntegerType)),
            AgentLabToken.TokenType.FloatingPoint => SymbolTable.Lookup(nameof(AgentLabToken.TokenType.FloatType)),
            _ => null
        };
    }
    
    private Object VisitUnaryOperationNode(IAgentLabTreeNode node)
    {
        var unaryOp = (UnaryOperationNode)node;
        var type = Visit(unaryOp.Expression) as AgentLabSymbol;
        if (IsUnknown(type))
        {
            return UnknownType;
        }

        if (!IsNumber(type))
        {
            throw ErrorAt($"{unaryOp.Token} only goes with numbers, not {type.Name}", unaryOp, unaryOp.Token);
        }
        
        return type;
    }

    private Object VisitBinaryOperation(IAgentLabTreeNode node)
    {
        var binOp = (BinaryOperationNode)node;
        var left = Visit(binOp.Left) as AgentLabSymbol;
        var right = Visit(binOp.Right) as AgentLabSymbol;
        if (IsUnknown(left) || IsUnknown(right))
        {
            return UnknownType;
        }

        var leftIsString = IsType(left, nameof(AgentLabToken.TokenType.StringType));
        var rightIsString = IsType(right, nameof(AgentLabToken.TokenType.StringType));
        if (leftIsString != rightIsString)
        {
            throw ErrorAt($"Binary operation {binOp.Token} of {left.Name} and {right.Name} isn't supported", binOp, binOp.Token);
        }

        if (IsType(left, nameof(AgentLabToken.TokenType.BooleanType)) || IsType(right, nameof(AgentLabToken.TokenType.BooleanType)))
        {
            throw ErrorAt($"Binary operation {binOp.Token} of booleans isn't supported", binOp, binOp.Token);
        }

        if (leftIsString)
        {
            if (binOp.Token.Type != AgentLabToken.TokenType.AddOperator)
            {
                throw ErrorAt($"Binary operation {binOp.Token} of strings isn't supported", binOp, binOp.Token);
            }

            return SymbolTable.Lookup(nameof(AgentLabToken.TokenType.StringType));
        }

        if (!IsNumber(left) || !IsNumber(right))
        {
            throw ErrorAt($"Binary operation {binOp.Token} of {left.Name} and {right.Name} isn't supported", binOp, binOp.Token);
        }

        // What the compiler can't work out (a division of integers by zero, an integer past 32 bits) is an error here too
        TryValue(binOp, out _);
        if (IsType(left, nameof(AgentLabToken.TokenType.FloatType)) || IsType(right, nameof(AgentLabToken.TokenType.FloatType)))
        {
            return SymbolTable.Lookup(nameof(AgentLabToken.TokenType.FloatType));
        }

        return SymbolTable.Lookup(nameof(AgentLabToken.TokenType.IntegerType));
    }

    private Object VisitConstDeclaration(IAgentLabTreeNode node)
    {
        var constDecl = (ConstDeclarationNode)node;
        var constNode = (ConstNode)constDecl.Assign.Left;
        // Written where something is referred to, none and any are the values the game reads as nothing and as every one, never a const
        if (constNode.Name is ReferenceNode.NoneWord or ReferenceNode.AnyWord)
        {
            var meaning = constNode.Name == ReferenceNode.NoneWord ? "nothing" : "every one";
            throw new AgentLabSyntaxException($"A const can't be named {constNode.Name}: where something is referred to, {constNode.Name} is the value the game reads as {meaning}", constNode.Token);
        }

        if (SymbolTable.Lookup(constNode.Name) != null)
        {
            throw new AgentLabSyntaxException($"Const {constNode.Name} redefinition!", constNode.Token);
        }
        
        // Unknown until its value is worked out
        var type = SymbolTable.Lookup(constNode.Type.ToString());
        var symbol = new AgentLabConstSymbol(constNode.Name, type, SymbolTable.GenerateConstId());
        SymbolTable.Define(symbol);
        _scriptConsts.Add(symbol);

        return null;
    }

    // A packet's data or setting, or an assigner's value, set to the right side: the left names one of the built-in names (an array
    // isn't one, the array's own check refuses it there)
    private Object VisitAssign(IAgentLabTreeNode node)
    {
        var assign = (AssignNode)node;
        var leftSymbol = assign.Left is ConstNode name and not ArrayNode ? TypeOfName(name, false) : Visit(assign.Left) as AgentLabSymbol;
        var integerSymbol = SymbolTable.Lookup(nameof(AgentLabToken.TokenType.IntegerType));
        var floatSymbol = SymbolTable.Lookup(nameof(AgentLabToken.TokenType.FloatType));
        
        // No, this is not a hack, this is going into Enum symbol scope :^)
        if (leftSymbol != null && leftSymbol.Name == SymbolTable.Lookup(nameof(AgentLabToken.TokenType.EnumType)).Name)
        {
            leftSymbol = SymbolTable.Lookup(((ConstNode)assign.Left).Name);
        }

        var rightSymbol = Visit(assign.Right) as AgentLabSymbol;

        // Can assign integers to floats just fine!
        if (leftSymbol?.Name == floatSymbol.Name && rightSymbol?.Name == integerSymbol.Name)
        {
            return null;
        }

        // An enum's setting or field takes its own enum's values and the consts of them, an enum's value goes nowhere else: a name given
        // where it doesn't go has an error naming both
        if (assign.Right is ConstNode given && leftSymbol != null && !IsUnknown(rightSymbol) && leftSymbol.Name != rightSymbol.Name &&
            (leftSymbol is AgentLabEnumSymbol || rightSymbol is AgentLabEnumSymbol))
        {
            throw ErrorAt($"{given.Name} is {Described(rightSymbol)}, {((ConstNode)assign.Left).Name} takes {Described(leftSymbol)}", assign.Right, assign.Token);
        }
        
        AssertType(leftSymbol, rightSymbol, assign.Right, assign.Token);
        
        return null;
    }

    // Every const on its own: its name, then its value once the consts its value names are known
    private Object VisitConstList(IAgentLabTreeNode node)
    {
        var consts = (ConstDeclarationListNode)node;
        foreach (var constDeclNode in consts.Children)
        {
            if (!Check(constDeclNode, () => Visit(constDeclNode)))
            {
                var declaration = (ConstDeclarationNode)constDeclNode;
                _constsNotDefined.Add(declaration);
                _constNamesNotDefined.Add(((ConstNode)declaration.Assign.Left).Name);
            }
        }

        // A name taken before stands for what took it, never for a declaration left out
        var constDeclarationReorder = new ConstDeclarationOrderAnalyzer(_constsNotDefined);
        constDeclarationReorder.Analyze(consts);
        
        DetermineConstTypes(consts, constDeclarationReorder.Cyclic);
        
        return null;
    }

    private void DetermineConstTypes(ConstDeclarationListNode consts, ICollection<ConstDeclarationNode> cyclic)
    {
        foreach (var constDeclNode in consts.Children.Cast<ConstDeclarationNode>())
        {
            if (_constsNotDefined.Contains(constDeclNode))
            {
                continue;
            }

            var assign = constDeclNode.Assign;
            var constNode = (ConstNode)assign.Left;
            Check(constDeclNode, () =>
            {
                if (cyclic.Contains(constDeclNode))
                {
                    throw new AgentLabSyntaxException($"Const {constNode.Name}'s value depends on itself", constNode.Token);
                }

                var type = Visit(assign.Right) as AgentLabSymbol;
                // A const of an enum's value is typed by its enum, which a value two enums have wouldn't tell (none of the built-in ones do)
                if (type is AgentLabEnumSymbol && assign.Right is ConstNode enumValue &&
                    Root.GetSymbols<AgentLabEnumSymbol>().Where(enumeration => enumeration.Enums.Lookup(enumValue.Name) != null).Select(enumeration => enumeration.Name).ToList()
                        is { Count: > 1 } enums)
                {
                    throw ErrorAt($"{enumValue.Name} is a value of both {string.Join(" and ", enums)}: a const of it can't tell which, write it where it's used", enumValue,
                        constNode.Token);
                }

                SymbolTable.Lookup(constNode.Name).Type = type ?? UnknownType;
                if (!IsUnknown(type) && TryValue(assign.Right, out var value))
                {
                    _constValues[constNode.Name] = value;
                }
            });
        }
    }
    
    private Object VisitStarterAssignNode(IAgentLabTreeNode node)
    {
        var assign = (StarterAssignNode)node;
        if (assign.Token.Type == AgentLabToken.TokenType.Identifier && assign.Token.GetValue<string>() == "GlobalObjectId")
        {
            throw new AgentLabSyntaxException("GlobalObjectId was renamed, write RefListIndex = the RefListIndex of the instance the assigner is", assign.Token);
        }

        Visit(assign.Assign);
        
        return null;
    }

    private Object VisitStarterAssignerNode(IAgentLabTreeNode node)
    {
        var starterAssigner = (StarterAssignerNode)node;
        foreach (var assign in starterAssigner.Children)
        {
            VisitChecked(assign);
        }
        
        return null;
    }

    private Object VisitStarterBodyNode(IAgentLabTreeNode node)
    {
        var starterBody = (StarterBodyNode)node;
        foreach (var assigner in starterBody.Children)
        {
            Visit(assigner);
        }
        
        return null;
    }
    
    private Object VisitStarterNode(IAgentLabTreeNode node)
    {
        var starterNode = (StarterNode)node;
        Check(starterNode, () =>
        {
            // The game reads every starter's first assigner (the graph it starts is its), never counting them
            if (starterNode.Body.Children.Count == 0)
            {
                throw ErrorAt("A starter needs an assigner, the game reads its first: take the starter out instead", starterNode, starterNode.OpenBrace);
            }
        });
        Visit(starterNode.Body);
        
        return null;
    }
    
    private Object VisitBehaviourBody(IAgentLabTreeNode node)
    {
        var behaviourBody = (BehaviourBodyNode)node;
        // Define consts then define control packets then define states in that exact order
        Visit(behaviourBody.Consts);
        Visit(behaviourBody.ControlPackets);
        Visit(behaviourBody.States);
        Visit(behaviourBody.Starter);
        return null;
    }

    private Object VisitBehaviour(IAgentLabTreeNode node)
    {
        var behaviour = (BehaviourNode)node;
        var behaviourSymbol = new AgentLabBehaviourSymbol(behaviour.Name, SymbolTable);
        Check(behaviour, () =>
        {
            if (SymbolTable.Lookup(behaviour.Name) != null)
            {
                throw new AgentLabSyntaxException($"Behaviour {behaviour.Name} redefinition!", behaviour.Token);
            }

            SymbolTable.Define(behaviourSymbol);
        });

        var oldSymbolTable = SymbolTable;
        SymbolTable = behaviourSymbol.BehaviourSymbolTable;
        Visit(behaviour.Body);
        VisitChecked(behaviour.Priority);
        VisitChecked(behaviour.GraphPriority);
        VisitChecked(behaviour.StartFrom);
        WarnAboutAttributes(behaviour.Attributes, "behaviour", typeof(PriorityAttributeNode), typeof(GraphPriorityAttributeNode), typeof(StartFromAttributeNode));
        SymbolTable = oldSymbolTable;
        return null;
    }
    
    private Object VisitArrayNode(IAgentLabTreeNode node)
    {
        var array = (ArrayNode)node;
        var arraySymbol = SymbolTable.Lookup(array.Name) as AgentLabArraySymbol;
        if (arraySymbol == null)
        {
            throw new AgentLabSyntaxException($"Undefined array {array.Name}", array.Token);
        }

        // The game reads an instance's floats through a control packet's data alone (its byte, 0x80 and the index), the compiler has no
        // value of one anywhere else
        if (node != _packetDataValue)
        {
            throw ErrorAt($"{array.Name} can only be the value of a control packet's data", array, array.Token);
        }

        // Const types should be determined by this point
        var indexType = Visit(array.Index) as AgentLabSymbol;
        CheckNoEnumValue(array.Index, indexType, $"the index of {array.Name}", "an integer", array.Token);
        AssertType(SymbolTable.Lookup(nameof(AgentLabToken.TokenType.IntegerType)), indexType, array.Index, array.Token);
        
        return arraySymbol.StorageType;
    }

    private Object VisitConst(IAgentLabTreeNode node)
    {
        return TypeOfName((ConstNode)node, true);
    }

    // The type of what a name stands for. Values are literals, the script's consts and an enum's values (set to a packet's setting or an
    // assigner's field): the built-in consts (a packet's data and settings, an assigner's RefListIndex) are only set, and a behaviour's,
    // library's or type's name has no value (the compiler has none of either). A name the script declared a const of, taken before by
    // what it stands for, means the const: its declaration's error stands for it
    private AgentLabSymbol TypeOfName(ConstNode name, bool isValue)
    {
        var symbol = SymbolTable.Lookup(name.Name);
        if (symbol == null)
        {
            // A const of a name no const can have has its declaration's error
            if (isValue && _constNamesNotDefined.Contains(name.Name))
            {
                return UnknownType;
            }

            throw new AgentLabSyntaxException($"Undefined const {name.Name}!", name.Token);
        }

        var isScriptConst = _scriptConsts.Contains(symbol);
        if (isValue && !isScriptConst && _constNamesNotDefined.Contains(name.Name))
        {
            return UnknownType;
        }

        if (symbol.Type == null || (isValue && !isScriptConst && symbol is AgentLabConstSymbol { Type: AgentLabBuiltInSymbol }))
        {
            throw new AgentLabSyntaxException($"{name.Name} isn't a value", name.Token);
        }

        return symbol.Type;
    }

    private void AssertType(AgentLabSymbol expectedType, AgentLabSymbol actualType, IAgentLabTreeNode value, AgentLabToken fallback)
    {
        if (!IsUnknown(actualType) && expectedType.Name != actualType.Name)
        {
            throw ErrorAt($"Expected {expectedType.Name} but got {actualType.Name}", value, fallback);
        }
    }
}
