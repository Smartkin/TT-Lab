using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Twinsanity.AgentLab.AbstractSyntaxTree;
using Twinsanity.AgentLab.SymbolTable;
using Twinsanity.Libraries;

namespace Twinsanity.AgentLab;

/// <summary>
/// The definitions the compiler, completion and hover read by name: the files TwinTech embeds (ActionDefinitionsPs2.lab,
/// ActionDefinitionsXbox.lab and the ConditionDefinitions.lab both go with) and definitions registered while running (a
/// project's PS2 definitions with what its engine changes add). A registered name carries a hash of its texts, so changed
/// definitions are a name the parsed definitions' caches never had, and the same texts registered again are the same name
/// </summary>
public static class AgentLabDefinitionFiles
{
    private const string EmbeddedConditions = "ConditionDefinitions.lab";
    private const string RegisteredActions = "ActionDefinitionsPs2.lab";

    private static readonly ConcurrentDictionary<string, string> Texts = new();
    // The conditions a registered name of commands goes with
    private static readonly ConcurrentDictionary<string, string> PairedConditions = new();

    /// <summary>
    /// Registers commands with the conditions they go with. Registered definitions stay for as long as the program runs
    /// </summary>
    /// <param name="actionsText">The commands' definitions, as <see cref="LabDefinitionsWriter.Actions"/> writes them</param>
    /// <param name="conditionsText">The conditions' definitions, as <see cref="LabDefinitionsWriter.Conditions"/> writes them</param>
    /// <returns>The name to compile, complete and hover with: <c>ActionDefinitionsPs2.lab#</c> and 12 hex digits of both
    /// texts' SHA-256, so other conditions are another name too</returns>
    /// <exception cref="InvalidDataException">A text isn't definitions the compiler can read, or the two don't go together (a
    /// name defined twice), which every script compiled with them would fail on</exception>
    public static string Register(string actionsText, string conditionsText)
    {
        ArgumentNullException.ThrowIfNull(actionsText);
        ArgumentNullException.ThrowIfNull(conditionsText);
        var actionsHash = SHA256.HashData(Encoding.UTF8.GetBytes(actionsText));
        var conditionsHash = SHA256.HashData(Encoding.UTF8.GetBytes(conditionsText));
        var conditionsName = EmbeddedConditions + "#" + Hex(conditionsHash);
        var name = RegisteredActions + "#" + Hex(SHA256.HashData(Concat(actionsHash, conditionsHash)));
        if (PairedConditions.ContainsKey(name))
        {
            Keep(conditionsName, conditionsText);
            Keep(name, actionsText);
            return name;
        }

        var (actions, conditions) = Check(actionsText, conditionsText);
        Keep(conditionsName, conditionsText);
        Keep(name, actionsText);
        // the trees the check read are what a compile would read again
        AgentLabSymbolTableBuilder.KeepDefinitions(conditionsName, conditions);
        AgentLabSymbolTableBuilder.KeepDefinitions(name, actions);
        PairedConditions.TryAdd(name, conditionsName);
        return name;
    }

    /// <summary>
    /// The text of definitions by their name: a registered one's, else the embedded file's
    /// </summary>
    /// <exception cref="FileNotFoundException">Nothing is registered or embedded of the name</exception>
    public static string ReadText(string name)
    {
        if (Texts.TryGetValue(name, out var text))
        {
            return text;
        }

        if (name.Contains('#'))
        {
            throw new FileNotFoundException($"No AgentLab definitions are registered as {name}", name);
        }

        return EmbeddedFiles.ReadText(name);
    }

    /// <summary>
    /// The name of the conditions that go with commands: a registered name's own, ConditionDefinitions.lab for the embedded
    /// commands and any other name
    /// </summary>
    public static string ConditionsFor(string actionsName)
    {
        return actionsName != null && PairedConditions.TryGetValue(actionsName, out var conditions) ? conditions : EmbeddedConditions;
    }

    // What every compile of a script would fail on fails here instead: each text reads as definitions of its kind, and the two
    // make a symbol table (no name defined twice)
    private static (IAgentLabTreeNode Actions, IAgentLabTreeNode Conditions) Check(string actionsText, string conditionsText)
    {
        var actions = Parse(actionsText, "commands");
        var conditions = Parse(conditionsText, "conditions");
        if (actions is not ActionDefinitionListNode)
        {
            throw new InvalidDataException("The commands' definitions don't define commands");
        }

        if (conditions is not ConditionDefinitionListNode)
        {
            throw new InvalidDataException("The conditions' definitions don't define conditions");
        }

        try
        {
            new AgentLabSymbolTableBuilder().BuildBuiltInTypes().BuildFromAst(actions).BuildFromAst(conditions);
        }
        catch (Exception exception)
        {
            throw new InvalidDataException($"The commands and conditions don't go together: {exception.Message}", exception);
        }

        return (actions, conditions);
    }

    private static IAgentLabTreeNode Parse(string text, string kind)
    {
        try
        {
            using var parser = new AgentLabParser(new AgentLabLexer(text));
            return parser.Parse();
        }
        catch (AgentLabSyntaxException exception)
        {
            throw new InvalidDataException($"The {kind}' definitions don't read at line {exception.Line}, column {exception.Column}: {exception.Message}", exception);
        }
        catch (Exception exception)
        {
            throw new InvalidDataException($"The {kind}' definitions don't read: {exception.Message}", exception);
        }
    }

    private static void Keep(string name, string text)
    {
        // 48 bits of SHA-256 two texts would have to share
        if (Texts.GetOrAdd(name, text) != text)
        {
            throw new InvalidOperationException($"Other AgentLab definitions are registered as {name}");
        }
    }

    private static byte[] Concat(byte[] first, byte[] second)
    {
        var both = new byte[first.Length + second.Length];
        first.CopyTo(both, 0);
        second.CopyTo(both, first.Length);
        return both;
    }

    private static string Hex(byte[] hash)
    {
        return Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
    }
}
