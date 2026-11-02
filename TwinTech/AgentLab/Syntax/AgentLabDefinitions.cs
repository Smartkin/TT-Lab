using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Twinsanity.AgentLab.SymbolTable;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.PS2.Items.RM2.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Implementations.Xbox.Items.RMX.Code.AgentLab;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A field of a command's packed argument as the definitions declare it
/// </summary>
public sealed class FieldDefinition
{
    internal FieldDefinition(string name, int bit, int width, bool isUnread, ValueSlot slot)
    {
        Name = name;
        Bit = bit;
        Width = width;
        IsUnread = isUnread;
        Slot = slot;
    }

    /// <summary>
    /// The field's name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The bit of the word it starts at
    /// </summary>
    public int Bit { get; }

    /// <summary>
    /// How many bits it takes
    /// </summary>
    public int Width { get; }

    /// <summary>
    /// Whether the game never reads it: scripts don't write it
    /// </summary>
    public bool IsUnread { get; }

    /// <summary>
    /// What it takes
    /// </summary>
    public ValueSlot Slot { get; }

    /// <summary>
    /// The field as the definitions declare it, for debugging
    /// </summary>
    public override string ToString() => Slot.Description ?? Name;
}

/// <summary>
/// A word a command or condition reads, as the definitions declare it: a plain value, a reference or a packed argument's fields
/// </summary>
public sealed class ParameterDefinition
{
    internal ParameterDefinition(string name, int word, int argument, bool isUnread, ValueSlot slot, IReadOnlyList<FieldDefinition> fields)
    {
        Name = name;
        Word = word;
        Argument = argument;
        IsUnread = isUnread;
        Slot = slot;
        Fields = fields;
        ReadFields = fields.Where(field => !field.IsUnread).ToList();
    }

    /// <summary>
    /// The parameter's name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Its place among the command's words, counted from 0
    /// </summary>
    public int Word { get; }

    /// <summary>
    /// Its place among the arguments scripts write (the words the game reads), counted from 0; -1 for a word the game never reads
    /// </summary>
    public int Argument { get; }

    /// <summary>
    /// Whether the game never reads it: scripts don't write it
    /// </summary>
    public bool IsUnread { get; }

    /// <summary>
    /// What it takes, a packed argument's <see cref="AgentLabValueKind.Fields"/>
    /// </summary>
    public ValueSlot Slot { get; }

    /// <summary>
    /// A packed argument's fields in their order, bit 0 first; none for a plain one
    /// </summary>
    public IReadOnlyList<FieldDefinition> Fields { get; }

    /// <summary>
    /// The fields scripts write, the ones the game reads
    /// </summary>
    public IReadOnlyList<FieldDefinition> ReadFields { get; }

    /// <summary>
    /// Whether it's a packed argument
    /// </summary>
    public bool IsPacked => Fields.Count > 0;

    /// <summary>
    /// The field of the name scripts write, null for none
    /// </summary>
    public FieldDefinition FindField(string name) => ReadFields.FirstOrDefault(field => field.Name == name);

    /// <summary>
    /// The parameter as the definitions declare it, for debugging
    /// </summary>
    public override string ToString() => Slot.Description ?? Name;
}

/// <summary>
/// A command as the definitions declare it, under its own name
/// </summary>
public sealed class CommandDefinition
{
    internal CommandDefinition(string name, int index, string description, IReadOnlyList<ParameterDefinition> parameters)
    {
        Name = name;
        Index = index;
        Description = description;
        Parameters = parameters;
        Arguments = parameters.Where(parameter => !parameter.IsUnread).ToList();
        NewText = $"{name}({string.Join(", ", Arguments.Select(argument => argument.Slot.NewValue))});";
    }

    /// <summary>
    /// The command's name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Its index in the game's table of commands
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// What it does, null when the definitions don't say
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Every word it has, the ones the game never reads too
    /// </summary>
    public IReadOnlyList<ParameterDefinition> Parameters { get; }

    /// <summary>
    /// The words scripts write, the ones the game reads, in their order
    /// </summary>
    public IReadOnlyList<ParameterDefinition> Arguments { get; }

    /// <summary>
    /// The command a new node writes: every argument at what a new one has (0, a packed one's fields left out, a reference's none)
    /// </summary>
    public string NewText { get; }

    /// <summary>
    /// The name, for debugging
    /// </summary>
    public override string ToString() => Name;
}

/// <summary>
/// A condition as the definitions declare it, under its own name
/// </summary>
public sealed class ConditionDefinition
{
    internal ConditionDefinition(string name, int index, string description, ParameterDefinition parameter)
    {
        Name = name;
        Index = index;
        Description = description;
        Parameter = parameter;
        NewCall = $"{name}({parameter?.Slot.NewValue})";
    }

    /// <summary>
    /// The condition's name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Its index in the game's table of conditions
    /// </summary>
    public int Index { get; }

    /// <summary>
    /// What it checks, null when the definitions don't say
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// The parameter its check reads, null for one that reads none
    /// </summary>
    public ParameterDefinition Parameter { get; }

    /// <summary>
    /// The call a new node writes: its parameter at what a new one has
    /// </summary>
    public string NewCall { get; }

    /// <summary>
    /// The name, for debugging
    /// </summary>
    public override string ToString() => Name;
}

/// <summary>
/// What the definitions a script is read with say of every value it can write: the commands and conditions with their parameters, a
/// control packet's settings and data, an assigner's fields and the values of the built-in enums. Made once for each definitions' name
/// and only read, so any thread can have it
/// </summary>
public sealed class AgentLabDefinitions
{
    private const string SettingsWithoutConstants = "A control packet's setting takes one of its values: the compiler takes no const there";
    private const string AssignerTypeWithoutConstants = "An assigner's type is one of its values: the compiler takes no const there";
    private const string AttributeWithoutConstants = "An attribute takes a number: the compiler takes no const there";
    private const string ReferenceWithoutConstants = "A reference takes no const: name what it refers to";
    private const string PackedWithoutConstants = "A packed argument takes consts in its fields";

    private static readonly ConcurrentDictionary<string, AgentLabDefinitions> Cache = new();

    private readonly Dictionary<string, CommandDefinition> _commands;
    private readonly Dictionary<string, ConditionDefinition> _conditions;
    private readonly Dictionary<string, IReadOnlyList<string>> _enums;
    private readonly Dictionary<string, ValueSlot> _settings;
    private readonly Dictionary<string, ValueSlot> _data;
    private readonly Dictionary<string, ValueSlot> _assignerFields;

    private AgentLabDefinitions(string actionDefinitionsFile, AgentLabSymbolTable table)
    {
        ActionDefinitionsFile = actionDefinitionsFile;
        var hexWords = HexWordsOf(actionDefinitionsFile);
        _commands = new Dictionary<string, CommandDefinition>(StringComparer.Ordinal);
        foreach (var action in table.GetSymbols<AgentLabActionSymbol>().Where(action => action.NewName == null && !action.IsDeleted))
        {
            _commands[action.Name] = Command(action, hexWords);
        }

        _conditions = new Dictionary<string, ConditionDefinition>(StringComparer.Ordinal);
        foreach (var condition in table.GetSymbols<AgentLabConditionSymbol>().Where(condition => condition.NewName == null && !condition.IsDeleted))
        {
            var parameter = condition.Parameter == null ? null : new ParameterDefinition(condition.Parameter.Name, 0, 0, false, ConditionParameterSlot(condition), Array.Empty<FieldDefinition>());
            _conditions[condition.Name] = new ConditionDefinition(condition.Name, condition.Id, condition.Description, parameter);
        }

        Commands = _commands.Values.OrderBy(command => command.Name, StringComparer.OrdinalIgnoreCase).ToList();
        Conditions = _conditions.Values.OrderBy(condition => condition.Name, StringComparer.OrdinalIgnoreCase).ToList();
        _enums = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var enumeration in table.GetSymbols<AgentLabEnumSymbol>())
        {
            _enums[enumeration.Name] = enumeration.Enums.GetSymbols<AgentLabConstSymbol>().Select(value => value.Name).ToList();
        }

        _settings = new Dictionary<string, ValueSlot>(StringComparer.Ordinal);
        var settings = new List<ValueSlot>();
        foreach (var (name, value) in AgentLabFormat.PacketSettings(new TwinBehaviourControlPacket()))
        {
            // A setting not written is a new packet's
            var slot = _enums.TryGetValue(name, out var values)
                ? new ValueSlot(name, AgentLabValueKind.Enum, value, value, enumName: name, choices: values, whyNoConstants: SettingsWithoutConstants)
                : new ValueSlot(name, AgentLabValueKind.Bool, value, value);
            _settings[name] = slot;
            settings.Add(slot);
        }

        PacketSettings = settings;
        _data = new Dictionary<string, ValueSlot>(StringComparer.Ordinal);
        var data = new List<ValueSlot>();
        foreach (var value in Enum.GetValues<TwinBehaviourControlPacket.ControlPacketData>())
        {
            var name = value.ToString();
            var slot = TwinBehaviourControlPacket.IsIntegerPacket(value)
                ? new ValueSlot(name, AgentLabValueKind.Int, propertyForm: AgentLabPropertyForm.InstanceFloat, minimum: int.MinValue, maximum: uint.MaxValue, isOptional: true)
                : new ValueSlot(name, AgentLabValueKind.Float, propertyForm: AgentLabPropertyForm.InstanceFloat, isOptional: true);
            _data[name] = slot;
            data.Add(slot);
        }

        PacketData = data;
        _assignerFields = new Dictionary<string, ValueSlot>(StringComparer.Ordinal)
        {
            [nameof(TwinBehaviourAssigner.AssignType)] = AssignerEnum(nameof(TwinBehaviourAssigner.AssignType), TwinBehaviourAssigner.AssignTypeID.ME.ToString(), null),
            [nameof(TwinBehaviourAssigner.RefListIndex)] = new(nameof(TwinBehaviourAssigner.RefListIndex), AgentLabValueKind.Int,
                defaultValue: TwinBehaviourAssigner.NoRefListIndex.ToString(CultureInfo.InvariantCulture), minimum: 0, maximum: ushort.MaxValue, isOptional: true),
            [nameof(TwinBehaviourAssigner.AssignLocality)] = AssignerEnum(nameof(TwinBehaviourAssigner.AssignLocality), null, TwinBehaviourAssigner.AssignLocalityID.ANYWHERE.ToString()),
            [nameof(TwinBehaviourAssigner.AssignStatus)] = AssignerEnum(nameof(TwinBehaviourAssigner.AssignStatus), null, TwinBehaviourAssigner.AssignStatusID.ANYSTATE.ToString()),
            [nameof(TwinBehaviourAssigner.AssignPreference)] = AssignerEnum(nameof(TwinBehaviourAssigner.AssignPreference), null, TwinBehaviourAssigner.AssignPreferenceID.ANYHOW.ToString())
        };
        Priority = new ValueSlot("Priority", AgentLabValueKind.Int, defaultValue: "0", minimum: 0, maximum: byte.MaxValue, isOptional: true, whyNoConstants: AttributeWithoutConstants);
        GraphPriority = new ValueSlot("Graph priority", AgentLabValueKind.Int, defaultValue: "0", choices: new[] { "0", "1", "3" }, minimum: 0, maximum: byte.MaxValue,
            isOptional: true, whyNoConstants: AttributeWithoutConstants);
        ObjectSlots = EnumValues("ObjectBehaviourSlot") ?? Array.Empty<string>();
    }

    /// <summary>
    /// The definitions of the name (<see cref="AgentLabDefinitionFiles"/>), embedded or registered; null or empty for none (no commands, the
    /// conditions every version has). Made once a name
    /// </summary>
    /// <exception cref="System.IO.FileNotFoundException">Nothing is registered or embedded of the name</exception>
    public static AgentLabDefinitions Of(string actionDefinitionsFile)
    {
        var name = actionDefinitionsFile ?? string.Empty;
        return Cache.GetOrAdd(name, file => new AgentLabDefinitions(file, AgentLabDefinitionTables.Of(file)));
    }

    /// <summary>
    /// The definitions a script was read with (<see cref="AgentLabScript.ActionDefinitionsFile"/>), none's for a script read without
    /// </summary>
    public static AgentLabDefinitions Of(AgentLabScript script)
    {
        return Of(script?.ActionDefinitionsFile);
    }

    /// <summary>
    /// The definitions' name, empty for none
    /// </summary>
    public string ActionDefinitionsFile { get; }

    /// <summary>
    /// The commands under their own names (no old names, nothing the game has no class for), by name
    /// </summary>
    public IReadOnlyList<CommandDefinition> Commands { get; }

    /// <summary>
    /// The conditions under their own names, by name
    /// </summary>
    public IReadOnlyList<ConditionDefinition> Conditions { get; }

    /// <summary>
    /// A control packet's settings in the decompiler's order, each what a new packet has
    /// </summary>
    public IReadOnlyList<ValueSlot> PacketSettings { get; }

    /// <summary>
    /// A control packet's data in the order of their indexes, none given in a new packet
    /// </summary>
    public IReadOnlyList<ValueSlot> PacketData { get; }

    /// <summary>
    /// The behaviour's <c>[Priority(n)]</c>
    /// </summary>
    public ValueSlot Priority { get; }

    /// <summary>
    /// The behaviour's <c>[GraphPriority(n)]</c>: 0, 1 or 3
    /// </summary>
    public ValueSlot GraphPriority { get; }

    /// <summary>
    /// The object's behaviour slots a state can run (<c>[UseObjectSlot(...)]</c>)
    /// </summary>
    public IReadOnlyList<string> ObjectSlots { get; }

    /// <summary>
    /// The command of the name, null for none (an old name, one the game has no class for)
    /// </summary>
    public CommandDefinition FindCommand(string name) => name != null && _commands.TryGetValue(name, out var command) ? command : null;

    /// <summary>
    /// The condition of the name, null for none
    /// </summary>
    public ConditionDefinition FindCondition(string name) => name != null && _conditions.TryGetValue(name, out var condition) ? condition : null;

    /// <summary>
    /// The values of a built-in enum (Space, Motion, AssignType, ObjectBehaviourSlot, ...), null for no enum of the name
    /// </summary>
    public IReadOnlyList<string> EnumValues(string enumName) => enumName != null && _enums.TryGetValue(enumName, out var values) ? values : null;

    /// <summary>
    /// The built-in enum the value is one of, null for none
    /// </summary>
    public string EnumOf(string value)
    {
        foreach (var (name, values) in _enums)
        {
            if (values.Contains(value))
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>
    /// The setting of a control packet of the name, null for none
    /// </summary>
    public ValueSlot FindPacketSetting(string name) => name != null && _settings.TryGetValue(name, out var slot) ? slot : null;

    /// <summary>
    /// The data of a control packet of the name, null for none
    /// </summary>
    public ValueSlot FindPacketData(string name) => name != null && _data.TryGetValue(name, out var slot) ? slot : null;

    /// <summary>
    /// The field of an assigner of the name (AssignType, RefListIndex, and the ones the game never reads), null for none
    /// </summary>
    public ValueSlot FindAssignerField(string name) => name != null && _assignerFields.TryGetValue(name, out var slot) ? slot : null;

    private ValueSlot AssignerEnum(string name, string newValue, string defaultValue)
    {
        return new ValueSlot(name, AgentLabValueKind.Enum, newValue, defaultValue, enumName: name, choices: EnumValues(name), isOptional: newValue == null,
            whyNoConstants: AssignerTypeWithoutConstants);
    }

    private static CommandDefinition Command(AgentLabActionSymbol action, HashSet<(string, int, string)> hexWords)
    {
        var parameters = new List<ParameterDefinition>();
        var argument = 0;
        foreach (var parameter in action.Parameters.GetSymbols<AgentLabParamSymbol>())
        {
            var word = parameters.Count;
            var fields = parameter.Fields?.Select(field => new FieldDefinition(field.Name, field.Bit, field.Width, field.Unread, FieldSlot(field, parameter.Name, action.Name)))
                .ToList() ?? new List<FieldDefinition>();
            var isHex = hexWords.Contains((action.Name, word, parameter.Name));
            parameters.Add(new ParameterDefinition(parameter.Name, word, parameter.IsUnread ? -1 : argument++, parameter.IsUnread, WordSlot(parameter, action.Name, isHex), fields));
        }

        return new CommandDefinition(action.Name, action.Id, action.Description, parameters);
    }

    private static ValueSlot WordSlot(AgentLabParamSymbol parameter, string command, bool isHex)
    {
        var description = ParameterText(parameter);
        if (parameter.Fields != null)
        {
            return new ValueSlot(parameter.Name, AgentLabValueKind.Fields, "{}", whyNoConstants: PackedWithoutConstants, description: description);
        }

        if (parameter.Reference != null)
        {
            var slot = AgentLabReferenceSlot.OfWord(parameter, command);
            return ReferenceSlot(parameter.Name, slot, ReferenceText(slot.Spec, slot.Spec.LeftOut), null, description);
        }

        return parameter.Type?.Name switch
        {
            nameof(AgentLabToken.TokenType.FloatType) => new ValueSlot(parameter.Name, AgentLabValueKind.Float, "0.0", description: description, takesBits: true),
            nameof(AgentLabToken.TokenType.IntegerType) when isHex => new ValueSlot(parameter.Name, AgentLabValueKind.Hex, "0x00000000", minimum: int.MinValue,
                maximum: uint.MaxValue, description: description),
            nameof(AgentLabToken.TokenType.IntegerType) => new ValueSlot(parameter.Name, AgentLabValueKind.Int, "0", minimum: int.MinValue, maximum: uint.MaxValue,
                description: description),
            nameof(AgentLabToken.TokenType.TaggedFloatType) => new ValueSlot(parameter.Name, AgentLabValueKind.Float, "0.0", propertyForm: AgentLabPropertyForm.Prop,
                description: description),
            nameof(AgentLabToken.TokenType.TaggedIntType) => new ValueSlot(parameter.Name, AgentLabValueKind.Int, "0", propertyForm: AgentLabPropertyForm.Prop,
                minimum: -(1L << 28), maximum: (1L << 28) - 1, description: description),
            nameof(AgentLabToken.TokenType.TaggedAngleType) => new ValueSlot(parameter.Name, AgentLabValueKind.Angle, "0.0", propertyForm: AgentLabPropertyForm.Prop,
                description: description),
            _ => new ValueSlot(parameter.Name, AgentLabValueKind.Expression, "0", description: description)
        };
    }

    // A field the game never reads is never written: what's left out of its braces
    private static ValueSlot FieldSlot(AgentLabArgumentField field, string parameter, string command)
    {
        var description = field.ToString();
        if (field.Reference != null)
        {
            var slot = AgentLabReferenceSlot.OfField(field, parameter, command);
            return ReferenceSlot(field.Name, slot, null, ReferenceText(slot.Spec, slot.Spec.LeftOut), description, field.Width);
        }

        if (field.IsBool)
        {
            return new ValueSlot(field.Name, AgentLabValueKind.Bool, defaultValue: "false", isOptional: true, description: description, width: 1, isSigned: false);
        }

        var least = field.IsSigned ? -(1L << (field.Width - 1)) : 0;
        var most = field.IsSigned ? (1L << (field.Width - 1)) - 1 : field.Width >= 32 ? uint.MaxValue : (1L << field.Width) - 1;
        // leftover tool memory the Xbox's own layouts keep is written in hex, PackedArgument.Format's rule
        var kind = field.Name.StartsWith("unused", StringComparison.Ordinal) ? AgentLabValueKind.Hex : AgentLabValueKind.Int;
        return new ValueSlot(field.Name, kind, defaultValue: kind == AgentLabValueKind.Hex ? "0x0" : "0", minimum: least, maximum: most, isOptional: true,
            description: description, isSigned: field.IsSigned, width: field.Width);
    }

    private static ValueSlot ConditionParameterSlot(AgentLabConditionSymbol condition)
    {
        var parameter = condition.Parameter;
        var description = ParameterText(parameter);
        if (parameter.Reference != null)
        {
            var slot = AgentLabReferenceSlot.OfCondition(parameter, condition.Name);
            return ReferenceSlot(parameter.Name, slot, ReferenceText(slot.Spec, slot.Spec.LeftOut), null, description);
        }

        return new ValueSlot(parameter.Name, AgentLabValueKind.Int, "0", minimum: 0, maximum: AgentLabReferenceSlot.ConditionParameterMost, description: description);
    }

    private static ValueSlot ReferenceSlot(string name, AgentLabReferenceSlot slot, string newValue, string defaultValue, string description, int width = 32)
    {
        return new ValueSlot(name, AgentLabValueKind.Reference, newValue, defaultValue, reference: slot.Spec, minimum: slot.Least, maximum: slot.Most,
            isOptional: newValue == null, whyNoConstants: ReferenceWithoutConstants, description: description, width: width);
    }

    // A reference's value as a new element writes it: none, any or the number left out
    private static string ReferenceText(AgentLabReferenceSpec spec, long value)
    {
        if (AgentLabReferenceSlot.IsSame(value, spec.None))
        {
            return AbstractSyntaxTree.ReferenceNode.NoneWord;
        }

        return AgentLabReferenceSlot.IsSame(value, spec.Any) ? AbstractSyntaxTree.ReferenceNode.AnyWord : AgentLabFormat.ReferenceNumber(value);
    }

    private static string ParameterText(AgentLabParamSymbol parameter)
    {
        if (parameter.Fields != null)
        {
            return parameter.Name;
        }

        var type = parameter.Type?.Name switch
        {
            nameof(AgentLabToken.TokenType.IntegerType) => "int",
            nameof(AgentLabToken.TokenType.FloatType) => "float",
            nameof(AgentLabToken.TokenType.TaggedFloatType) => "tfloat",
            nameof(AgentLabToken.TokenType.TaggedIntType) => "tint",
            nameof(AgentLabToken.TokenType.TaggedAngleType) => "tangle",
            _ => "value"
        };
        return $"{type}{parameter.Reference?.ToString() ?? string.Empty} {parameter.Name}";
    }

    // The words the JSON of the definitions types hex, which the .lab files write as ints: plain words the decompiler writes in hex.
    // Registered definitions are the PS2 version's with what an engine adds, its commands of the same names and parameters are the PS2's
    private static HashSet<(string, int, string)> HexWordsOf(string actionDefinitionsFile)
    {
        var words = new HashSet<(string, int, string)>();
        AgentLabDefs defs = null;
        if (actionDefinitionsFile.StartsWith("ActionDefinitionsXbox.lab", StringComparison.Ordinal))
        {
            defs = XboxBehaviourGraph.GetAgentLabDefs();
        }
        else if (actionDefinitionsFile.StartsWith("ActionDefinitionsPs2.lab", StringComparison.Ordinal))
        {
            defs = PS2BehaviourGraph.GetAgentLabDefs();
        }

        if (defs?.CommandMap == null)
        {
            return words;
        }

        foreach (var command in defs.CommandMap.Values)
        {
            for (var word = 0; word < (command.Arguments?.Count ?? 0); word++)
            {
                if (command.Arguments[word] == "hex" && command.GetFields(word) == null && command.GetReference(word) == null && command.ArgumentNames != null &&
                    word < command.ArgumentNames.Count)
                {
                    words.Add((command.Name, word, command.ArgumentNames[word]));
                }
            }
        }

        return words;
    }
}
