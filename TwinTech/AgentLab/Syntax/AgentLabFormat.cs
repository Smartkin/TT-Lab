using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Twinsanity.AgentLab.AbstractSyntaxTree;
using Twinsanity.Libraries;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A line of text and how many indent units past its first line it's indented
/// </summary>
public readonly struct FormattedLine : IEquatable<FormattedLine>
{
    /// <summary>
    /// The text, indented <paramref name="depth"/> units past the first line of what it's part of
    /// </summary>
    public FormattedLine(int depth, string text)
    {
        if (depth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(depth), depth, "A line is indented 0 units or more");
        }

        Depth = depth;
        Text = text ?? throw new ArgumentNullException(nameof(text));
    }

    /// <summary>
    /// How many indent units past the first line it's indented
    /// </summary>
    public int Depth { get; }

    /// <summary>
    /// The line without its indent and end of line
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Whether the lines have the same text at the same depth
    /// </summary>
    public bool Equals(FormattedLine other)
    {
        return Depth == other.Depth && Text == other.Text;
    }

    /// <summary>
    /// Whether the object is a line of the same text at the same depth
    /// </summary>
    public override bool Equals(object obj)
    {
        return obj is FormattedLine other && Equals(other);
    }

    /// <summary>
    /// The hash of the depth and the text
    /// </summary>
    public override int GetHashCode()
    {
        return HashCode.Combine(Depth, Text);
    }

    /// <summary>
    /// The line indented by its depth the way the decompiler indents, for debugging
    /// </summary>
    public override string ToString()
    {
        return StringUtils.GetTabulatedString(Text, Depth);
    }
}

/// <summary>
/// What the decompiler writes of a behaviour graph's parts, a line at a time without its indent. The decompiler and the edits of scripts
/// (<see cref="BehaviourEdits"/>) both write their text with it, so what an edit puts into a script reads the way a decompiled script does
/// </summary>
public static class AgentLabFormat
{
    /// <summary>
    /// The brace closing a block, on a line of its own
    /// </summary>
    public const string CloseBrace = "}";

    /// <summary>
    /// The keyword of a body that runs when no other body of its state passes, its head
    /// </summary>
    public const string ElseKeyword = "else";

    /// <summary>
    /// The keyword of a state's first body run when the state's control packet or child behaviour finishes, its head
    /// </summary>
    public const string CompletionKeyword = "completion";

    /// <summary>
    /// The line a body that runs when no other body of its state passes starts with
    /// </summary>
    public const string ElseHead = ElseKeyword + " {";

    /// <summary>
    /// The line a state's first body run when the state's control packet or child behaviour finishes starts with
    /// </summary>
    public const string CompletionHead = CompletionKeyword + " {";

    /// <summary>
    /// The attribute keeping a state's conditions evaluated while its child behaviour runs
    /// </summary>
    public const string InterruptingAttribute = "[Interrupting]";

    /// <summary>
    /// The head of a control packet's settings block
    /// </summary>
    public const string SettingsHead = "settings {";

    /// <summary>
    /// The head of a control packet's data block
    /// </summary>
    public const string DataHead = "data {";

    /// <summary>
    /// A reference to what a script names (a behaviour, an object): bare when it's an identifier no keyword or token type is spelled like
    /// (<see cref="AgentLabLexer.IsReservedKeyword"/>), otherwise a string in the quotes the text doesn't have (double ones first). The
    /// only way references are written
    /// </summary>
    /// <exception cref="ArgumentException">The text has both quote characters: strings can't hold their quote, so nothing can say it</exception>
    public static string Reference(string nameOrUri)
    {
        if (nameOrUri == null)
        {
            throw new ArgumentNullException(nameof(nameOrUri));
        }

        if (AgentLabLexer.IsIdentifier(nameOrUri) && !AgentLabLexer.IsReservedKeyword(nameOrUri))
        {
            return nameOrUri;
        }

        if (!nameOrUri.Contains('"'))
        {
            return $"\"{nameOrUri}\"";
        }

        if (!nameOrUri.Contains('\''))
        {
            return $"'{nameOrUri}'";
        }

        throw new ArgumentException($"{nameOrUri} has both quote characters, no string of a script can hold it", nameof(nameOrUri));
    }

    /// <summary>
    /// Whether a script can refer to something by the name or URI (<see cref="Reference"/>): it hasn't both quote characters, which no
    /// string can hold
    /// </summary>
    public static bool CanBeReference(string nameOrUri)
    {
        if (nameOrUri == null)
        {
            throw new ArgumentNullException(nameof(nameOrUri));
        }

        return !(nameOrUri.Contains('"') && nameOrUri.Contains('\''));
    }

    /// <summary>
    /// What a state's halfword holds when the state runs no child behaviour
    /// </summary>
    public const int NoChild = -1;

    /// <summary>
    /// Whether the decompiler writes a reference's value as the name of what has it, asking for its name: a value a name compiles back to
    /// in a place of the spec, the compiler's rule (not the spec's none or any, which are written as such, nor an object's ID past its low
    /// 15 bits, bit 15 in a masked field, or a behaviour past a state's halfword, which are written as numbers), that isn't negative:
    /// nothing has a negative value
    /// </summary>
    public static bool IsNamed(AgentLabReferenceSpec spec, long value)
    {
        if (spec == null)
        {
            throw new ArgumentNullException(nameof(spec));
        }

        return value >= 0 && AgentLabReferenceSlot.NameCompilesTo(spec, value);
    }

    /// <summary>
    /// A reference's value as the decompiler writes it, the one rule of every kind: <c>none</c> or <c>any</c> for the spec's special
    /// values, the name or URI of what has it by <see cref="Reference"/> when it's written by name (<see cref="IsNamed"/>), else its
    /// number (<see cref="ReferenceNumber"/>): when <paramref name="name"/> is null (nothing has the value, the resolver keeps the warning)
    /// and for a name no string can hold (both quote characters). A field holding what a script leaving it out compiles to is left out
    /// before (<see cref="PackedArgument.Format"/>)
    /// </summary>
    /// <param name="spec">What the place refers to</param>
    /// <param name="value">The value the place holds, a whole word's signed when its type is</param>
    /// <param name="name">The name or URI of what has the value, null for nothing</param>
    public static string ReferenceValue(AgentLabReferenceSpec spec, long value, string name)
    {
        if (spec == null)
        {
            throw new ArgumentNullException(nameof(spec));
        }

        if (AgentLabReferenceSlot.IsSame(value, spec.None))
        {
            return NoneValue;
        }

        if (AgentLabReferenceSlot.IsSame(value, spec.Any))
        {
            return AnyValue;
        }

        if (name == null || !IsNamed(spec, value) || !CanBeReference(name))
        {
            return ReferenceNumber(value);
        }

        return Reference(name);
    }

    /// <summary>
    /// A reference written as its number: decimal, the word's bits in hex where the lexer reads no decimal (<c>int.MinValue</c>'s magnitude
    /// and what's past <c>int.MaxValue</c> don't fit its integers)
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value doesn't fit a word, signed or not</exception>
    public static string ReferenceNumber(long value)
    {
        if (value < Int32.MinValue || value > UInt32.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "A reference's value is a word, signed or not");
        }

        return value is > Int32.MinValue and <= Int32.MaxValue
            ? value.ToString(CultureInfo.InvariantCulture)
            : "0x" + unchecked((uint)value).ToString("X8", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A state's child behaviour as the decompiler writes it in the state's parentheses (<see cref="ReferenceValue"/>): the name or URI of
    /// the behaviour, its number when nothing names it; null for no child (<see cref="NoChild"/>)
    /// </summary>
    /// <param name="child">The state's halfword</param>
    /// <param name="name">The name or URI of the behaviour of the index, null for nothing</param>
    public static string ChildReference(int child, string name)
    {
        return child == NoChild ? null : ReferenceValue(ReferenceNode.ChildBehaviour, child, name);
    }

    private const string NoneValue = ReferenceNode.NoneWord;
    private const string AnyValue = ReferenceNode.AnyWord;

    /// <summary>
    /// A float the way scripts write a body's values: a literal lexing as a float that reads back as the same bits
    /// (<see cref="TaggedValue.FloatLiteral"/>), else its round trip text (NaN, infinities, denormals)
    /// </summary>
    public static string Float(float value)
    {
        return TaggedValue.FloatLiteral(value) ?? value.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The name the decompiler gives the state of an index
    /// </summary>
    public static string StateName(int index)
    {
        return $"State_{index}";
    }

    /// <summary>
    /// The name the decompiler gives the control packet of the state of an index
    /// </summary>
    public static string ControlPacketName(int stateIndex)
    {
        return $"ControlPacket_{stateIndex}";
    }

    /// <summary>
    /// <c>[StartFrom(state)]</c>, the state a behaviour starts in
    /// </summary>
    public static string StartFromAttribute(string state)
    {
        return $"[StartFrom({state})]";
    }

    /// <summary>
    /// <c>[Priority(n)]</c>, a behaviour's priority, its starter's when it has one
    /// </summary>
    public static string PriorityAttribute(int priority)
    {
        return $"[Priority({priority})]";
    }

    /// <summary>
    /// <c>[GraphPriority(n)]</c>, the priority of a behaviour with a starter of its own
    /// </summary>
    public static string GraphPriorityAttribute(int priority)
    {
        return $"[GraphPriority({priority})]";
    }

    /// <summary>
    /// The line a behaviour starts with, its brace opening its body
    /// </summary>
    public static string BehaviourHeader(string name)
    {
        return $"behaviour {name} {{";
    }

    /// <summary>
    /// <c>[ControlPacket(packet)]</c>, the packet moving the object while a state lasts
    /// </summary>
    public static string ControlPacketAttribute(string packet)
    {
        return $"[ControlPacket({packet})]";
    }

    /// <summary>
    /// <c>[UseObjectSlot(slot)]</c>, the object's behaviour slot a state runs as its child
    /// </summary>
    public static string ObjectSlotAttribute(string slot)
    {
        return $"[UseObjectSlot({slot})]";
    }

    /// <summary>
    /// A state's attributes in the decompiler's order, a line each: its control packet, its object slot and <see cref="InterruptingAttribute"/>;
    /// null leaves the packet or slot out
    /// </summary>
    public static IReadOnlyList<string> StateAttributes(string controlPacket, string objectSlot, bool interrupting)
    {
        var attributes = new List<string>(3);
        if (controlPacket != null)
        {
            attributes.Add(ControlPacketAttribute(controlPacket));
        }

        if (objectSlot != null)
        {
            attributes.Add(ObjectSlotAttribute(objectSlot));
        }

        if (interrupting)
        {
            attributes.Add(InterruptingAttribute);
        }

        return attributes;
    }

    /// <summary>
    /// The line a state starts with: <c>state Name(child) {</c>, the child behaviour as it's written (<see cref="ChildReference"/>, a
    /// <see cref="Reference"/>), empty parentheses for none (a state running an object slot has none)
    /// </summary>
    public static string StateHeader(string name, string child)
    {
        return $"state {name}({child ?? ""}) {{";
    }

    /// <summary>
    /// An if body's head without its brace: <c>if Condition(parameter) &gt; threshold</c>, &lt; for an inverted condition; the
    /// parameter and threshold as they're written
    /// </summary>
    public static string IfCondition(string condition, string parameter, bool isNot, string threshold)
    {
        return $"if {condition}({parameter}) {(isNot ? "<" : ">")} {threshold}";
    }

    /// <summary>
    /// The line an if body starts with: <c>if Condition(parameter) &gt; threshold {</c>, &lt; for an inverted condition; the
    /// parameter and threshold as they're written
    /// </summary>
    public static string IfHead(string condition, string parameter, bool isNot, string threshold)
    {
        return IfCondition(condition, parameter, isNot, threshold) + " {";
    }

    /// <summary>
    /// <inheritdoc cref="IfHead(string, string, bool, string)"/>; the threshold a <see cref="Float"/>
    /// </summary>
    public static string IfHead(string condition, string parameter, bool isNot, float threshold)
    {
        return IfHead(condition, parameter, isNot, Float(threshold));
    }

    /// <summary>
    /// <c>threshold = value;</c>, an else or completion body's threshold, the value as it's written
    /// </summary>
    public static string ThresholdStatement(string value)
    {
        return $"threshold = {value};";
    }

    /// <summary>
    /// <c>window = value;</c>, the time window the event conditions read, the value as it's written
    /// </summary>
    public static string WindowStatement(string value)
    {
        return $"window = {value};";
    }

    /// <summary>
    /// <c>weight = value;</c>, what a passing body's result is weighed by, the value as it's written
    /// </summary>
    public static string WeightStatement(string value)
    {
        return $"weight = {value};";
    }

    /// <summary>
    /// <c>restart = true;</c> or false, whether a jump to the body's own state enters it again
    /// </summary>
    public static string RestartStatement(bool restart)
    {
        return $"restart = {(restart ? "true" : "false")};";
    }

    /// <summary>
    /// The values of a body that the decompiler writes, a line each in its order: the threshold (only as a statement, an else or
    /// completion body's, when it isn't <see cref="TwinBehaviourCondition.DefaultThreshold"/>), the window (when it isn't 0), the
    /// weight (when it isn't the threshold's <see cref="TwinBehaviourCondition.DefaultWeight"/>) and restart (when it's set): what an
    /// absent statement compiles to is left out
    /// </summary>
    public static IReadOnlyList<string> BodyValues(float threshold, float window, float weight, bool restart, bool thresholdStatement)
    {
        var values = new List<string>(4);
        if (thresholdStatement && threshold != TwinBehaviourCondition.DefaultThreshold)
        {
            values.Add(ThresholdStatement(Float(threshold)));
        }

        if (window != 0.0f)
        {
            values.Add(WindowStatement(Float(window)));
        }

        if (weight != TwinBehaviourCondition.DefaultWeight(threshold))
        {
            values.Add(WeightStatement(Float(weight)));
        }

        if (restart)
        {
            values.Add(RestartStatement(true));
        }

        return values;
    }

    /// <summary>
    /// <c>execute State;</c>, the state a body goes to
    /// </summary>
    public static string Execute(string state)
    {
        return $"execute {state};";
    }

    /// <summary>
    /// The line a control packet's declaration starts with
    /// </summary>
    public static string ControlPacketHeader(string name)
    {
        return $"packet {name} {{";
    }

    /// <summary>
    /// <c>Name = value;</c>, a line of a control packet's settings or data
    /// </summary>
    public static string PacketValue(string name, string value)
    {
        return $"{name} = {value};";
    }

    /// <summary>
    /// The line a starter starts with
    /// </summary>
    public const string StarterHead = "starter {";

    /// <summary>
    /// The line an assigner of a starter starts with
    /// </summary>
    public const string AssignerHead = "assigner = {";

    /// <summary>
    /// <c>Name = value;</c>, a field of a starter's assigner
    /// </summary>
    public static string AssignerField(string name, string value)
    {
        return $"{name} = {value};";
    }

    /// <summary>
    /// An assigner's lines as the decompiler writes them: its type, its RefListIndex when it has one (<see cref="TwinBehaviourAssigner.NoRefListIndex"/>
    /// it hasn't) and the values the game never reads where they aren't their defaults
    /// </summary>
    public static IReadOnlyList<FormattedLine> Assigner(TwinBehaviourAssigner assigner)
    {
        if (assigner == null)
        {
            throw new ArgumentNullException(nameof(assigner));
        }

        var lines = new List<FormattedLine> { new(0, AssignerHead), new(1, AssignerField(nameof(TwinBehaviourAssigner.AssignType), assigner.AssignType.ToString())) };
        if (assigner.RefListIndex != TwinBehaviourAssigner.NoRefListIndex)
        {
            lines.Add(new FormattedLine(1, AssignerField(nameof(TwinBehaviourAssigner.RefListIndex), assigner.RefListIndex.ToString(CultureInfo.InvariantCulture))));
        }

        if (assigner.AssignLocality != TwinBehaviourAssigner.AssignLocalityID.ANYWHERE)
        {
            lines.Add(new FormattedLine(1, AssignerField(nameof(TwinBehaviourAssigner.AssignLocality), assigner.AssignLocality.ToString())));
        }

        if (assigner.AssignStatus != TwinBehaviourAssigner.AssignStatusID.ANYSTATE)
        {
            lines.Add(new FormattedLine(1, AssignerField(nameof(TwinBehaviourAssigner.AssignStatus), assigner.AssignStatus.ToString())));
        }

        if (assigner.AssignPreference != TwinBehaviourAssigner.AssignPreferenceID.ANYHOW)
        {
            lines.Add(new FormattedLine(1, AssignerField(nameof(TwinBehaviourAssigner.AssignPreference), assigner.AssignPreference.ToString())));
        }

        lines.Add(new FormattedLine(0, CloseBrace));
        return lines;
    }

    /// <summary>
    /// A new assigner: the object itself (<c>AssignType = ME;</c>), what a <see cref="TwinBehaviourAssigner"/> made anew is
    /// </summary>
    public static IReadOnlyList<FormattedLine> NewAssigner()
    {
        return Assigner(new TwinBehaviourAssigner());
    }

    /// <summary>
    /// A new starter: one assigner, the object itself running the behaviour
    /// </summary>
    public static IReadOnlyList<FormattedLine> NewStarter()
    {
        var lines = new List<FormattedLine> { new(0, StarterHead) };
        lines.AddRange(NewAssigner().Select(line => new FormattedLine(line.Depth + 1, line.Text)));
        lines.Add(new FormattedLine(0, CloseBrace));
        return lines;
    }

    /// <summary>
    /// <c>const NAME = value;</c>, the value as it's written
    /// </summary>
    public static string ConstDeclaration(string name, string value)
    {
        return $"const {name} = {value};";
    }

    /// <summary>
    /// The settings of a control packet as the decompiler writes them, every one in its order
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> PacketSettings(TwinBehaviourControlPacket packet)
    {
        if (packet == null)
        {
            throw new ArgumentNullException(nameof(packet));
        }

        return new[]
        {
            Pair("Space", packet.Space.ToString()),
            Pair("Motion", packet.Motion.ToString()),
            Pair("ContinuousRotate", packet.ContinuousRotate.ToString()),
            Pair("AccelerationFunction", packet.AccelerationFunction.ToString()),
            Pair("Translates", Bool(packet.Translates)),
            Pair("Rotates", Bool(packet.Rotates)),
            Pair("TranslationContinues", Bool(packet.TranslationContinues)),
            Pair("TracksDestination", Bool(packet.TracksDestination)),
            Pair("InterpolatesAngles", Bool(packet.InterpolatesAngles)),
            Pair("YawFaces", Bool(packet.YawFaces)),
            Pair("PitchFaces", Bool(packet.PitchFaces)),
            Pair("OrientsPredicts", Bool(packet.OrientsPredicts)),
            Pair("KeyIsLocal", Bool(packet.KeyIsLocal)),
            Pair("UsesRotator", Bool(packet.UsesRotator)),
            Pair("UsesInterpolator", Bool(packet.UsesInterpolator)),
            Pair("UsesPhysics", Bool(packet.UsesPhysics)),
            Pair("ContinuouslyRotatesInWorldSpace", Bool(packet.ContinuouslyRotatesInWorldSpace)),
            Pair("Axes", packet.Axes.ToString()),
            Pair("Stalls", Bool(packet.Stalls))
        };
    }

    /// <summary>
    /// The data a control packet has as the decompiler writes it: in the order compiling gives the values their float slots (the
    /// slots' order, an instance's floats after them), an instance's float as <c>InstanceFloat[n]</c>
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, string>> PacketData(TwinBehaviourControlPacket packet)
    {
        if (packet == null)
        {
            throw new ArgumentNullException(nameof(packet));
        }

        var bytes = packet.Bytes;
        var data = new List<KeyValuePair<string, string>>();
        foreach (var i in Enumerable.Range(0, bytes.Count).Where(i => bytes[i] != 0xFF).OrderBy(i => bytes[i] >= 0x80 ? 0x100 + i : bytes[i]))
        {
            var name = ((TwinBehaviourControlPacket.ControlPacketData)i).ToString();
            if (bytes[i] >= 0x80)
            {
                data.Add(Pair(name, $"InstanceFloat[{bytes[i] - 128}]"));
            }
            else if (TwinBehaviourControlPacket.IsIntegerPacket((TwinBehaviourControlPacket.ControlPacketData)i))
            {
                data.Add(Pair(name, packet.Floats[bytes[i]].ToString(CultureInfo.InvariantCulture)));
            }
            else
            {
                data.Add(Pair(name, BitConverter.UInt32BitsToSingle(packet.Floats[bytes[i]]).ToString(CultureInfo.InvariantCulture)));
            }
        }

        return data;
    }

    /// <summary>
    /// A control packet's declaration as the decompiler writes it: its settings block with every setting and its data block
    /// </summary>
    public static IReadOnlyList<FormattedLine> ControlPacket(string name, TwinBehaviourControlPacket packet)
    {
        var lines = new List<FormattedLine> { new(0, ControlPacketHeader(name)), new(1, SettingsHead) };
        foreach (var setting in PacketSettings(packet))
        {
            lines.Add(new FormattedLine(2, PacketValue(setting.Key, setting.Value)));
        }

        lines.Add(new FormattedLine(1, CloseBrace));
        lines.Add(new FormattedLine(1, DataHead));
        foreach (var value in PacketData(packet))
        {
            lines.Add(new FormattedLine(2, PacketValue(value.Key, value.Value)));
        }

        lines.Add(new FormattedLine(1, CloseBrace));
        lines.Add(new FormattedLine(0, CloseBrace));
        return lines;
    }

    /// <summary>
    /// A new control packet's declaration: the settings of a <see cref="TwinBehaviourControlPacket"/> made anew and an empty data block
    /// </summary>
    public static IReadOnlyList<FormattedLine> NewControlPacket(string name)
    {
        return ControlPacket(name, new TwinBehaviourControlPacket());
    }

    /// <summary>
    /// The lines as text, each after <paramref name="indent"/> and its depth's units and ending with <paramref name="newLine"/>; an
    /// empty line has no indent
    /// </summary>
    public static string Text(IEnumerable<FormattedLine> lines, string indent, string indentUnit, string newLine)
    {
        if (lines == null)
        {
            throw new ArgumentNullException(nameof(lines));
        }

        var text = new StringBuilder();
        foreach (var line in lines)
        {
            if (line.Text.Length > 0)
            {
                text.Append(indent);
                for (var i = 0; i < line.Depth; i++)
                {
                    text.Append(indentUnit);
                }

                text.Append(line.Text);
            }

            text.Append(newLine);
        }

        return text.ToString();
    }

    private static string Bool(bool value)
    {
        return value ? "true" : "false";
    }

    private static KeyValuePair<string, string> Pair(string name, string value)
    {
        return new KeyValuePair<string, string>(name, value);
    }
}
