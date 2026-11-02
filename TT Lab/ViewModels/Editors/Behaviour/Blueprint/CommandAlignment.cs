using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using TT_Lab.Blueprints;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// Where the elements of a list went when their texts changed (BlueprintAlignment), which what's shown of them follows: a card's rows its
// bodies, and the field typed in a row's place with it
internal static class CommandAlignment
{
    internal readonly record struct Alignment(int[] Before, bool[] Moved);

    // For each element after, the index it had before (-1 for a new one) and whether it left the order of the others (moved)
    public static Alignment Align(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        var (takes, moved) = BlueprintAlignment.Align(before, after);
        return new Alignment(takes, moved);
    }

    // The items shown for the elements before (one each, in their order) made to follow them: the items of the elements gone go and are
    // forgotten, a moved element's item leaves its place and goes back in at its new one, new elements get an item made at their places, and
    // every item kept is told its element's place now. Only a moved element's item leaves the collection, so the views of the others stay (a
    // row the field typed in its place, and the focus)
    public static void Apply<T>(ObservableCollection<T> items, Alignment alignment, Func<int, T> make, Action<T> forget, Action<T, int> keep)
    {
        var (before, moved) = alignment;
        var shown = items.ToList();
        var kept = before.Where(index => index >= 0).ToHashSet();
        for (var i = shown.Count - 1; i >= 0; i--)
        {
            if (!kept.Contains(i))
            {
                items.RemoveAt(i);
                forget(shown[i]);
            }
        }

        for (var at = 0; at < before.Length; at++)
        {
            if (moved[at])
            {
                items.Remove(shown[before[at]]);
            }
        }

        // What's left is in the elements' order: the moved items and new ones go in at their places
        for (var at = 0; at < before.Length; at++)
        {
            if (before[at] < 0)
            {
                items.Insert(at, make(at));
            }
            else if (moved[at])
            {
                items.Insert(at, shown[before[at]]);
            }
        }

        for (var at = 0; at < before.Length; at++)
        {
            if (before[at] >= 0)
            {
                keep(shown[before[at]], at);
            }
        }
    }
}
