using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Twinsanity.AgentLab.Syntax;

// The values written at a script's places and its consts
public static partial class BehaviourEdits
{
    private static readonly Regex TaggedLiteral = new(@"^(Float|Int|Angle)\(\s*(.*?)\s*\)$", RegexOptions.CultureInvariant | RegexOptions.Singleline);
    private static readonly Regex AnyTaggedLiteral = new(@"^(Float|Int|Angle|Prop|Raw)\(.*\)$", RegexOptions.CultureInvariant | RegexOptions.Singleline);
    private static readonly string[] AssignerFieldOrder =
    {
        nameof(TwinsanityInterchange.Common.AgentLab.TwinBehaviourAssigner.AssignType), nameof(TwinsanityInterchange.Common.AgentLab.TwinBehaviourAssigner.RefListIndex),
        nameof(TwinsanityInterchange.Common.AgentLab.TwinBehaviourAssigner.AssignLocality), nameof(TwinsanityInterchange.Common.AgentLab.TwinBehaviourAssigner.AssignStatus),
        nameof(TwinsanityInterchange.Common.AgentLab.TwinBehaviourAssigner.AssignPreference)
    };

    /// <summary>
    /// Writes a value at a place of the script (<see cref="ValueSite"/>) the way the decompiler writes it there (<see cref="ValueSlot.Format"/>),
    /// what the place takes read with the definitions the script was read with: a const's name as it is where the place takes consts of the
    /// const's kind, else the value formatted for the place. What leaving the value out compiles to is left out the decompiler's way (a field
    /// of 0, false or its none leaves its braces, a window of 0, an else body's threshold of 0.5, the weight of its threshold, restart false,
    /// an assigner's RefListIndex of none), and null leaves a value out that can be (a packet's data not given, a statement taken out)
    /// </summary>
    /// <exception cref="AgentLabEditException">The script hasn't the place, the value doesn't read for it, a const of another kind or where
    /// the compiler takes none, or null for what can't be left out</exception>
    public static ScriptChange SetValue(AgentLabScript script, ValueSite site, string value)
    {
        var editing = new Editing(script);
        var found = ValueSites.Find(editing.Script, site) ?? throw new AgentLabEditException($"The script has no {site}");
        var slot = ValueSites.SlotOf(editing.Script, site) ?? UntypedSlot(editing.Script, site, found);
        var text = ValueFor(editing.Script, site, slot, value);
        var description = text == null ? $"Took {slot.Name} out" : $"Set {slot.Name} to {text}";
        if (text == found.Text)
        {
            return editing.Finish(description);
        }

        ScriptChange change;
        switch (site.Kind)
        {
            case ValueSiteKind.Argument:
            case ValueSiteKind.ConditionParameter:
            case ValueSiteKind.Comparison:
            case ValueSiteKind.Const:
                change = Replaced(editing, found.Span, text);
                break;
            case ValueSiteKind.Field:
                change = SetField(editing, found, site, text);
                break;
            case ValueSiteKind.Threshold:
                change = SetBodyValue(script, site.State, site.Body, BodyValue.Threshold, text);
                break;
            case ValueSiteKind.Window:
                change = SetBodyValue(script, site.State, site.Body, BodyValue.Window, text);
                break;
            case ValueSiteKind.Weight:
                change = SetBodyValue(script, site.State, site.Body, BodyValue.Weight, text);
                break;
            case ValueSiteKind.Restart:
                change = SetRestart(script, site.State, site.Body, text == "true");
                break;
            case ValueSiteKind.PacketSetting:
                change = SetPacketValue(script, site.Packet, PacketBlock.Settings, site.Name, text);
                break;
            case ValueSiteKind.PacketData:
                change = SetPacketValue(script, site.Packet, PacketBlock.Data, site.Name, text);
                break;
            case ValueSiteKind.AssignerField:
                change = SetAssignerField(editing, site.Assigner, site.Name, text);
                break;
            case ValueSiteKind.Priority:
                change = SetPriority(script, text == null ? null : int.Parse(text, CultureInfo.InvariantCulture));
                break;
            case ValueSiteKind.GraphPriority:
                change = SetGraphPriority(script, text == null ? null : int.Parse(text, CultureInfo.InvariantCulture));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(site), site, "Not a place a value is written at");
        }

        // A const's name is the compiler's to take there: what it refuses that the slot's kinds don't tell (a value past the place's range)
        if (text != null && site.Kind != ValueSiteKind.Const && script.Behaviour.FindConst(text) != null)
        {
            CheckCompiles(script, change, $"{text} can't go at {slot.Name}");
        }

        if (site.Kind == ValueSiteKind.Const)
        {
            CheckUses(script, site.Name, text, change);
        }

        return change.WithDescription(description);
    }

    /// <summary>
    /// Writes the value of the const a place names in its place (a pin unwired from a const node), so what the game does stays: the const's
    /// value (<see cref="ConstValue"/>, through the consts it names) as <see cref="SetValue"/> writes it there (a tagged literal of the place's
    /// tag as its value, Float(2.5) as 2.5; what leaving it out compiles to left out, a field of 0 out of its braces), an operation in
    /// parentheses
    /// </summary>
    /// <exception cref="AgentLabEditException">The place doesn't name a const of the script</exception>
    public static ScriptChange WriteConstValue(AgentLabScript script, ValueSite site)
    {
        var editing = new Editing(script);
        var written = ValueSites.TextOf(editing.Script, site);
        if (written == null || editing.Behaviour.FindConst(written) is not { } constant)
        {
            throw new AgentLabEditException($"{site} names no const of the script");
        }

        var slot = ValueSites.SlotOf(editing.Script, site);
        var text = ConstValueFor(ConstValue(editing.Script, constant.Name) ?? constant.ValueText.Trim(), slot);
        var description = $"Wrote {constant.Name}'s value at {slot?.Name ?? site.ToString()}";
        if (slot != null && slot.Kind != AgentLabValueKind.Expression && slot.Format(text, out _) != null)
        {
            return SetValue(script, site, text).WithDescription(description);
        }

        var found = ValueSites.Find(editing.Script, site);
        return (site.Kind == ValueSiteKind.Field ? SetField(editing, found, site, text) : Replaced(editing, found.Span, text)).WithDescription(description);
    }

    /// <summary>
    /// The value a const holds as it's written, through the consts it names (<c>const B = A;</c> holds A's value); null for no const of the
    /// name and for consts naming each other round
    /// </summary>
    public static string ConstValue(AgentLabScript script, string name)
    {
        var behaviour = script?.Behaviour;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (behaviour?.FindConst(name) is { } constant && seen.Add(name))
        {
            var value = constant.ValueText.Trim();
            if (behaviour.FindConst(value) == null)
            {
                return value;
            }

            name = value;
        }

        return null;
    }

    /// <summary>
    /// What kind of value a const holds (<see cref="ConstValue"/>), by what its value is written as: an integer an
    /// <see cref="AgentLabValueKind.Int"/> (in hex a <see cref="AgentLabValueKind.Hex"/>), a float a <see cref="AgentLabValueKind.Float"/>, true or
    /// false a <see cref="AgentLabValueKind.Bool"/>, an enum's value an <see cref="AgentLabValueKind.Enum"/> (<paramref name="enumName"/> which),
    /// a tagged literal its tag's (Float(x), Int(x), Angle(x)), an operation of numbers an Int or a Float; null for what's none of them
    /// </summary>
    public static AgentLabValueKind? ConstKind(AgentLabScript script, string name, out string enumName)
    {
        enumName = null;
        return ConstValue(script, name) is { } value ? KindOfValue(script, value, out enumName) : null;
    }

    /// <summary>
    /// Whether the const's value is a tagged literal (<c>Float(x)</c>, <c>Int(x)</c>, <c>Angle(x)</c>, <c>Prop(n)</c>, <c>Raw(0x...)</c>),
    /// through the consts it names: the compiler takes one only where a tagged argument goes, never where a plain value does
    /// </summary>
    public static bool IsTaggedConst(AgentLabScript script, string name)
    {
        return ConstValue(script, name) is { } value && AnyTaggedLiteral.IsMatch(value);
    }

    /// <summary>
    /// The places of the script where its values name the const: every name of it in what's written at a value's place (an argument, a
    /// field, a condition's parameter, a body's value, a packet's setting or data, an assigner's field, another const's value), not at a
    /// place that refers to something (a name there is a reference), in the text's order
    /// </summary>
    public static IReadOnlyList<(ValueSite Site, TextSpan Span)> ConstUses(AgentLabScript script, string name)
    {
        var uses = new List<(ValueSite Site, TextSpan Span)>();
        if (script?.Behaviour == null || string.IsNullOrEmpty(name))
        {
            return uses;
        }

        foreach (var (site, span) in ValueSites.Written(script))
        {
            if (IsReference(script, site) || (site.Kind == ValueSiteKind.Const && site.Name == name))
            {
                continue;
            }

            var text = script.Text.Substring(span.Start, span.Length);
            if (!text.Contains(name, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var token in AgentLabLexer.Tokenize(text).Tokens)
            {
                if (token.Type == AgentLabToken.TokenType.Identifier && token.GetValue<string>() == name)
                {
                    uses.Add((site, new TextSpan(span.Start + token.Start, token.Length)));
                }
            }
        }

        return uses;
    }

    /// <summary>
    /// Declares a const: <c>const NAME = value;</c> after the last const, the first one before what comes after the starter
    /// </summary>
    /// <exception cref="AgentLabEditException">The name can't be a const's (<see cref="WhyNotConstName"/>) or the value doesn't read</exception>
    public static ScriptChange AddConst(AgentLabScript script, string name, string value, string actionDefinitionsFile)
    {
        var editing = new Editing(script);
        var reasons = WhyNotConstName(script, name, actionDefinitionsFile);
        if (reasons.Count > 0)
        {
            throw new AgentLabEditException($"A const can't be named {name}: {string.Join("; ", reasons)}");
        }

        CheckExpression(value, $"{name}'s value");
        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour));
        var lines = editing.Lines;
        var behaviour = editing.Behaviour;
        var edits = editing.NewEdits();
        var line = AgentLabFormat.ConstDeclaration(name, value.Trim());
        if (behaviour.Consts.Count > 0)
        {
            var consts = ItemsOf(lines, behaviour.Consts.Select(constant => constant.Span));
            Insert(edits, lines, consts, consts.Count, lines.Indent(lines.Of(behaviour.Consts[^1].Span.Start)) + line + lines.NewLine, NoSeparators,
                lines.Of(behaviour.CloseBrace.Start));
        }
        else
        {
            InsertMember(edits, lines, behaviour, member => behaviour.Starter == null || member != behaviour.Starter.Span, new[] { new FormattedLine(0, line) });
        }

        editing.Apply(edits);
        return editing.Finish($"Added const {name}");
    }

    /// <summary>
    /// Renames the const where it's declared and wherever a value names it (<see cref="ConstUses"/>)
    /// </summary>
    /// <exception cref="AgentLabEditException">The new name can't be a const's (<see cref="WhyNotConstName"/>)</exception>
    public static ScriptChange RenameConst(AgentLabScript script, string name, string newName, string actionDefinitionsFile)
    {
        var editing = new Editing(script);
        var constant = ConstNamed(editing.Behaviour, name);
        var description = $"Renamed const {name} to {newName}";
        if (newName == name)
        {
            return editing.Finish(description);
        }

        var reasons = WhyNotConstName(script, newName, actionDefinitionsFile, name);
        if (reasons.Count > 0)
        {
            throw new AgentLabEditException($"{name} can't be renamed to {newName}: {string.Join("; ", reasons)}");
        }

        var edits = editing.NewEdits();
        edits.Replace(constant.NameSpan, newName);
        foreach (var (_, span) in ConstUses(editing.Script, name))
        {
            edits.Replace(span, newName);
        }

        editing.Apply(edits);
        return editing.Finish(description);
    }

    /// <summary>
    /// Sets the const's value as it's written
    /// </summary>
    /// <exception cref="AgentLabEditException">The value doesn't read, or isn't one a place using the const takes (another kind of value, one
    /// past its range): the compiler's reason for the first</exception>
    public static ScriptChange SetConstValue(AgentLabScript script, string name, string value)
    {
        var editing = new Editing(script);
        var constant = ConstNamed(editing.Behaviour, name);
        CheckExpression(value, $"{name}'s value");
        var change = Replaced(editing, constant.ValueSpan, value.Trim());
        CheckUses(script, name, value.Trim(), change);
        return change.WithDescription($"Set const {name} to {value.Trim()}");
    }

    /// <summary>
    /// Takes the const out and writes its value (<see cref="ConstValue"/>, through the consts it names) wherever a value names it: a value
    /// that's the const alone as <see cref="WriteConstValue"/> writes it, one it's a part of in parentheses where it's more than a word
    /// </summary>
    public static ScriptChange RemoveConst(AgentLabScript script, string name)
    {
        var constant = ConstNamed(new Editing(script).Behaviour, name);
        var value = ConstValue(script, name) ?? constant.ValueText.Trim();
        var current = script;
        ScriptChange change = null;
        // A use at a time, the uses after it moved by what it wrote
        while (ConstUses(current, name) is { Count: > 0 } uses)
        {
            var (site, span) = uses[0];
            var step = ValueSites.SpanOf(current, site) == span
                ? WriteConstValue(current, site)
                : Replaced(new Editing(current), span, IsOneWord(value) ? value : $"({value})");
            change = change == null ? step : change.Then(step);
            current = step.NewScript;
        }

        var editing = new Editing(current);
        var lines = editing.Lines;
        var members = BehaviourBlock(editing.Behaviour).Members;
        var removal = editing.NewEdits();
        Remove(removal, lines, ItemsOf(lines, members), members.ToList().IndexOf(ConstNamed(editing.Behaviour, name).Span));
        editing.Apply(removal);
        var removed = editing.Finish(string.Empty);
        return (change == null ? removed : change.Then(removed)).WithDescription($"Removed const {name}");
    }

    // What's written at a place for the value given: a const's name as it is, the value formatted for the place, null where leaving it out
    // compiles to the same
    private static string ValueFor(AgentLabScript script, ValueSite site, ValueSlot slot, string value)
    {
        if (value == null)
        {
            return slot.IsOptional ? null : throw new AgentLabEditException($"{slot.Name} needs a value");
        }

        var trimmed = value.Trim();
        if (script.Behaviour.FindConst(trimmed) != null && site.Kind != ValueSiteKind.Const)
        {
            if (!slot.TakesConstants)
            {
                throw new AgentLabEditException(slot.WhyNoConstants);
            }

            if (slot.Kind != AgentLabValueKind.Expression && !Fits(script, trimmed, slot, out var why))
            {
                throw new AgentLabEditException(why);
            }

            return trimmed;
        }

        var text = slot.Format(trimmed, out var reason) ?? throw new AgentLabEditException(reason);
        // The decompiler leaves out what leaving out compiles to, but the priority it always writes
        return slot.IsOptional && slot.DefaultValue != null && site.Kind != ValueSiteKind.Priority && slot.SameValue(text, slot.DefaultValue) ? null : text;
    }

    private static void CheckExpression(string value, string what)
    {
        var fragment = AgentLabFragment.Parse(FragmentKind.Expression, value ?? string.Empty);
        if (fragment.Error != null)
        {
            throw new AgentLabEditException($"{what} {value} doesn't read, {fragment.Error}");
        }

        if (HasComment(value))
        {
            throw new AgentLabEditException($"{what} {value} has a comment, it would take in what's after it");
        }
    }

    // A place the definitions don't tell of: a command's or condition's they don't have takes any value, one of theirs is refused saying why
    private static ValueSlot UntypedSlot(AgentLabScript script, ValueSite site, ValueSites.Found found)
    {
        var definitions = AgentLabDefinitions.Of(script);
        if (site.Kind is ValueSiteKind.Argument or ValueSiteKind.Field && definitions.FindCommand(found.Command.Name) is { } command)
        {
            if (command.Arguments.Count != found.Command.Arguments.Count)
            {
                throw new AgentLabEditException($"{command.Name} takes {command.Arguments.Count} arguments, it's written with {found.Command.Arguments.Count}");
            }

            throw new AgentLabEditException($"Parameter {command.Arguments[site.Argument].Name} of {command.Name} has no field {site.Field} scripts write");
        }

        return new ValueSlot(site.Field ?? site.Name ?? site.Kind.ToString(), AgentLabValueKind.Expression);
    }

    // Whether a const goes where the slot is: the same kind of value, an enum's of the same enum, a tagged literal's only where a tagged
    // argument goes
    private static bool Fits(AgentLabScript script, string name, ValueSlot slot, out string why)
    {
        why = null;
        var kind = ConstKind(script, name, out var enumName);
        if (kind != slot.Kind || (kind == AgentLabValueKind.Enum && enumName != slot.EnumName))
        {
            why = $"{name} is {Described(kind, enumName)}, {slot.Name} takes {Described(slot.Kind, slot.EnumName)}";
            return false;
        }

        if (IsTaggedConst(script, name) && slot.PropertyForm != AgentLabPropertyForm.Prop)
        {
            why = $"{name} is a tagged {(kind == AgentLabValueKind.Int ? "integer" : kind == AgentLabValueKind.Angle ? "angle" : "float")}, {slot.Name} takes a plain number";
            return false;
        }

        return true;
    }

    // A const's value goes everywhere the const is used: what the compiler finds wrong at a use (another kind of value, one past the
    // place's range) refuses it, the first said with its line. What's wrong with the value itself (a name nothing has) is the code's to tell
    private static void CheckUses(AgentLabScript script, string name, string value, ScriptChange change)
    {
        if (ConstUses(script, name).Count == 0)
        {
            return;
        }

        // The compiler tells a command's or condition's error anywhere in it (a field's at its name)
        var uses = ConstUses(change.NewScript, name).Select(use => ValueSites.Find(change.NewScript, use.Site) switch
        {
            { Command: { } command } when use.Site.Kind is ValueSiteKind.Argument or ValueSiteKind.Field => command.Span,
            { Body.Condition: { } condition } when use.Site.Kind == ValueSiteKind.ConditionParameter => condition.CallSpan,
            _ => ValueSites.SpanOf(change.NewScript, use.Site) ?? use.Span
        }).ToList();
        CheckCompiles(script, change, $"{name} can't be {value}, where it's used",
            error => uses.Any(use => error.Offset < use.End && use.Start < error.Offset + Math.Max(error.Length, 1)), true);
    }

    // What the compiler finds wrong with the change that it didn't with the script (of what's asked about) refuses it, the first said
    private static void CheckCompiles(AgentLabScript script, ScriptChange change, string what, Func<AgentLabDiagnostic, bool> isAbout = null, bool sayLine = false)
    {
        var before = AgentLabCompiler.Diagnose(script.Text, script.ActionDefinitionsFile).Errors.Select(error => error.Message).ToList();
        foreach (var error in AgentLabCompiler.Diagnose(change.NewText, change.NewScript.ActionDefinitionsFile).Errors)
        {
            if (!before.Remove(error.Message) && isAbout?.Invoke(error) != false)
            {
                throw new AgentLabEditException(sayLine ? $"{what}: {error.Message} (line {error.Line})" : $"{what}: {error.Message}");
            }
        }
    }

    // A value kind in the words the compiler's errors and the canvas say it in (AgentLabSymbolTableNodeVisitor.Described, see there)
    private static string Described(AgentLabValueKind? kind, string enumName)
    {
        return kind switch
        {
            AgentLabValueKind.Float => "a float",
            AgentLabValueKind.Int => "an integer",
            AgentLabValueKind.Hex => "a hex word",
            AgentLabValueKind.Bool => "true or false",
            AgentLabValueKind.Angle => "an angle",
            AgentLabValueKind.Enum => $"a value of {enumName}",
            AgentLabValueKind.Reference => "a reference",
            null => "a value of no kind",
            _ => $"a {kind.ToString()!.ToLowerInvariant()}"
        };
    }

    // A const's value as a place has it written where the place is the const alone: a tagged literal of the place's tag as its value, a
    // value the place writes otherwise as the place writes it, the rest as it's written
    private static string ConstValueFor(string value, ValueSlot slot)
    {
        if (slot != null && TaggedLiteral.Match(value) is { Success: true } tagged && TagOf(tagged.Groups[1].Value) == slot.Kind &&
            slot.PropertyForm == AgentLabPropertyForm.Prop)
        {
            value = tagged.Groups[2].Value;
        }

        // An operation goes where a value does in parentheses
        var formatted = slot == null || slot.Kind == AgentLabValueKind.Expression ? null : slot.Format(value, out _);
        return formatted ?? (IsOneWord(value) ? value : $"({value})");
    }

    private static AgentLabValueKind? TagOf(string tag)
    {
        return tag switch
        {
            "Float" => AgentLabValueKind.Float,
            "Int" => AgentLabValueKind.Int,
            "Angle" => AgentLabValueKind.Angle,
            _ => null
        };
    }

    // What a value written for a const is: its literal's kind, an enum's value's enum, a tagged literal's tag, an operation's numbers'
    private static AgentLabValueKind? KindOfValue(AgentLabScript script, string value, out string enumName)
    {
        enumName = null;
        if (value is "true" or "false")
        {
            return AgentLabValueKind.Bool;
        }

        if (TaggedLiteral.Match(value) is { Success: true } tagged)
        {
            return TagOf(tagged.Groups[1].Value);
        }

        if (AgentLabFragment.Parse(FragmentKind.Expression, value) is not { Error: null } fragment)
        {
            return null;
        }

        if (fragment.Value.Kind == ArgumentKind.Const)
        {
            enumName = AgentLabDefinitions.Of(script).EnumOf(value);
            return enumName == null ? null : AgentLabValueKind.Enum;
        }

        // Numbers and the consts they name: a float among them makes a float
        AgentLabValueKind? kind = null;
        foreach (var token in AgentLabLexer.Tokenize(value).Tokens)
        {
            if (token.Type is AgentLabToken.TokenType.AddOperator or AgentLabToken.TokenType.SubtractOperator or AgentLabToken.TokenType.MultiplyOperator or
                AgentLabToken.TokenType.DivideOperator or AgentLabToken.TokenType.LeftParen or AgentLabToken.TokenType.RightParen or AgentLabToken.TokenType.Eof)
            {
                continue;
            }

            var part = token.Type switch
            {
                AgentLabToken.TokenType.FloatingPoint => AgentLabValueKind.Float,
                AgentLabToken.TokenType.Integer => token.IsHexLiteral ? AgentLabValueKind.Hex : AgentLabValueKind.Int,
                AgentLabToken.TokenType.Identifier => ConstKind(script, token.GetValue<string>(), out _),
                _ => null
            };
            if (part is not (AgentLabValueKind.Int or AgentLabValueKind.Hex or AgentLabValueKind.Float))
            {
                return null;
            }

            kind = kind == null || kind == part ? part : kind == AgentLabValueKind.Float || part == AgentLabValueKind.Float ? AgentLabValueKind.Float : AgentLabValueKind.Int;
        }

        return kind;
    }

    // Whether what's written at the place is a reference: a name there is what it refers to, not a const
    private static bool IsReference(AgentLabScript script, ValueSite site)
    {
        var found = ValueSites.Find(script, site);
        if (found == null)
        {
            return false;
        }

        return site.Kind switch
        {
            ValueSiteKind.Argument => found.Argument.Kind == ArgumentKind.Reference,
            ValueSiteKind.Field => found.Argument.Fields.LastOrDefault(field => field.Name == site.Field)?.Value.Kind == ArgumentKind.Reference,
            ValueSiteKind.ConditionParameter => found.Body.Condition.Parameter?.Kind == ArgumentKind.Reference,
            _ => false
        };
    }

    private static bool IsOneWord(string value)
    {
        return AgentLabLexer.Tokenize(value).Tokens.Count(token => token.Type != AgentLabToken.TokenType.Eof) == 1;
    }

    private static ScriptChange Replaced(Editing editing, TextSpan span, string text)
    {
        if (text == null)
        {
            throw new AgentLabEditException("The value can't be left out");
        }

        var edits = editing.NewEdits();
        edits.Replace(span, text);
        editing.Apply(edits);
        return editing.Finish(string.Empty);
    }

    // A field of a packed argument given, its value replaced, or left out of the braces (null); a field given goes in where its
    // declaration has it among the fields written
    private static ScriptChange SetField(Editing editing, ValueSites.Found found, ValueSite site, string text)
    {
        var group = found.Argument;
        var fields = group.Fields;
        var existing = fields.LastOrDefault(field => field.Name == site.Field);
        var open = editing.Script.Text.IndexOf('{', group.Span.Start);
        var close = editing.Script.Text.LastIndexOf('}', group.Span.End - 1);
        var edits = editing.NewEdits();
        if (existing != null)
        {
            var index = fields.ToList().IndexOf(existing);
            if (text != null)
            {
                edits.Replace(existing.Value.Span, text);
            }
            else if (fields.Count == 1)
            {
                edits.Replace(open + 1, close, string.Empty);
            }
            else if (index < fields.Count - 1)
            {
                edits.Replace(existing.Span.Start, fields[index + 1].Span.Start, string.Empty);
            }
            else
            {
                edits.Replace(fields[index - 1].Span.End, existing.Span.End, string.Empty);
            }
        }
        else if (text != null)
        {
            var order = AgentLabDefinitions.Of(editing.Script).FindCommand(found.Command.Name)?.Arguments[site.Argument].ReadFields.Select(field => field.Name).ToList()
                        ?? new List<string>();
            var place = order.IndexOf(site.Field);
            var before = fields.LastOrDefault(field => order.IndexOf(field.Name) is var at && at >= 0 && at < place);
            var given = $"{site.Field} = {text}";
            if (before != null)
            {
                edits.Insert(before.Span.End, ", " + given);
            }
            else if (fields.Count > 0)
            {
                edits.Insert(fields[0].Span.Start, given + ", ");
            }
            else
            {
                edits.Replace(open + 1, close, given);
            }
        }

        editing.Apply(edits);
        return editing.Finish(string.Empty);
    }

    // An assigner's field: its value replaced, its line put in where the decompiler writes it, or taken out (null)
    private static ScriptChange SetAssignerField(Editing editing, int assigner, string name, string text)
    {
        var owner = AssignerAt(editing.Behaviour, assigner);
        if (owner.FindField(name) is { } existing)
        {
            if (text != null)
            {
                return Replaced(editing, existing.ValueSpan, text);
            }

            // Every line of the name goes, the compiler takes the last one
            while (AssignerAt(editing.Behaviour, assigner) is var current && current.Fields.ToList().FindLastIndex(field => field.Name == name) is var last && last >= 0)
            {
                var removal = editing.NewEdits();
                Remove(removal, editing.Lines, ItemsOf(editing.Lines, current.Fields.Select(field => field.Span)), last);
                editing.Apply(removal);
            }

            return editing.Finish(string.Empty);
        }

        if (text == null)
        {
            return editing.Finish(string.Empty);
        }

        editing.EnsureLineBased(e => BehaviourBlock(e.Behaviour), e => StarterBlock(e.Behaviour.Starter), e => AssignerBlock(AssignerAt(e.Behaviour, assigner)));
        owner = AssignerAt(editing.Behaviour, assigner);
        var layout = editing.Lines;
        var fields = ItemsOf(layout, owner.Fields.Select(field => field.Span));
        var order = Array.IndexOf(AssignerFieldOrder, name);
        var index = owner.Fields.ToList().FindIndex(field => Array.IndexOf(AssignerFieldOrder, field.Name) > order);
        index = index < 0 ? owner.Fields.Count : index;
        var insertion = editing.NewEdits();
        Insert(insertion, layout, fields, index, IndentFor(layout, fields, index, owner.OpenBrace) + AgentLabFormat.AssignerField(name, text) + layout.NewLine, NoSeparators,
            layout.Of(owner.CloseBrace.Start));
        editing.Apply(insertion);
        return editing.Finish(string.Empty);
    }

    private static ConstSyntax ConstNamed(BehaviourSyntax behaviour, string name)
    {
        var consts = behaviour.Consts.Where(constant => constant.Name == name).ToList();
        return consts.Count switch
        {
            0 => throw new AgentLabEditException($"The behaviour declares no const {name}"),
            1 => consts[0],
            _ => throw new AgentLabEditException($"Two consts are named {name}, rename one in the code")
        };
    }

    private static AssignerSyntax AssignerAt(BehaviourSyntax behaviour, int index)
    {
        var starter = behaviour.Starter ?? throw new AgentLabEditException("The behaviour has no starter");
        if (index < 0 || index >= starter.Assigners.Count)
        {
            throw new AgentLabEditException($"The starter has no assigner {index}, it has {starter.Assigners.Count}");
        }

        return starter.Assigners[index];
    }
}
