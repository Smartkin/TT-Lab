using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

namespace TT_Lab.Tests.Editor;

// Where a body's commands went when its text changed, which the command list's editors and what's typed in them follow
public sealed class CommandAlignmentTests
{
    private static CommandAlignment.Alignment Align(string before, string after) =>
        CommandAlignment.Align(before.Split(' ', StringSplitOptions.RemoveEmptyEntries), after.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public void ACommandTakenOutTakesItsEditorTheOthersMoveUp()
    {
        Assert.Equal([0, 2, 3], Align("N T S F", "N S F").Before);
        Assert.Equal([1, 2, 3], Align("N T S F", "T S F").Before);
        // Of two of a text, the one taken out
        Assert.Equal([0, 2], Align("N X N", "N N").Before);
    }

    [Fact]
    public void OnlyTheDraggedCommandLeavesTheOrderOfTheOthers()
    {
        var dragged = Align("N T S F", "T S F N");
        Assert.Equal([1, 2, 3, 0], dragged.Before);
        Assert.Equal([false, false, false, true], dragged.Moved);
        dragged = Align("N T S F", "N F T S");
        Assert.Equal([0, 3, 1, 2], dragged.Before);
        Assert.Equal([false, true, false, false], dragged.Moved);
        // A command of the same text as the dragged one stays where it was
        Assert.Equal([1, 0, 2], Align("N T N", "T N N").Before);
    }

    [Fact]
    public void ACommandChangedKeepsItsPlaceNewOnesGetNone()
    {
        Assert.Equal([0, 1, 2, 3], Align("A B C D", "A X C D").Before);
        Assert.Equal([false, false, false, false], Align("A B C D", "A X C D").Moved);
        // A line of two: the first in the line's place, the second new
        Assert.Equal([0, 1, -1, 2], Align("A B C", "A X Y C").Before);
        // Put back by an undo
        Assert.Equal([-1, 0, 1, 2], Align("W F N", "T W F N").Before);
        // Two lines made one: the second goes
        Assert.Equal([0, 1, 3], Align("A B C D", "A X D").Before);
        Assert.Equal([-1, -1], Align(string.Empty, "A B").Before);
        Assert.Empty(Align("A B", string.Empty).Before);
    }
}
