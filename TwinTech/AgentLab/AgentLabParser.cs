using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Twinsanity.AgentLab.AbstractSyntaxTree;
using Twinsanity.AgentLab.AbstractSyntaxTree.Attributes;
using Twinsanity.AgentLab.AbstractSyntaxTree.ControlPacket;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace Twinsanity.AgentLab;


/// <summary>
/// Parses text form AgentLab files in custom TwinTech format and returns the Abstract Syntax Tree (AST), every node with the tokens
/// it covers and its span in the text
/// The grammar rules may be incorrect (I've never written ones before) or outdated
/// <code>
///******************************* GRAMMAR RULES ************************************
/// * action_definition_list : action_definition - parser implemented
/// *                         | action_definition_list
/// * action_definition : (TILDE | empty) ACTION action_name LPAREN param_definition_list RPAREN - parser implemented
/// *                               ((ATTRIBUTE_OPEN alias_list ATTRIBUTE_CLOSE) | empty) (STRING | empty) ((COLON INTEGER) | empty) SEMICOLON
/// *                     (~ a command the game has no class for, the aliases its old names and the string its description)
/// * alias_list : alias - parser implemented
/// *            | (alias COMMA alias_list)
/// * param_definition_list : param_definition - parser implemented
/// *                        | (param_definition COLON param_definition_list)
/// * param_definition : (TILDE | empty) ((BOOL | INT (reference_definition | empty) | FLOAT | TFLOAT | TINT | TANGLE) param_name | param_name field_group) - parser implemented
/// *                               ((ATTRIBUTE_OPEN field_group ATTRIBUTE_CLOSE) | empty)
/// *                    (~ what the game never reads, the bracketed group the parameter's old fields)
/// * field_group : OPEN_BRACKET field_definition (COMMA field_definition)* CLOSE_BRACKET - parser implemented
/// * field_definition : (TILDE | empty) ((INT (reference_definition | empty) | SINT) field_name COLON INTEGER | BOOL field_name) - parser implemented
/// * reference_definition : LESS reference_kind (COMMA (NONE ASSIGN reference_value | ANY ASSIGN reference_value | WHOLE | SPAWNS - parser implemented
/// *                               | COUNTED_BY ASSIGN STRING | HANGING ASSIGN STRING))* GREATER
/// *                    (what an int refers to: object, surface or particle, its special values, whether an object's whole ID is
/// *                     compared, whether the game makes an instance of the object, and a list's count and RequestFocus's hanging
/// *                     count as "parameter" or "parameter.field")
/// * reference_value : (SUBTRACT_OP | empty) INTEGER - parser implemented
/// * condition_definition_list : condition_definition - parser implemented
/// *                            | condition_definition_list
/// * condition_definition : (TILDE | empty) CONDITION condition_name LPAREN (param_definition | empty) RPAREN - parser implemented
/// *                               ((ATTRIBUTE_OPEN alias_list ATTRIBUTE_CLOSE) | empty) (STRING | empty) ((COLON INTEGER) | empty) SEMICOLON
/// * behaviour_library : global_index_attribute instance_key_attribute LIBRARY behaviour_library_name OPEN_BRACKET linear_behaviour_list action CLOSE_BRACKET - parser implemented
/// * global_index_attribute : ATTRIBUTE_OPEN GLOBAL_INDEX LPAREN INTEGER RPAREN ATTRIBUTE_CLOSE - parser implemented
/// * instance_key_attribute : ATTRIBUTE_OPEN INSTANCE_KEY LPAREN KEY RPAREN ATTRIBUTE_CLOSE - parser implemented
/// * linear_behaviour_list : linear_behaviour - parser implemented
/// *                        | linear_behaviour_list
/// * linear_behaviour : BEHAVIOUR linear_behaviour_name OPEN_BRACKET action_list CLOSE_BRACKET - parser implemented
/// * behaviour : (priority_attribute | BEHAVIOUR) behaviour_name OPEN_BRACKET behaviour_body CLOSE_BRACKET - parser implemented
/// * priority_attribute : ATTRIBUTE_OPEN PRIORITY LPAREN number RPAREN ATTRIBUTE_CLOSE - parser implemented
/// * behaviour_body : (const_declaration_list | state_declaration_list | control_packet_declaration_list | starter_declaration) - parser implemented
/// * const_declaration_list : const_declaration | const_declaration SEMI const_declaration_list - parser implemented
/// * const_declaration : (CONST const_name ASSIGN factor) | empty - parser implemented
/// * starter_declaration : STARTER OPEN_BRACKET starter_body CLOSE_BRACKET - parser implemented
/// * starter_body : (global_object_id | ASSIGN_TYPE | ASSIGN_LOCALITY | ASSIGN_STATUS | ASSIGN_PREFERENCE) - parser implemented
/// * global_object_id : GLOBAL_OBJECT_ID ASSIGN INTEGER - parser implemented
/// * state_declaration_list : state_declaration - parser implemented
/// *                         | state_declaration_list
/// * state_declaration : ((interrupting_attribute | skip_first_body_attribute | use_object_slot_attribute | control_packet_attribute) - parser implemented
/// *                         STATE state_name LPAREN (behaviour_reference | empty) RPAREN OPEN_BRACKET (state_body_list | empty) CLOSE_BRACKET)
/// *                     | empty
/// * behaviour_reference : IDENTIFIER | STRING | INTEGER - parser implemented (a name, a URI or name as a string, a number; none and any too, which a child doesn't take)
/// * state_body_list : state_body | state_body_list - parser implemented
/// * state_body : (IF condition (GREATER | LESS) factor | ELSE | COMPLETION) OPEN_BRACKET body_value_list (action_list | empty) (state_execute | empty) CLOSE_BRACKET - parser implemented
/// * body_value_list : ((WINDOW | WEIGHT | THRESHOLD) ASSIGN factor SEMICOLON | RESTART ASSIGN bool SEMICOLON)* - parser implemented
/// *                   (the old spellings GEQUAL, LEQUAL, interval and unknown are errors naming these)
/// * condition : CONDITION_ID LPAREN (INTEGER | empty) RPAREN - parser implemented
/// * action_list : action | action_list - parser implemented
/// * action : ACTION_ID LPAREN (param_list | empty) RPAREN SEMICOLON - parser implemented
/// * param_list : param | (param COLON param_list) - parser implemented
/// * param : (factor | bool | tagged_literal | OPEN_BRACKET (field_name ASSIGN expression (COMMA field_name ASSIGN expression)*)? CLOSE_BRACKET) - parser implemented
/// * tagged_literal : (PROP | RAW | FLOAT | INT | ANGLE) LPAREN factor RPAREN - parser implemented
/// * state_execute : EXECUTE state_name - parser implemented
/// * interrupting_attribute : ATTRIBUTE_OPEN INTERRUPTING ATTRIBUTE_CLOSE - parser implemented (NON_BLOCKING, and UNKNOWN LPAREN number RPAREN, are errors)
/// * skip_first_body_attribute : ATTRIBUTE_OPEN SKIP_FIRST_BODY ATTRIBUTE_CLOSE - parser implemented
/// * use_object_slot_attribute : ATTRIBUTE_OPEN USE_OBJECT_SLOT LPAREN SLOT_NAME RPAREN ATTRIBUTE_CLOSE - parser implemented
/// * control_packet_attribute : ATTRIBUTE_OPEN CONTROL_PACKET LPAREN packet_name RPAREN ATTRIBUTE_CLOSE - parser implemented
/// * control_packet_declaration_list : control_packet_declaration | control_packet_declaration_list - parser implemented
/// * control_packet_declaration : (CONTROL_PACKET packet_name OPEN_BRACKET control_packet_body CLOSE_BRACKET) | empty - parser implemented
/// * control_packet_body : settings_block - parser implemented
/// *                       | packet_data_block
/// *                       | empty
/// * settings_block : SETTINGS OPEN_BRACKET (setting_name ASSIGN factor SEMICOLON)* CLOSE_BRACKET - parser implemented
/// * packet_data_block : DATA OPEN_BRACKET (packet_data_name ASSIGN factor SEMICOLON)* CLOSE_BRACKET - parser implemented
/// * setting_name : (SPACE_TYPE | MOTION_TYPE | ACCELERATION_FUNCTION | DOES_TRANSLATE | DOES_ROTATE | DOES_TRANSLATION_CONTINUE - parser implemented
/// *                       | DOES_INTERPOLATE_ANGLES | DOES_YAW_FACES | DOES_PITCH_FACES | DOES_ORIENT_PREDICTS | KEY_IS_LOCAL
/// *                       | USES_ROTATOR | USES_INTERPOLATOR | USES_PHYSICS | CONTINUOUSLY_ROTATES_IN_WORLD_SPACE | AXES | DOES_STALL)
/// * packet_data_name : (SELECTOR | KEY_INDEX | MOVE_SPEED | TURN_SPEED | RAW_POS_X | RAW_POS_Y | RAW_POS_Z | PITCH | YAW | ROLL - parser implemented
/// *                    | DELAY | DURATION | TUMBLE_DATA | SPIN_DATA | TWIST_DATA | RAND_RANGE | POWER | DAMPING | AC_DIST | DEC_DIST
/// *                    | BOUNCE | SYNC_UNIT | JOINT_INDEX)
/// * factor : ADD_OP factor - parser implemented
/// *          | SUBTRACT_OP factor
/// *          | number
/// *          | const
/// *          (values nest no deeper than MostNesting: parentheses, signs, tagged literals and array indexes, operations' levels)
/// * number : INTEGER | FLOAT - parser implemented
/// * bool : TRUE | FALSE - parser implemented
/// * empty : - parser implemented
/// ******************************************************************************************************/
/// </code>
/// </summary>
public class AgentLabParser : IDisposable
{
    private AgentLabLexer _lexer;
    private AgentLabToken _currentToken;
    // The last token eaten and how many were, which give the nodes their spans
    private AgentLabToken _lastToken;
    private int _eaten;

    /// <summary>
    /// Constructs new instance of a parser
    /// </summary>
    /// <param name="lexer">Previously constructed lexer/tokenizer</param>
    public AgentLabParser(AgentLabLexer lexer)
    {
        _lexer = lexer;
        _currentToken = _lexer.GetNextToken();
    }

    /// <summary>
    /// Perform the parsing
    /// </summary>
    /// <returns>Abstract Syntax Tree (AST)</returns>
    public IAgentLabTreeNode Parse()
    {
        IAgentLabTreeNode result = null;

        if (_currentToken.Type == AgentLabToken.TokenType.Identifier)
        {
            result = ActionList();
        }
        else if (_currentToken.Type == AgentLabToken.TokenType.Behaviour)
        {
            var start = Begin();
            result = Behaviour(Close(new AttributeListNode(), start), start);
        }
        else switch (_currentToken.Type)
        {
            case AgentLabToken.TokenType.Action:
            case AgentLabToken.TokenType.Condition:
            case AgentLabToken.TokenType.Tilde:
                result = DefinitionList();
                break;
            default:
            {
                var start = Begin();
                var attributes = AttributeList();
                if (attributes.Children.Any(attrib => attrib is PriorityAttributeNode or GraphPriorityAttributeNode or StartFromAttributeNode))
                {
                    result = Behaviour(attributes, start);
                }
                else
                {
                    result = BehaviourLibrary(attributes, start);
                }
                break;
            }
        }

        if (_currentToken.Type != AgentLabToken.TokenType.Eof)
        {
            // TODO: Raise parser error instead of throwing an exception
            throw Error($"Unexpected token {_currentToken.Type}");
        }
        
        return result;
    }

    /// <summary>
    /// Parses a script that can only be a list of commands, like an object's command pack
    /// </summary>
    /// <returns>The commands, null when there aren't any</returns>
    public IAgentLabTreeNode ParseCommands()
    {
        if (_currentToken.Type == AgentLabToken.TokenType.Eof)
        {
            return null;
        }

        if (_currentToken.Type != AgentLabToken.TokenType.Identifier)
        {
            throw Error($"Only commands can be written here, found {_currentToken.Type}");
        }

        var result = ActionList();
        if (_currentToken.Type != AgentLabToken.TokenType.Eof)
        {
            throw Error($"Only commands can be written here, found {_currentToken.Type}");
        }

        return result;
    }

    // Parts of a script parsed on their own (a value, a condition's call, commands, a state's child behaviour), each the grammar's
    // production over the whole text
    internal IAgentLabTreeNode ParseFactor() => Whole(Factor());

    internal IAgentLabTreeNode ParseExpression() => Whole(Expression());

    internal ConditionNode ParseCondition() => Whole(Condition());

    internal ActionListNode ParseActionList() => Whole(ActionList());

    // Null for no text, a state without a child behaviour
    internal ReferenceNode ParseBehaviourReference() => Whole(_currentToken.Type == AgentLabToken.TokenType.Eof ? null : BehaviourReference());

    private T Whole<T>(T node)
    {
        if (_currentToken.Type != AgentLabToken.TokenType.Eof)
        {
            throw Error($"Unexpected token {_currentToken.Type}");
        }

        return node;
    }

    private IAgentLabTreeNode ParamDefinitionList()
    {
        if (_currentToken.Type == AgentLabToken.TokenType.RightParen)
        {
            return Empty();
        }

        var paramList = new ParamDefinitionListNode(ParamDefinition());
        while (_currentToken.Type == AgentLabToken.TokenType.Comma)
        {
            EatToken(AgentLabToken.TokenType.Comma);
            paramList.Children.Add(ParamDefinition());
        }

        return CloseList(paramList);
    }

    private ParamDefinitionNode ParamDefinition()
    {
        var start = Begin();
        // ~ marks a parameter the game never reads; [{ ... }] after it the fields scripts gave it before
        var unread = TryEat(AgentLabToken.TokenType.Tilde);
        var parameter = PlainOrPackedParamDefinition();
        List<FieldDefinitionNode> oldFields = null;
        if (_currentToken.Type == AgentLabToken.TokenType.AttributeOpen)
        {
            EatToken(AgentLabToken.TokenType.AttributeOpen);
            oldFields = FieldDefinitionGroup();
            EatToken(AgentLabToken.TokenType.AttributeClose);
        }

        if (unread && parameter.Reference != null)
        {
            throw new AgentLabSyntaxException($"The game never reads {parameter.Name}, it can't refer to anything", parameter.Token);
        }

        parameter.Unread = unread;
        parameter.OldFields = oldFields;
        return Close(parameter, start);
    }

    private List<FieldDefinitionNode> FieldDefinitionGroup()
    {
        EatToken(AgentLabToken.TokenType.OpenBracket);
        var fields = new List<FieldDefinitionNode> { FieldDefinition() };
        while (_currentToken.Type == AgentLabToken.TokenType.Comma)
        {
            EatToken(AgentLabToken.TokenType.Comma);
            fields.Add(FieldDefinition());
        }

        EatToken(AgentLabToken.TokenType.CloseBracket);
        return fields;
    }

    private ParamDefinitionNode PlainOrPackedParamDefinition()
    {
        // name { int a : 4, bool b, sint c : 16 } declares the fields the game packs into one dword
        if (IsDefinitionName(_currentToken))
        {
            var groupName = DefinitionName();
            var fieldsStart = Begin();
            var packed = new ParamDefinitionNode(groupName, FieldDefinitionGroup());
            // A packed parameter's type is its fields
            Close(packed.Type, fieldsStart);
            return packed;
        }

        var typeStart = Begin();
        var type = _currentToken;
        switch (_currentToken.Type)
        {
            case AgentLabToken.TokenType.BooleanType:
            case AgentLabToken.TokenType.IntegerType:
            case AgentLabToken.TokenType.FloatType:
            case AgentLabToken.TokenType.TaggedFloatType:
            case AgentLabToken.TokenType.TaggedIntType:
            case AgentLabToken.TokenType.TaggedAngleType:
                EatToken(_currentToken.Type);
                break;
            default:
                // TODO: Raise type error instead of throwing an exception
                throw Error($"Unsupported parameter type {_currentToken.Type}");
        }

        // A parameter's type is what it refers to too
        var reference = OptionalReferenceDefinition(type, out var referenceTokens);
        var typeNode = Close(new TypeNode(type), typeStart);
        var identifier = DefinitionName();
        if (reference != null)
        {
            // a whole word: an int32's or a hex word's values
            CheckReferenceValues(reference, referenceTokens, identifier.GetValue<string>(), Int32.MinValue, UInt32.MaxValue);
        }

        return new ParamDefinitionNode(identifier, typeNode) { Reference = reference };
    }

    // <kind, ...> after an int, null without one: what it refers to. The tokens it was read from (the first and last) give its errors
    private AgentLabReferenceDef OptionalReferenceDefinition(AgentLabToken type, out (AgentLabToken First, AgentLabToken Last) tokens)
    {
        tokens = default;
        if (_currentToken.Type != AgentLabToken.TokenType.Less)
        {
            return null;
        }

        if (type.Type != AgentLabToken.TokenType.IntegerType)
        {
            throw Error($"Only an int refers to an object, a surface, a particle system or a cutscene, not {type.Type}");
        }

        var first = _currentToken;
        var reference = ReferenceDefinition();
        tokens = (first, _lastToken);
        return reference;
    }

    private AgentLabReferenceDef ReferenceDefinition()
    {
        EatToken(AgentLabToken.TokenType.Less);
        var kindToken = _currentToken;
        var kind = DefinitionWord("an object, a surface, a particle system or a cutscene");
        if (!AgentLabReferenceSpec.TryParseKind(kind, out var referenceKind))
        {
            throw new AgentLabSyntaxException($"An int refers to an object, a surface, a particle system or a cutscene, not {kind}", kindToken);
        }

        var reference = new AgentLabReferenceDef { Kind = kind };
        var given = new HashSet<string>();
        while (_currentToken.Type == AgentLabToken.TokenType.Comma)
        {
            EatToken(AgentLabToken.TokenType.Comma);
            var optionToken = _currentToken;
            var option = DefinitionWord("none, any, whole, spawns, countedBy or hanging");
            if (!given.Add(option))
            {
                throw new AgentLabSyntaxException($"The reference's {option} is given twice", optionToken);
            }

            switch (option)
            {
                case "none":
                    EatToken(AgentLabToken.TokenType.Assign);
                    reference.None = ReferenceValue();
                    break;
                case "any":
                    EatToken(AgentLabToken.TokenType.Assign);
                    reference.Any = ReferenceValue();
                    break;
                case "whole":
                    if (referenceKind != AgentLabReferenceKind.Object)
                    {
                        throw new AgentLabSyntaxException($"Only an object's ID is compared whole, not a {kind}'s", optionToken);
                    }

                    reference.Whole = true;
                    break;
                case "spawns":
                    if (referenceKind != AgentLabReferenceKind.Object)
                    {
                        throw new AgentLabSyntaxException($"Only an object is spawned, not a {kind}", optionToken);
                    }

                    reference.Spawns = true;
                    break;
                case "countedBy":
                    EatToken(AgentLabToken.TokenType.Assign);
                    reference.CountedBy = ReferencePath();
                    break;
                case "hanging":
                    EatToken(AgentLabToken.TokenType.Assign);
                    reference.Hanging = ReferencePath();
                    break;
                default:
                    throw new AgentLabSyntaxException($"A reference takes none, any, whole, spawns, countedBy or hanging, not {option}", optionToken);
            }
        }

        if (_currentToken.Type != AgentLabToken.TokenType.Greater)
        {
            throw Error($"A reference ends with >, not {_currentToken.Type}");
        }

        var end = _currentToken;
        EatToken(AgentLabToken.TokenType.Greater);
        if (reference.Hanging != null && reference.CountedBy == null)
        {
            throw new AgentLabSyntaxException("A hanging list's slots are only read while the list's count isn't 0, they need the list's countedBy", end);
        }

        if (AgentLabReferenceDef.TryParseValue(reference.None, out var none) && AgentLabReferenceDef.TryParseValue(reference.Any, out var any) && none == any)
        {
            throw new AgentLabSyntaxException($"A reference's none and any can't be the same value, {reference.None}", end);
        }

        return reference;
    }

    // A word of a reference's declaration: its kind or an option's name
    private string DefinitionWord(string expected)
    {
        if (!_currentToken.IsWord)
        {
            throw Error($"Expected {expected}, found {_currentToken.Type}");
        }

        var word = _currentToken.GetValue<string>();
        Advance();
        return word;
    }

    // none's and any's values: an integer, hex or decimal, with a - before it or not, kept as text the way it's written
    private string ReferenceValue()
    {
        var negative = TryEat(AgentLabToken.TokenType.SubtractOperator);
        var token = _currentToken;
        EatToken(AgentLabToken.TokenType.Integer);
        var value = token.GetValue<int>();
        var text = token.IsHexLiteral ? $"0x{(uint)value:X}" : value.ToString(CultureInfo.InvariantCulture);
        return negative ? "-" + text : text;
    }

    // countedBy's and hanging's parameter, or parameter.field, as a string
    private string ReferencePath()
    {
        var token = _currentToken;
        EatToken(AgentLabToken.TokenType.String);
        var path = token.GetValue<string>();
        var parts = path.Split('.');
        if (parts.Length > 2 || !parts.All(AgentLabLexer.IsIdentifier))
        {
            throw new AgentLabSyntaxException($"A count is a parameter or a parameter's field (\"parameter.field\"), not \"{path}\"", token);
        }

        return path;
    }

    // What none and any are has to fit what holds them
    private static void CheckReferenceValues(AgentLabReferenceDef reference, (AgentLabToken First, AgentLabToken Last) tokens, string holder, long least, long most)
    {
        foreach (var (option, text) in new[] { ("none", reference.None), ("any", reference.Any) })
        {
            if (text != null && (!AgentLabReferenceDef.TryParseValue(text, out var value) || value < least || value > most))
            {
                throw new AgentLabSyntaxException($"The {option} of {holder}, {text}, doesn't fit it", tokens.First, tokens.Last);
            }
        }
    }

    // Parameters and fields are named after what the game does with them, which can be a word scripts have as a keyword (threshold,
    // interval, settings, priority): where only a name can be, any word is one
    private static bool IsDefinitionName(AgentLabToken token) => token.IsWord;

    private AgentLabToken DefinitionName()
    {
        var token = _currentToken;
        if (token.Type == AgentLabToken.TokenType.Identifier || !token.IsWord)
        {
            EatToken(AgentLabToken.TokenType.Identifier);
            return token;
        }

        Advance();
        return AgentLabToken.Name(token.GetValue<string>()).WithPosition(token.Line, token.Column).WithSpan(token.Start, token.Length);
    }

    private FieldDefinitionNode FieldDefinition()
    {
        var start = Begin();
        var unread = TryEat(AgentLabToken.TokenType.Tilde);
        var type = _currentToken;
        if (type.Type is not (AgentLabToken.TokenType.IntegerType or AgentLabToken.TokenType.SignedIntegerType or AgentLabToken.TokenType.BooleanType))
        {
            throw Error($"A field is an int, a sint or a bool, not {type.Type}");
        }

        EatToken(type.Type);
        var reference = OptionalReferenceDefinition(type, out var referenceTokens);
        var name = DefinitionName();
        var width = type.Type == AgentLabToken.TokenType.BooleanType ? 1 : 0;
        if (_currentToken.Type == AgentLabToken.TokenType.Colon)
        {
            EatToken(AgentLabToken.TokenType.Colon);
            var widthToken = _currentToken;
            EatToken(AgentLabToken.TokenType.Integer);
            width = widthToken.GetValue<int>();
        }

        if (width is < 1 or > 32)
        {
            throw Error($"Field {name.GetValue<string>()} needs a width of 1 to 32 bits");
        }

        if (reference != null)
        {
            if (unread)
            {
                throw new AgentLabSyntaxException($"The game never reads {name.GetValue<string>()}, it can't refer to anything", name);
            }

            // an int field's values
            CheckReferenceValues(reference, referenceTokens, name.GetValue<string>(), 0, (1L << width) - 1);
        }

        return Close(new FieldDefinitionNode(name, type, width) { Unread = unread, Reference = reference }, start);
    }

    private ActionDefinitionNode ActionDefinition(NodeStart start, bool deleted)
    {
        EatToken(AgentLabToken.TokenType.Action);
        var token = _currentToken;
        EatToken(AgentLabToken.TokenType.Identifier);
        EatToken(AgentLabToken.TokenType.LeftParen);
        var parameters = ParamDefinitionList();
        EatToken(AgentLabToken.TokenType.RightParen);
        
        IAgentLabTreeNode aliases = Empty();
        if (_currentToken.Type == AgentLabToken.TokenType.AttributeOpen)
        {
            aliases = AliasList();
        }

        var description = Description();
        IAgentLabTreeNode number = Empty();
        if (_currentToken.Type == AgentLabToken.TokenType.Colon)
        {
            EatToken(AgentLabToken.TokenType.Colon);
            number = Number();
        }
        
        EatToken(AgentLabToken.TokenType.Semicolon);
        
        return Close(new ActionDefinitionNode(token, parameters, number, aliases) { Deleted = deleted, Description = description }, start);
    }

    // What a definition's hover hint says: a string after its aliases
    private string Description()
    {
        if (_currentToken.Type != AgentLabToken.TokenType.String)
        {
            return null;
        }

        var description = _currentToken.GetValue<string>();
        EatToken(AgentLabToken.TokenType.String);
        return description;
    }

    // Definitions of actions or of conditions, each with ~ before it when the game has no class for it
    private IAgentLabTreeNode DefinitionList()
    {
        var start = Begin();
        var deleted = TryEat(AgentLabToken.TokenType.Tilde);
        if (_currentToken.Type == AgentLabToken.TokenType.Condition)
        {
            var conditions = new ConditionDefinitionListNode();
            conditions.Children.Add(ConditionDefinition(start, deleted));
            while (_currentToken.Type is AgentLabToken.TokenType.Condition or AgentLabToken.TokenType.Tilde)
            {
                var next = Begin();
                conditions.Children.Add(ConditionDefinition(next, TryEat(AgentLabToken.TokenType.Tilde)));
            }

            return CloseList(conditions);
        }

        var actions = new ActionDefinitionListNode();
        actions.Children.Add(ActionDefinition(start, deleted));
        while (_currentToken.Type is AgentLabToken.TokenType.Action or AgentLabToken.TokenType.Tilde)
        {
            var next = Begin();
            actions.Children.Add(ActionDefinition(next, TryEat(AgentLabToken.TokenType.Tilde)));
        }

        return CloseList(actions);
    }

    private bool TryEat(AgentLabToken.TokenType tokenType)
    {
        if (_currentToken.Type != tokenType)
        {
            return false;
        }

        EatToken(tokenType);
        return true;
    }

    private AliasListNode AliasList()
    {
        var start = Begin();
        EatToken(AgentLabToken.TokenType.AttributeOpen);
        var aliasList = new AliasListNode(Alias());
        while (_currentToken.Type == AgentLabToken.TokenType.Comma)
        {
            EatToken(AgentLabToken.TokenType.Comma);
            aliasList.Children.Add(Alias());
        }
        EatToken(AgentLabToken.TokenType.AttributeClose);

        return Close(aliasList, start);
    }

    private AliasNode Alias()
    {
        var start = Begin();
        var token = _currentToken;
        EatToken(AgentLabToken.TokenType.Identifier);
        return Close(new AliasNode(token), start);
    }

    private ConditionDefinitionNode ConditionDefinition(NodeStart start, bool deleted)
    {
        EatToken(AgentLabToken.TokenType.Condition);
        var token = _currentToken;
        EatToken(AgentLabToken.TokenType.Identifier);
        EatToken(AgentLabToken.TokenType.LeftParen);
        IAgentLabTreeNode parameter = Empty();
        if (_currentToken.Type != AgentLabToken.TokenType.RightParen)
        {
            var definition = ParamDefinition();
            if (definition.Reference is { } reference && (reference.CountedBy != null || reference.Hanging != null))
            {
                throw new AgentLabSyntaxException($"{definition.Name} is a condition's only parameter, no slot of a list", definition.Token);
            }

            parameter = definition;
        }
        EatToken(AgentLabToken.TokenType.RightParen);

        IAgentLabTreeNode aliases = Empty();
        if (_currentToken.Type == AgentLabToken.TokenType.AttributeOpen)
        {
            aliases = AliasList();
        }

        var description = Description();
        IAgentLabTreeNode number = Empty();
        if (_currentToken.Type == AgentLabToken.TokenType.Colon)
        {
            EatToken(AgentLabToken.TokenType.Colon);
            number = Number();
        }
        
        EatToken(AgentLabToken.TokenType.Semicolon);
        
        return Close(new ConditionDefinitionNode(token, parameter, number, aliases) { Deleted = deleted, Description = description }, start);
    }

    private AttributeListNode AttributeList()
    {
        var attribList = new AttributeListNode();

        while (_currentToken.Type == AgentLabToken.TokenType.AttributeOpen)
        {
            var attribute = Attribute();
            if (attribute != null)
            {
                attribList.Children.Add(attribute);
            }
        }

        return CloseList(attribList);
    }

    // An attribute covers its brackets
    private IAttributeNode Attribute()
    {
        var start = Begin();
        IAttributeNode node;
        EatToken(AgentLabToken.TokenType.AttributeOpen);
        switch (_currentToken.Type)
        {
            case AgentLabToken.TokenType.StartFrom:
                node = StartFromAttribute();
                break;
            case AgentLabToken.TokenType.Priority:
                node = PriorityAttribute();
                break;
            case AgentLabToken.TokenType.GraphPriority:
                node = GraphPriorityAttribute();
                break;
            case AgentLabToken.TokenType.NonBlocking:
                throw Error("[NonBlocking] was renamed, write [Interrupting]");
            case AgentLabToken.TokenType.SkipFirstBody:
                throw Error("[SkipFirstBody] is gone: write the state's first body as completion { ... }");
            case AgentLabToken.TokenType.Interrupting:
            case AgentLabToken.TokenType.UseObjectSlot:
            case AgentLabToken.TokenType.ControlPacket:
                node = StateAttribute();
                break;
            case AgentLabToken.TokenType.GlobalIndex:
            case AgentLabToken.TokenType.InstanceType:
                node = BehaviourLibraryAttribute();
                break;
            case AgentLabToken.TokenType.Unknown:
                throw Error("[Unknown(n)] held state bits the game never reads, remove it");
            default:
                // TODO: Raise parser error instead of throwing an exception
                throw Error($"Unknown attribute {_currentToken.Value} {_currentToken.Type}");
        }
        EatToken(AgentLabToken.TokenType.AttributeClose);

        Close((AgentLabTreeNode)node, start);
        return node;
    }

    private NumberNode Number()
    {
        var start = Begin();
        var number = new NumberNode(_currentToken);
        switch (_currentToken.Type)
        {
            case AgentLabToken.TokenType.Integer:
                EatToken(AgentLabToken.TokenType.Integer);
                break;
            case AgentLabToken.TokenType.FloatingPoint:
                EatToken(AgentLabToken.TokenType.FloatingPoint);
                break;
            default:
                // TODO: Raise parser error instead of throwing an exception
                throw Error($"Unexpected token type: {_currentToken.Type} Expected: {AgentLabToken.TokenType.Integer} or {AgentLabToken.TokenType.FloatingPoint}");
        }
        
        return Close(number, start);
    }

    private IAgentLabTreeNode Factor()
    {
        var start = Begin();
        var token = _currentToken;
        IAgentLabTreeNode node;
        switch (token.Type)
        {
            case AgentLabToken.TokenType.AddOperator:
            case AgentLabToken.TokenType.SubtractOperator:
                EnterNesting();
                EatToken(token.Type);
                node = Close(new UnaryOperationNode(token, Factor()), start);
                LeaveNesting(_height + 1, token);
                break;
            case AgentLabToken.TokenType.Integer:
            case AgentLabToken.TokenType.FloatingPoint:
                node = Number();
                _height = 1;
                break;
            case AgentLabToken.TokenType.LeftParen:
                EnterNesting();
                EatToken(AgentLabToken.TokenType.LeftParen);
                node = Expression();
                EatToken(AgentLabToken.TokenType.RightParen);
                // No node stands for the parentheses, the value they hold covers them
                Close((AgentLabTreeNode)node, start);
                LeaveNesting(_height, token);
                break;
            case AgentLabToken.TokenType.String:
                node = String();
                _height = 1;
                break;
            case AgentLabToken.TokenType.False:
            case AgentLabToken.TokenType.True:
                node = Boolean();
                _height = 1;
                break;
            case AgentLabToken.TokenType.Identifier when TaggedLiteralNode.Names.Contains(token.GetValue<string>()):
                EatToken(AgentLabToken.TokenType.Identifier);
                if (_currentToken.Type == AgentLabToken.TokenType.LeftParen)
                {
                    EnterNesting();
                    EatToken(AgentLabToken.TokenType.LeftParen);
                    var value = Factor();
                    EatToken(AgentLabToken.TokenType.RightParen);
                    node = Close(new TaggedLiteralNode(token, value), start);
                    LeaveNesting(_height + 1, token);
                }
                else
                {
                    node = Close(new ConstNode(token), start);
                    _height = 1;
                }
                break;
            default:
                node = Const();
                break;
        }

        return node;
    }

    // Values nest: parentheses, signs, tagged literals and array indexes take the parser a level deeper, and an operation makes the tree
    // a level higher, which the checks and the compiler walk a level at a time. Past a nesting no script has the parse stops with an
    // error, deep enough nesting ran the stack out and ended the program
    internal const int MostNesting = 256;
    private int _nesting;
    // The height of the value read last, its levels of nodes
    private int _height;

    private void EnterNesting()
    {
        if (++_nesting > MostNesting)
        {
            throw Error($"Values can't be nested more than {MostNesting} deep");
        }
    }

    private void LeaveNesting(int height, AgentLabToken at)
    {
        _nesting--;
        Heighten(height, at);
    }

    private void Heighten(int height, AgentLabToken at)
    {
        if (height > MostNesting)
        {
            throw new AgentLabSyntaxException($"Values can't be nested more than {MostNesting} deep", at);
        }

        _height = height;
    }

    private StringNode String()
    {
        var start = Begin();
        var stringNode = new StringNode(_currentToken);
        EatToken(AgentLabToken.TokenType.String);
        return Close(stringNode, start);
    }

    private ControlPacketListNode ControlPacketList(ref ControlPacketListNode controlPackets)
    {
        while (_currentToken.Type == AgentLabToken.TokenType.Packet)
        {
            controlPackets.Children.Add(ControlPacket());
        }

        return controlPackets;
    }

    private ControlPacketNode ControlPacket()
    {
        var start = Begin();
        EatToken(AgentLabToken.TokenType.Packet);
        var token = _currentToken;
        EatToken(AgentLabToken.TokenType.Identifier);
        var openBrace = _currentToken;
        EatToken(AgentLabToken.TokenType.OpenBracket);
        var body = ControlPacketBody(token);
        var closeBrace = _currentToken;
        EatToken(AgentLabToken.TokenType.CloseBracket);
        return Close(new ControlPacketNode(token, body) { OpenBrace = openBrace, CloseBrace = closeBrace }, start);
    }

    private ControlPacketBodyNode ControlPacketBody(AgentLabToken owner)
    {
        var start = Begin();
        var settings = new List<ControlPacketSettingNode>();
        var datas = new List<ControlPacketDataNode>();
        AgentLabToken? settingsKeyword = null;
        AgentLabToken? settingsOpen = null;
        AgentLabToken? settingsClose = null;
        AgentLabToken? dataKeyword = null;
        AgentLabToken? dataOpen = null;
        AgentLabToken? dataClose = null;

        if (_currentToken.Type == AgentLabToken.TokenType.Settings)
        {
            settingsKeyword = _currentToken;
            EatToken(AgentLabToken.TokenType.Settings);
            settingsOpen = _currentToken;
            EatToken(AgentLabToken.TokenType.OpenBracket);
            while (_currentToken.Type == AgentLabToken.TokenType.Identifier)
            {
                settings.Add(ControlPacketSetting(owner));
            }
            settingsClose = _currentToken;
            EatToken(AgentLabToken.TokenType.CloseBracket);
        }

        if (_currentToken.Type == AgentLabToken.TokenType.Data)
        {
            dataKeyword = _currentToken;
            EatToken(AgentLabToken.TokenType.Data);
            dataOpen = _currentToken;
            EatToken(AgentLabToken.TokenType.OpenBracket);
            while (_currentToken.Type == AgentLabToken.TokenType.Identifier)
            {
                datas.Add(ControlPacketData(owner));
            }
            dataClose = _currentToken;
            EatToken(AgentLabToken.TokenType.CloseBracket);
        }
        
        return Close(new ControlPacketBodyNode(settings, datas, owner.GetValue<string>())
        {
            SettingsKeyword = settingsKeyword, SettingsOpenBrace = settingsOpen, SettingsCloseBrace = settingsClose,
            DataKeyword = dataKeyword, DataOpenBrace = dataOpen, DataCloseBrace = dataClose
        }, start);
    }

    private ControlPacketSettingNode ControlPacketSetting(AgentLabToken owner)
    {
        var start = Begin();
        var token = _currentToken;
        var assign = Assign();
        EatToken(AgentLabToken.TokenType.Semicolon);
        return Close(new ControlPacketSettingNode(token, assign, owner.GetValue<string>()), start);
    }

    private ControlPacketDataNode ControlPacketData(AgentLabToken owner)
    {
        var start = Begin();
        var token = _currentToken;
        var assign = Assign();
        EatToken(AgentLabToken.TokenType.Semicolon);
        return Close(new ControlPacketDataNode(token, assign, owner.GetValue<string>()), start);
    }

    private BooleanNode Boolean()
    {
        var start = Begin();
        var token = _currentToken;
        switch (token.Type)
        {
            case AgentLabToken.TokenType.False:
                EatToken(AgentLabToken.TokenType.False);
                break;
            case AgentLabToken.TokenType.True:
                EatToken(AgentLabToken.TokenType.True);
                break;
            default:
                // TODO: Raise parser error instead of throwing an exception
                throw Error($"Expected boolean instead got {token.Type}");
        }
        
        return Close(new BooleanNode(token), start);
    }

    // Left-associative: a * b * c is (a * b) * c, it used to leave b out
    private IAgentLabTreeNode Term()
    {
        var start = Begin();
        var node = Factor();
        var height = _height;

        while (_currentToken.Type is AgentLabToken.TokenType.MultiplyOperator or AgentLabToken.TokenType.DivideOperator)
        {
            var token = _currentToken;
            EatToken(token.Type);
            node = Close(new BinaryOperationNode(node, token, Factor()), start);
            Heighten(Math.Max(height, _height) + 1, token);
            height = _height;
        }

        _height = height;
        return node;
    }

    private IAgentLabTreeNode Expression()
    {
        var start = Begin();
        var node = Term();
        var height = _height;

        while (_currentToken.Type is AgentLabToken.TokenType.AddOperator or AgentLabToken.TokenType.SubtractOperator)
        {
            var token = _currentToken;
            EatToken(token.Type);
            node = Close(new BinaryOperationNode(node, token, Term()), start);
            Heighten(Math.Max(height, _height) + 1, token);
            height = _height;
        }

        _height = height;
        return node;
    }

    private AssignNode Assign()
    {
        var start = Begin();
        var left = Const();
        var token = _currentToken;
        EatToken(AgentLabToken.TokenType.Assign);
        var right = Expression();
        return Close(new AssignNode(left, token, right), start);
    }

    private ConstNode Const()
    {
        var start = Begin();
        var identifier = _currentToken;
        ConstNode node;
        EatToken(AgentLabToken.TokenType.Identifier);
        if (_currentToken.Type == AgentLabToken.TokenType.AttributeOpen)
        {
            var open = _currentToken;
            EnterNesting();
            EatToken(AgentLabToken.TokenType.AttributeOpen);
            var index = Factor();
            node = new ArrayNode(identifier, index);
            EatToken(AgentLabToken.TokenType.AttributeClose);
            LeaveNesting(_height + 1, open);
        }
        else
        {
            node = new ConstNode(identifier);
            _height = 1;
        }
        return Close(node, start);
    }

    private StarterNode Starter()
    {
        var start = Begin();
        EatToken(AgentLabToken.TokenType.Starter);
        var openBrace = _currentToken;
        EatToken(AgentLabToken.TokenType.OpenBracket);
        var body = StarterBody();
        var closeBrace = _currentToken;
        EatToken(AgentLabToken.TokenType.CloseBracket);
        return Close(new StarterNode(body) { OpenBrace = openBrace, CloseBrace = closeBrace }, start);
    }

    private StarterBodyNode StarterBody()
    {
        var body = new StarterBodyNode();
        while (_currentToken.Type == AgentLabToken.TokenType.Assigner)
        {
            body.Children.Add(StarterAssignerNode());
        }

        return CloseList(body);
    }

    private StarterAssignerNode StarterAssignerNode()
    {
        var start = Begin();
        EatToken(AgentLabToken.TokenType.Assigner);
        EatToken(AgentLabToken.TokenType.Assign);
        var assignerNode = new StarterAssignerNode { OpenBrace = _currentToken };
        EatToken(AgentLabToken.TokenType.OpenBracket);
        while (_currentToken.Type == AgentLabToken.TokenType.Identifier)
        {
            assignerNode.Children.Add(StarterAssign());
        }
        assignerNode.CloseBrace = _currentToken;
        EatToken(AgentLabToken.TokenType.CloseBracket);

        return Close(assignerNode, start);
    }

    private StarterAssignNode StarterAssign()
    {
        var start = Begin();
        var token = _currentToken;
        var assign = Assign();
        EatToken(AgentLabToken.TokenType.Semicolon);
        return Close(new StarterAssignNode(token, assign), start);
    }

    private ConditionNode Condition()
    {
        var start = Begin();
        var conditionIdentifier = _currentToken;
        
        EatToken(AgentLabToken.TokenType.Identifier);
        var leftParen = _currentToken;
        EatToken(AgentLabToken.TokenType.LeftParen);
        IAgentLabTreeNode factor = null;
        if (_currentToken.Type != AgentLabToken.TokenType.RightParen)
        {
            factor = Factor();
        }
        var rightParen = _currentToken;
        EatToken(AgentLabToken.TokenType.RightParen);
        
        return Close(new ConditionNode(conditionIdentifier, factor) { LeftParen = leftParen, RightParen = rightParen }, start);
    }

    private StateListNode StateList(ref StateListNode stateList)
    {
        while (_currentToken.Type is AgentLabToken.TokenType.State or AgentLabToken.TokenType.AttributeOpen)
        {
            stateList.Children.Add(State());
        }
        
        return stateList;
    }

    // A state covers its attributes
    private StateNode State()
    {
        var start = Begin();
        var attributes = AttributeList();
        
        var stateKeyword = _currentToken;
        EatToken(AgentLabToken.TokenType.State);
        var stateNameToken = _currentToken;
        EatToken(AgentLabToken.TokenType.Identifier);
        var leftParen = _currentToken;
        EatToken(AgentLabToken.TokenType.LeftParen);
        var behaviourId = BehaviourReference();
        var rightParen = _currentToken;
        EatToken(AgentLabToken.TokenType.RightParen);
        var openBrace = _currentToken;
        EatToken(AgentLabToken.TokenType.OpenBracket);
        var bodies = StateBodyList();
        var closeBrace = _currentToken;
        EatToken(AgentLabToken.TokenType.CloseBracket);

        return Close(new StateNode(stateNameToken, behaviourId, bodies, attributes)
        {
            StateKeyword = stateKeyword, LeftParen = leftParen, RightParen = rightParen, OpenBrace = openBrace, CloseBrace = closeBrace
        }, start);
    }

    // The child behaviour by its name, a string (a URI, or a name that isn't an identifier) or its number; null for none. none and any
    // are read as what they are, which a child behaviour doesn't take: the check says so
    private ReferenceNode BehaviourReference()
    {
        var start = Begin();
        var token = _currentToken;
        switch (token.Type)
        {
            case AgentLabToken.TokenType.Identifier:
                EatToken(AgentLabToken.TokenType.Identifier);
                return Close(ReferenceNode.OfWord(token, ReferenceNode.ChildBehaviour), start);
            case AgentLabToken.TokenType.String:
                EatToken(AgentLabToken.TokenType.String);
                return Close(ReferenceNode.OfString(token, ReferenceNode.ChildBehaviour), start);
            case AgentLabToken.TokenType.Integer:
                EatToken(AgentLabToken.TokenType.Integer);
                return Close(ReferenceNode.OfNumber(token, false, ReferenceNode.ChildBehaviour), start);
            case AgentLabToken.TokenType.RightParen:
                return null;
            default:
                throw Error($"A state's child behaviour is a behaviour's name, a string or a number, not {_currentToken.Type}");
        }
    }

    private StateBodyListNode StateBodyList()
    {
        var bodies = new StateBodyListNode();

        while (_currentToken.Type == AgentLabToken.TokenType.If || IsKeyword("else") || IsKeyword("completion"))
        {
            bodies.Children.Add(StateBody());
        }
        
        return CloseList(bodies);
    }

    private bool IsKeyword(string keyword)
    {
        return _currentToken.Type == AgentLabToken.TokenType.Identifier && _currentToken.GetValue<string>() == keyword;
    }

    // else and completion run the fallback and the always passing condition, neither reads its parameter. Their keyword stands for it
    private static ConditionNode BuiltInCondition(AgentLabToken at, string name)
    {
        var condition = new ConditionNode(new AgentLabToken(AgentLabToken.TokenType.Identifier, name).WithPosition(at.Line, at.Column).WithSpan(at.Start, at.Length));
        condition.Cover(at, at);
        return condition;
    }

    private StateBodyNode StateBody()
    {
        var start = Begin();
        var token = _currentToken;
        var kind = StateBodyKind.If;
        ConditionNode condition;
        IAgentLabTreeNode threshold = null;
        AgentLabToken? comparison = null;
        var isNot = false;
        if (IsKeyword("else"))
        {
            EatToken(AgentLabToken.TokenType.Identifier);
            kind = StateBodyKind.Else;
            condition = BuiltInCondition(token, "Else");
        }
        else if (IsKeyword("completion"))
        {
            EatToken(AgentLabToken.TokenType.Identifier);
            kind = StateBodyKind.Completion;
            condition = BuiltInCondition(token, "Next");
        }
        else
        {
            EatToken(AgentLabToken.TokenType.If);
            condition = Condition();
            comparison = _currentToken;
            switch (_currentToken.Type)
            {
                case AgentLabToken.TokenType.Greater:
                    EatToken(AgentLabToken.TokenType.Greater);
                    break;
                case AgentLabToken.TokenType.Less:
                    EatToken(AgentLabToken.TokenType.Less);
                    isNot = true;
                    break;
                case AgentLabToken.TokenType.GreaterEqual:
                    throw Error("Write >, the game only compares greater than");
                case AgentLabToken.TokenType.LessEqual:
                    throw Error("Write <, the game only compares less than");
                default:
                    throw Error($"Expected a comparison after the condition, found {_currentToken.Type}");
            }

            threshold = Factor();
        }

        var openBrace = _currentToken;
        EatToken(AgentLabToken.TokenType.OpenBracket);
        IAgentLabTreeNode window = null;
        IAgentLabTreeNode weight = null;
        IAgentLabTreeNode restart = null;
        TextSpan? windowStatement = null;
        TextSpan? weightStatement = null;
        TextSpan? thresholdStatement = null;
        TextSpan? restartStatement = null;
        while (true)
        {
            if (_currentToken.Type == AgentLabToken.TokenType.Interval)
            {
                throw Error("interval was renamed, write window");
            }

            if (_currentToken.Type == AgentLabToken.TokenType.Unknown)
            {
                throw Error("unknown was renamed, write restart");
            }

            TextSpan statement;
            if (IsKeyword("window"))
            {
                window = BodyValue(window, "window", out statement);
                windowStatement = statement;
            }
            else if (IsKeyword("weight"))
            {
                weight = BodyValue(weight, "weight", out statement);
                weightStatement = statement;
            }
            else if (IsKeyword("threshold") && kind != StateBodyKind.If)
            {
                threshold = BodyValue(threshold, "threshold", out statement);
                thresholdStatement = statement;
            }
            else if (IsKeyword("restart"))
            {
                if (restart != null)
                {
                    throw Error("restart is set twice");
                }

                var restartStart = Begin();
                EatToken(AgentLabToken.TokenType.Identifier);
                EatToken(AgentLabToken.TokenType.Assign);
                restart = Boolean();
                EatToken(AgentLabToken.TokenType.Semicolon);
                restartStatement = SpanFrom(restartStart);
            }
            else
            {
                break;
            }
        }

        ActionListNode actions = null;
        StateExecuteNode execute = null;
        if (_currentToken.Type == AgentLabToken.TokenType.Identifier)
        {
            actions = ActionList();
        }
        
        if (_currentToken.Type == AgentLabToken.TokenType.Execute)
        {
            execute = Execute();
        }

        var closeBrace = _currentToken;
        EatToken(AgentLabToken.TokenType.CloseBracket);

        return Close(new StateBodyNode(token, kind, condition, threshold, isNot, window, weight, restart, actions, execute)
        {
            Comparison = comparison, OpenBrace = openBrace, CloseBrace = closeBrace,
            WindowStatement = windowStatement, ThresholdStatement = thresholdStatement, WeightStatement = weightStatement, RestartStatement = restartStatement
        }, start);
    }

    // The value of a window, weight or threshold statement, the statement through its ;
    private IAgentLabTreeNode BodyValue(IAgentLabTreeNode current, string name, out TextSpan statement)
    {
        if (current != null)
        {
            throw Error($"{name} is set twice");
        }

        var start = Begin();
        EatToken(_currentToken.Type);
        EatToken(AgentLabToken.TokenType.Assign);
        var factor = Factor();
        EatToken(AgentLabToken.TokenType.Semicolon);
        statement = SpanFrom(start);
        return factor;
    }

    private NoOpNode Empty()
    {
        return Close(new NoOpNode(), Begin());
    }

    private StateExecuteNode Execute()
    {
        var start = Begin();
        EatToken(AgentLabToken.TokenType.Execute);
        var token = _currentToken;
        EatToken(AgentLabToken.TokenType.Identifier);
        EatToken(AgentLabToken.TokenType.Semicolon);
        return Close(new StateExecuteNode(token), start);
    }

    private ActionListNode ActionList()
    {
        var actionList = new ActionListNode();
        actionList.Children.Add(Action());

        while (_currentToken.Type == AgentLabToken.TokenType.Identifier)
        {
            actionList.Children.Add(Action());
        }

        return CloseList(actionList);
    }

    // A command covers its ;
    private ActionNode Action()
    {
        var start = Begin();
        var token = _currentToken;
        EatToken(AgentLabToken.TokenType.Identifier);
        var leftParen = _currentToken;
        EatToken(AgentLabToken.TokenType.LeftParen);

        ParamListNode paramList = null;
        if (_currentToken.Type != AgentLabToken.TokenType.RightParen)
        {
            paramList = ParamList();
        }

        var rightParen = _currentToken;
        EatToken(AgentLabToken.TokenType.RightParen);
        EatToken(AgentLabToken.TokenType.Semicolon);
        return Close(new ActionNode(token, paramList) { LeftParen = leftParen, RightParen = rightParen }, start);
    }

    private ParamListNode ParamList()
    {
        var @params = new ParamListNode();
        @params.Children.Add(Param());
        
        while (_currentToken.Type == AgentLabToken.TokenType.Comma)
        {
            EatToken(AgentLabToken.TokenType.Comma);
            @params.Children.Add(Param());
        }
        
        return CloseList(@params);
    }

    private ParamNode Param()
    {
        var start = Begin();
        return Close(new ParamNode(Argument()), start);
    }

    private IAgentLabTreeNode Argument()
    {
        return _currentToken.Type == AgentLabToken.TokenType.OpenBracket ? FieldGroup() : Factor();
    }

    // {name = value, ...}: the fields of a packed parameter, the ones left out are 0 (the ones the game never reads the filler's bits)
    private FieldGroupNode FieldGroup()
    {
        var start = Begin();
        var token = _currentToken;
        EatToken(AgentLabToken.TokenType.OpenBracket);
        var fields = new List<(AgentLabToken, IAgentLabTreeNode)>();
        while (_currentToken.Type != AgentLabToken.TokenType.CloseBracket)
        {
            var name = DefinitionName();
            EatToken(AgentLabToken.TokenType.Assign);
            fields.Add((name, Expression()));
            if (_currentToken.Type != AgentLabToken.TokenType.Comma)
            {
                break;
            }

            EatToken(AgentLabToken.TokenType.Comma);
        }

        EatToken(AgentLabToken.TokenType.CloseBracket);
        return Close(new FieldGroupNode(token, fields), start);
    }

    private UseObjectSlotAttributeNode UseObjectSlot()
    {
        EatToken(AgentLabToken.TokenType.UseObjectSlot);
        EatToken(AgentLabToken.TokenType.LeftParen);
        var start = Begin();
        var slot = _currentToken;
        EatToken(AgentLabToken.TokenType.Identifier);
        var node = Close(new ObjectSlotNameNode(slot), start);
        EatToken(AgentLabToken.TokenType.RightParen);
        return new UseObjectSlotAttributeNode(node);
    }

    private GlobalIndexAttributeNode GlobalIndexAttribute()
    {
        EatToken(AgentLabToken.TokenType.GlobalIndex);
        EatToken(AgentLabToken.TokenType.LeftParen);
        var node = Number();
        EatToken(AgentLabToken.TokenType.RightParen);
        return new GlobalIndexAttributeNode(node);
    }

    private InstanceTypeAttributeNode InstanceTypeAttribute()
    {
        EatToken(AgentLabToken.TokenType.InstanceType);
        EatToken(AgentLabToken.TokenType.LeftParen);
        var node = Const();
        EatToken(AgentLabToken.TokenType.RightParen);
        return new InstanceTypeAttributeNode(node);
    }

    private IAttributeNode BehaviourLibraryAttribute()
    {
        IAttributeNode attribute;
        switch (_currentToken.Type)
        {
            case AgentLabToken.TokenType.GlobalIndex:
                attribute = GlobalIndexAttribute();
                break;
            case AgentLabToken.TokenType.InstanceType:
                attribute = InstanceTypeAttribute();
                break;
            default:
                // TODO: Raise a parser error instead of throwing an exception
                throw Error($"Unexpected attribute type {_currentToken.Type}");
        }

        return attribute;
    }

    // A library covers its attributes
    private BehaviourLibraryNode BehaviourLibrary(AttributeListNode attributes, NodeStart start)
    {
        EatToken(AgentLabToken.TokenType.Library);
        var token = _currentToken;
        EatToken(AgentLabToken.TokenType.Identifier);
        EatToken(AgentLabToken.TokenType.OpenBracket);
        var behaviours = LinearBehaviourList();
        var action = Action();
        EatToken(AgentLabToken.TokenType.CloseBracket);
        
        var globalIndexAttribute = attributes.Children.FirstOrDefault(attrib => attrib is GlobalIndexAttributeNode);
        var instanceTypeAttribute = attributes.Children.FirstOrDefault(attrib => attrib is InstanceTypeAttributeNode);
        return Close(new BehaviourLibraryNode(token, behaviours, action, globalIndexAttribute as IAttributeNode, instanceTypeAttribute as IAttributeNode) { Attributes = attributes }, start);
    }

    private LinearBehaviourListNode LinearBehaviourList()
    {
        var node = new LinearBehaviourListNode();

        while (_currentToken.Type == AgentLabToken.TokenType.Behaviour)
        {
            node.Children.Add(LinearBehaviour());
        }

        return CloseList(node);
    }

    private LinearBehaviourNode LinearBehaviour()
    {
        var start = Begin();
        EatToken(AgentLabToken.TokenType.Behaviour);
        var token = _currentToken;
        EatToken(AgentLabToken.TokenType.Identifier);
        EatToken(AgentLabToken.TokenType.OpenBracket);
        ActionListNode actionList = null;
        if (_currentToken.Type == AgentLabToken.TokenType.Identifier)
        {
            actionList = ActionList();
        }
        EatToken(AgentLabToken.TokenType.CloseBracket);
        
        return Close(new LinearBehaviourNode(token, actionList), start);
    }

    private IAttributeNode StateAttribute()
    {
        IAttributeNode attribute;
        switch (_currentToken.Type)
        {
            case AgentLabToken.TokenType.Interrupting:
                EatToken(AgentLabToken.TokenType.Interrupting);
                attribute = new InterruptingAttributeNode();
                break;
            case AgentLabToken.TokenType.UseObjectSlot:
                attribute = UseObjectSlot();
                break;
            case AgentLabToken.TokenType.ControlPacket:
                attribute = ControlPacketAttribute();
                break;
            default:
                // TODO: Raise parse error without throwing an exception
                throw Error($"Unexpected token type {_currentToken.Type}");
        }
        
        return attribute;
    }

    private ControlPacketAttributeNode ControlPacketAttribute()
    {
        EatToken(AgentLabToken.TokenType.ControlPacket);
        EatToken(AgentLabToken.TokenType.LeftParen);
        var node = new ControlPacketAttributeNode(_currentToken);
        EatToken(AgentLabToken.TokenType.Identifier);
        EatToken(AgentLabToken.TokenType.RightParen);
        return node;
    }

    private StartFromAttributeNode StartFromAttribute()
    {
        EatToken(AgentLabToken.TokenType.StartFrom);
        EatToken(AgentLabToken.TokenType.LeftParen);
        var state = _currentToken;
        EatToken(AgentLabToken.TokenType.Identifier);
        EatToken(AgentLabToken.TokenType.RightParen);

        return new StartFromAttributeNode(state);
    }

    private PriorityAttributeNode PriorityAttribute()
    {
        EatToken(AgentLabToken.TokenType.Priority);
        EatToken(AgentLabToken.TokenType.LeftParen);
        var resultNode = Number();
        EatToken(AgentLabToken.TokenType.RightParen);
        
        return new PriorityAttributeNode(resultNode);
    }

    private GraphPriorityAttributeNode GraphPriorityAttribute()
    {
        EatToken(AgentLabToken.TokenType.GraphPriority);
        EatToken(AgentLabToken.TokenType.LeftParen);
        var resultNode = Number();
        EatToken(AgentLabToken.TokenType.RightParen);

        return new GraphPriorityAttributeNode(resultNode);
    }

    private ConstDeclarationListNode ConstList(ref ConstDeclarationListNode consts)
    {
        while (_currentToken.Type == AgentLabToken.TokenType.Const)
        {
            var start = Begin();
            EatToken(AgentLabToken.TokenType.Const);
            var declaration = new ConstDeclarationNode(Assign());
            EatToken(AgentLabToken.TokenType.Semicolon);
            consts.Children.Add(Close(declaration, start));
        }

        return consts;
    }

    private BehaviourBodyNode BehaviourBody()
    {
        var start = Begin();
        var consts = new ConstDeclarationListNode();
        StarterNode starter = null;
        var states = new StateListNode();
        var controlPackets = new ControlPacketListNode();

        while (_currentToken.Type != AgentLabToken.TokenType.CloseBracket)
        {
            switch (_currentToken.Type)
            {
                case AgentLabToken.TokenType.Const:
                    consts = ConstList(ref consts);
                    break;
                case AgentLabToken.TokenType.Starter:
                    if (starter != null)
                    {
                        // TODO: Raise parser error instead of throwing an exception
                        throw Error("Only one Starter definition can exist for a given behaviour");
                    }
                    starter = Starter();
                    break;
                case AgentLabToken.TokenType.State or AgentLabToken.TokenType.AttributeOpen:
                    states = StateList(ref states);
                    break;
                case AgentLabToken.TokenType.Packet:
                    controlPackets = ControlPacketList(ref controlPackets);
                    break;
                default:
                    throw Error($"Unexpected token type {_currentToken.Type}");
            }
        }

        // Consts, states and packets can come in any order: each list covers its elements, wherever they are
        CloseList(consts);
        CloseList(states);
        CloseList(controlPackets);
        return Close(new BehaviourBodyNode(consts, states, controlPackets, starter), start);
    }

    // A behaviour covers its attributes
    private BehaviourNode Behaviour(AttributeListNode attributes, NodeStart start)
    {
        EatToken(AgentLabToken.TokenType.Behaviour);
        var behaviourNameToken = _currentToken;
        EatToken(AgentLabToken.TokenType.Identifier);
        var openBrace = _currentToken;
        EatToken(AgentLabToken.TokenType.OpenBracket);
        var behaviourBody = BehaviourBody();
        var closeBrace = _currentToken;
        EatToken(AgentLabToken.TokenType.CloseBracket);

        var priorityAttribute = attributes.Children.FirstOrDefault(attrib => attrib is PriorityAttributeNode, null);
        var graphPriorityAttribute = attributes.Children.FirstOrDefault(attrib => attrib is GraphPriorityAttributeNode, null);
        var startFrom = attributes.Children.FirstOrDefault(attrib => attrib is StartFromAttributeNode, null);
        return Close(new BehaviourNode(behaviourNameToken, behaviourBody, priorityAttribute as PriorityAttributeNode, startFrom as StartFromAttributeNode, graphPriorityAttribute as GraphPriorityAttributeNode)
        {
            Attributes = attributes, OpenBrace = openBrace, CloseBrace = closeBrace
        }, start);
    }
    
    private void EatToken(AgentLabToken.TokenType tokenType)
    {
        if (_currentToken.Type != tokenType)
        {
            throw Error($"Unexpected token {_currentToken.Type} ({_currentToken}), expected {tokenType}");
        }
        
        Advance();
    }

    private void Advance()
    {
        _lastToken = _currentToken;
        _eaten++;
        _currentToken = _lexer.GetNextToken();
    }

    // Where a node starts: the token current then, and how many were eaten before it
    private readonly struct NodeStart
    {
        public NodeStart(AgentLabToken token, int eaten)
        {
            Token = token;
            Eaten = eaten;
        }

        public AgentLabToken Token { get; }
        public int Eaten { get; }
    }

    private NodeStart Begin()
    {
        return new NodeStart(_currentToken, _eaten);
    }

    // The node covers the tokens eaten since its start, a node of none is an empty span where it would have been
    private T Close<T>(T node, NodeStart start) where T : AgentLabTreeNode
    {
        if (_eaten == start.Eaten)
        {
            node.Place(start.Token.Start);
        }
        else
        {
            node.Cover(start.Token, _lastToken);
        }

        return node;
    }

    // A list covers its elements, an empty one is where its first element would be
    private T CloseList<T>(T list) where T : AgentLabTreeNode, IAgentLabListNode
    {
        AgentLabTreeNode first = null;
        AgentLabTreeNode last = null;
        foreach (var child in list.Children)
        {
            if (child is AgentLabTreeNode { CoversTokens: true } element)
            {
                first ??= element;
                last = element;
            }
        }

        if (first == null)
        {
            list.Place(_currentToken.Start);
        }
        else
        {
            list.Cover(first.FirstToken, last.LastToken);
        }

        return list;
    }

    private TextSpan SpanFrom(NodeStart start)
    {
        return TextSpan.FromBounds(start.Token.Start, _lastToken.End);
    }

    private AgentLabSyntaxException Error(string message)
    {
        // No rule takes a number the lexer couldn't read, so wherever the parser stops at one it's the number that's wrong
        if (_currentToken.IsInvalidNumber)
        {
            message = $"Invalid number {_currentToken}";
        }

        return new AgentLabSyntaxException(message, _currentToken);
    }

    /// <summary>
    /// Disposes the lexer
    /// </summary>
    public void Dispose()
    {
        _lexer?.Dispose();
    }
}