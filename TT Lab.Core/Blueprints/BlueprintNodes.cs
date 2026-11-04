using System.Collections.Generic;
using System.Linq;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Blueprints;

internal enum BlueprintNodeKind
{
    Behaviour,
    State,
    Condition,
    Command,
    Packet,
    Const,
    Assigner
}

internal enum BlueprintPinDirection
{
    In,
    Out
}

// What a pin carries (the nodes design's pin types): the structure's flow, commands, conditions, packets and assigners, and values of each
// kind, an enum's each its own (Name), a reference's of each kind (Name); Text for what the definitions don't type (a command they don't know)
internal enum BlueprintPinKind
{
    Flow,
    Command,
    Condition,
    Packet,
    Assigner,
    Float,
    Int,
    Bool,
    Angle,
    Hex,
    Enum,
    Reference,
    Text
}

// A pin's type: its kind and, for an enum or a reference, which one. A wire goes between pins of one type
internal readonly record struct BlueprintPinType(BlueprintPinKind Kind, string? Name = null)
{
    public static BlueprintPinType Flow { get; } = new(BlueprintPinKind.Flow);
    public static BlueprintPinType Command { get; } = new(BlueprintPinKind.Command);
    public static BlueprintPinType Condition { get; } = new(BlueprintPinKind.Condition);
    public static BlueprintPinType Packet { get; } = new(BlueprintPinKind.Packet);
    public static BlueprintPinType Assigner { get; } = new(BlueprintPinKind.Assigner);
    public static BlueprintPinType Bool { get; } = new(BlueprintPinKind.Bool);

    // The flow and the elements of the script that are nodes of their own: what the structure is wired with
    public bool IsStructural => Kind is BlueprintPinKind.Flow or BlueprintPinKind.Command or BlueprintPinKind.Condition or BlueprintPinKind.Packet or BlueprintPinKind.Assigner;

    // The type of the values a slot takes, of a const's value of the kind
    public static BlueprintPinType Of(AgentLabValueKind? kind, string? enumName = null, AgentLabReferenceKind? reference = null)
    {
        return kind switch
        {
            AgentLabValueKind.Float => new BlueprintPinType(BlueprintPinKind.Float),
            AgentLabValueKind.Int => new BlueprintPinType(BlueprintPinKind.Int),
            AgentLabValueKind.Hex => new BlueprintPinType(BlueprintPinKind.Hex),
            AgentLabValueKind.Bool => Bool,
            AgentLabValueKind.Angle => new BlueprintPinType(BlueprintPinKind.Angle),
            AgentLabValueKind.Enum => new BlueprintPinType(BlueprintPinKind.Enum, enumName),
            AgentLabValueKind.Comparison => new BlueprintPinType(BlueprintPinKind.Enum, "Comparison"),
            AgentLabValueKind.Reference => new BlueprintPinType(BlueprintPinKind.Reference, reference?.ToString()),
            _ => new BlueprintPinType(BlueprintPinKind.Text)
        };
    }

    public override string ToString() => Name == null ? Kind.ToString() : $"{Kind}({Name})";
}

// What edits a pin's value while nothing is wired to it: nothing for the structure's pins, a number box, a hex box, a check box, a list of
// choices (an enum, the comparison, a graph's priority, an object slot), a reference's searchable list, text for what has no type
internal enum BlueprintPinEditor
{
    None,
    Number,
    Hex,
    CheckBox,
    Choices,
    Reference,
    Text
}

// A pin of a node. Inputs of values have their place in the script (Site, of the loose node's own script for a loose node's) and what
// it takes (Slot); a pin of a numbered list (a body's commands, the starter's assigners) has its place in it, an empty one none
internal sealed class BlueprintPin
{
    public required BlueprintPinKey Key { get; init; }
    public required string Label { get; init; }
    public required BlueprintPinDirection Direction { get; init; }
    public required BlueprintPinType Type { get; init; }
    public BlueprintPinEditor Editor { get; init; }
    // A section's index, -1 for a pin of the node itself
    public int Section { get; init; } = -1;
    // The packed argument a field's pin is of
    public string? Group { get; init; }
    public string? Description { get; init; }
    public ValueSite? Site { get; init; }
    public ValueSlot? Slot { get; init; }
    // As the script has it written, null for nothing written; a tagged literal const's value its number alone (Tag)
    public string? Value { get; init; }
    // A const's value of a tagged literal (Float(x), Int(x), Angle(x)): the tag the script writes the number in (TaggedLiterals)
    public string? Tag { get; init; }
    // What a new node has there (null: nothing written)
    public string? NewValue { get; init; }
    public IReadOnlyList<string> Choices { get; init; } = [];
    public AgentLabReferenceSpec? Reference { get; init; }
    // Whether it holds what a new node has there (0, false, not given, a reference's none)
    public bool IsDefault { get; init; }
    // Hidden under the node's "Show N more" (decision 5): at a new node's value, nothing wired to it, the node not unfolded
    public bool IsFolded { get; init; }
    // Shown only because the canvas keeps it shown (BlueprintGraph.Kept): folding the node again folds it
    public bool IsKept { get; init; }
    // Shown greyed, with why: a value the game doesn't read as it's set (RefListIndex of an assigner of another type, a completion body's
    // threshold, window and weight), a weight not written
    public string? WhyGrayed { get; init; }
    public bool IsGrayed => WhyGrayed != null;
    public string? WhyNoConstants { get; init; }
    // A tagged argument's value (a tagged literal or Prop(n) goes there), or the output of a const of a tagged literal, which goes only
    // into such a pin
    public bool IsTagged { get; init; }
    public bool TakesConstants => Direction == BlueprintPinDirection.In && !Type.IsStructural && WhyNoConstants == null;
    // How many wires it takes: an input one, a flow input any, a packet's or const's output any, the rest one
    public int MostWires { get; init; } = 1;
    // A numbered list's: its place among the list's pins, the command or assigner wired to it (-1 for an empty one) and the place a node
    // wired into it goes at
    public int ListIndex { get; init; } = -1;
    public int Element { get; init; } = -1;
    public int InsertAt { get; init; } = -1;
    // The gap an empty pin put into the list is (the list's last pin is none)
    public BlueprintGap? Gap { get; init; }

    public bool IsEmptySlot => ListIndex >= 0 && Element < 0;

    // The instance property a tagged argument's or packet's data value is (Prop(n), InstanceFloat[n]), null for another value
    public bool IsProperty => Value != null && Slot?.PropertyForm is AgentLabPropertyForm.Prop or AgentLabPropertyForm.InstanceFloat &&
                              (Value.StartsWith("Prop(") || Value.StartsWith("InstanceFloat["));

    public override string ToString() => $"{Key} {Type} = {Value}";
}

// A body of a state: its kind and its pins
internal sealed class BlueprintSection
{
    public required int Index { get; init; }
    public required BodyKind Kind { get; init; }
    public required IReadOnlyList<BlueprintPin> Pins { get; init; }
    public BodySyntax? Syntax { get; init; }

    public string Title => Kind switch
    {
        BodyKind.If => "if",
        BodyKind.Else => "else",
        _ => "completion"
    };
}

// A node of a blueprint: its key, kind, what it shows and its pins, where it is (its layout's place, or one worked out) and how big it is
internal sealed class BlueprintNode
{
    public required BlueprintNodeKey Key { get; init; }
    public required BlueprintNodeKind Kind { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public bool IsLoose { get; init; }
    // The pins of the node itself in their order, then its sections' (a state's bodies)
    public required IReadOnlyList<BlueprintPin> Pins { get; init; }
    public IReadOnlyList<BlueprintSection> Sections { get; init; } = [];
    public bool IsUnfolded { get; init; }
    // Where it is in the text (a loose node's in its own script), for selection and diagnostics
    public TextSpan? Span { get; init; }
    // A loose node's own script (its text with the main script's consts), what its pins' sites are of; null for the script's nodes
    public AgentLabScript? Script { get; init; }
    // Why a loose node's text doesn't read, null when it does
    public string? Problem { get; init; }
    public BlueprintPoint Place { get; set; }
    // Whether the layout has a place of its own for it (else it's worked out, BlueprintPlacement)
    public bool HasOwnPlace { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    public IEnumerable<BlueprintPin> AllPins => Pins.Concat(Sections.SelectMany(section => section.Pins));

    // The enum a const node's value is of, its type of node: null for another node
    public string? ConstEnum => Kind == BlueprintNodeKind.Const && Pins.FirstOrDefault(pin => pin.Direction == BlueprintPinDirection.Out)?.Type is
        { Kind: BlueprintPinKind.Enum, Name: { } name } ? name : null;

    public int FoldedCount => AllPins.Count(pin => pin.IsFolded);

    // The pins folding it again would fold: the ones kept shown
    public int KeptCount => AllPins.Count(pin => pin.IsKept);

    public override string ToString() => $"{Key} {Title}";
}

// A wire from an output to an input. A const's wire the code made into a pin of another type (an integer const where a float goes, which
// the compiler takes) says why it isn't one CanWire would make, for the canvas to mark it
internal readonly record struct BlueprintWire(BlueprintPinKey From, BlueprintPinKey To)
{
    public string? Mismatch { get; init; }

    public bool Joins(BlueprintPinKey from, BlueprintPinKey to) => From == from && To == to;
}

// An empty pin put into a numbered list before the element of the index (a body's commands by its state and body, the starter's assigners
// with no state), which a node wired into it goes at; session state, never in the layout
internal readonly record struct BlueprintGap(string? State, int Body, int Before)
{
    public static BlueprintGap OfAssigners(int before) => new(null, -1, before);
}
