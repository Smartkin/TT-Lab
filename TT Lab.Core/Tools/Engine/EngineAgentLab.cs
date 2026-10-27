using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Twinsanity.AgentLab;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace TT_Lab.Tools.Engine;

// A problem of engine/agentlab.json, where it is in the file (1-based, 0 for the file as a whole) and, of a merge of several files, which one
internal sealed record EngineAgentLabProblem(string Message, int Line, int Column, string? Source = null);

// A command engine/agentlab.json adds, by its index of the game's size table
internal sealed record EngineAgentLabCommand(int Index, AgentLabCommandDef Definition)
{
    internal JObject? Token { get; init; }
}

// A condition engine/agentlab.json adds, by its index
internal sealed record EngineAgentLabCondition(int Index, AgentLabConditionDef Definition)
{
    internal JObject? Token { get; init; }
}

// engine/agentlab.json as it reads: its commands and conditions and what didn't read of it
internal sealed class EngineAgentLabAdditions
{
    internal EngineAgentLabAdditions(string sha256, IReadOnlyList<EngineAgentLabCommand> commands, IReadOnlyList<EngineAgentLabCondition> conditions,
        IReadOnlyList<EngineAgentLabProblem> problems)
    {
        Sha256 = sha256;
        Commands = commands;
        Conditions = conditions;
        Problems = problems;
    }

    // Of the file's text, which the problems are told once for
    public string Sha256 { get; }

    public IReadOnlyList<EngineAgentLabCommand> Commands { get; }

    public IReadOnlyList<EngineAgentLabCondition> Conditions { get; }

    public IReadOnlyList<EngineAgentLabProblem> Problems { get; }
}

// The game's definitions with the additions, none with the problems that keep them from being merged
internal sealed record EngineAgentLabMerge(AgentLabDefs? Definitions, IReadOnlyList<EngineAgentLabProblem> Problems);

// The AgentLab commands and conditions a project's engine changes add (the decomp design's 6), written by hand in engine/agentlab.json in
// AgentLabDefsPS2.json's format with only the additions: a command's Name, Arguments, ArgumentNames, ArgumentFields, ArgumentReferences, Unread
// and Description (its size is 0xC + 4 for each argument), a condition's Name, Parameter, ParameterReference and Description, line comments
// allowed. Read with where everything is (Parse), checked against the game's PS2 definitions and merged into them (Merge): a command's index
// one of the size table's with no command of the game there but a deleted one (which it replaces, its names dropped), a condition's of a
// halfword and free the same way, names identifiers that aren't reserved words or any of the game's names and old names of either kind,
// argument types the writer knows, packed fields from bit 0 up covering the word, and what a word, a field or a condition's parameter refers to
// (R1's three places) a reference the definitions can have where the game reads an int (Spawns where the engine makes an instance of the
// object, which builds bring into the chunks the scripts naming it run in, like the game's own spawning commands). Register gives the merged
// definitions' name
internal static class EngineAgentLab
{
    // What the merged definitions' header says they're made of
    public const string Source = "AgentLabDefsPS2.json and engine/agentlab.json";

    private const int MostConditionIndex = 0xFFFF;

    // The build keys of the definitions Register registered, by their names: registrations stay for as long as the program runs
    private static readonly ConcurrentDictionary<string, string> Keys = new(StringComparer.Ordinal);

    private static readonly HashSet<string> ArgumentTypes = new(StringComparer.OrdinalIgnoreCase) { "single", "float", "int32", "hex", "tfloat", "tint", "tangle" };
    private static readonly HashSet<string> IntTypes = new(StringComparer.OrdinalIgnoreCase) { "int32", "hex" };

    private static readonly HashSet<string> TopKeys = new(StringComparer.Ordinal) { "CommandMap", "Conditions" };
    private static readonly HashSet<string> CommandKeys = new(StringComparer.Ordinal)
    {
        "Name", "Arguments", "ArgumentNames", "ArgumentFields", "ArgumentReferences", "Unread", "Description"
    };
    private static readonly HashSet<string> ConditionKeys = new(StringComparer.Ordinal) { "Name", "Parameter", "ParameterReference", "Description" };
    private static readonly HashSet<string> FieldKeys = new(StringComparer.Ordinal) { "Name", "Bit", "Width", "Type", "Unread", "Reference" };
    private static readonly HashSet<string> ReferenceKeys = new(StringComparer.Ordinal) { "Kind", "None", "Any", "Whole", "Spawns", "CountedBy", "Hanging" };

    // What the game's definitions keep that an addition has none of
    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["CommandSizes"] = "a command's size is 0xC + 4 for each of its arguments, engine/agentlab.json gives none",
        ["DeletedCommands"] = "engine/agentlab.json only adds commands",
        ["OldNames"] = "an addition has no names from before",
        ["OldFields"] = "an addition has no fields from before",
        ["Deleted"] = "engine/agentlab.json only adds what the game has a class for"
    };

    public static EngineAgentLabAdditions Load(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new EngineAgentLabAdditions(string.Empty, [], [], [new EngineAgentLabProblem($"It doesn't read: {exception.Message}", 0, 0)]);
        }

        return Parse(text);
    }

    public static EngineAgentLabAdditions Parse(string text)
    {
        var sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        var reader = new Reader();
        JObject root;
        try
        {
            using var json = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None };
            var token = JToken.ReadFrom(json, new JsonLoadSettings
            {
                CommentHandling = CommentHandling.Ignore,
                LineInfoHandling = LineInfoHandling.Load,
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
            });
            while (json.Read())
            {
                if (json.TokenType != JsonToken.Comment)
                {
                    return Failed(sha256, new EngineAgentLabProblem("There's more after the file's object", json.LineNumber, json.LinePosition));
                }
            }

            if (token is not JObject read)
            {
                return Failed(sha256, Located(token, "The file isn't a JSON object of CommandMap and Conditions"));
            }

            root = read;
        }
        catch (JsonReaderException exception)
        {
            return Failed(sha256, new EngineAgentLabProblem(WithoutPlace(exception.Message), exception.LineNumber, exception.LinePosition));
        }

        var commands = new List<EngineAgentLabCommand>();
        var conditions = new List<EngineAgentLabCondition>();
        reader.Keys(root, "The file", TopKeys);
        if (reader.Object(root, "CommandMap") is { } commandMap)
        {
            foreach (var entry in commandMap.Properties())
            {
                if (reader.Index(entry, "command") is { } index && reader.AsObject(entry.Value, $"Command {entry.Name}") is { } command)
                {
                    commands.Add(new EngineAgentLabCommand(index, reader.Command(command, entry.Name)) { Token = command });
                }
            }
        }

        if (reader.Object(root, "Conditions") is { } conditionMap)
        {
            foreach (var entry in conditionMap.Properties())
            {
                if (reader.Index(entry, "condition") is { } index && reader.AsObject(entry.Value, $"Condition {entry.Name}") is { } condition)
                {
                    conditions.Add(new EngineAgentLabCondition(index, reader.Condition(condition, entry.Name)) { Token = condition });
                }
            }
        }

        return new EngineAgentLabAdditions(sha256, commands, conditions, reader.Problems);
    }

    public static EngineAgentLabMerge Merge(AgentLabDefs game, EngineAgentLabAdditions additions)
    {
        var problems = new List<EngineAgentLabProblem>(additions.Problems);
        var sizes = game.CommandSizes ?? [];
        var gameCommands = game.CommandMap ?? new Dictionary<string, AgentLabCommandDef>();
        var gameConditions = game.Conditions ?? new Dictionary<string, AgentLabConditionDef>();
        // The game's deleted entries the additions take the place of drop their names
        var replaced = additions.Commands.Where(command => gameCommands.TryGetValue(Key(command.Index), out var gameCommand) && gameCommand.Deleted)
            .Select(command => (Kind: "command", command.Index)).Concat(additions.Conditions
                .Where(condition => gameConditions.TryGetValue(Key(condition.Index), out var gameCondition) && gameCondition.Deleted)
                .Select(condition => (Kind: "condition", condition.Index))).ToHashSet();
        var gameNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, command) in gameCommands.Where(entry => entry.Value != null && !replaced.Contains(("command", ParseKey(entry.Key)))))
        {
            NameOf(gameNames, command.Name, $"the name of command {key}");
            foreach (var old in command.OldNames ?? [])
            {
                NameOf(gameNames, old, $"an old name of command {key} ({command.Name})");
            }
        }

        foreach (var (key, condition) in gameConditions.Where(entry => entry.Value != null && !replaced.Contains(("condition", ParseKey(entry.Key)))))
        {
            NameOf(gameNames, condition.Name, $"the name of condition {key}");
            foreach (var old in condition.OldNames ?? [])
            {
                NameOf(gameNames, old, $"an old name of condition {key} ({condition.Name})");
            }
        }

        var ownNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var command in additions.Commands)
        {
            var at = command.Token;
            var definition = command.Definition;
            if (command.Index >= sizes.Count)
            {
                problems.Add(Located(at, $"Command {command.Index} isn't one of the game's: its size table has commands 0 to {sizes.Count - 1}"));
            }
            else if (gameCommands.TryGetValue(Key(command.Index), out var gameCommand) && gameCommand != null && !gameCommand.Deleted)
            {
                problems.Add(Located(at, $"Index {command.Index} is {gameCommand.Name}'s"));
            }
            else if (SizeOf(sizes[command.Index]) != 0)
            {
                problems.Add(Located(at, $"Index {command.Index} has a size in the game's table, a command of the game's is there"));
            }

            CheckName(problems, at, definition.Name, gameNames, ownNames, $"command {command.Index}");
            CheckArguments(problems, command);
        }

        foreach (var condition in additions.Conditions)
        {
            var at = condition.Token;
            var definition = condition.Definition;
            if (condition.Index > MostConditionIndex)
            {
                problems.Add(Located(at, $"Condition {condition.Index} doesn't fit: a condition's word keeps its index in its low half, 0 to {MostConditionIndex}"));
            }
            else if (gameConditions.TryGetValue(Key(condition.Index), out var gameCondition) && gameCondition != null && !gameCondition.Deleted)
            {
                problems.Add(Located(at, $"Index {condition.Index} is {gameCondition.Name}'s"));
            }

            CheckName(problems, at, definition.Name, gameNames, ownNames, $"condition {condition.Index}");
            CheckParameter(problems, condition);
        }

        if (problems.Count > 0)
        {
            return new EngineAgentLabMerge(null, problems);
        }

        // The game's tables copied, their entries replaced and never changed: the game's definitions are TwinTech's one instance
        var merged = new AgentLabDefs
        {
            CommandSizes = new List<string>(sizes),
            DeletedCommands = game.DeletedCommands == null ? null : new List<int>(game.DeletedCommands),
            CommandMap = new Dictionary<string, AgentLabCommandDef>(gameCommands),
            Conditions = new Dictionary<string, AgentLabConditionDef>(gameConditions)
        };
        foreach (var command in additions.Commands)
        {
            merged.CommandSizes[command.Index] = "0x" + (0xC + 4 * (command.Definition.Arguments?.Count ?? 0)).ToString("X2", CultureInfo.InvariantCulture);
            merged.DeletedCommands?.Remove(command.Index);
            merged.CommandMap[Key(command.Index)] = command.Definition;
        }

        foreach (var condition in additions.Conditions)
        {
            merged.Conditions[Key(condition.Index)] = condition.Definition;
        }

        return new EngineAgentLabMerge(merged, []);
    }

    // Several files' additions merged one after the other into the game's definitions (an engine and the engine changes made on it), each
    // checked against the game's and what the files before it added: every problem named after its file, none merged while there's one
    public static EngineAgentLabMerge Merge(AgentLabDefs game, IReadOnlyList<(string Source, EngineAgentLabAdditions Additions)> files)
    {
        var merged = game;
        var problems = new List<EngineAgentLabProblem>();
        foreach (var (source, additions) in files)
        {
            var result = Merge(merged, additions);
            if (result.Definitions == null)
            {
                problems.AddRange(result.Problems.Select(problem => problem with { Source = source }));
                continue;
            }

            merged = result.Definitions;
        }

        return problems.Count > 0 ? new EngineAgentLabMerge(null, problems) : new EngineAgentLabMerge(merged, []);
    }

    // The merged definitions registered for the compiler, completion and hover (ActionDefinitionsPs2.lab#<hash>, the same name for the same
    // definitions) with their build key (KeyOf); an InvalidDataException when the compiler can't read them, which the checks didn't catch
    public static string Register(AgentLabDefs merged)
    {
        var name = AgentLabDefinitionFiles.Register(LabDefinitionsWriter.Actions(merged, Source), LabDefinitionsWriter.Conditions(merged, Source));
        Keys.GetOrAdd(name, _ => BuildKey(merged));
        return name;
    }

    // The build cache's key of the definitions of a name (agentlab:PS2, ProjectAgentLab.DefinitionsHash): empty for the game's own, BuildKey's
    // for what Register registered, else the name's own hash (definitions registered otherwise)
    public static string KeyOf(string definitionsName)
    {
        var hash = definitionsName.IndexOf('#');
        if (hash < 0)
        {
            return string.Empty;
        }

        return Keys.TryGetValue(definitionsName, out var key) ? key : definitionsName[(hash + 1)..];
    }

    // What the bytes scripts compile to depend on of merged definitions, 12 hex digits of SHA-256: the definitions the compiler reads without
    // the descriptions, which only hovers show, and the names and packed layouts from before, which only make errors. Keyed by the registered
    // name, a command's description changed built every PS2 chunk again (the engine check: 135 chunks, 680 s)
    public static string BuildKey(AgentLabDefs merged)
    {
        // A copy of everything, the game's entries are TwinTech's one instance
        var compiled = System.Text.Json.JsonSerializer.Deserialize<AgentLabDefs>(System.Text.Json.JsonSerializer.Serialize(merged))!;
        foreach (var command in compiled.CommandMap?.Values.OfType<AgentLabCommandDef>() ?? [])
        {
            command.Description = null;
            command.OldNames = null;
            command.OldFields = null;
        }

        foreach (var condition in compiled.Conditions?.Values.OfType<AgentLabConditionDef>() ?? [])
        {
            condition.Description = null;
            condition.OldNames = null;
        }

        var text = LabDefinitionsWriter.Actions(compiled, Source) + LabDefinitionsWriter.Conditions(compiled, Source);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 6).ToLowerInvariant();
    }

    private static void CheckArguments(List<EngineAgentLabProblem> problems, EngineAgentLabCommand command)
    {
        var at = command.Token;
        var definition = command.Definition;
        var arguments = definition.Arguments ?? [];
        var names = definition.ArgumentNames ?? [];
        for (var argument = 0; argument < arguments.Count; argument++)
        {
            if (arguments[argument] is not { } type || !ArgumentTypes.Contains(type))
            {
                problems.Add(Located(Token(at, "Arguments", argument), $"{arguments[argument] ?? "null"} isn't an argument's type: {string.Join(", ", ArgumentTypes)}"));
            }
        }

        if (names.Count > arguments.Count)
        {
            problems.Add(Located(Token(at, "ArgumentNames"), $"{definition.Name} has {names.Count} argument names and {arguments.Count} arguments"));
        }

        var parameterNames = new HashSet<string>(StringComparer.Ordinal);
        for (var argument = 0; argument < names.Count; argument++)
        {
            var name = names[argument];
            if (string.IsNullOrEmpty(name))
            {
                // The writer names it param<n>
                continue;
            }

            if (WhyNotName(name) is { } reason)
            {
                problems.Add(Located(Token(at, "ArgumentNames", argument), $"Argument {argument}'s name {reason}"));
            }
            else if (!parameterNames.Add(name))
            {
                problems.Add(Located(Token(at, "ArgumentNames", argument), $"{definition.Name} has two arguments named {name}"));
            }
        }

        foreach (var unread in definition.Unread ?? [])
        {
            if (unread < 0 || unread >= arguments.Count)
            {
                problems.Add(Located(Token(at, "Unread"), $"Unread argument {unread} isn't one of {definition.Name}'s {arguments.Count}"));
            }
        }

        foreach (var (key, fields) in definition.ArgumentFields ?? [])
        {
            var fieldsAt = Token(at, "ArgumentFields", key);
            if (!TryArgument(key, arguments.Count, out var argument))
            {
                problems.Add(Located(fieldsAt, $"Fields of argument {key}, which {definition.Name} doesn't have"));
                continue;
            }

            if (arguments[argument] is not { } type || !IntTypes.Contains(type))
            {
                problems.Add(Located(fieldsAt, $"Argument {argument} is {arguments[argument]}: only an int32 or hex word is packed"));
            }

            CheckFields(problems, fieldsAt, definition, argument, fields ?? []);
        }

        foreach (var (key, reference) in definition.ArgumentReferences ?? [])
        {
            var referenceAt = Token(at, "ArgumentReferences", key);
            if (!TryArgument(key, arguments.Count, out var argument))
            {
                problems.Add(Located(referenceAt, $"A reference of argument {key}, which {definition.Name} doesn't have"));
                continue;
            }

            if (definition.GetFields(argument) is { Count: > 0 })
            {
                problems.Add(Located(referenceAt, $"Argument {argument} is packed: its fields refer to what they name (their Reference)"));
            }
            else if (arguments[argument] is not { } type || !IntTypes.Contains(type))
            {
                problems.Add(Located(referenceAt, $"Argument {argument} is {arguments[argument]}: only an int32 or hex word refers to something"));
            }
            else if (definition.IsUnread(argument))
            {
                problems.Add(Located(referenceAt, $"Argument {argument} is unread: what the game never reads refers to nothing"));
            }

            CheckReference(problems, referenceAt, definition, reference);
        }
    }

    private static void CheckFields(List<EngineAgentLabProblem> problems, JToken? at, AgentLabCommandDef definition, int argument, List<AgentLabArgumentField> fields)
    {
        var bit = 0;
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var place = 0; place < fields.Count; place++)
        {
            var field = fields[place];
            var fieldAt = Token(at, place) ?? at;
            if (WhyNotName(field.Name) is { } reason)
            {
                problems.Add(Located(fieldAt, $"Field {place} of argument {argument}: its name {reason}"));
            }
            else if (!names.Add(field.Name))
            {
                problems.Add(Located(fieldAt, $"Argument {argument} has two fields named {field.Name}"));
            }

            if (field.Type is not (AgentLabArgumentField.BoolType or AgentLabArgumentField.IntType or AgentLabArgumentField.SignedIntType))
            {
                problems.Add(Located(fieldAt, $"Field {field.Name}'s type is {field.Type ?? "none"}: bool, int or sint"));
            }

            if (field.Width < 1 || field.IsBool && field.Width != 1)
            {
                problems.Add(Located(fieldAt, field.IsBool ? $"Field {field.Name} is a bool, of 1 bit" : $"Field {field.Name} has {field.Width} bits"));
            }

            if (field.Bit != bit)
            {
                problems.Add(Located(fieldAt, $"Field {field.Name} starts at bit {field.Bit}, after the fields before it it's bit {bit}: fields go from bit 0 up"));
            }

            bit = field.Bit + Math.Max(field.Width, 0);
            if (field.Reference is { } reference)
            {
                if (field.IsBool)
                {
                    problems.Add(Located(fieldAt, $"Field {field.Name} is a bool: only an int field refers to something"));
                }
                else if (field.Unread)
                {
                    problems.Add(Located(fieldAt, $"Field {field.Name} is unread: what the game never reads refers to nothing"));
                }

                CheckReference(problems, Token(fieldAt, "Reference") ?? fieldAt, definition, reference);
            }
        }

        if (bit != 32)
        {
            problems.Add(Located(at, $"Argument {argument}'s fields cover {bit} bits, they cover all 32"));
        }
    }

    // A reference of R1's: a kind and values the definitions take, and the counts of a list's slot naming an int parameter or field the
    // command reads
    private static void CheckReference(List<EngineAgentLabProblem> problems, JToken? at, AgentLabCommandDef? definition, AgentLabReferenceDef reference)
    {
        try
        {
            reference.ToSpec();
        }
        catch (InvalidDataException exception)
        {
            problems.Add(Located(at, exception.Message));
            return;
        }

        foreach (var (count, what) in new[] { (reference.CountedBy, "CountedBy"), (reference.Hanging, "Hanging") })
        {
            if (string.IsNullOrEmpty(count))
            {
                continue;
            }

            if (definition == null)
            {
                problems.Add(Located(at, $"A condition's parameter is one value, not a slot of a list ({what})"));
                continue;
            }

            if (WhyNotCount(definition, count) is { } reason)
            {
                problems.Add(Located(at, $"{what} {count} {reason}"));
            }
        }
    }

    // Why a count isn't an int parameter or field the command reads, none when it is
    private static string? WhyNotCount(AgentLabCommandDef definition, string count)
    {
        var dot = count.IndexOf('.');
        var parameter = dot < 0 ? count : count[..dot];
        var argument = definition.ArgumentNames?.IndexOf(parameter) ?? -1;
        if (argument < 0 || argument >= (definition.Arguments?.Count ?? 0))
        {
            return $"names no parameter of {definition.Name}";
        }

        if (definition.IsUnread(argument))
        {
            return "is unread";
        }

        if (dot < 0)
        {
            return definition.GetFields(argument) is { Count: > 0 } ? "is packed, the count is one of its fields (parameter.field)" :
                definition.Arguments![argument] is { } type && IntTypes.Contains(type) ? null : "isn't an int";
        }

        var fieldName = count[(dot + 1)..];
        var field = definition.GetFields(argument)?.Find(candidate => candidate.Name == fieldName);
        if (field == null)
        {
            return $"names no field of {parameter}";
        }

        return field.Unread ? "is unread" : field.IsBool ? "is a bool, not an int" : null;
    }

    private static void CheckParameter(List<EngineAgentLabProblem> problems, EngineAgentLabCondition condition)
    {
        var at = condition.Token;
        var definition = condition.Definition;
        if (!string.IsNullOrEmpty(definition.Parameter) && WhyNotName(definition.Parameter) is { } reason)
        {
            problems.Add(Located(Token(at, "Parameter") ?? at, $"The parameter's name {reason}"));
        }

        if (definition.ParameterReference is not { } reference)
        {
            return;
        }

        var referenceAt = Token(at, "ParameterReference") ?? at;
        if (string.IsNullOrEmpty(definition.Parameter))
        {
            problems.Add(Located(referenceAt, $"{definition.Name} reads no parameter (none is named), there's nothing to refer to anything"));
        }

        CheckReference(problems, referenceAt, null, reference);
    }

    private static void CheckName(List<EngineAgentLabProblem> problems, JToken? at, string? name, Dictionary<string, string> gameNames,
        Dictionary<string, string> ownNames, string what)
    {
        var nameAt = Token(at, "Name") ?? at;
        if (WhyNotName(name) is { } reason)
        {
            problems.Add(Located(nameAt, $"The name of {what} {reason}"));
            return;
        }

        if (gameNames.TryGetValue(name!, out var game))
        {
            problems.Add(Located(nameAt, $"{name} is {game}"));
        }
        else if (ownNames.TryGetValue(name!, out var own))
        {
            problems.Add(Located(nameAt, $"{name} is {own}'s name too"));
        }
        else
        {
            ownNames[name!] = what;
        }
    }

    // Why a text isn't a name the definitions can declare: an identifier of plain ASCII the lexer doesn't take for a keyword
    private static string? WhyNotName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "is missing";
        }

        if (!AgentLabLexer.IsIdentifier(name) || !name.All(char.IsAscii))
        {
            return $"{name} isn't an identifier (ASCII letters, digits and underscores, not starting with a digit)";
        }

        return AgentLabLexer.IsReservedKeyword(name) ? $"{name} is a word of the language" : null;
    }

    private static void NameOf(Dictionary<string, string> names, string? name, string what)
    {
        if (!string.IsNullOrEmpty(name))
        {
            names.TryAdd(name, what);
        }
    }

    private static bool TryArgument(string key, int count, out int argument)
    {
        return int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out argument) && argument < count;
    }

    private static int ParseKey(string key) => int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : -1;

    private static string Key(int index) => index.ToString(CultureInfo.InvariantCulture);

    // The game's sizes are hex, 0x optional (LabDefinitionsWriter's reading)
    private static int SizeOf(string? size)
    {
        var digits = size?.Trim() ?? string.Empty;
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            digits = digits[2..];
        }

        return int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    private static JToken? Token(JToken? token, params object[] path)
    {
        var current = token;
        foreach (var step in path)
        {
            current = step switch
            {
                string key when current is JObject json => json[key],
                int index when current is JArray array && index < array.Count => array[index],
                _ => null
            };
        }

        return current;
    }

    private static EngineAgentLabProblem Located(JToken? token, string message)
    {
        return token is IJsonLineInfo { } info && info.HasLineInfo()
            ? new EngineAgentLabProblem(message, info.LineNumber, info.LinePosition)
            : new EngineAgentLabProblem(message, 0, 0);
    }

    private static EngineAgentLabAdditions Failed(string sha256, EngineAgentLabProblem problem) => new(sha256, [], [], [problem]);

    // Newtonsoft ends its messages with where they are, which the problem has
    private static string WithoutPlace(string message)
    {
        var place = message.IndexOf(" Path '", StringComparison.Ordinal);
        if (place < 0)
        {
            place = message.IndexOf(", line ", StringComparison.Ordinal);
        }

        return place < 0 ? message : message[..place].TrimEnd('.', ',') + ".";
    }

    // Reads the file's objects into the definitions' classes, every problem with where it is
    private sealed class Reader
    {
        public List<EngineAgentLabProblem> Problems { get; } = [];

        public void Keys(JObject json, string what, HashSet<string> allowed)
        {
            foreach (var property in json.Properties())
            {
                if (allowed.Contains(property.Name))
                {
                    continue;
                }

                Problems.Add(Located(property, Refused.TryGetValue(property.Name, out var why)
                    ? $"{what} has {property.Name}: {why}"
                    : $"{what} has {property.Name}, which isn't one of {string.Join(", ", allowed)}"));
            }
        }

        public JObject? Object(JObject json, string key) => json[key] is { Type: not JTokenType.Null } value ? AsObject(value, key) : null;

        public JObject? AsObject(JToken token, string what)
        {
            if (token is JObject json)
            {
                return json;
            }

            Problems.Add(Located(token, $"{what} isn't an object"));
            return null;
        }

        public int? Index(JProperty entry, string kind)
        {
            if (int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && entry.Name == Key(index))
            {
                return index;
            }

            Problems.Add(Located(entry, $"A {kind}'s key is its index, a number: {entry.Name} isn't one"));
            return null;
        }

        public AgentLabCommandDef Command(JObject json, string key)
        {
            Keys(json, $"Command {key}", CommandKeys);
            return new AgentLabCommandDef
            {
                Name = String(json, "Name"),
                Arguments = Strings(json, "Arguments"),
                ArgumentNames = Strings(json, "ArgumentNames"),
                ArgumentFields = FieldLists(json, "ArgumentFields"),
                ArgumentReferences = References(json, "ArgumentReferences"),
                Unread = Ints(json, "Unread"),
                Description = String(json, "Description")
            };
        }

        public AgentLabConditionDef Condition(JObject json, string key)
        {
            Keys(json, $"Condition {key}", ConditionKeys);
            return new AgentLabConditionDef
            {
                Name = String(json, "Name"),
                Parameter = String(json, "Parameter"),
                ParameterReference = json["ParameterReference"] is { Type: not JTokenType.Null } reference ? Reference(reference, "ParameterReference") : null,
                Description = String(json, "Description")
            };
        }

        private string? String(JObject json, string key)
        {
            var token = json[key];
            switch (token)
            {
                case null or { Type: JTokenType.Null }:
                    return null;
                case JValue { Type: JTokenType.String } value:
                    return (string?)value.Value;
                default:
                    Problems.Add(Located(token, $"{key} is text"));
                    return null;
            }
        }

        private List<string>? Strings(JObject json, string key)
        {
            if (json[key] is not { Type: not JTokenType.Null } token)
            {
                return null;
            }

            if (token is not JArray array)
            {
                Problems.Add(Located(token, $"{key} is a list of text"));
                return null;
            }

            // TwinTech's lists keep a missing name or type as null, which the checks and the writer take
            var strings = new List<string>();
            foreach (var item in array)
            {
                if (item is JValue { Type: JTokenType.String or JTokenType.Null } value)
                {
                    strings.Add((string)value.Value!);
                    continue;
                }

                Problems.Add(Located(item, $"{key} is a list of text"));
                strings.Add(null!);
            }

            return strings;
        }

        private List<int>? Ints(JObject json, string key)
        {
            if (json[key] is not { Type: not JTokenType.Null } token)
            {
                return null;
            }

            if (token is not JArray array)
            {
                Problems.Add(Located(token, $"{key} is a list of argument indexes"));
                return null;
            }

            var ints = new List<int>();
            foreach (var item in array)
            {
                if (item.Type == JTokenType.Integer && (long)item is >= 0 and <= int.MaxValue)
                {
                    ints.Add((int)(long)item);
                    continue;
                }

                Problems.Add(Located(item, $"{key} is a list of argument indexes"));
            }

            return ints;
        }

        private Dictionary<string, List<AgentLabArgumentField>>? FieldLists(JObject json, string key)
        {
            if (Object(json, key) is not { } byArgument)
            {
                return null;
            }

            var fieldLists = new Dictionary<string, List<AgentLabArgumentField>>(StringComparer.Ordinal);
            foreach (var entry in byArgument.Properties())
            {
                if (entry.Value is not JArray array)
                {
                    Problems.Add(Located(entry, $"{key} {entry.Name} is a list of fields"));
                    continue;
                }

                var fields = new List<AgentLabArgumentField>();
                foreach (var item in array)
                {
                    if (AsObject(item, $"A field of {key} {entry.Name}") is { } field)
                    {
                        fields.Add(Field(field));
                    }
                }

                fieldLists[entry.Name] = fields;
            }

            return fieldLists;
        }

        private AgentLabArgumentField Field(JObject json)
        {
            Keys(json, "A field", FieldKeys);
            return new AgentLabArgumentField
            {
                Name = String(json, "Name"),
                Bit = Int(json, "Bit"),
                Width = Int(json, "Width"),
                Type = String(json, "Type"),
                Unread = Bool(json, "Unread"),
                Reference = json["Reference"] is { Type: not JTokenType.Null } reference ? Reference(reference, "Reference") : null
            };
        }

        private Dictionary<string, AgentLabReferenceDef>? References(JObject json, string key)
        {
            if (Object(json, key) is not { } byArgument)
            {
                return null;
            }

            var references = new Dictionary<string, AgentLabReferenceDef>(StringComparer.Ordinal);
            foreach (var entry in byArgument.Properties())
            {
                if (Reference(entry.Value, $"{key} {entry.Name}") is { } reference)
                {
                    references[entry.Name] = reference;
                }
            }

            return references;
        }

        private AgentLabReferenceDef? Reference(JToken token, string what)
        {
            if (AsObject(token, what) is not { } json)
            {
                return null;
            }

            Keys(json, what, ReferenceKeys);
            return new AgentLabReferenceDef
            {
                Kind = String(json, "Kind"),
                None = Number(json, "None"),
                Any = Number(json, "Any"),
                Whole = Bool(json, "Whole"),
                Spawns = Bool(json, "Spawns"),
                CountedBy = String(json, "CountedBy"),
                Hanging = String(json, "Hanging")
            };
        }

        // The definitions keep a reference's numbers as text ("0xFF", "-1"); a plain JSON number is taken as its decimal text
        private string? Number(JObject json, string key)
        {
            return json[key] is { Type: JTokenType.Integer } number ? ((long)number).ToString(CultureInfo.InvariantCulture) : String(json, key);
        }

        private int Int(JObject json, string key)
        {
            var token = json[key];
            if (token is { Type: JTokenType.Integer } && (long)token is >= int.MinValue and <= int.MaxValue)
            {
                return (int)(long)token;
            }

            Problems.Add(Located(token ?? json, token == null ? $"A field has no {key}" : $"{key} is a whole number"));
            return 0;
        }

        private bool Bool(JObject json, string key)
        {
            var token = json[key];
            if (token is null or { Type: JTokenType.Null })
            {
                return false;
            }

            if (token.Type == JTokenType.Boolean)
            {
                return (bool)token;
            }

            Problems.Add(Located(token, $"{key} is true or false"));
            return false;
        }
    }
}
