using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;

namespace TT_Lab.Project.Links;

// What a holder's extractors found in it and the files they read: the links as written and the names, and whether that's only some of them
// (a script that doesn't parse)
internal sealed record Extraction(string Key, LinkStamp[] Stamps, IReadOnlyList<(string Raw, string Kind)> Links, IReadOnlyList<(string Name, string Kind)> Names, bool Failed,
    bool Partial = false);

// The links of every holder by their targets, URIs and names kept once each as numbers. A link's target is its canonical asset: a pack
// alias's is its command sequence. Links to nothing stay, links to no asset (Empty, TT Lab's built-in meshes and folders) and to the holder
// itself don't count. Not thread safe, the index guards it
internal sealed class LinkModel
{
    private static readonly string EmptyUri = LabURI.Empty.ToString();
    private static readonly string[] BuiltInPrefixes = ["res://__GLOBAL__/", "res://__GLOBAL_FOLDER__/"];

    internal readonly record struct Link(int Target, int Raw, int Kind, LinkFlags Flags);

    internal readonly record struct NameLink(int Name, int Kind, int Target);

    internal sealed class Holder
    {
        public required int Key { get; init; }
        public required LinkStamp[] Stamps { get; init; }
        public required Link[] Links { get; set; }
        public required NameLink[] Names { get; set; }
        public bool Failed { get; init; }
        public bool Partial { get; init; }
    }

    private readonly List<string> _strings = [];
    private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);
    private readonly List<string> _kinds = [];
    private readonly Dictionary<int, Holder> _holders = new();
    private readonly Dictionary<int, List<int>> _byTarget = new();
    private readonly Dictionary<int, List<int>> _byName = new();
    // A pack alias to its command sequence's URI
    private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);

    public int HolderCount => _holders.Count;

    public IEnumerable<Holder> Holders => _holders.Values;

    public static bool IsExcluded(string uri) => uri == EmptyUri || BuiltInPrefixes.Any(prefix => uri.StartsWith(prefix, StringComparison.Ordinal));

    public int Intern(string text)
    {
        if (_ids.TryGetValue(text, out var id))
        {
            return id;
        }

        id = _strings.Count;
        _strings.Add(text);
        _ids.Add(text, id);
        return id;
    }

    public int? Find(string text) => _ids.TryGetValue(text, out var id) ? id : null;

    public string Text(int id) => _strings[id];

    public string KindText(int kind) => _kinds[kind];

    private int KindId(string kind)
    {
        var index = _kinds.IndexOf(kind);
        if (index >= 0)
        {
            return index;
        }

        _kinds.Add(kind);
        return _kinds.Count - 1;
    }

    public Holder? Get(string key) => _ids.TryGetValue(key, out var id) ? Get(id) : null;

    public Holder? Get(int key) => _holders.GetValueOrDefault(key);

    public Holder Apply(Extraction extraction)
    {
        var key = Intern(extraction.Key);
        Remove(key);
        var links = new List<Link>(extraction.Links.Count);
        var seenLinks = new HashSet<(int, int)>();
        foreach (var (raw, kind) in extraction.Links)
        {
            if (IsExcluded(raw))
            {
                continue;
            }

            var rawId = Intern(raw);
            var kindId = KindId(kind);
            if (seenLinks.Add((rawId, kindId)))
            {
                links.Add(Canonical(rawId, kindId));
            }
        }

        var names = new List<NameLink>(extraction.Names.Count);
        var seenNames = new HashSet<(int, int)>();
        foreach (var (name, kind) in extraction.Names)
        {
            var nameId = Intern(name);
            var kindId = KindId(kind);
            if (seenNames.Add((nameId, kindId)))
            {
                names.Add(new NameLink(nameId, kindId, -1));
            }
        }

        var holder = new Holder { Key = key, Stamps = extraction.Stamps, Links = links.ToArray(), Names = names.ToArray(), Failed = extraction.Failed, Partial = extraction.Partial };
        _holders[key] = holder;
        Index(holder);
        return holder;
    }

    public bool Remove(string key) => _ids.TryGetValue(key, out var id) && Remove(id);

    private bool Remove(int key)
    {
        if (!_holders.Remove(key, out var holder))
        {
            return false;
        }

        Unindex(holder);
        return true;
    }

    private Link Canonical(int raw, int kind)
    {
        return _aliases.TryGetValue(_strings[raw], out var sequence) ? new Link(Intern(sequence), raw, kind, LinkFlags.PackAlias) : new Link(raw, raw, kind, LinkFlags.None);
    }

    /// <summary>
    /// Gives the names of the holder the targets the resolver finds, none when it finds nothing
    /// </summary>
    public void Resolve(Holder holder, Func<string, string, string?> resolve)
    {
        if (holder.Names.Length == 0)
        {
            return;
        }

        Unindex(holder);
        holder.Names = holder.Names.Select(name => name with { Target = resolve(_strings[name.Name], _kinds[name.Kind]) is { } target && !IsExcluded(target) ? Intern(target) : -1 }).ToArray();
        Index(holder);
    }

    /// <summary>
    /// Sets what the pack alias stands for (none when it's gone), the holders linking through it are what changed
    /// </summary>
    public List<Holder> SetAlias(string alias, string? sequence)
    {
        if (sequence == null ? !_aliases.Remove(alias) : _aliases.TryGetValue(alias, out var current) && current == sequence)
        {
            return [];
        }

        if (sequence != null)
        {
            _aliases[alias] = sequence;
        }

        var changed = _ids.TryGetValue(alias, out var id) && _byTarget.TryGetValue(id, out var holders) ? holders.Select(key => _holders[key]).ToList() : [];
        foreach (var holder in changed)
        {
            Unindex(holder);
            holder.Links = holder.Links.Select(link => Canonical(link.Raw, link.Kind)).ToArray();
            Index(holder);
        }

        return changed;
    }

    /// <summary>
    /// The command sequence the URI is a pack alias of, none when it's no alias
    /// </summary>
    public string? SequenceOf(string uri) => _aliases.GetValueOrDefault(uri);

    private void Index(Holder holder)
    {
        foreach (var target in TargetsOf(holder))
        {
            Add(_byTarget, target, holder.Key);
        }

        foreach (var name in holder.Names.Select(name => name.Name).Distinct())
        {
            Add(_byName, name, holder.Key);
        }
    }

    private void Unindex(Holder holder)
    {
        foreach (var target in TargetsOf(holder))
        {
            Take(_byTarget, target, holder.Key);
        }

        foreach (var name in holder.Names.Select(name => name.Name).Distinct())
        {
            Take(_byName, name, holder.Key);
        }
    }

    // What the holder is found by: its links' targets and the aliases they're written through, its names' targets, never itself
    private static HashSet<int> TargetsOf(Holder holder)
    {
        var targets = new HashSet<int>();
        foreach (var link in holder.Links)
        {
            targets.Add(link.Target);
            targets.Add(link.Raw);
        }

        foreach (var name in holder.Names)
        {
            if (name.Target >= 0)
            {
                targets.Add(name.Target);
            }
        }

        targets.Remove(holder.Key);
        return targets;
    }

    private static void Add(Dictionary<int, List<int>> index, int key, int holder)
    {
        if (!index.TryGetValue(key, out var holders))
        {
            index[key] = holders = [];
        }

        holders.Add(holder);
    }

    private static void Take(Dictionary<int, List<int>> index, int key, int holder)
    {
        if (!index.TryGetValue(key, out var holders))
        {
            return;
        }

        holders.Remove(holder);
        if (holders.Count == 0)
        {
            index.Remove(key);
        }
    }

    /// <summary>
    /// The holders linking to the target, through an alias of it or by a name finding it too
    /// </summary>
    public List<Holder> Linking(int target) => _byTarget.TryGetValue(target, out var holders) ? holders.Select(key => _holders[key]).ToList() : [];

    public List<Holder> Naming(int name) => _byName.TryGetValue(name, out var holders) ? holders.Select(key => _holders[key]).ToList() : [];

    /// <summary>
    /// The holders whose names find the target: the ones to find again once it changes (a default chunk's particles saved with a system of
    /// another name)
    /// </summary>
    public List<Holder> NamingTarget(int target) => Linking(target).Where(holder => holder.Names.Any(name => name.Target == target)).ToList();

    public IEnumerable<int> Targets => _byTarget.Keys;

    public IEnumerable<Holder> WithNames => _holders.Values.Where(holder => holder.Names.Length > 0);
}
