using System;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Blueprints;

// The geometry of a blueprint's cards, which the canvas's templates bind to: the sizes worked out here are the cards' own until a row is
// expanded. Every height is even, so a card's middle is a whole pixel
internal static class BlueprintMetrics
{
    public const int CardWidth = 300;
    // Above the header and below the last row
    public const int CardPadding = 8;
    // The state's name and the Start badge
    public const int HeaderHeight = 32;
    // The child behaviour or object slot, and the Interrupting and SkipFirstBody chips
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
        if (state.Child.Reference != null || state.ObjectSlot != null || state.Interrupting != null || state.SkipFirstBody != null)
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
