using System;
using System.Collections.Generic;
using System.Linq;

namespace TT_Lab.Mods.Install;

// What a move in the load order made of the player's order (the IDs as the player has them now), and why mods went elsewhere than where they
// were dropped
internal sealed record OrderMove(IReadOnlyList<string> Order, IReadOnlyList<string> Reasons);

// The order an install layers its mods in (Q12): a mod after every mod it depends on, otherwise in the player's order. A later mod's value of
// something two mods set wins
internal static class LoadOrder
{
    // The mods arranged: each after the mods of the list it depends on, otherwise in the player's order, a mod the player's order doesn't
    // have after the ones it has, by ID. Mods depending on each other in a circle are no order: the circle's IDs come back instead, in the
    // order they depend on each other
    public static IReadOnlyList<ModManifest> Arrange(IReadOnlyList<ModManifest> mods, IReadOnlyList<string> playerOrder, out IReadOnlyList<string>? cycle)
    {
        var byId = new Dictionary<string, ModManifest>(StringComparer.Ordinal);
        foreach (var mod in mods)
        {
            byId.TryAdd(mod.Id, mod);
        }

        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in playerOrder)
        {
            rank.TryAdd(id, rank.Count);
        }

        int RankOf(string id) => rank.TryGetValue(id, out var place) ? place : int.MaxValue;

        var dependencies = byId.Values.ToDictionary(mod => mod.Id, mod => mod.Dependencies.Select(dependency => dependency.Id).Where(byId.ContainsKey).Distinct().ToList(),
            StringComparer.Ordinal);
        var waiting = dependencies.ToDictionary(pair => pair.Key, pair => pair.Value.Count, StringComparer.Ordinal);
        var dependents = byId.Keys.ToDictionary(id => id, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var (id, needs) in dependencies)
        {
            foreach (var need in needs)
            {
                dependents[need].Add(id);
            }
        }

        // Kahn's: of the mods whose dependencies are placed, the first of the player's order goes next
        var ready = new SortedSet<(int Rank, string Id)>(waiting.Where(pair => pair.Value == 0).Select(pair => (RankOf(pair.Key), pair.Key)), ReadyOrder.Instance);
        var arranged = new List<ModManifest>();
        while (ready.Count > 0)
        {
            var next = ready.Min;
            ready.Remove(next);
            arranged.Add(byId[next.Id]);
            foreach (var dependent in dependents[next.Id])
            {
                if (--waiting[dependent] == 0)
                {
                    ready.Add((RankOf(dependent), dependent));
                }
            }
        }

        if (arranged.Count == byId.Count)
        {
            cycle = null;
            return arranged;
        }

        cycle = FindCycle(dependencies, waiting.Where(pair => pair.Value > 0).Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal));
        return [];
    }

    // The mod dropped at the place (an index of the arranged mods) and the mods arranged again: a mod dropped above one it depends on goes
    // below it, one dropped below a mod depending on it takes that mod below itself, each told
    public static OrderMove Move(IReadOnlyList<ModManifest> mods, IReadOnlyList<string> playerOrder, string id, int index)
    {
        var arranged = Arrange(mods, playerOrder, out var cycle);
        if (cycle != null)
        {
            return new OrderMove(playerOrder, [$"{Join(cycle)} depend on each other in a circle, they have no order"]);
        }

        var order = arranged.Select(mod => mod.Id).ToList();
        if (!order.Remove(id))
        {
            return new OrderMove(order, []);
        }

        order.Insert(Math.Clamp(index, 0, order.Count), id);
        var placed = Arrange(mods, order, out _).Select(mod => mod.Id).ToList();
        var reasons = new List<string>();
        var dropped = order.IndexOf(id);
        var landed = placed.IndexOf(id);
        var names = mods.ToDictionary(mod => mod.Id, mod => mod.Name, StringComparer.Ordinal);
        var moved = mods.First(mod => mod.Id == id);
        var below = DependencyClosure(moved, mods).Where(dependency => order.IndexOf(dependency) > dropped).ToList();
        if (landed > dropped && below.Count > 0)
        {
            reasons.Add($"{moved.Name} depends on {Join(below.Select(dependency => names[dependency]))}, it goes below {(below.Count > 1 ? "them" : "it")}");
        }

        // The mods depending on it the player had above it: they go below it whatever else waits
        var pushed = DependentsOf(id, mods).Where(other => order.IndexOf(other) < dropped).ToList();
        if (pushed.Count > 0)
        {
            reasons.Add($"{Join(pushed.Select(other => names[other]))} {(pushed.Count > 1 ? "depend" : "depends")} on {moved.Name}, " +
                        $"{(pushed.Count > 1 ? "they go" : "it goes")} below it");
        }

        return new OrderMove(placed, reasons);
    }

    // The mods of the list that depend on the mod, through others too: what disabling it asks to disable with it, in the list's order
    public static IReadOnlyList<string> DependentsOf(string id, IReadOnlyList<ModManifest> mods)
    {
        var dependents = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>([id]);
        while (pending.TryPop(out var current))
        {
            foreach (var mod in mods.Where(mod => mod.Dependencies.Any(dependency => dependency.Id == current)))
            {
                if (mod.Id != id && dependents.Add(mod.Id))
                {
                    pending.Push(mod.Id);
                }
            }
        }

        return mods.Select(mod => mod.Id).Where(dependents.Contains).Distinct().ToList();
    }

    private static string Join(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count <= 1 ? string.Join(string.Empty, list) : $"{string.Join(", ", list.Take(list.Count - 1))} and {list[^1]}";
    }

    // The mods of the list the mod depends on, through others too
    private static HashSet<string> DependencyClosure(ModManifest mod, IReadOnlyList<ModManifest> mods)
    {
        var byId = mods.GroupBy(other => other.Id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var closure = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<ModManifest>([mod]);
        while (pending.TryPop(out var current))
        {
            foreach (var dependency in current.Dependencies)
            {
                if (byId.TryGetValue(dependency.Id, out var found) && closure.Add(found.Id))
                {
                    pending.Push(found);
                }
            }
        }

        return closure;
    }

    // A mod left waiting has a dependency left waiting: followed from one, they come round to a mod again, that circle (in the order they
    // depend on each other)
    private static IReadOnlyList<string> FindCycle(Dictionary<string, List<string>> dependencies, IReadOnlySet<string> waiting)
    {
        var path = new List<string>();
        var onPath = new Dictionary<string, int>(StringComparer.Ordinal);
        var current = waiting.Order(StringComparer.Ordinal).First();
        while (onPath.TryAdd(current, path.Count))
        {
            path.Add(current);
            current = dependencies[current].Where(waiting.Contains).Order(StringComparer.Ordinal).First();
        }

        return path.Skip(onPath[current]).ToList();
    }

    private sealed class ReadyOrder : IComparer<(int Rank, string Id)>
    {
        public static ReadyOrder Instance { get; } = new();

        public int Compare((int Rank, string Id) x, (int Rank, string Id) y)
        {
            var byRank = x.Rank.CompareTo(y.Rank);
            return byRank != 0 ? byRank : string.CompareOrdinal(x.Id, y.Id);
        }
    }
}
