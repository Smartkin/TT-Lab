using System.Collections.Generic;

namespace Twinsanity.AgentLab.Syntax;

/// <summary>
/// A line of a control packet's settings or data block: <c>Name = value;</c>
/// </summary>
public sealed class PacketValueSyntax
{
    internal PacketValueSyntax(string name, TextSpan nameSpan, string valueText, TextSpan span, TextSpan valueSpan)
    {
        Name = name;
        NameSpan = nameSpan;
        ValueText = valueText;
        Span = span;
        ValueSpan = valueSpan;
    }

    /// <summary>
    /// The setting's or data's name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Where the name is
    /// </summary>
    public TextSpan NameSpan { get; }

    /// <summary>
    /// The value as it's written (WORLD, true, 2.5, InstanceFloat[3])
    /// </summary>
    public string ValueText { get; }

    /// <summary>
    /// The line, from the name through its ;
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// Where the value is
    /// </summary>
    public TextSpan ValueSpan { get; }

    /// <summary>
    /// The line and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"{Name} = {ValueText} {Span}";
    }
}

/// <summary>
/// A control packet a behaviour declares, <c>packet Name { settings { ... } data { ... } }</c>
/// </summary>
public sealed class ControlPacketSyntax
{
    internal ControlPacketSyntax(string name, TextSpan nameSpan, TextSpan span, TextSpan openBrace, TextSpan closeBrace, IReadOnlyList<PacketValueSyntax> settings,
        IReadOnlyList<PacketValueSyntax> data, TextSpan? settingsBraces, TextSpan? dataBraces, IReadOnlyList<string> usedBy)
    {
        Name = name;
        NameSpan = nameSpan;
        Span = span;
        OpenBrace = openBrace;
        CloseBrace = closeBrace;
        Settings = settings;
        Data = data;
        SettingsBraces = settingsBraces;
        DataBraces = dataBraces;
        UsedBy = usedBy;
    }

    /// <summary>
    /// The packet's name
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Where the name is
    /// </summary>
    public TextSpan NameSpan { get; }

    /// <summary>
    /// The declaration, from its packet keyword to its closing brace
    /// </summary>
    public TextSpan Span { get; }

    /// <summary>
    /// The brace opening the packet
    /// </summary>
    public TextSpan OpenBrace { get; }

    /// <summary>
    /// The brace closing the packet
    /// </summary>
    public TextSpan CloseBrace { get; }

    /// <summary>
    /// The settings block's lines in their order, none when it isn't written
    /// </summary>
    public IReadOnlyList<PacketValueSyntax> Settings { get; }

    /// <summary>
    /// The data block's lines in their order, none when it isn't written
    /// </summary>
    public IReadOnlyList<PacketValueSyntax> Data { get; }

    /// <summary>
    /// The settings block's braces and what's between them, null when the block isn't written
    /// </summary>
    public TextSpan? SettingsBraces { get; }

    /// <summary>
    /// The data block's braces and what's between them, null when the block isn't written
    /// </summary>
    public TextSpan? DataBraces { get; }

    /// <summary>
    /// The names of the states whose [ControlPacket] names the packet, in the states' order (a state of the name twice when two of
    /// that name use it)
    /// </summary>
    public IReadOnlyList<string> UsedBy { get; }

    /// <summary>
    /// The packet's name and where it is, for debugging
    /// </summary>
    public override string ToString()
    {
        return $"packet {Name} {Span}";
    }
}
