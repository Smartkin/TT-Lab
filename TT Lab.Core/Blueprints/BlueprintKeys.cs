using System;
using System.Globalization;

namespace TT_Lab.Blueprints;

// What a node of a blueprint is, what its key names
internal enum BlueprintKeyKind
{
    Behaviour,
    State,
    Condition,
    Command,
    Packet,
    Const,
    Assigner,
    Loose
}

// A node of a blueprint by what it stands for, the same across models of the script while that stays: the behaviour, a state by its name,
// a body's condition by its state and body, a command by its state, body and place, a packet or const by its name, an assigner by its place
// and a loose node by the ID its layout keeps it under. Its text is what the layout file keeps places under: behaviour, state:Idle,
// condition:Idle/1, command:Idle/1/0, packet:ControlPacket_1, const:SPEED, assigner:0, loose:1a2b3c4d
internal readonly record struct BlueprintNodeKey(BlueprintKeyKind Kind, string Name = "", int Body = -1, int Index = -1)
{
    public static BlueprintNodeKey Behaviour { get; } = new(BlueprintKeyKind.Behaviour);

    public static BlueprintNodeKey State(string state) => new(BlueprintKeyKind.State, state);

    public static BlueprintNodeKey Condition(string state, int body) => new(BlueprintKeyKind.Condition, state, body);

    public static BlueprintNodeKey Command(string state, int body, int index) => new(BlueprintKeyKind.Command, state, body, index);

    public static BlueprintNodeKey Packet(string packet) => new(BlueprintKeyKind.Packet, packet);

    public static BlueprintNodeKey Const(string name) => new(BlueprintKeyKind.Const, name);

    public static BlueprintNodeKey Assigner(int index) => new(BlueprintKeyKind.Assigner, Index: index);

    public static BlueprintNodeKey Loose(string id) => new(BlueprintKeyKind.Loose, id);

    // Whether it's a node of a state's: the state itself, a body's condition or a command
    public bool IsOfState(string state) => Kind is BlueprintKeyKind.State or BlueprintKeyKind.Condition or BlueprintKeyKind.Command && Name == state;

    public override string ToString()
    {
        return Kind switch
        {
            BlueprintKeyKind.Behaviour => "behaviour",
            BlueprintKeyKind.State => $"state:{Name}",
            BlueprintKeyKind.Condition => Invariant($"condition:{Name}/{Body}"),
            BlueprintKeyKind.Command => Invariant($"command:{Name}/{Body}/{Index}"),
            BlueprintKeyKind.Packet => $"packet:{Name}",
            BlueprintKeyKind.Const => $"const:{Name}",
            BlueprintKeyKind.Assigner => Invariant($"assigner:{Index}"),
            _ => $"loose:{Name}"
        };
    }

    // The key of its text, none for text that isn't one
    public static BlueprintNodeKey? Parse(string? text)
    {
        if (text == null)
        {
            return null;
        }

        if (text == "behaviour")
        {
            return Behaviour;
        }

        var colon = text.IndexOf(':');
        if (colon <= 0 || colon == text.Length - 1)
        {
            return null;
        }

        var rest = text[(colon + 1)..];
        switch (text[..colon])
        {
            case "state":
                return State(rest);
            case "packet":
                return Packet(rest);
            case "const":
                return Const(rest);
            case "loose":
                return Loose(rest);
            case "assigner":
                return Number(rest) is { } assigner ? Assigner(assigner) : null;
            case "condition":
            {
                var slash = rest.LastIndexOf('/');
                return slash > 0 && Number(rest[(slash + 1)..]) is { } body ? Condition(rest[..slash], body) : null;
            }
            case "command":
            {
                var last = rest.LastIndexOf('/');
                var slash = last > 0 ? rest.LastIndexOf('/', last - 1) : -1;
                return slash > 0 && Number(rest[(slash + 1)..last]) is { } body && Number(rest[(last + 1)..]) is { } index ? Command(rest[..slash], body, index) : null;
            }
            default:
                return null;
        }
    }

    private static int? Number(string text)
    {
        return text.Length > 0 && char.IsAsciiDigit(text[0]) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

// A pin of a node: the node's key and the pin's name on it (in, out, start, arg:0, arg:0.slotCount, section:1/command:2, setting:Space, ...)
internal readonly record struct BlueprintPinKey(BlueprintNodeKey Node, string Name)
{
    public override string ToString() => $"{Node}#{Name}";
}
