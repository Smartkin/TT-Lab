using System;
using System.Collections.Generic;

namespace TT_Lab.Tools.Engine.Patches;

// Myers' O(ND) difference of two lists of lines in linear space, the way diff-match-patch's bisect does it: the furthest reaching paths are
// followed from both ends a difference at a time (paths that run off the grid narrowing the diagonals walked) until they overlap, where the
// problem splits in two of fewer differences each, down to what's left of one side once the common head and tail are taken off. It marks the
// lines of each side that aren't in the common subsequence it found; the same lists always give the same marks
internal static class LineDiff
{
    public static (bool[] Removed, bool[] Added) Diff(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var a = new int[before.Count];
        var b = new int[after.Count];
        for (var i = 0; i < a.Length; i++)
        {
            a[i] = IdOf(ids, before[i]);
        }

        for (var i = 0; i < b.Length; i++)
        {
            b[i] = IdOf(ids, after[i]);
        }

        var removed = new bool[a.Length];
        var added = new bool[b.Length];
        Compare(a, 0, a.Length, b, 0, b.Length, removed, added);
        return (removed, added);
    }

    private static int IdOf(Dictionary<string, int> ids, string line)
    {
        if (!ids.TryGetValue(line, out var id))
        {
            id = ids.Count;
            ids[line] = id;
        }

        return id;
    }

    // The second half goes round the loop, the first is a call: each has fewer differences than the range split
    private static void Compare(int[] a, int aStart, int aEnd, int[] b, int bStart, int bEnd, bool[] removed, bool[] added)
    {
        while (true)
        {
            while (aStart < aEnd && bStart < bEnd && a[aStart] == b[bStart])
            {
                aStart++;
                bStart++;
            }

            while (aStart < aEnd && bStart < bEnd && a[aEnd - 1] == b[bEnd - 1])
            {
                aEnd--;
                bEnd--;
            }

            var split = aStart == aEnd || bStart == bEnd ? null : Bisect(a, aStart, aEnd, b, bStart, bEnd);
            if (split is not { } point || point.X == aStart && point.Y == bStart || point.X == aEnd && point.Y == bEnd)
            {
                // One side is empty, or nothing is common
                Array.Fill(removed, true, aStart, aEnd - aStart);
                Array.Fill(added, true, bStart, bEnd - bStart);
                return;
            }

            Compare(a, aStart, point.X, b, bStart, point.Y, removed, added);
            aStart = point.X;
            bStart = point.Y;
        }
    }

    // Where an optimal path splits, none when the ranges have nothing in common. Diagonal k holds the points where x - y is k, the reverse
    // paths counted from the ranges' ends
    private static (int X, int Y)? Bisect(int[] a, int aStart, int aEnd, int[] b, int bStart, int bEnd)
    {
        var n = aEnd - aStart;
        var m = bEnd - bStart;
        var most = (n + m + 1) / 2;
        var offset = most;
        var length = 2 * most + 2;
        var forward = new int[length];
        var reverse = new int[length];
        Array.Fill(forward, -1);
        Array.Fill(reverse, -1);
        forward[offset + 1] = 0;
        reverse[offset + 1] = 0;
        var delta = n - m;
        // The paths meet going forward when the difference of the lengths is odd, going backward otherwise
        var front = (delta & 1) != 0;
        int forwardStart = 0, forwardEnd = 0, reverseStart = 0, reverseEnd = 0;
        for (var d = 0; d < most; d++)
        {
            for (var k = -d + forwardStart; k <= d - forwardEnd; k += 2)
            {
                var at = offset + k;
                var x = k == -d || k != d && forward[at - 1] < forward[at + 1] ? forward[at + 1] : forward[at - 1] + 1;
                var y = x - k;
                while (x < n && y < m && a[aStart + x] == b[bStart + y])
                {
                    x++;
                    y++;
                }

                forward[at] = x;
                if (x > n)
                {
                    // Off the right of the grid
                    forwardEnd += 2;
                }
                else if (y > m)
                {
                    // Off its bottom
                    forwardStart += 2;
                }
                else if (front)
                {
                    var mirror = offset + delta - k;
                    if (mirror >= 0 && mirror < length && reverse[mirror] != -1 && x >= n - reverse[mirror])
                    {
                        return (aStart + x, bStart + y);
                    }
                }
            }

            for (var k = -d + reverseStart; k <= d - reverseEnd; k += 2)
            {
                var at = offset + k;
                var x = k == -d || k != d && reverse[at - 1] < reverse[at + 1] ? reverse[at + 1] : reverse[at - 1] + 1;
                var y = x - k;
                while (x < n && y < m && a[aEnd - 1 - x] == b[bEnd - 1 - y])
                {
                    x++;
                    y++;
                }

                reverse[at] = x;
                if (x > n)
                {
                    reverseEnd += 2;
                }
                else if (y > m)
                {
                    reverseStart += 2;
                }
                else if (!front)
                {
                    var mirror = offset + delta - k;
                    if (mirror >= 0 && mirror < length && forward[mirror] != -1)
                    {
                        var forwardX = forward[mirror];
                        var forwardY = offset + forwardX - mirror;
                        if (forwardX >= n - x)
                        {
                            return (aStart + forwardX, bStart + forwardY);
                        }
                    }
                }
            }
        }

        return null;
    }
}
