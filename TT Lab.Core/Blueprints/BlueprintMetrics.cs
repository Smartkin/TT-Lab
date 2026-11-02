using System;
using System.Collections.Generic;
using System.Linq;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Blueprints;

// The geometry of a blueprint's nodes (and of the cards of before them, which the card canvas still binds to), which the canvas's templates
// bind to: a node's size worked out here is its view's, its height going by the pins it shows. Every size is a multiple of 8, a node's
// width and the gaps between them of the grid's 16
internal static class BlueprintMetrics
{
    // What nodes, frames and notes snap to
    public const int GridSize = 16;
    // The title, with the node's own output (or a state's In, the behaviour's Start)
    public const int NodeHeaderHeight = 32;
    public const int PinRowHeight = 24;
    // A packed argument's name above its fields' pins
    public const int GroupRowHeight = 24;
    // A body's kind with its Condition and Next pins
    public const int SectionHeaderHeight = 32;
    public const int SectionGap = 8;
    // "Show N more" under the pins shown, of the pins folded away
    public const int MoreRowHeight = 24;
    // A state's Add body
    public const int AddBodyHeight = 32;
    public const int NodePadding = 8;
    // Between nodes stacked in a column, a state and its column of conditions and commands
    public const int NodeGap = 32;
    public const int ColumnGap = 64;

    public static int Width(BlueprintNodeKind kind)
    {
        return kind switch
        {
            BlueprintNodeKind.Behaviour => 256,
            BlueprintNodeKind.State => 288,
            BlueprintNodeKind.Condition => 256,
            BlueprintNodeKind.Command => 288,
            BlueprintNodeKind.Packet => 288,
            BlueprintNodeKind.Const => 224,
            _ => 240
        };
    }

    // The node's height: its title, the rows of the pins it shows (a packed argument's fields under its name), its sections each with its
    // head, "Show N more" when it folds pins away and a state's Add body
    public static int Height(BlueprintNode node)
    {
        var height = 2 * NodePadding + NodeHeaderHeight + Rows(node.Pins.Where(pin => !InHeader(pin)));
        foreach (var section in node.Sections)
        {
            height += SectionGap + SectionHeaderHeight + Rows(section.Pins.Where(pin => !InSectionHeader(pin)));
        }

        if (node.FoldedCount > 0)
        {
            height += MoreRowHeight;
        }

        return node.Kind == BlueprintNodeKind.State ? height + AddBodyHeight : height;
    }

    // Where a pin's row is in its node, from the node's top: a pin of the title's or a section's head at their middle; none for one folded
    // away (or not of the node)
    public static int? PinOffset(BlueprintNode node, BlueprintPinKey pin)
    {
        var top = NodePadding;
        if (node.Pins.FirstOrDefault(candidate => candidate.Key == pin) is { } own && InHeader(own))
        {
            return top + NodeHeaderHeight / 2;
        }

        top += NodeHeaderHeight;
        string? group = null;
        foreach (var candidate in node.Pins.Where(candidate => !InHeader(candidate) && !candidate.IsFolded))
        {
            (top, group) = GroupRow(candidate, top, group);
            if (candidate.Key == pin)
            {
                return top + PinRowHeight / 2;
            }

            top += PinRowHeight;
        }

        foreach (var section in node.Sections)
        {
            top += SectionGap;
            if (section.Pins.Any(candidate => candidate.Key == pin && InSectionHeader(candidate)))
            {
                return top + SectionHeaderHeight / 2;
            }

            top += SectionHeaderHeight;
            foreach (var candidate in section.Pins.Where(candidate => !InSectionHeader(candidate) && !candidate.IsFolded))
            {
                if (candidate.Key == pin)
                {
                    return top + PinRowHeight / 2;
                }

                top += PinRowHeight;
            }
        }

        return null;
    }

    // The node's own output, a state's In and the behaviour's Start are in its title's row
    public static bool InHeader(BlueprintPin pin) => pin.Section < 0 && pin.Key.Name is BlueprintGraph.Out or BlueprintGraph.In or BlueprintGraph.Start;

    // A body's Condition and Next are in its head's row
    public static bool InSectionHeader(BlueprintPin pin) => pin.Key.Name.EndsWith("/condition") || pin.Key.Name.EndsWith("/next");

    private static int Rows(IEnumerable<BlueprintPin> pins)
    {
        var height = 0;
        string? group = null;
        foreach (var pin in pins.Where(pin => !pin.IsFolded))
        {
            (height, group) = GroupRow(pin, height, group);
            height += PinRowHeight;
        }

        return height;
    }

    // A field's pin of another packed argument than the pin before it has its argument's name above it
    private static (int Top, string? Group) GroupRow(BlueprintPin pin, int top, string? group)
    {
        return pin.Group != null && pin.Group != group ? (top + GroupRowHeight, pin.Group) : (top, pin.Group);
    }

    // The place snapped to the grid, the nearest point of it
    public static BlueprintPoint Snap(BlueprintPoint point) => new(Snap(point.X), Snap(point.Y));

    public static int Snap(int value) => (int)Math.Round(value / (double)GridSize, MidpointRounding.AwayFromZero) * GridSize;

    // The grid's first line at the value or past it
    public static int SnapUp(int value) => (int)Math.Ceiling(value / (double)GridSize) * GridSize;

    public const int CardWidth = 300;
    // Above the header and below the last row
    public const int CardPadding = 8;
    // The state's name and the Start badge
    public const int HeaderHeight = 32;
    // The child behaviour or object slot, and the Interrupting chip
    public const int ChipLineHeight = 24;
    // The control packet's summary, collapsed
    public const int PacketLineHeight = 24;
    // The state's leading comments, a line each
    public const int DescriptionLineHeight = 16;
    public const int MaxDescriptionLines = 3;
    // "Ends the behaviour", a state without bodies
    public const int EndsLineHeight = 24;

    // A body's row: its head (if Cond(p) > t, else, completion), its window, weight and restart chips, then its commands
    public const int RowHeadHeight = 24;
    public const int RowChipsHeight = 20;
    public const int CommandLineHeight = 18;
    // Then a line of "+N more"
    public const int MaxCommandLines = 4;
    public const int RowPadding = 6;
    public const int RowSpacing = 4;

    // Between cards: across a column of the layout and between its columns
    public const int NodeSeparation = 40;
    public const int LayerSeparation = 120;

    public static int CommandLines(int commands)
    {
        return commands <= MaxCommandLines ? commands : MaxCommandLines + 1;
    }

    public static int RowHeight(BodySyntax body)
    {
        return RowHeadHeight + RowChipsHeight + CommandLines(body.Commands.Count) * CommandLineHeight + RowPadding;
    }

    // From a card's top to its first row: its padding, header, chips, control packet, description and "Ends the behaviour"
    public static int RowsTop(StateSyntax state)
    {
        var top = CardPadding + HeaderHeight;
        if (state.Child.Reference != null || state.ObjectSlot != null || state.Interrupting != null)
        {
            top += ChipLineHeight;
        }

        if (state.ControlPacket != null)
        {
            top += PacketLineHeight;
        }

        top += Math.Min(state.LeadingComments.Count, MaxDescriptionLines) * DescriptionLineHeight;
        if (state.Bodies.Count == 0)
        {
            top += EndsLineHeight;
        }

        return top;
    }

    public static int CardHeight(StateSyntax state)
    {
        var height = RowsTop(state);
        for (var i = 0; i < state.Bodies.Count; i++)
        {
            height += (i > 0 ? RowSpacing : 0) + RowHeight(state.Bodies[i]);
        }

        return height + CardPadding;
    }
}
