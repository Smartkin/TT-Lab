using System;
using System.Collections.Generic;
using TT_Lab.Tools.Engine.Patches;

namespace TT_Lab.Blueprints;

// Where the elements of a list went when their texts changed, which what's shown of them follows (a state's bodies, a body's commands, the
// starter's assigners): the elements of the same text in the same order (the lines a diff keeps), then one of the same text elsewhere
// (moved), then what's left between the same two kept ones, in order (changed in place)
internal static class BlueprintAlignment
{
    internal readonly record struct Alignment(int[] Before, bool[] Moved);

    // For each element after, the index it had before (-1 for a new one) and whether it left the order of the others (moved)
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
}
