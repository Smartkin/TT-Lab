using System;
using System.Globalization;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// What kind of place of a behaviour's script a <see cref="ValueSite"/> is
/// </summary>
public enum ValueSiteKind
{
    /// <summary>
    /// A command's argument the game reads, a plain one or a packed one as a whole
    /// </summary>
    Argument,

    /// <summary>
    /// A field of a command's packed argument
    /// </summary>
    Field,

    /// <summary>
    /// The parameter of an if body's condition
    /// </summary>
    ConditionParameter,

    /// <summary>
    /// A body's threshold, in an if body's head or an else or completion body's statement
    /// </summary>
    Threshold,

    /// <summary>
    /// A body's <c>window = value;</c>
    /// </summary>
    Window,

    /// <summary>
    /// A body's <c>weight = value;</c>
    /// </summary>
    Weight,

    /// <summary>
    /// A body's <c>restart = true;</c>
    /// </summary>
    Restart,

    /// <summary>
    /// An if body's comparison, &gt; or &lt;
    /// </summary>
    Comparison,

    /// <summary>
    /// A setting of a control packet
    /// </summary>
    PacketSetting,

    /// <summary>
    /// A data value of a control packet
    /// </summary>
    PacketData,

    /// <summary>
    /// A field of a starter's assigner
    /// </summary>
    AssignerField,

    /// <summary>
    /// A const's value
    /// </summary>
    Const,

    /// <summary>
    /// The behaviour's <c>[Priority(n)]</c>
    /// </summary>
    Priority,

    /// <summary>
    /// The behaviour's <c>[GraphPriority(n)]</c>
    /// </summary>
    GraphPriority
}

/// <summary>
/// A place of a behaviour's script where a value is written, whether it's written there or not: a command's argument or field by its
/// state, body, command and argument (counted among the arguments the script writes, the ones the game reads), a body's values, a control
/// packet's setting or data, an assigner's field, a const's value or the behaviour's priorities. What a blueprint's pins and the edits
/// setting values (<see cref="BehaviourEdits.SetValue"/>) go by
/// </summary>
public readonly struct ValueSite : IEquatable<ValueSite>
{
    private ValueSite(ValueSiteKind kind, string state = null, int body = -1, int command = -1, int argument = -1, string field = null, string packet = null,
        int assigner = -1, string name = null)
    {
        Kind = kind;
        State = state;
        Body = body;
        Command = command;
        Argument = argument;
        Field = field;
        Packet = packet;
        Assigner = assigner;
        Name = name;
    }

    /// <summary>
    /// What kind of place it is
    /// </summary>
    public ValueSiteKind Kind { get; }

    /// <summary>
    /// The state of a command's argument or field, a condition's parameter or a body's value, null otherwise
    /// </summary>
    public string State { get; }

    /// <summary>
    /// The body among its state's, counted from 0; -1 for what isn't in a body
    /// </summary>
    public int Body { get; }

    /// <summary>
    /// The command among its body's, counted from 0; -1 for what isn't a command's
    /// </summary>
    public int Command { get; }

    /// <summary>
    /// The argument among the ones the command's script writes (the ones the game reads), counted from 0; -1 for what isn't an argument's
    /// </summary>
    public int Argument { get; }

    /// <summary>
    /// The field of a packed argument, null otherwise
    /// </summary>
    public string Field { get; }

    /// <summary>
    /// The control packet of a setting or data, null otherwise
    /// </summary>
    public string Packet { get; }

    /// <summary>
    /// The assigner among the starter's, counted from 0; -1 for what isn't an assigner's
    /// </summary>
    public int Assigner { get; }

    /// <summary>
    /// The name of a packet's setting or data, of an assigner's field or of a const, null otherwise
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Whether it's a place of a state's (a command's, a condition's or a body's)
    /// </summary>
    public bool IsInBody => Body >= 0;

    /// <summary>
    /// A command's argument
    /// </summary>
    public static ValueSite OfArgument(string state, int body, int command, int argument)
    {
        return new ValueSite(ValueSiteKind.Argument, state, body, command, argument);
    }

    /// <summary>
    /// A field of a command's packed argument
    /// </summary>
    public static ValueSite OfField(string state, int body, int command, int argument, string field)
    {
        return new ValueSite(ValueSiteKind.Field, state, body, command, argument, field ?? throw new ArgumentNullException(nameof(field)));
    }

    /// <summary>
    /// The parameter of the condition of an if body
    /// </summary>
    public static ValueSite OfConditionParameter(string state, int body)
    {
        return new ValueSite(ValueSiteKind.ConditionParameter, state, body);
    }

    /// <summary>
    /// A body's threshold, window, weight, restart or comparison
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Another kind of place</exception>
    public static ValueSite OfBody(ValueSiteKind kind, string state, int body)
    {
        if (kind is not (ValueSiteKind.Threshold or ValueSiteKind.Window or ValueSiteKind.Weight or ValueSiteKind.Restart or ValueSiteKind.Comparison))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a value of a body");
        }

        return new ValueSite(kind, state, body);
    }

    /// <summary>
    /// A setting of a control packet
    /// </summary>
    public static ValueSite OfPacketSetting(string packet, string setting)
    {
        return new ValueSite(ValueSiteKind.PacketSetting, packet: packet, name: setting);
    }

    /// <summary>
    /// A data value of a control packet
    /// </summary>
    public static ValueSite OfPacketData(string packet, string data)
    {
        return new ValueSite(ValueSiteKind.PacketData, packet: packet, name: data);
    }

    /// <summary>
    /// A field of a starter's assigner
    /// </summary>
    public static ValueSite OfAssignerField(int assigner, string field)
    {
        return new ValueSite(ValueSiteKind.AssignerField, assigner: assigner, name: field);
    }

    /// <summary>
    /// A const's value
    /// </summary>
    public static ValueSite OfConst(string name)
    {
        return new ValueSite(ValueSiteKind.Const, name: name);
    }

    /// <summary>
    /// The behaviour's <c>[Priority(n)]</c>
    /// </summary>
    public static ValueSite Priority => new(ValueSiteKind.Priority);

    /// <summary>
    /// The behaviour's <c>[GraphPriority(n)]</c>
    /// </summary>
    public static ValueSite GraphPriority => new(ValueSiteKind.GraphPriority);

    /// <summary>
    /// The same place of another state, for a state renamed
    /// </summary>
    public ValueSite InState(string state)
    {
        return new ValueSite(Kind, state, Body, Command, Argument, Field, Packet, Assigner, Name);
    }

    /// <summary>
    /// The same place of another body or command, for elements moved
    /// </summary>
    public ValueSite At(int body, int command)
    {
        return new ValueSite(Kind, State, body, command, Argument, Field, Packet, Assigner, Name);
    }

    /// <summary>
    /// The same place of another assigner
    /// </summary>
    public ValueSite OfAssigner(int assigner)
    {
        return new ValueSite(Kind, State, Body, Command, Argument, Field, Packet, assigner, Name);
    }

    /// <summary>
    /// Whether the places are the same
    /// </summary>
    public bool Equals(ValueSite other)
    {
        return Kind == other.Kind && State == other.State && Body == other.Body && Command == other.Command && Argument == other.Argument && Field == other.Field &&
               Packet == other.Packet && Assigner == other.Assigner && Name == other.Name;
    }

    /// <summary>
    /// Whether the object is the same place
    /// </summary>
    public override bool Equals(object obj)
    {
        return obj is ValueSite other && Equals(other);
    }

    /// <summary>
    /// The hash of the place
    /// </summary>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Kind);
        hash.Add(State, StringComparer.Ordinal);
        hash.Add(Body);
        hash.Add(Command);
        hash.Add(Argument);
        hash.Add(Field, StringComparer.Ordinal);
        hash.Add(Packet, StringComparer.Ordinal);
        hash.Add(Assigner);
        hash.Add(Name, StringComparer.Ordinal);
        return hash.ToHashCode();
    }

    /// <summary>
    /// Whether the places are the same
    /// </summary>
    public static bool operator ==(ValueSite left, ValueSite right) => left.Equals(right);

    /// <summary>
    /// Whether the places differ
    /// </summary>
    public static bool operator !=(ValueSite left, ValueSite right) => !left.Equals(right);

    /// <summary>
    /// The place as words and numbers: <c>argument Idle/0/1/2</c>, <c>field Idle/0/1/0.slotCount</c>, <c>window Idle/0</c>,
    /// <c>setting ControlPacket_0.Space</c>, <c>assigner 1.AssignType</c>, <c>const SPEED</c>, <c>priority</c>
    /// </summary>
    public override string ToString()
    {
        return Kind switch
        {
            ValueSiteKind.Argument => Invariant($"argument {State}/{Body}/{Command}/{Argument}"),
            ValueSiteKind.Field => Invariant($"field {State}/{Body}/{Command}/{Argument}.{Field}"),
            ValueSiteKind.ConditionParameter => Invariant($"parameter {State}/{Body}"),
            ValueSiteKind.PacketSetting => $"setting {Packet}.{Name}",
            ValueSiteKind.PacketData => $"data {Packet}.{Name}",
            ValueSiteKind.AssignerField => Invariant($"assigner {Assigner}.{Name}"),
            ValueSiteKind.Const => $"const {Name}",
            ValueSiteKind.Priority => "priority",
            ValueSiteKind.GraphPriority => "graph priority",
            _ => Invariant($"{Kind.ToString().ToLowerInvariant()} {State}/{Body}")
        };
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
