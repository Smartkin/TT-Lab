using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using TT_Lab.Tools.Engine.Patches;

namespace TT_Lab.ViewModels.Editors.Behaviour.Blueprint;

// Where a body's commands went when its text changed, which the commands' editors and what's typed in them follow: the commands of the same
// text in the same order (the lines a diff keeps), then one of the same text elsewhere (dragged), then what's left between the same two kept
// ones, in order (changed in place). A card's rows follow its bodies the same way
internal static class CommandAlignment
{
    internal readonly record struct Alignment(int[] Before, bool[] Moved);

    // For each command after, the index it had before (-1 for a new one) and whether it left the order of the others (dragged)
    public static Alignment Align(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        var (removed, added) = LineDiff.Diff(before, after);
        var takes = new int[after.Count];
        Array.Fill(takes, -1);
        var moved = new bool[after.Count];
        var taken = new bool[before.Count];
        var kept = new List<(int Before, int After)>();
        for (int i = 0, j = 0; i < before.Count && j < after.Count;)
        {
            if (removed[i])
            {
                i++;
            }
            else if (added[j])
            {
                j++;
            }
            else
            {
                takes[j] = i;
                taken[i] = true;
                kept.Add((i, j));
                i++;
                j++;
            }
        }

        for (var j = 0; j < after.Count; j++)
        {
            if (takes[j] >= 0)
            {
                continue;
            }

            for (var i = 0; i < before.Count; i++)
            {
                if (!taken[i] && before[i] == after[j])
                {
                    takes[j] = i;
                    taken[i] = true;
                    moved[j] = true;
                    break;
                }
            }
        }

        kept.Add((before.Count, after.Count));
        var (lastBefore, lastAfter) = (-1, -1);
        foreach (var (keptBefore, keptAfter) in kept)
        {
            var i = lastBefore + 1;
            for (var j = lastAfter + 1; j < keptAfter; j++)
            {
                if (takes[j] >= 0)
                {
                    continue;
                }

                while (i < keptBefore && taken[i])
                {
                    i++;
                }

                if (i == keptBefore)
                {
                    break;
                }

                takes[j] = i;
                taken[i] = true;
                i++;
            }

            (lastBefore, lastAfter) = (keptBefore, keptAfter);
        }

        return new Alignment(takes, moved);
    }

    // The items shown for the elements before (one each, in their order) made to follow them: the items of the elements gone go and are
    // forgotten, a moved element's item leaves its place and goes back in at its new one, new elements get an item made at their places, and
    // every item kept is told its element's place now. Only a moved element's item leaves the collection, so the views of the others stay (a
    // command's line typed in keeps the focus, a row its open editor)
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
