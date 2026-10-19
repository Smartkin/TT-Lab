using System;
using System.Collections.Generic;

namespace TT_Lab.Patching;

// The suffix array of a file by Larsson and Sadakane's qsufsort, the way bsdiff 4.3 sorts (THIRD-PARTY-NOTICES.md): suffixes are put in
// groups of their first h bytes, h doubling, a group split by the group its suffixes have h bytes on. The result has the file's length + 1
// starts, the empty suffix first. bsdiff's split is recursive, here the same splits are made in the same order through a stack of its own:
// a file's groups can nest deep enough to run out of the thread's
internal static class SuffixSort
{
    private const int SmallGroup = 16;

    public static int[] Sort(ReadOnlySpan<byte> data)
    {
        var length = data.Length;
        var groups = new int[length + 1];
        var ranks = new int[length + 1];
        Span<int> buckets = stackalloc int[256];
        foreach (var value in data)
        {
            buckets[value]++;
        }

        for (var i = 1; i < 256; i++)
        {
            buckets[i] += buckets[i - 1];
        }

        for (var i = 255; i > 0; i--)
        {
            buckets[i] = buckets[i - 1];
        }

        buckets[0] = 0;
        for (var i = 0; i < length; i++)
        {
            groups[++buckets[data[i]]] = i;
        }

        groups[0] = length;
        for (var i = 0; i < length; i++)
        {
            ranks[i] = buckets[data[i]];
        }

        ranks[length] = 0;
        for (var i = 1; i < 256; i++)
        {
            if (buckets[i] == buckets[i - 1] + 1)
            {
                groups[buckets[i]] = -1;
            }
        }

        // A negative entry is a run of sorted suffixes that long
        groups[0] = -1;
        var work = new Stack<(bool Assign, int Start, int Length)>();
        for (var h = 1; groups[0] != -(length + 1); h += h)
        {
            var sorted = 0;
            var i = 0;
            while (i < length + 1)
            {
                if (groups[i] < 0)
                {
                    sorted -= groups[i];
                    i -= groups[i];
                    continue;
                }

                if (sorted != 0)
                {
                    groups[i - sorted] = -sorted;
                }

                var group = ranks[groups[i]] + 1 - i;
                Split(groups, ranks, i, group, h, work);
                i += group;
                sorted = 0;
            }

            if (sorted != 0)
            {
                groups[i - sorted] = -sorted;
            }
        }

        for (var i = 0; i < length + 1; i++)
        {
            groups[ranks[i]] = i;
        }

        return groups;
    }

    // bsdiff's split: a group partitioned around the rank its middle suffix has h bytes on, the part ranked lower split, the equal part given
    // its rank (and marked sorted when it's one suffix), the part ranked higher split
    private static void Split(int[] groups, int[] ranks, int start, int length, int h, Stack<(bool Assign, int Start, int Length)> work)
    {
        work.Push((false, start, length));
        while (work.TryPop(out var task))
        {
            if (task.Assign)
            {
                // The equal part, task.Start to task.Start + task.Length, its rank the part's last place
                var last = task.Start + task.Length - 1;
                for (var i = 0; i < task.Length; i++)
                {
                    ranks[groups[task.Start + i]] = last;
                }

                if (task.Length == 1)
                {
                    groups[task.Start] = -1;
                }

                continue;
            }

            (start, length) = (task.Start, task.Length);
            if (length < SmallGroup)
            {
                SplitSmall(groups, ranks, start, length, h);
                continue;
            }

            var pivot = ranks[groups[start + length / 2] + h];
            var less = 0;
            var equal = 0;
            for (var i = start; i < start + length; i++)
            {
                var rank = ranks[groups[i] + h];
                if (rank < pivot)
                {
                    less++;
                }
                else if (rank == pivot)
                {
                    equal++;
                }
            }

            var equalStart = start + less;
            var greaterStart = equalStart + equal;
            var j = 0;
            var k = 0;
            for (var i = start; i < equalStart;)
            {
                var rank = ranks[groups[i] + h];
                if (rank < pivot)
                {
                    i++;
                }
                else if (rank == pivot)
                {
                    (groups[i], groups[equalStart + j]) = (groups[equalStart + j], groups[i]);
                    j++;
                }
                else
                {
                    (groups[i], groups[greaterStart + k]) = (groups[greaterStart + k], groups[i]);
                    k++;
                }
            }

            while (equalStart + j < greaterStart)
            {
                if (ranks[groups[equalStart + j] + h] == pivot)
                {
                    j++;
                }
                else
                {
                    (groups[equalStart + j], groups[greaterStart + k]) = (groups[greaterStart + k], groups[equalStart + j]);
                    k++;
                }
            }

            // Run in bsdiff's order: the lesser part, the equal part, the greater part
            if (start + length > greaterStart)
            {
                work.Push((false, greaterStart, start + length - greaterStart));
            }

            work.Push((true, equalStart, greaterStart - equalStart));
            if (equalStart > start)
            {
                work.Push((false, start, equalStart - start));
            }
        }
    }

    // A small group sorted by selection, each run of equal ranks given its rank
    private static void SplitSmall(int[] groups, int[] ranks, int start, int length, int h)
    {
        int j;
        for (var k = start; k < start + length; k += j)
        {
            j = 1;
            var lowest = ranks[groups[k] + h];
            for (var i = 1; k + i < start + length; i++)
            {
                var rank = ranks[groups[k + i] + h];
                if (rank < lowest)
                {
                    lowest = rank;
                    j = 0;
                }

                if (rank == lowest)
                {
                    (groups[k + j], groups[k + i]) = (groups[k + i], groups[k + j]);
                    j++;
                }
            }

            for (var i = 0; i < j; i++)
            {
                ranks[groups[k + i]] = k + j - 1;
            }

            if (j == 1)
            {
                groups[k] = -1;
            }
        }
    }
}
