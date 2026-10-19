using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Twinsanity.AgentLab.AbstractSyntaxTree;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.AgentLab.SymbolTable;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace Twinsanity.AgentLab;

/// <summary>
/// What a completion suggestion refers to
/// </summary>
public enum AgentLabCompletionKind
{
    /// <summary>
    /// Language keyword
    /// </summary>
    Keyword,
    /// <summary>
    /// Action from the action definitions
    /// </summary>
    Action,
    /// <summary>
    /// Field of a packed argument
    /// </summary>
    Field,
    /// <summary>
    /// Literal helper of a tagged argument: Prop(n), Raw(bits), Float(x), Int(n) or Angle(degrees)
    /// </summary>
    Literal,
    /// <summary>
    /// Condition from the condition definitions
    /// </summary>
    Condition,
    /// <summary>
    /// State of the behaviour being edited
    /// </summary>
    State,
    /// <summary>
    /// Control packet of the behaviour being edited
    /// </summary>
    ControlPacket,
    /// <summary>
    /// Attribute name
    /// </summary>
    Attribute,
    /// <summary>
    /// Constant, either built in or declared in the behaviour
    /// </summary>
    Constant,
    /// <summary>
    /// Value of an enumeration
    /// </summary>
    EnumValue,
    /// <summary>
    /// Behaviour graph a state runs as its child
    /// </summary>
    Behaviour,
    /// <summary>
    /// Game object a command or condition reads the ID of
    /// </summary>
    Object,
    /// <summary>
    /// Collision surface of the default chunk a command reads the ID of
    /// </summary>
    CollisionSurface,
    /// <summary>
    /// Particle system of the default chunk a command reads the index of
    /// </summary>
    ParticleSystem
}

/// <summary>
/// Single completion suggestion
/// </summary>
public class AgentLabCompletionItem
{
    /// <summary>
    /// Creates a suggestion that inserts its text
    /// </summary>
    public AgentLabCompletionItem(string text, AgentLabCompletionKind kind, string description) : this(text, kind, description, null)
    {
    }

    /// <summary>
    /// Creates a suggestion that inserts other text than it shows: a reference a script can't write bare (a name that isn't an
    /// identifier, a URI), quoted
    /// </summary>
    /// <param name="text">What the suggestion shows</param>
    /// <param name="kind">What it refers to</param>
    /// <param name="description">Signature or explanation shown next to it</param>
    /// <param name="insertText">What choosing it writes, null for its text</param>
    public AgentLabCompletionItem(string text, AgentLabCompletionKind kind, string description, string insertText)
    {
        Text = text;
        Kind = kind;
        Description = description;
        InsertText = insertText ?? text;
    }

    /// <summary>
    /// Text the suggestion shows, which the typed word is matched with
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// What the suggestion refers to
    /// </summary>
    public AgentLabCompletionKind Kind { get; }

    /// <summary>
    /// Signature or explanation shown next to the suggestion
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Text that gets inserted: the text, or for a reference a script can't write bare its string
    /// (<see cref="AgentLabFormat.Reference"/>: a name in quotes, a URI)
    /// </summary>
    public string InsertText { get; }
}

/// <summary>
/// Suggestions for a place in a script
/// </summary>
public class AgentLabCompletionResult
{
    /// <summary>
    /// Creates the result
    /// </summary>
    public AgentLabCompletionResult(int startOffset, IReadOnlyList<AgentLabCompletionItem> items)
    {
        StartOffset = startOffset;
        Items = items;
    }

    /// <summary>
    /// Start of the word being completed, a suggestion replaces the text from here up to the caret
    /// </summary>
    public int StartOffset { get; }

    /// <summary>
    /// Suggestions valid at the caret
    /// </summary>
    public IReadOnlyList<AgentLabCompletionItem> Items { get; }
}

/// <summary>
/// What the word under the pointer is, for a hover hint
/// </summary>
public class AgentLabHover
{
    private readonly bool _isBehaviourReference;

    /// <summary>
    /// Creates the hint
    /// </summary>
    /// <param name="title">The word and what kind of thing it is</param>
    /// <param name="description">What it does or holds</param>
    /// <param name="isBehaviourReference">Whether the word is the behaviour a state runs, for hints made without the
    /// <see cref="Reference"/></param>
    public AgentLabHover(string title, string description, bool isBehaviourReference = false)
    {
        Title = title;
        Description = description;
        _isBehaviourReference = isBehaviourReference;
    }

    /// <summary>
    /// Creates the hint of a reference
    /// </summary>
    /// <param name="title">The reference and what kind of thing it names</param>
    /// <param name="description">What its place refers to</param>
    /// <param name="reference">The reference the word is</param>
    public AgentLabHover(string title, string description, AgentLabReference reference) : this(title, description)
    {
        Reference = reference;
    }

    /// <summary>
    /// The reference the word is (a state's child behaviour, an object, a collision surface or a particle system), which the editor can
    /// look up, describe and open; null for anything else
    /// </summary>
    public AgentLabReference Reference { get; }

    /// <summary>
    /// Whether the word is the behaviour a state runs as its child, a <see cref="Reference"/> of
    /// <see cref="AgentLabReferenceKind.Behaviour"/>
    /// </summary>
    public bool IsBehaviourReference => _isBehaviourReference || Reference?.Kind == AgentLabReferenceKind.Behaviour;

    /// <summary>
    /// The word and what kind of thing it is, like an action's signature
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// What it does or holds
    /// </summary>
    public string Description { get; }
}

/// <summary>
/// Parameters of the action or condition call the caret is in
/// </summary>
public class AgentLabSignature
{
    /// <summary>
    /// Creates the signature
    /// </summary>
    public AgentLabSignature(string name, AgentLabCompletionKind kind, IReadOnlyList<string> parameters, int currentParameter, string currentField = null,
        string currentFieldText = null, AgentLabReferenceSpec currentReference = null)
    {
        Name = name;
        Kind = kind;
        Parameters = parameters;
        CurrentParameter = currentParameter;
        CurrentField = currentField;
        CurrentFieldText = currentFieldText;
        CurrentReference = currentReference;
    }

    /// <summary>
    /// Name of the called action or condition
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Whether it's an action or a condition
    /// </summary>
    public AgentLabCompletionKind Kind { get; }

    /// <summary>
    /// Every parameter as its type and name, what it refers to after an int's type (<c>int&lt;object&gt; objectId</c>); a packed one as
    /// its fields, the ones that refer to something with their type too (<c>object {int&lt;object&gt; id, designator, nearDistance}</c>)
    /// </summary>
    public IReadOnlyList<string> Parameters { get; }

    /// <summary>
    /// Index of the parameter the caret is at
    /// </summary>
    public int CurrentParameter { get; }

    /// <summary>
    /// The field of the current packed parameter whose value the caret is in (after its <c>name =</c>), null anywhere else
    /// </summary>
    public string CurrentField { get; }

    /// <summary>
    /// <see cref="CurrentField"/> as its type and name (<c>int&lt;object&gt; id</c>, <c>bool byIndex</c>), null without one
    /// </summary>
    public string CurrentFieldText { get; }

    /// <summary>
    /// What the current parameter, or the current field of a packed one, refers to (an object, a collision surface, a particle system),
    /// null when it refers to nothing
    /// </summary>
    public AgentLabReferenceSpec CurrentReference { get; }
}

/// <summary>
/// A reference written in a script where something is referred to: the behaviour a state runs as its child, or an object, a collision
/// surface or a particle system a command's argument, a packed argument's field or a condition's parameter refers to; written as a name,
/// a string in either quotes (a URI when it starts with res://), an integer, none or any
/// </summary>
public class AgentLabReference
{
    internal AgentLabReference(AgentLabReferenceSlot slot, AgentLabReferenceForm form, string reference, int start, int end, TextSpan span, long? value,
        string owner, string parameter, string field)
    {
        Slot = slot;
        Form = form;
        Reference = reference;
        Start = start;
        End = end;
        Span = span;
        Value = value;
        Owner = owner;
        Parameter = parameter;
        Field = field;
    }

    /// <summary>
    /// The name, the string's content, the number the way the compiler reads it (its sign, hex as 0x and capitals), or none or any
    /// </summary>
    public string Reference { get; }

    /// <summary>
    /// Offset of the reference's first character: a name's, the first after a string's quote, a number's sign
    /// </summary>
    public int Start { get; }

    /// <summary>
    /// Offset after the reference's last character, the closing quote of a string
    /// </summary>
    public int End { get; }

    /// <summary>
    /// The reference as it's written: a string's quotes, a number's sign and the parentheses it's written in included, where the
    /// compiler's errors about it are
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// Whether it names what it refers to by its name: written bare, or a string that isn't a URI
    /// </summary>
    public bool IsName => Form == AgentLabReferenceForm.Name || (Form == AgentLabReferenceForm.String && !IsUri);

    /// <summary>
    /// Whether it's a string naming an asset by its URI
    /// </summary>
    public bool IsUri => Form == AgentLabReferenceForm.String && Reference.StartsWith(AgentLabReferenceSite.UriPrefix, StringComparison.Ordinal);

    /// <summary>
    /// What it refers to
    /// </summary>
    public AgentLabReferenceKind Kind => Spec.Kind;

    /// <summary>
    /// How it's written
    /// </summary>
    public AgentLabReferenceForm Form { get; }

    /// <summary>
    /// What its place refers to: the kind, the values the game gives a meaning of there and the list it's a slot of
    /// </summary>
    public AgentLabReferenceSpec Spec => Slot.Spec;

    /// <summary>
    /// The value of a number, of none and of any (the place's, null where the place has none), null for a name or a string
    /// </summary>
    public long? Value { get; }

    /// <summary>
    /// The command or condition it's an argument of, or the state whose child behaviour it is
    /// </summary>
    public string Owner { get; }

    /// <summary>
    /// The parameter it's given for, null for a child behaviour
    /// </summary>
    public string Parameter { get; }

    /// <summary>
    /// The packed field it's given for, null for a whole parameter, a condition's parameter or a child behaviour
    /// </summary>
    public string Field { get; }

    /// <summary>
    /// The place it's written in, the way the compiler's errors say it: <c>field object of flags of SendUserMessage</c>,
    /// <c>the child behaviour of state S</c>
    /// </summary>
    public string Place => Slot.Place;

    internal AgentLabReferenceSlot Slot { get; }

    /// <summary>
    /// The reference and where it's written, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Form} {Reference} {Span} in {Place}";
    }
}

/// <summary>
/// A state or control packet declared in a behaviour script, where its name is
/// </summary>
public class AgentLabDeclaration
{
    /// <summary>
    /// Creates the declaration
    /// </summary>
    public AgentLabDeclaration(string keyword, string name, int start)
    {
        Keyword = keyword;
        Name = name;
        Start = start;
    }

    /// <summary>
    /// What declares it, <c>state</c> or <c>packet</c>
    /// </summary>
    public string Keyword { get; }

    /// <summary>
    /// The declared name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Offset of the name's first character
    /// </summary>
    public int Start { get; }

    /// <summary>
    /// Offset after the name's last character
    /// </summary>
    public int End => Start + Name.Length;
}

/// <summary>
/// Suggests what can be written at a place in a behaviour script. Scripts being edited are rarely valid so they aren't parsed,
/// the text before the caret is scanned to find out which block and statement the caret is in instead
/// </summary>
public static class AgentLabCompletion
{
    private static readonly ConcurrentDictionary<string, Definitions> DefinitionsCache = new();

    private static readonly string[] BehaviourAttributes = { "StartFrom", "Priority", "GraphPriority" };
    private static readonly string[] LibraryAttributes = { "GlobalIndex", "InstanceType" };
    private static readonly string[] StateAttributes = { "Interrupting", "SkipFirstBody", "UseObjectSlot", "ControlPacket" };
    private static readonly HashSet<string> StarterNames = new() { "AssignType", "AssignLocality", "AssignStatus", "AssignPreference", "RefListIndex" };
    private static readonly HashSet<string> AttributeEnums = new() { "ObjectBehaviourSlot", "InstanceType" };

    // What ends a value where something is referred to: a state's child and a condition's parameter their parentheses, an argument the next
    // one or the call's end, a field the next field or the braces' end
    private static readonly string[] CallEnds = { ")" };
    private static readonly string[] ArgumentEnds = { ",", ")" };
    private static readonly string[] FieldEnds = { ",", "}" };

    private enum BlockKind
    {
        TopLevel,
        Behaviour,
        Library,
        LinearBehaviour,
        State,
        StateBody,
        Packet,
        Settings,
        Data,
        Starter,
        Assigner,
        Unknown
    }

    private enum TokenKind
    {
        Identifier,
        Number,
        Symbol,
        String
    }

    private readonly struct Token
    {
        public Token(TokenKind kind, string text, int start)
        {
            Kind = kind;
            Text = text;
            Start = start;
        }

        public TokenKind Kind { get; }
        // A string's as it's written, its quotes included
        public string Text { get; }
        public int Start { get; }
        public int End => Start + Text.Length;
        // A string closed on its line ends with the quote it starts with
        public bool IsClosedString => Kind == TokenKind.String && Text.Length >= 2 && Text[^1] == Text[0];
    }

    private sealed class Block
    {
        public Block(BlockKind kind)
        {
            Kind = kind;
        }

        public BlockKind Kind { get; }
        public HashSet<string> Statements { get; } = new();
    }

    private sealed class Context
    {
        public BlockKind Block { get; init; }
        public HashSet<string> BlockStatements { get; init; }
        public List<Token> Statement { get; init; }
    }

    private sealed class Callable
    {
        public string Name { get; init; }
        public AgentLabCompletionKind Kind { get; init; }
        public List<string> Parameters { get; init; }
        /// <summary>
        /// The field names of each packed parameter (the fields the game reads), null for plain ones
        /// </summary>
        public List<List<string>> Fields { get; init; } = new();
        /// <summary>
        /// Each packed parameter's fields as their declaration (int name : 4), null for plain ones
        /// </summary>
        public List<Dictionary<string, string>> FieldDescriptions { get; init; } = new();
        /// <summary>
        /// The parameters scripts give as the definitions have them: what each of them and their fields refer to
        /// </summary>
        public List<AgentLabParamSymbol> ParameterSymbols { get; init; } = new();
        public string Description { get; init; }
        public bool IsDeleted { get; init; }
        /// <summary>
        /// The command's or condition's own name when this is one of its old names
        /// </summary>
        public string NewName { get; init; }

        // Its own name of something the game has, which the compiler binds the references of
        public bool IsCurrent => NewName == null && !IsDeleted;

        // What the hover hint says about it after the signature
        public string Notes(string kindNote)
        {
            var notes = new List<string>();
            var kind = Kind == AgentLabCompletionKind.Action ? "command" : "condition";
            if (NewName != null)
            {
                notes.Add($"The old name of {NewName}, scripts write that now");
            }

            if (IsDeleted)
            {
                notes.Add($"The game has no such {kind}");
            }

            if (!string.IsNullOrEmpty(Description))
            {
                notes.Add(Description);
            }

            notes.Add(kindNote);
            return string.Join("\n", notes);
        }

        public string Signature => $"{(Kind == AgentLabCompletionKind.Action ? "action" : "condition")} {Name}({string.Join(", ", Parameters)})";
    }

    private sealed class Definitions
    {
        public Dictionary<string, Callable> Actions { get; } = new();
        public Dictionary<string, Callable> Conditions { get; } = new();
        public Dictionary<string, List<string>> Enums { get; } = new();
        public Dictionary<string, string> Constants { get; } = new();
        // The suggestion lists don't change, so every completion hands out the same items (the editor caches its rows by them)
        public List<AgentLabCompletionItem> ActionItems { get; set; } = new();
        public List<AgentLabCompletionItem> ConditionItems { get; set; } = new();
        // none and any of every place that has them, by the place
        public ConcurrentDictionary<string, IReadOnlyList<AgentLabCompletionItem>> SpecialItems { get; } = new();
    }

    // A ( or { a statement leaves open: where it is, the last comma it has (itself without one) and how many it has
    private sealed class Group
    {
        public Group(int open, bool isParenthesis)
        {
            Open = open;
            IsParenthesis = isParenthesis;
            LastSeparator = open;
        }

        public int Open { get; }
        public bool IsParenthesis { get; }
        public int LastSeparator { get; set; }
        public int Commas { get; set; }
    }

    // Where a value refers to something: the compiler's words for the place, what it's an argument of and what ends a value there
    private sealed class ReferencePlace
    {
        public AgentLabReferenceSlot Slot { get; init; }
        public string Owner { get; init; }
        public string Parameter { get; init; }
        public string Field { get; init; }
        public bool IsChild { get; init; }
        public string[] Ends { get; init; }
        public AgentLabReferenceSpec Spec => Slot.Spec;
    }

    private static readonly Dictionary<string, string> KeywordDescriptions = new()
    {
        ["behaviour"] = "A behaviour graph made of states, or a behaviour of a library made of actions only",
        ["library"] = "Library of behaviours made of actions only",
        ["state"] = "State of the behaviour: its bodies' conditions are evaluated every update while the state runs",
        ["if"] = "Body that runs when its condition's result passes the threshold (> or <)",
        ["else"] = "Body that runs when no other body of the state passes",
        ["completion"] = "First body of a state, runs when the state's control packet or child behaviour finishes",
        ["execute"] = "Jumps to another state after the body's commands",
        ["window"] = "window = <seconds>; time window of the event conditions (touched, spun, got a message)",
        ["weight"] = "weight = <value>; how the body wins over other passing bodies, 1 / threshold by default",
        ["threshold"] = "threshold = <value>; of an else or completion body, 0.5 by default",
        ["restart"] = "restart = true; a jump to the body's own state enters it again, restarting its child behaviour and timer",
        ["starter"] = "How the behaviour starts on its own when the object gets an event, with the agents its commands address",
        ["assigner"] = "assigner = { AssignType = ...; } an agent the behaviour's commands address by its index",
        ["packet"] = "Control packet a state moves the object with",
        ["settings"] = "How the packet moves the agent",
        ["data"] = "Values the packet moves the agent with",
        ["const"] = "Constant of the behaviour",
        ["true"] = "bool",
        ["false"] = "bool",
        ["Prop"] = "Prop(n): a tagged argument taken from the instance's property n when the command runs",
        ["Raw"] = "Raw(bits): the argument's 32 bits as they are, for values no literal reproduces",
        ["Float"] = "Float(x): a tagged float literal",
        ["Int"] = "Int(n): a tagged int literal",
        ["Angle"] = "Angle(degrees): a tagged angle literal"
    };

    private static readonly Dictionary<string, string> AttributeDescriptions = new()
    {
        ["StartFrom"] = "[StartFrom(State)] the state the behaviour starts in, the first one without it",
        ["Priority"] = "[Priority(n)] the starter's priority: a behaviour started with a higher one takes over a running one",
        ["GraphPriority"] = "[GraphPriority(n)] the graph's own priority (0, 1 or 3)",
        ["Interrupting"] = "[Interrupting] the state's conditions keep being evaluated while its child behaviour runs, a passing body ends it",
        ["SkipFirstBody"] = "[SkipFirstBody] the first body is the completion body (the same as writing completion { })",
        ["UseObjectSlot"] = "[UseObjectSlot(Slot)] the child behaviour is the one the object has in that event slot",
        ["ControlPacket"] = "[ControlPacket(Name)] the state moves the object the way the packet says while it lasts",
        ["GlobalIndex"] = "[GlobalIndex(n)] index of the library in the game's global storage",
        ["InstanceType"] = "[InstanceType(Type)] the kind of instance the library's behaviours run on"
    };

    private static readonly AgentLabCompletionItem[] Literals =
    {
        new("Prop", AgentLabCompletionKind.Literal, KeywordDescriptions["Prop"]),
        new("Raw", AgentLabCompletionKind.Literal, KeywordDescriptions["Raw"]),
        new("Float", AgentLabCompletionKind.Literal, KeywordDescriptions["Float"]),
        new("Int", AgentLabCompletionKind.Literal, KeywordDescriptions["Int"]),
        new("Angle", AgentLabCompletionKind.Literal, KeywordDescriptions["Angle"])
    };

    /// <summary>
    /// Reads the definitions ahead of the first completion, which otherwise pays for parsing them
    /// </summary>
    public static void Warm(string actionDefinitionsFile)
    {
        GetDefinitions(actionDefinitionsFile);
    }

    /// <summary>
    /// The kind of suggestion a reference of the kind is, the one an editor's suggestions of what's referred to have
    /// </summary>
    public static AgentLabCompletionKind CompletionKindOf(AgentLabReferenceKind kind)
    {
        return kind switch
        {
            AgentLabReferenceKind.Object => AgentLabCompletionKind.Object,
            AgentLabReferenceKind.CollisionSurface => AgentLabCompletionKind.CollisionSurface,
            AgentLabReferenceKind.ParticleSystem => AgentLabCompletionKind.ParticleSystem,
            _ => AgentLabCompletionKind.Behaviour
        };
    }

    /// <summary>
    /// What the word at an offset is: a reference (<see cref="GetReference"/>, the hint's <see cref="AgentLabHover.Reference"/>), a
    /// keyword, an attribute, an action or condition with its parameters, a field of a packed argument, a literal helper, an enum value or
    /// setting, or something the script declares. Null over anything else
    /// </summary>
    public static AgentLabHover GetHover(string script, int offset, string actionDefinitionsFile)
    {
        offset = Math.Clamp(offset, 0, script.Length);
        if (GetReference(script, offset, actionDefinitionsFile) is { } reference)
        {
            return new AgentLabHover(TitleOf(reference), DescriptionOf(reference), reference);
        }

        var start = offset;
        while (start > 0 && IsIdentifierChar(script[start - 1]))
        {
            start--;
        }

        var end = offset;
        while (end < script.Length && IsIdentifierChar(script[end]))
        {
            end++;
        }

        if (start == end || char.IsAsciiDigit(script[start]))
        {
            return null;
        }

        var word = script.Substring(start, end - start);
        var tokens = Scan(script, start, out var insideCommentOrString);
        if (insideCommentOrString)
        {
            return null;
        }

        var definitions = GetDefinitions(actionDefinitionsFile);
        var statement = GetContext(tokens).Statement;
        var call = FindOpenCall(statement);
        if (call > 0 && statement[call - 1].Kind == TokenKind.Identifier && definitions.Actions.TryGetValue(statement[call - 1].Text, out var callable))
        {
            var parameter = CurrentParameter(statement, call, out var insideFields);
            if (insideFields && parameter < callable.FieldDescriptions.Count && callable.FieldDescriptions[parameter] is { } fields && fields.TryGetValue(word, out var field))
            {
                return new AgentLabHover($"{field}", $"Field of {callable.Parameters[parameter]}, parameter {parameter + 1} of {callable.Name}");
            }
        }

        if (definitions.Actions.TryGetValue(word, out var action))
        {
            return new AgentLabHover(action.Signature, action.Notes(action.Fields.Any(fields => fields != null) ? "Parameters in braces are fields packed into one value, written as {name = value, ...}" : "Action"));
        }

        if (definitions.Conditions.TryGetValue(word, out var condition))
        {
            return new AgentLabHover(condition.Signature, condition.Notes("Condition, compared with the body's threshold"));
        }

        if (statement.Count > 0 && statement[0].Text == "[" && AttributeDescriptions.TryGetValue(word, out var attribute))
        {
            return new AgentLabHover(word, attribute);
        }

        if (KeywordDescriptions.TryGetValue(word, out var keyword))
        {
            return new AgentLabHover(word, keyword);
        }

        if (ObjectSlotNames.Describe(word) is { } slot)
        {
            return new AgentLabHover(word, slot);
        }

        if (definitions.Enums.TryGetValue(word, out var values))
        {
            return new AgentLabHover($"{word} = {string.Join(" | ", values)}", StarterNames.Contains(word) ? "Assigner setting" : "Control packet setting");
        }

        var enumOwner = definitions.Enums.FirstOrDefault(e => e.Value.Contains(word)).Key;
        if (enumOwner != null)
        {
            return new AgentLabHover(word, $"Value of {enumOwner}");
        }

        if (definitions.Constants.TryGetValue(word, out var type))
        {
            return new AgentLabHover($"{type} {word}", StarterNames.Contains(word) ? "Assigner setting" : "Control packet value");
        }

        foreach (var (keywordName, kind) in new[] { ("state", "State"), ("packet", "Control packet"), ("const", "Constant") })
        {
            if (GetDeclared(script, keywordName).Contains(word))
            {
                return new AgentLabHover($"{keywordName} {word}", $"{kind} declared in this script");
            }
        }

        return null;
    }

    /// <summary>
    /// The reference at an offset of the script, where the offset is in it or right after it: the behaviour a state names in its
    /// parentheses (<c>state S(COM_X)</c>), or with definitions what a command's argument, a packed argument's field or a condition's
    /// parameter refers to (an object, a collision surface, a particle system); written as a name, a string in either quotes, an integer
    /// with its sign, none or any, in parentheses or not. Null anywhere else: in comments, in a string that isn't closed on its line, for
    /// what the compiler doesn't take for a reference (an expression, a float, a keyword) and in what it doesn't bind (a command or
    /// condition of an old name, one the game doesn't have). The text is scanned like completion scans it, so the script doesn't have to
    /// compile
    /// </summary>
    /// <param name="script">AgentLab code</param>
    /// <param name="offset">Offset in the script</param>
    /// <param name="actionDefinitionsFile">Name of the AgentLab file that contains action definitions, null for the states' child
    /// behaviours alone</param>
    /// <returns>The reference, null where there's none</returns>
    public static AgentLabReference GetReference(string script, int offset, string actionDefinitionsFile)
    {
        if (string.IsNullOrEmpty(script))
        {
            return null;
        }

        offset = Math.Clamp(offset, 0, script.Length);
        var tokens = Scan(script, script.Length, out _);
        var at = ReferenceTokenAt(tokens, offset);
        if (at < 0 || !TryReadReference(tokens[at], out var form, out var text, out var number))
        {
            return null;
        }

        var token = tokens[at];
        var definitions = actionDefinitionsFile == null ? null : GetDefinitions(actionDefinitionsFile);
        var statement = GetContext(tokens.GetRange(0, at)).Statement;
        var valueStart = ValueStart(statement, form == AgentLabReferenceForm.Number, out var groups, out var sign);
        var place = FindPlace(statement, valueStart, definitions);
        // A child is the token alone
        if (place == null || (place.IsChild && valueStart < statement.Count))
        {
            return null;
        }

        // After it the parentheses it's written in, then what ends a value there, or nothing yet
        var next = at + 1;
        var closed = 0;
        while (closed < groups && next < tokens.Count && tokens[next].Text == ")")
        {
            closed++;
            next++;
        }

        if (next < tokens.Count && (closed < groups || Array.IndexOf(place.Ends, tokens[next].Text) < 0))
        {
            return null;
        }

        var negative = sign >= 0;
        long? value = form switch
        {
            AgentLabReferenceForm.Number => negative ? -number : number,
            AgentLabReferenceForm.None => place.Spec.None,
            AgentLabReferenceForm.Any => place.Spec.Any,
            _ => null
        };
        var first = valueStart < statement.Count ? statement[valueStart].Start : token.Start;
        var last = closed > 0 ? tokens[next - 1].End : token.End;
        var start = negative ? statement[sign].Start : form == AgentLabReferenceForm.String ? token.Start + 1 : token.Start;
        var end = form == AgentLabReferenceForm.String ? token.End - 1 : token.End;
        return new AgentLabReference(place.Slot, form, negative ? "-" + text : text, start, end, TextSpan.FromBounds(first, last), value, place.Owner,
            place.Parameter, place.Field);
    }

    /// <summary>
    /// The behaviour reference of a state header the offset is in (<c>state Name(Behaviour)</c> or <c>state Name("res://...")</c>),
    /// null anywhere else: <see cref="GetReference"/> of a state's child written as a name or a string
    /// </summary>
    public static AgentLabReference GetBehaviourReference(string script, int offset)
    {
        return GetReference(script, offset, null) is { Kind: AgentLabReferenceKind.Behaviour, Form: AgentLabReferenceForm.Name or AgentLabReferenceForm.String } reference
            ? reference
            : null;
    }

    /// <summary>
    /// The declaration of the state or control packet the name at the offset refers to: the state an <c>execute</c> or a
    /// <c>[StartFrom]</c> names, the packet a <c>[ControlPacket]</c> names. Null anywhere else and for names the script doesn't declare
    /// </summary>
    public static AgentLabDeclaration GetDeclaration(string script, int offset)
    {
        offset = Math.Clamp(offset, 0, script.Length);
        var start = offset;
        while (start > 0 && IsIdentifierChar(script[start - 1]))
        {
            start--;
        }

        var end = offset;
        while (end < script.Length && IsIdentifierChar(script[end]))
        {
            end++;
        }

        if (start == end || char.IsAsciiDigit(script[start]))
        {
            return null;
        }

        var tokens = Scan(script, start, out var insideCommentOrString);
        if (insideCommentOrString)
        {
            return null;
        }

        var context = GetContext(tokens);
        var keyword = context.Statement switch
        {
            [{ Text: "execute" }] when context.Block == BlockKind.StateBody => "state",
            [{ Text: "[" }, { Text: "StartFrom" }, { Text: "(" }] => "state",
            [{ Text: "[" }, { Text: "ControlPacket" }, { Text: "(" }] => "packet",
            _ => null
        };
        if (keyword == null)
        {
            return null;
        }

        var name = script.Substring(start, end - start);
        var declared = Scan(script, script.Length, out _);
        for (var i = 0; i < declared.Count - 1; i++)
        {
            if (declared[i].Kind == TokenKind.Identifier && declared[i].Text == keyword && declared[i + 1].Kind == TokenKind.Identifier && declared[i + 1].Text == name)
            {
                return new AgentLabDeclaration(keyword, name, declared[i + 1].Start);
            }
        }

        return null;
    }

    /// <summary>
    /// Gets the suggestions for the caret's place in the script
    /// </summary>
    /// <param name="script">AgentLab code</param>
    /// <param name="offset">Caret's offset in the script</param>
    /// <param name="actionDefinitionsFile">Name of the AgentLab file that contains action definitions</param>
    /// <param name="commandsOnly">Whether the script can only be a list of commands, like an object's command pack</param>
    /// <param name="references">What can be written where something is referred to, which only the editor knows: asked with the kind of
    /// what the place refers to (a state's child behaviour, an object, a collision surface or a particle system a command's argument, a
    /// packed argument's field or a condition's parameter refers to) when the caret is where such a value starts. Null suggests none</param>
    /// <returns>Suggestions, empty inside of comments, strings and numbers. Where something is referred to the references and, where the
    /// place has them, none and any</returns>
    public static AgentLabCompletionResult GetCompletions(string script, int offset, string actionDefinitionsFile, bool commandsOnly,
        Func<AgentLabReferenceKind, IEnumerable<AgentLabCompletionItem>> references)
    {
        return Complete(script, offset, actionDefinitionsFile, commandsOnly, references);
    }

    /// <summary>
    /// Gets the suggestions for the caret's place in the script, the behaviours a state can run as its child given apart: the
    /// <see cref="GetCompletions(string, int, string, bool, Func{AgentLabReferenceKind, IEnumerable{AgentLabCompletionItem}})"/> of
    /// references that are behaviours alone
    /// </summary>
    /// <param name="script">AgentLab code</param>
    /// <param name="offset">Caret's offset in the script</param>
    /// <param name="actionDefinitionsFile">Name of the AgentLab file that contains action definitions</param>
    /// <param name="commandsOnly">Whether the script can only be a list of commands, like an object's command pack</param>
    /// <param name="behaviours">The behaviours a state can run as its child, asked for inside a state's parentheses only. Null suggests none</param>
    /// <returns>Suggestions, empty inside of comments, strings and numbers</returns>
    public static AgentLabCompletionResult GetCompletions(string script, int offset, string actionDefinitionsFile, bool commandsOnly = false, Func<IEnumerable<AgentLabCompletionItem>> behaviours = null)
    {
        return Complete(script, offset, actionDefinitionsFile, commandsOnly,
            behaviours == null ? null : kind => kind == AgentLabReferenceKind.Behaviour ? behaviours() : Enumerable.Empty<AgentLabCompletionItem>());
    }

    /// <summary>
    /// Gets the parameters of the action or condition call the caret is in
    /// </summary>
    /// <param name="script">AgentLab code</param>
    /// <param name="offset">Caret's offset in the script</param>
    /// <param name="actionDefinitionsFile">Name of the AgentLab file that contains action definitions</param>
    /// <returns>The signature, null when the caret isn't within a call's parentheses</returns>
    public static AgentLabSignature GetSignature(string script, int offset, string actionDefinitionsFile)
    {
        offset = Math.Clamp(offset, 0, script.Length);
        var tokens = Scan(script, offset, out var insideCommentOrString);
        if (insideCommentOrString)
        {
            return null;
        }

        var statement = GetContext(tokens).Statement;
        var call = FindOpenCall(statement);
        if (call < 1 || statement[call - 1].Kind != TokenKind.Identifier)
        {
            return null;
        }

        var definitions = GetDefinitions(actionDefinitionsFile);
        var name = statement[call - 1].Text;
        if (!definitions.Actions.TryGetValue(name, out var callable) && !definitions.Conditions.TryGetValue(name, out callable))
        {
            return null;
        }

        var parameter = CurrentParameter(statement, call, out var insideFields);
        var symbol = parameter < callable.ParameterSymbols.Count ? callable.ParameterSymbols[parameter] : null;
        var field = insideFields && symbol != null && CurrentField(statement) is { } fieldName ? symbol.FindField(fieldName) : null;
        var reference = field != null ? AgentLabParamSymbol.SpecOf(field) : insideFields ? null : symbol?.ReferenceSpec;
        return new AgentLabSignature(callable.Name, callable.Kind, callable.Parameters, parameter, field?.Name, field == null ? null : FieldText(field), reference);
    }

    private static AgentLabCompletionResult Complete(string script, int offset, string actionDefinitionsFile, bool commandsOnly,
        Func<AgentLabReferenceKind, IEnumerable<AgentLabCompletionItem>> references)
    {
        offset = Math.Clamp(offset, 0, script.Length);
        var wordStart = offset;
        while (wordStart > 0 && IsIdentifierChar(script[wordStart - 1]))
        {
            wordStart--;
        }

        var empty = new AgentLabCompletionResult(wordStart, Array.Empty<AgentLabCompletionItem>());
        if (wordStart < offset && char.IsAsciiDigit(script[wordStart]))
        {
            return empty;
        }

        var tokens = Scan(script, wordStart, out var insideCommentOrString);
        if (insideCommentOrString)
        {
            return empty;
        }

        var definitions = GetDefinitions(actionDefinitionsFile);
        var items = GetItems(GetContext(tokens), definitions, script, commandsOnly, references);
        return new AgentLabCompletionResult(wordStart, items);
    }

    // Which argument of the call opened at statement[call] the caret is in, and whether it's inside that argument's {...}
    private static int CurrentParameter(List<Token> statement, int call, out bool insideFields)
    {
        var parameter = 0;
        var depth = 0;
        var braces = 0;
        for (var i = call + 1; i < statement.Count; i++)
        {
            switch (statement[i].Text)
            {
                case "(":
                    depth++;
                    break;
                case ")":
                    depth--;
                    break;
                case "{":
                    braces++;
                    break;
                case "}":
                    braces--;
                    break;
                case "," when depth == 0 && braces == 0:
                    parameter++;
                    break;
            }
        }

        insideFields = braces > 0;
        return parameter;
    }

    // The field whose value the statement ends in: the name before = right after the innermost open braces' { or their last comma, null
    // outside braces and at a field's name
    private static string CurrentField(List<Token> statement)
    {
        var groups = OpenGroups(statement, statement.Count);
        if (groups.Count == 0 || groups[^1].IsParenthesis)
        {
            return null;
        }

        var name = groups[^1].LastSeparator + 1;
        return name + 1 < statement.Count && statement[name].Kind == TokenKind.Identifier && statement[name + 1].Text == "=" ? statement[name].Text : null;
    }

    private static List<AgentLabCompletionItem> GetItems(Context context, Definitions definitions, string script, bool commandsOnly,
        Func<AgentLabReferenceKind, IEnumerable<AgentLabCompletionItem>> references)
    {
        var items = new List<AgentLabCompletionItem>();
        var statement = context.Statement;

        // Where something is referred to (a state's child behaviour among them): what the editor has of the kind, and none and any where
        // the place has them. A child is written without parentheses of its own
        var valueStart = ValueStart(statement, false, out _, out _);
        if (FindPlace(statement, valueStart, definitions) is { } place && (!place.IsChild || valueStart == statement.Count))
        {
            if (references != null)
            {
                items.AddRange(references(place.Spec.Kind) ?? Enumerable.Empty<AgentLabCompletionItem>());
            }

            items.AddRange(SpecialItems(definitions, place));
            return items;
        }

        // Attributes are only written in front of behaviours, libraries and states, anywhere else a bracket indexes an array
        if (statement.Count > 0 && statement[0].Text == "[")
        {
            if (statement.Count == 1)
            {
                var attributes = context.Block switch
                {
                    BlockKind.TopLevel => BehaviourAttributes.Concat(LibraryAttributes),
                    BlockKind.Behaviour => StateAttributes,
                    _ => Enumerable.Empty<string>()
                };
                items.AddRange(attributes.Select(attribute => new AgentLabCompletionItem(attribute, AgentLabCompletionKind.Attribute, $"[{attribute}] attribute")));
            }
            else if (statement.Count == 3 && statement[2].Text == "(")
            {
                switch (statement[1].Text)
                {
                    case "StartFrom":
                        items.AddRange(GetStates(script));
                        break;
                    case "ControlPacket":
                        items.AddRange(GetPackets(script));
                        break;
                    case "UseObjectSlot":
                        items.AddRange(GetEnumValues(definitions, "ObjectBehaviourSlot"));
                        break;
                    case "InstanceType":
                        items.AddRange(GetEnumValues(definitions, "InstanceType"));
                        break;
                }
            }

            return items;
        }

        if (statement.Count > 0 && statement[^1].Text == "[")
        {
            return items;
        }

        var openCall = FindOpenCall(statement);
        if (openCall >= 0)
        {
            var parameter = CurrentParameter(statement, openCall, out var insideFields);
            if (insideFields && openCall > 0 && definitions.Actions.TryGetValue(statement[openCall - 1].Text, out var callable) && parameter < callable.Fields.Count && callable.Fields[parameter] != null)
            {
                // A field's value: true or false for a bool, the script's consts for a number (a reference's are offered above)
                if (CurrentField(statement) is { } fieldName)
                {
                    var field = callable.ParameterSymbols[parameter].FindField(fieldName);
                    items.AddRange(field is { IsBool: true } ? GetBooleans() : GetValues(script, false));
                    return items;
                }

                // the fields of the packed argument, the ones already given left out
                var given = new HashSet<string>(statement.Skip(openCall + 1).Where((token, index) => index + openCall + 2 < statement.Count && statement[index + openCall + 2].Text == "=").Select(token => token.Text));
                items.AddRange(callable.Fields[parameter].Where(field => !given.Contains(field)).Select(field => new AgentLabCompletionItem(field, AgentLabCompletionKind.Field, $"Field of {callable.Parameters[parameter]}")));
                return items;
            }

            items.AddRange(GetValues(script, true));
            items.AddRange(Literals);
            return items;
        }

        var first = statement.Count > 0 ? statement[0].Text : null;
        switch (context.Block)
        {
            case BlockKind.TopLevel when statement.Count == 0 && commandsOnly:
                items.AddRange(GetActions(definitions));
                break;
            case BlockKind.TopLevel when statement.Count == 0:
                items.Add(Keyword("behaviour", "Behaviour made of states"));
                items.Add(Keyword("library", "Library of behaviours made of actions only"));
                break;
            case BlockKind.Library when statement.Count == 0:
                items.Add(Keyword("behaviour", "Behaviour made of actions only"));
                items.AddRange(GetActions(definitions));
                break;
            case BlockKind.LinearBehaviour when statement.Count == 0:
                items.AddRange(GetActions(definitions));
                break;
            case BlockKind.Behaviour when statement.Count == 0:
                items.Add(Keyword("state", "State of the behaviour"));
                items.Add(Keyword("packet", "Control packet that states can use"));
                items.Add(Keyword("const", "Constant of the behaviour"));
                items.Add(Keyword("starter", "Rules the behaviour gets started with"));
                break;
            case BlockKind.Behaviour when first == "const" && IsAfterAssign(statement):
                items.AddRange(GetValues(script, true));
                break;
            case BlockKind.State when statement.Count == 0:
                items.Add(Keyword("if", "Body that runs when its condition passes"));
                items.Add(Keyword("else", "Body that runs when no other body passes"));
                items.Add(Keyword("completion", "First body, runs when the state's control packet or child behaviour finishes"));
                break;
            case BlockKind.State when statement.Count == 1 && first == "if":
                items.AddRange(GetConditions(definitions));
                break;
            case BlockKind.StateBody when statement.Count == 0:
                if (!context.BlockStatements.Contains("window"))
                {
                    items.Add(Keyword("window", "window = <seconds>; time window of the event conditions"));
                }

                if (!context.BlockStatements.Contains("weight"))
                {
                    items.Add(Keyword("weight", "weight = <value>; how the body wins over other passing bodies, 1 / threshold by default"));
                }

                if (!context.BlockStatements.Contains("threshold"))
                {
                    items.Add(Keyword("threshold", "threshold = <value>; of an else or completion body, 0.5 by default"));
                }

                if (!context.BlockStatements.Contains("restart"))
                {
                    items.Add(Keyword("restart", "restart = true; entering the state again restarts its child behaviour"));
                }

                items.Add(Keyword("execute", "Switches to another state"));
                items.AddRange(GetActions(definitions));
                break;
            case BlockKind.StateBody when statement.Count == 1 && first == "execute":
                items.AddRange(GetStates(script));
                break;
            case BlockKind.StateBody when first == "restart" && statement.Count == 2 && statement[1].Text == "=":
                items.AddRange(GetBooleans());
                break;
            case BlockKind.Packet when statement.Count == 0:
                items.Add(Keyword("settings", "How the packet moves the agent"));
                items.Add(Keyword("data", "Values the packet moves the agent with"));
                break;
            case BlockKind.Settings when statement.Count == 0:
                items.AddRange(definitions.Enums.Keys.Where(IsSetting).Select(name => Constant(name, $"{name} = {string.Join(" | ", definitions.Enums[name])}")));
                items.AddRange(definitions.Constants.Where(constant => constant.Value == "bool").Select(constant => Constant(constant.Key, $"{constant.Key} = <true or false>")));
                break;
            case BlockKind.Settings when statement.Count == 2 && statement[1].Text == "=":
                items.AddRange(definitions.Enums.ContainsKey(first) ? GetEnumValues(definitions, first) : GetBooleans());
                break;
            case BlockKind.Data when statement.Count == 0:
                items.AddRange(definitions.Constants.Where(constant => constant.Value is "int" or "float").Select(constant => Constant(constant.Key, $"{constant.Value} {constant.Key}")));
                break;
            case BlockKind.Data when IsAfterAssign(statement):
                items.Add(Constant("InstanceFloat", "InstanceFloat[<index>], float parameter of the instance"));
                items.AddRange(GetValues(script, false));
                break;
            case BlockKind.Starter when statement.Count == 0:
                items.Add(Keyword("assigner", "assigner = { ... }"));
                break;
            case BlockKind.Assigner when statement.Count == 0:
                items.AddRange(StarterNames.Select(name => Constant(name, definitions.Enums.TryGetValue(name, out var values) ? $"{name} = {string.Join(" | ", values)}" : $"{name} = <value>")));
                break;
            case BlockKind.Assigner when statement.Count == 2 && statement[1].Text == "=" && definitions.Enums.ContainsKey(first):
                items.AddRange(GetEnumValues(definitions, first));
                break;
        }

        return items;
    }

    private static bool IsSetting(string enumName) => !StarterNames.Contains(enumName) && !AttributeEnums.Contains(enumName);

    private static bool IsAfterAssign(List<Token> statement) => statement.Any(token => token.Text == "=");

    private static AgentLabCompletionItem Keyword(string keyword, string description) => new(keyword, AgentLabCompletionKind.Keyword, description);

    private static AgentLabCompletionItem Constant(string name, string description) => new(name, AgentLabCompletionKind.Constant, description);

    private static IEnumerable<AgentLabCompletionItem> GetBooleans()
    {
        yield return new AgentLabCompletionItem("true", AgentLabCompletionKind.Keyword, "bool");
        yield return new AgentLabCompletionItem("false", AgentLabCompletionKind.Keyword, "bool");
    }

    private static IEnumerable<AgentLabCompletionItem> GetActions(Definitions definitions) => definitions.ActionItems;

    private static IEnumerable<AgentLabCompletionItem> GetConditions(Definitions definitions) => definitions.ConditionItems;

    private static IEnumerable<AgentLabCompletionItem> GetEnumValues(Definitions definitions, string enumName)
    {
        return definitions.Enums.TryGetValue(enumName, out var values)
            ? values.Select(value => new AgentLabCompletionItem(value, AgentLabCompletionKind.EnumValue, $"{enumName} value"))
            : Enumerable.Empty<AgentLabCompletionItem>();
    }

    private static IEnumerable<AgentLabCompletionItem> GetStates(string script)
    {
        return GetDeclared(script, "state").Select(state => new AgentLabCompletionItem(state, AgentLabCompletionKind.State, $"state {state}"));
    }

    private static IEnumerable<AgentLabCompletionItem> GetPackets(string script)
    {
        return GetDeclared(script, "packet").Select(packet => new AgentLabCompletionItem(packet, AgentLabCompletionKind.ControlPacket, $"packet {packet}"));
    }

    private static IEnumerable<AgentLabCompletionItem> GetValues(string script, bool withBooleans)
    {
        var constants = GetDeclared(script, "const").Select(constant => new AgentLabCompletionItem(constant, AgentLabCompletionKind.Constant, $"const {constant}"));
        return withBooleans ? constants.Concat(GetBooleans()) : constants;
    }

    // none and any where the place has them, the same items every time the place is completed
    private static IReadOnlyList<AgentLabCompletionItem> SpecialItems(Definitions definitions, ReferencePlace place)
    {
        var spec = place.Spec;
        if (spec.None == null && spec.Any == null)
        {
            return Array.Empty<AgentLabCompletionItem>();
        }

        return definitions.SpecialItems.GetOrAdd(place.Slot.Place, _ =>
        {
            var items = new List<AgentLabCompletionItem>();
            if (spec.None is { } none)
            {
                items.Add(Keyword(ReferenceNode.NoneWord, $"none = {Format(none)}, which {place.Slot.Reader} reads as nothing"));
            }

            if (spec.Any is { } any)
            {
                items.Add(Keyword(ReferenceNode.AnyWord, $"any = {Format(any)}, which {place.Slot.Reader} reads as every one"));
            }

            return items;
        });
    }

    // Names declared by the keyword anywhere in the script, in the order they're declared
    private static IEnumerable<string> GetDeclared(string script, string keyword)
    {
        var tokens = Scan(script, script.Length, out _);
        var names = new List<string>();
        for (var i = 0; i < tokens.Count - 1; i++)
        {
            if (tokens[i].Kind == TokenKind.Identifier && tokens[i].Text == keyword && tokens[i + 1].Kind == TokenKind.Identifier && !names.Contains(tokens[i + 1].Text))
            {
                names.Add(tokens[i + 1].Text);
            }
        }

        return names;
    }

    // Index of the innermost parenthesis in the statement that isn't closed yet, -1 when there's none
    private static int FindOpenCall(List<Token> statement)
    {
        var open = new Stack<int>();
        for (var i = 0; i < statement.Count; i++)
        {
            if (statement[i].Text == "(")
            {
                open.Push(i);
            }
            else if (statement[i].Text == ")" && open.Count > 0)
            {
                open.Pop();
            }
        }

        return open.Count > 0 ? open.Peek() : -1;
    }

    // The ( and { the statement's first tokens (up to end) leave open, the innermost last
    private static List<Group> OpenGroups(List<Token> statement, int end)
    {
        var groups = new List<Group>();
        for (var i = 0; i < end; i++)
        {
            switch (statement[i].Text)
            {
                case "(" or "{":
                    groups.Add(new Group(i, statement[i].Text == "("));
                    break;
                case ")" or "}" when groups.Count > 0:
                    groups.RemoveAt(groups.Count - 1);
                    break;
                case "," when groups.Count > 0:
                    groups[^1].Commas++;
                    groups[^1].LastSeparator = i;
                    break;
            }
        }

        return groups;
    }

    // Where the value the statement ends in starts: before the parentheses it's written in (one right after a name is a call's) and, for
    // a number, its sign. How many parentheses there are, and where the sign is (-1 for none)
    private static int ValueStart(List<Token> statement, bool isNumber, out int groups, out int sign)
    {
        groups = 0;
        sign = -1;
        var start = statement.Count;
        while (start > 0)
        {
            var token = statement[start - 1];
            if (token.Text == "(" && (start < 2 || statement[start - 2].Kind != TokenKind.Identifier))
            {
                groups++;
            }
            else if (token.Text == "-" && isNumber && sign < 0)
            {
                sign = start - 1;
            }
            else
            {
                break;
            }

            start--;
        }

        return start;
    }

    // The place of a value written after the statement's first tokens (up to end) where it refers to something: a state's child behaviour,
    // a command's argument or packed argument's field, a condition's parameter (of an if's head); null anywhere else, and for all but a
    // state's child without definitions. The places the binder binds: of commands and conditions by their own names, whatever count of
    // arguments they're given here
    private static ReferencePlace FindPlace(List<Token> statement, int end, Definitions definitions)
    {
        if (end == 3 && statement[0].Text == "state" && statement[1].Kind == TokenKind.Identifier && statement[2].Text == "(")
        {
            var state = statement[1].Text;
            return new ReferencePlace { Slot = AgentLabReferenceSlot.OfChild(state), Owner = state, IsChild = true, Ends = CallEnds };
        }

        var groups = definitions == null ? null : OpenGroups(statement, end);
        if (groups == null || groups.Count == 0)
        {
            return null;
        }

        var innermost = groups[^1];
        if (innermost.IsParenthesis)
        {
            // an argument: right after the call's ( or one of its commas
            if (innermost.LastSeparator != end - 1 || !IsCall(statement, innermost.Open))
            {
                return null;
            }

            var callee = statement[innermost.Open - 1].Text;
            if (groups.Count == 1 && innermost.Open == 2 && statement[0].Text == "if")
            {
                if (!definitions.Conditions.TryGetValue(callee, out var condition) || !condition.IsCurrent || innermost.Commas > 0 || condition.ParameterSymbols.Count == 0
                    || condition.ParameterSymbols[0].Reference == null)
                {
                    return null;
                }

                var conditionParameter = condition.ParameterSymbols[0];
                return new ReferencePlace
                {
                    Slot = AgentLabReferenceSlot.OfCondition(conditionParameter, callee), Owner = callee, Parameter = conditionParameter.Name, Ends = CallEnds
                };
            }

            if (!definitions.Actions.TryGetValue(callee, out var action) || !action.IsCurrent || innermost.Commas >= action.ParameterSymbols.Count)
            {
                return null;
            }

            var parameter = action.ParameterSymbols[innermost.Commas];
            return parameter.Fields == null && parameter.Reference != null
                ? new ReferencePlace { Slot = AgentLabReferenceSlot.OfWord(parameter, callee), Owner = callee, Parameter = parameter.Name, Ends = ArgumentEnds }
                : null;
        }

        // a field's value: right after name =, the name right after the braces' { or one of their commas, the braces an argument of a call
        if (groups.Count < 2 || end < 3 || statement[end - 1].Text != "=" || statement[end - 2].Kind != TokenKind.Identifier || innermost.LastSeparator != end - 3)
        {
            return null;
        }

        var call = groups[^2];
        if (!call.IsParenthesis || call.LastSeparator != innermost.Open - 1 || !IsCall(statement, call.Open))
        {
            return null;
        }

        var command = statement[call.Open - 1].Text;
        if (!definitions.Actions.TryGetValue(command, out var callable) || !callable.IsCurrent || call.Commas >= callable.ParameterSymbols.Count)
        {
            return null;
        }

        var packed = callable.ParameterSymbols[call.Commas];
        var field = packed.Fields == null ? null : packed.FindField(statement[end - 2].Text);
        return field?.Reference == null
            ? null
            : new ReferencePlace { Slot = AgentLabReferenceSlot.OfField(field, packed.Name, command), Owner = command, Parameter = packed.Name, Field = field.Name, Ends = FieldEnds };
    }

    // A parenthesis right after a name opens its call
    private static bool IsCall(List<Token> statement, int open) => open > 0 && statement[open - 1].Kind == TokenKind.Identifier;

    // The token of a word, number or string holding the character at the offset, else the one ending there (a caret right after it); -1
    // for none
    private static int ReferenceTokenAt(List<Token> tokens, int offset)
    {
        var ending = -1;
        for (var i = 0; i < tokens.Count && tokens[i].Start <= offset; i++)
        {
            if (tokens[i].Kind == TokenKind.Symbol)
            {
                continue;
            }

            if (offset < tokens[i].End)
            {
                return i;
            }

            if (offset == tokens[i].End)
            {
                ending = i;
            }
        }

        return ending;
    }

    // What a token is as a reference: none, any, a name (a word that lexes as an identifier no keyword is spelled like), an integer the way
    // the lexer reads it (its text the way the compiler gives it) or a string closed on its line (its text without the quotes)
    private static bool TryReadReference(Token token, out AgentLabReferenceForm form, out string text, out long number)
    {
        form = AgentLabReferenceForm.Name;
        text = token.Text;
        number = 0;
        switch (token.Kind)
        {
            case TokenKind.Identifier when text == ReferenceNode.NoneWord:
                form = AgentLabReferenceForm.None;
                return true;
            case TokenKind.Identifier when text == ReferenceNode.AnyWord:
                form = AgentLabReferenceForm.Any;
                return true;
            case TokenKind.Identifier:
                return AgentLabLexer.IsIdentifier(text) && !AgentLabLexer.IsReservedKeyword(text);
            case TokenKind.Number:
                form = AgentLabReferenceForm.Number;
                return TryReadInteger(token.Text, out number, out text);
            case TokenKind.String when token.IsClosedString:
                form = AgentLabReferenceForm.String;
                text = token.Text[1..^1];
                return true;
            default:
                return false;
        }
    }

    // An integer of the lexer's (decimal of an int, hex of 32 bits at most) and its text the way a reference node has it: decimal, or hex as
    // 0x and capitals
    private static bool TryReadInteger(string written, out long value, out string text)
    {
        value = 0;
        text = null;
        if (written.Length > 2 && written.StartsWith("0x", StringComparison.Ordinal))
        {
            if (!int.TryParse(written.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bits))
            {
                return false;
            }

            value = unchecked((uint)bits);
            text = "0x" + unchecked((uint)bits).ToString("X", CultureInfo.InvariantCulture);
            return true;
        }

        if (!int.TryParse(written, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }

        value = number;
        text = number.ToString(CultureInfo.InvariantCulture);
        return true;
    }

    // What the hint says a reference is: what it names and its name (a URI as it is), or none or any
    private static string TitleOf(AgentLabReference reference)
    {
        return reference.Form is AgentLabReferenceForm.None or AgentLabReferenceForm.Any || reference.IsUri
            ? reference.Reference
            : $"{KindWord(reference.Kind)} {reference.Reference}";
    }

    // What the place takes, in the compiler's words: what it refers to and the values the game reads otherwise there
    private static string DescriptionOf(AgentLabReference reference)
    {
        var slot = reference.Slot;
        var spec = reference.Spec;
        switch (reference.Form)
        {
            case AgentLabReferenceForm.None when spec.None is { } none:
                return $"{slot.PlaceStarting} takes none as {Format(none)}, which {slot.Reader} reads as nothing";
            case AgentLabReferenceForm.Any when spec.Any is { } any:
                return $"{slot.PlaceStarting} takes any as {Format(any)}, which {slot.Reader} reads as every one";
            case AgentLabReferenceForm.None or AgentLabReferenceForm.Any:
                var special = reference.Form == AgentLabReferenceForm.None ? ReferenceNode.NoneWord : ReferenceNode.AnyWord;
                return reference.Kind == AgentLabReferenceKind.Behaviour
                    ? $"{slot.PlaceStarting} takes no {special}, a state without one has empty parentheses"
                    : $"{slot.PlaceStarting} takes no {special}, it takes {slot.Takes}";
        }

        if (reference.Kind == AgentLabReferenceKind.Behaviour)
        {
            return "Behaviour the state runs as its child while it lasts";
        }

        var lines = new List<string> { $"{slot.PlaceStarting} refers to {ArticleNounOf(reference.Kind)}" };
        if (spec.None is { } noneValue)
        {
            lines.Add($"none is {Format(noneValue)}, which {slot.Reader} reads as nothing");
        }

        if (spec.Any is { } anyValue)
        {
            lines.Add($"any is {Format(anyValue)}, which {slot.Reader} reads as every one");
        }

        if (spec.IsCounted)
        {
            lines.Add($"A slot of a list {spec.CountedBy} counts: {slot.Reader} reads it while its place in the list is below the count");
        }

        if (spec.Hanging != null)
        {
            lines.Add($"A slot of the hanging list {spec.Hanging} counts too: read while its place there is below that count and {spec.CountedBy} isn't 0");
        }

        return string.Join("\n", lines);
    }

    private static string KindWord(AgentLabReferenceKind kind)
    {
        return kind switch
        {
            AgentLabReferenceKind.Object => "object",
            AgentLabReferenceKind.CollisionSurface => "collision surface",
            AgentLabReferenceKind.ParticleSystem => "particle system",
            _ => "behaviour"
        };
    }

    private static string ArticleNounOf(AgentLabReferenceKind kind)
    {
        return kind switch
        {
            AgentLabReferenceKind.Object => "an object",
            AgentLabReferenceKind.CollisionSurface => "a collision surface",
            AgentLabReferenceKind.ParticleSystem => "a particle system",
            _ => "a behaviour"
        };
    }

    // A special value the way the definitions write numbers that aren't theirs: decimal up to 9, hex past it
    private static string Format(long value)
    {
        return value < 10 ? value.ToString(CultureInfo.InvariantCulture) : "0x" + value.ToString("X", CultureInfo.InvariantCulture);
    }

    private static Context GetContext(List<Token> tokens)
    {
        var blocks = new Stack<Block>();
        var statement = new List<Token>();
        var bracketDepth = 0;
        foreach (var token in tokens)
        {
            switch (token.Text)
            {
                // braces inside a call hold the fields of a packed argument, not a block
                case "{" or "}" when FindOpenCall(statement) >= 0:
                    statement.Add(token);
                    break;
                case "{":
                    blocks.Push(new Block(GetBlockKind(statement, blocks.Count > 0 ? blocks.Peek().Kind : BlockKind.TopLevel)));
                    statement.Clear();
                    bracketDepth = 0;
                    break;
                case "}":
                    if (blocks.Count > 0)
                    {
                        blocks.Pop();
                    }

                    statement.Clear();
                    bracketDepth = 0;
                    break;
                case ";":
                    if (blocks.Count > 0 && statement.Count > 0)
                    {
                        blocks.Peek().Statements.Add(statement[0].Text);
                    }

                    statement.Clear();
                    bracketDepth = 0;
                    break;
                case "[":
                    bracketDepth++;
                    statement.Add(token);
                    break;
                case "]":
                    bracketDepth--;
                    // A finished attribute doesn't belong to the statement after it
                    if (bracketDepth == 0 && statement.Count > 0 && statement[0].Text == "[")
                    {
                        statement.Clear();
                    }
                    else
                    {
                        statement.Add(token);
                    }

                    break;
                default:
                    statement.Add(token);
                    break;
            }
        }

        var current = blocks.Count > 0 ? blocks.Peek() : null;
        return new Context
        {
            Block = current?.Kind ?? BlockKind.TopLevel,
            BlockStatements = current?.Statements ?? new HashSet<string>(),
            Statement = statement
        };
    }

    private static BlockKind GetBlockKind(List<Token> statement, BlockKind parent)
    {
        if (statement.Count == 0)
        {
            return BlockKind.Unknown;
        }

        return statement[0].Text switch
        {
            "behaviour" => parent == BlockKind.Library ? BlockKind.LinearBehaviour : BlockKind.Behaviour,
            "library" => BlockKind.Library,
            "state" => BlockKind.State,
            "if" or "else" or "completion" => BlockKind.StateBody,
            "packet" => BlockKind.Packet,
            "settings" => BlockKind.Settings,
            "data" => BlockKind.Data,
            "starter" => BlockKind.Starter,
            "assigner" => BlockKind.Assigner,
            _ => BlockKind.Unknown
        };
    }

    private static bool IsIdentifierChar(char character) => char.IsLetterOrDigit(character) || character == '_';

    // Splits the script up to the end into tokens, skipping comments: a string is a token of its own, to its closing quote or the end of
    // its line, made only when it ends before the end
    private static List<Token> Scan(string script, int end, out bool insideCommentOrString)
    {
        var tokens = new List<Token>();
        insideCommentOrString = false;
        var i = 0;
        while (i < end)
        {
            var character = script[i];
            if (char.IsWhiteSpace(character))
            {
                i++;
                continue;
            }

            if (character == '/' && i + 1 < script.Length && script[i + 1] == '/')
            {
                var lineEnd = script.IndexOf('\n', i);
                if (lineEnd == -1 || lineEnd >= end)
                {
                    insideCommentOrString = true;
                    break;
                }

                i = lineEnd + 1;
                continue;
            }

            if (character is '"' or '\'')
            {
                var closing = i + 1;
                while (closing < script.Length && script[closing] != character && script[closing] != '\n')
                {
                    closing++;
                }

                if (closing >= end)
                {
                    insideCommentOrString = true;
                    break;
                }

                var stringEnd = script[closing] == character ? closing + 1 : closing;
                tokens.Add(new Token(TokenKind.String, script[i..stringEnd], i));
                i = closing + 1;
                continue;
            }

            if (IsIdentifierChar(character) || character == '.' && i + 1 < end && char.IsAsciiDigit(script[i + 1]))
            {
                var start = i;
                while (i < end && (IsIdentifierChar(script[i]) || script[i] == '.'))
                {
                    i++;
                }

                var text = script[start..i];
                tokens.Add(new Token(char.IsAsciiDigit(text[0]) || text[0] == '.' ? TokenKind.Number : TokenKind.Identifier, text, start));
                continue;
            }

            if (character is '>' or '<' or '=' && i + 1 < end && script[i + 1] == '=')
            {
                tokens.Add(new Token(TokenKind.Symbol, script.Substring(i, 2), i));
                i += 2;
                continue;
            }

            tokens.Add(new Token(TokenKind.Symbol, character.ToString(), i));
            i++;
        }

        return tokens;
    }

    private static Definitions GetDefinitions(string actionDefinitionsFile)
    {
        return DefinitionsCache.GetOrAdd(actionDefinitionsFile ?? string.Empty, file =>
        {
            var table = AgentLabDefinitionTables.Of(file);
            var definitions = new Definitions();
            foreach (var action in table.GetSymbols<AgentLabActionSymbol>())
            {
                // Scripts only have the parameters the game reads
                var parameters = AgentLabReferenceBinder.ReadParameters(action);
                definitions.Actions[action.Name] = new Callable
                {
                    Name = action.Name,
                    Kind = AgentLabCompletionKind.Action,
                    Parameters = parameters.Select(ParameterText).ToList(),
                    Fields = parameters.Select(parameter => parameter.Fields == null ? null : parameter.ReadFields.Select(field => field.Name).ToList()).ToList(),
                    FieldDescriptions = parameters.Select(parameter => parameter.Fields == null ? null : parameter.ReadFields.ToDictionary(field => field.Name, field => field.ToString())).ToList(),
                    ParameterSymbols = parameters,
                    Description = action.Description,
                    IsDeleted = action.IsDeleted,
                    NewName = action.NewName
                };
            }

            // Old names and what the game has no class for are known for their errors and hover hints, never suggested
            definitions.ActionItems = definitions.Actions.Values.Where(action => action.NewName == null && !action.IsDeleted).OrderBy(action => action.Name, StringComparer.OrdinalIgnoreCase)
                .Select(action => new AgentLabCompletionItem(action.Name, AgentLabCompletionKind.Action, action.Signature)).ToList();

            foreach (var condition in table.GetSymbols<AgentLabConditionSymbol>())
            {
                definitions.Conditions[condition.Name] = new Callable
                {
                    Name = condition.Name,
                    Kind = AgentLabCompletionKind.Condition,
                    Parameters = condition.ParameterType switch
                    {
                        null => new List<string>(),
                        AgentLabParamSymbol parameter => new List<string> { ParameterText(parameter) },
                        var type => new List<string> { $"{GetTypeName(type)} param" }
                    },
                    ParameterSymbols = condition.Parameter == null ? new List<AgentLabParamSymbol>() : new List<AgentLabParamSymbol> { condition.Parameter },
                    Description = condition.Description,
                    IsDeleted = condition.IsDeleted,
                    NewName = condition.NewName
                };
            }

            definitions.ConditionItems = definitions.Conditions.Values.Where(condition => condition.NewName == null && !condition.IsDeleted).OrderBy(condition => condition.Name, StringComparer.OrdinalIgnoreCase)
                .Select(condition => new AgentLabCompletionItem(condition.Name, AgentLabCompletionKind.Condition, condition.Signature)).ToList();

            foreach (var enumSymbol in table.GetSymbols<AgentLabEnumSymbol>())
            {
                definitions.Enums[enumSymbol.Name] = enumSymbol.Enums.GetSymbols<AgentLabConstSymbol>().Select(value => value.Name).ToList();
            }

            foreach (var constant in table.GetSymbols<AgentLabConstSymbol>())
            {
                definitions.Constants[constant.Name] = GetTypeName(constant.Type);
            }

            return definitions;
        });
    }

    // A parameter as the signature shows it: a plain one's type with what it refers to (int<object> objectId), a packed one's fields the
    // game reads, the ones that refer to something with their type too (object {int<object> id, designator, nearDistance})
    private static string ParameterText(AgentLabParamSymbol parameter)
    {
        if (parameter.Fields == null)
        {
            return $"{GetTypeName(parameter.Type)}{ReferenceText(parameter.Reference)} {parameter.Name}";
        }

        return $"{parameter.Name} {{{string.Join(", ", parameter.ReadFields.Select(field => field.Reference == null ? field.Name : FieldText(field)))}}}";
    }

    // A field as the signature shows it, its type with what it refers to: int<object, none = 0xFF> object
    private static string FieldText(AgentLabArgumentField field)
    {
        var type = field.IsBool ? AgentLabArgumentField.BoolType : field.IsSigned ? AgentLabArgumentField.SignedIntType : AgentLabArgumentField.IntType;
        return $"{type}{ReferenceText(field.Reference)} {field.Name}";
    }

    // What a parameter or field refers to the way the definitions declare it after an int, nothing for none
    private static string ReferenceText(AgentLabReferenceDef reference) => reference?.ToString() ?? string.Empty;

    private static string GetTypeName(AgentLabSymbol type)
    {
        return type?.Name switch
        {
            nameof(AgentLabToken.TokenType.IntegerType) => "int",
            nameof(AgentLabToken.TokenType.FloatType) => "float",
            nameof(AgentLabToken.TokenType.BooleanType) => "bool",
            nameof(AgentLabToken.TokenType.TaggedFloatType) => "tfloat",
            nameof(AgentLabToken.TokenType.TaggedIntType) => "tint",
            nameof(AgentLabToken.TokenType.TaggedAngleType) => "tangle",
            nameof(AgentLabToken.TokenType.StringType) => "string",
            nameof(AgentLabToken.TokenType.EnumType) => "enum",
            null => "value",
            _ => type.Name
        };
    }
}
