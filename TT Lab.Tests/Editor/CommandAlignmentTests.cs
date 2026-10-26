using System.Collections.ObjectModel;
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

    // The items shown for the elements (a body's command editors, a card's rows) follow the alignment in the collection: only a moved
    // element's item leaves it and goes back in, a gone element's goes and is forgotten, a new element's is made at its place, and every item
    // kept is told its element's place
    [Fact]
    public void ItemsFollowTheirElementsOnlyTheMovedOnesLeavingTheCollection()
    {
        var dragged = Apply("N T S F", "T S F N");
        Assert.Equal(["t", "s", "f", "n"], dragged.Items);
        Assert.Equal(["- n", "+ n"], dragged.Changes);
        Assert.Equal([("t", 0), ("s", 1), ("f", 2), ("n", 3)], dragged.Kept);
        Assert.Empty(dragged.Forgotten);

        var taken = Apply("A B C D", "A X D");
        Assert.Equal(["a", "b", "d"], taken.Items);
        Assert.Equal(["- c"], taken.Changes);
        Assert.Equal(["c"], taken.Forgotten);
        Assert.Equal([("a", 0), ("b", 1), ("d", 2)], taken.Kept);

        var added = Apply("A B C", "A X Y C");
        Assert.Equal(["a", "b", "made 2", "c"], added.Items);
        Assert.Equal(["+ made 2"], added.Changes);
        Assert.Equal([("a", 0), ("b", 1), ("c", 3)], added.Kept);
    }

    private sealed record Applied(List<string> Items, List<string> Changes, List<string> Forgotten, List<(string Item, int At)> Kept);

    // The items before are the elements before in lower case
    private static Applied Apply(string before, string after)
    {
        var items = new ObservableCollection<string>(before.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(element => element.ToLowerInvariant()));
        var applied = new Applied([], [], [], []);
        items.CollectionChanged += (_, change) =>
        {
            applied.Changes.AddRange(change.OldItems?.Cast<string>().Select(item => $"- {item}") ?? []);
            applied.Changes.AddRange(change.NewItems?.Cast<string>().Select(item => $"+ {item}") ?? []);
        };
        CommandAlignment.Apply(items, Align(before, after), at => $"made {at}", applied.Forgotten.Add, (item, at) => applied.Kept.Add((item, at)));
        applied.Items.AddRange(items);
        return applied;
    }
}
