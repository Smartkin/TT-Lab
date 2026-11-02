using System;
using System.Diagnostics;
using System.Globalization;

namespace Twinsanity.AgentLab;

[DebuggerDisplay("{DebuggerDisplay,nq}")]
public struct AgentLabToken
{
    private readonly object _value;
    
    public enum TokenType
    {
        Eof,
        LeftParen, // '('
        RightParen, // ')'
        OpenBracket, // '{'
        CloseBracket, // '}'
        AttributeOpen, // '['
        AttributeClose, // ']'
        Semicolon, // ';'
        Colon, // ':'
        Comma, // ','
        Not, // '!'
        Equality, // "=="
        GreaterEqual, // ">=", refused: the game only compares greater than
        LessEqual, // "<=", refused
        Greater, // ">"
        Less, // "<"
        Interval, // "interval", refused: the old name of window
        Unknown, // "unknown", refused: the old name of restart and of state bits the game never reads
        Assign, // '='
        Identifier, // (any identifier including reserved keywords)
        Priority, // "Priority"
        GraphPriority, // "GraphPriority"
        StartFrom, // "StartFrom"
        NonBlocking, // "NonBlocking", refused: the old name of Interrupting
        Interrupting, // "Interrupting"
        SkipFirstBody, // "SkipFirstBody", refused: a state's first body run on completion is written as completion { }
        UseObjectSlot, // "UseObjectSlot"
        ControlPacket, // "ControlPacket"
        GlobalIndex, // "GlobalIndex"
        InstanceType, // "InstanceType"
        Const, // "const"
        Data, // "data"
        Settings, // "settings"
        Assigner, // "assigner"
        Starter, // "starter"
        If, // "if"
        Comment, // "//"
        Execute, // "execute"
        Behaviour, // "behaviour"
        Library, // "library"
        State, // "state"
        True, // "true"
        False, // "false"
        Boolean, // true or false
        String, // any string in single or double quotes
        Integer, // any integer number
        FloatingPoint, // any floating point number
        FloatType, // "float"
        EnumType, // "enum"
        StringType, // "string"
        IntegerType, // "int"
        BooleanType, // "bool"
        TaggedFloatType, // "tfloat", a float literal or an instance property index
        TaggedIntType, // "tint", an int literal or an instance property index
        TaggedAngleType, // "tangle", an angle in degrees or an instance property index
        SignedIntegerType, // "sint", a signed field of a packed parameter
        PackedType, // a parameter of named fields packed into one dword, written as {name = value, ...}
        ArrayType, // arrays
        Action, // "action"
        Condition, // "condition"
        Packet, // "packet"
        BehaviourLibrary, // "behaviour_library"
        Undefined, // "undefined", a number the lexer can't read (too big, malformed) and a character no token is made of (@, #, . outside a number): no rule takes them, a parse stops at them
        AddOperator, // "+"
        SubtractOperator, // "-"
        MultiplyOperator, // "*"
        DivideOperator, // "/"
        Tilde, // '~', in definitions: what the game never reads (scripts don't have it) or a command or condition it has no class for
    }

    public AgentLabToken(TokenType tokenType, object value)
    {
        // A word takes the type it names (that makes the keywords), but no word ends the script: the parser would leave out what
        // comes after it
        if (value != null && tokenType == TokenType.Identifier && Enum.TryParse(value.ToString(), true, out TokenType actualTokenType)
            && actualTokenType != TokenType.Eof)
        {
            tokenType = actualTokenType;
        }
        
        Type = tokenType;
        _value = value;
    }

    private AgentLabToken(string name)
    {
        Type = TokenType.Identifier;
        _value = name;
    }

    /// <summary>
    /// An identifier whatever it spells: names of parameters and fields can be words that are keywords elsewhere
    /// </summary>
    internal static AgentLabToken Name(string name) => new(name);

    /// <summary>
    /// Whether the token is a word, an identifier or a keyword spelled like one (but the types), which can be a parameter's or field's name
    /// </summary>
    internal bool IsWord => Type == TokenType.Identifier || (Type is not (TokenType.BooleanType or TokenType.IntegerType or TokenType.SignedIntegerType
        or TokenType.FloatType or TokenType.TaggedFloatType or TokenType.TaggedIntType or TokenType.TaggedAngleType) && _value is string word && AgentLabLexer.IsIdentifier(word));
    
    public TokenType Type { get; }

    /// <summary>
    /// Line in the script where the token starts, starting from 1. 0 if the token doesn't come from a script
    /// </summary>
    public int Line { get; private set; }

    /// <summary>
    /// Column in the script where the token starts, starting from 1. 0 if the token doesn't come from a script
    /// </summary>
    public int Column { get; private set; }

    /// <summary>
    /// Where the token starts in the script, counted in characters from 0. 0 if the token doesn't come from a script
    /// </summary>
    public int Start { get; private set; }

    /// <summary>
    /// How many characters of the script the token takes: a string's quotes included, 0 for the end of the script
    /// </summary>
    public int Length { get; private set; }

    /// <summary>
    /// Where the text after the token starts in the script
    /// </summary>
    public int End => Start + Length;

    /// <summary>
    /// The integer was written in hex, which stands for the argument's bits whatever the parameter's type
    /// </summary>
    public bool IsHexLiteral { get; private set; }

    /// <summary>
    /// A number the lexer couldn't read (too big, malformed), an <see cref="TokenType.Undefined"/> token holding its text
    /// </summary>
    internal bool IsInvalidNumber { get; private set; }

    internal AgentLabToken AsHexLiteral()
    {
        var token = this;
        token.IsHexLiteral = true;
        return token;
    }

    internal AgentLabToken AsInvalidNumber()
    {
        var token = this;
        token.IsInvalidNumber = true;
        return token;
    }

    internal AgentLabToken WithPosition(int line, int column)
    {
        var token = this;
        token.Line = line;
        token.Column = column;
        return token;
    }

    internal AgentLabToken WithSpan(int start, int length)
    {
        var token = this;
        token.Start = start;
        token.Length = length;
        return token;
    }

    internal object Value => _value;

    public T GetValue<T>()
    {
        return (T)_value;
    }

    public override String ToString()
    {
        return Type == TokenType.FloatingPoint ? GetValue<float>().ToString(CultureInfo.InvariantCulture) : _value?.ToString();
    }
    
    public string ToDebugString() => DebuggerDisplay;
    
    private string DebuggerDisplay => $"Token {Type.ToString()} {this}";
}