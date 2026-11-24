using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Pc.Documents;
using TT_Lab.Pc.Packaging;

namespace TT_Lab.Pc;

// Game objects. They link each other, even in circles, so what an object is in a level is its data there and what the objects it links are there: the levels
// whose objects are the same all the way down have one entry of it (a class of them), the others theirs
internal sealed partial class PcPackager
{
    // Passes over which the links of objects a level doesn't have settle. Retail takes one
    private const int MostPasses = 8;

    // What the PS2's chunk files are packed with, nothing of the object's
    private static readonly string[] LeftOut = [nameof(GameObjectData.BehaviourPack), nameof(GameObjectData.ReferencesResources), nameof(GameObjectData.GraphsWithoutStarter)];

    // The values an instance scripts spawn gets
    private static readonly string[] DefaultValues =
        [nameof(GameObjectData.InstanceStateFlags), nameof(GameObjectData.TaggedProperties), nameof(GameObjectData.FloatProperties), nameof(GameObjectData.IntProperties)];

    // An object's data read as a level has it, with its commands. A chunk's copy of an object it has from another chunk lists nothing and holds no commands
    private sealed record ObjectVersion(JObject Json, Content? Pack, bool ListsResources);

    // An object as a level has it: Key is the data but for what the objects it links are, BasePath where the base package has it, Links the objects it links
    // in the data's order, by the asset and the one of Contexts that's meant, none for one the level doesn't have
    private sealed record ObjectContext(DocumentContext Document, string Key, string? BasePath, IReadOnlyList<(string Uri, int? Context)> Links);

    private void MakeObjects()
    {
        var objects = _made.OfType<GameObject>().ToList();
        var read = new ConcurrentDictionary<(string Uri, string? Level), ObjectVersion>();
        ForEach(objects.SelectMany(asset => Versions(asset)).ToList(), "Objects", 0.73, 0.8, version => version.Asset.URI, version =>
        {
            var view = ViewOf(version);
            var json = JsonDocuments.DataOf(view);
            foreach (var name in LeftOut)
            {
                json.Remove(name);
            }

            var data = view.GetData<GameObjectData>();
            var pack = BytesOf(data.GetCompiledPack(_source.Factory).ItemOf<ITwinBehaviourCommandPack>(view));
            read[(version.Asset.URI, version.Level?.Path)] = new ObjectVersion(json, IsEmpty(pack) ? null : Add(pack), data.ReferencesResources);
        });
        var datas = new Dictionary<(string Uri, string? Level), DocumentData>();
        foreach (var asset in objects)
        {
            AddObject(asset, read, datas);
        }

        var contexts = ContextsOf(objects, LevelsWithAsset, datas);
        AssignObjects(ObjectContexts(contexts, datas), datas);
        var documents = WriteDocuments(PcKinds.GameObject, contexts, datas);
        foreach (var path in documents.GroupBy(document => _paths[document.Content.Uri, document.Content.Level]!, StringComparer.Ordinal)
                     .Where(path => path.Select(document => document.Content.Content.Hash).Distinct().Count() > 1))
        {
            Problem($"{path.Key} is another object in {string.Join(", ", path.Select(document => document.Content.Level))}");
        }

        SetDocuments(PcKinds.GameObject, documents);
    }

    private IEnumerable<LevelSource> LevelsWithAsset(IAsset asset) => LevelsWith(asset.URI);

    // A pack of no commands is its count alone
    private static bool IsEmpty(byte[] pack) => pack.All(value => value == 0);

    // What the levels have of an object, with the path of its commands. The game's tools kept the values spawned instances get only in the chunks whose
    // scripts spawn the object, and the commands only where the object lists its resources: a version without any takes them from the first that has some,
    // which is all that set most levels' versions apart
    private void AddObject(GameObject asset, ConcurrentDictionary<(string Uri, string? Level), ObjectVersion> read, Dictionary<(string Uri, string? Level), DocumentData> datas)
    {
        var versions = _levels.Select(level => (string?)level.Path).Prepend(null).Where(level => read.ContainsKey((asset.URI, level))).ToList();
        var defaults = versions.Select(level => read[(asset.URI, level)].Json).FirstOrDefault(HasDefaults);
        var listed = versions.Select(level => read[(asset.URI, level)]).FirstOrDefault(version => version.ListsResources);
        foreach (var level in versions)
        {
            var version = read[(asset.URI, level)];
            var json = version.Json;
            if (defaults != null && !HasDefaults(json))
            {
                foreach (var name in DefaultValues)
                {
                    json[name] = defaults[name]!.DeepClone();
                }
            }

            string? path = null;
            if ((version.Pack ?? (version.ListsResources ? null : listed?.Pack)) is { } pack)
            {
                path = $"{PcKinds.CommandPack}/{pack.Hash[..HashLength]}{PcKinds.BinaryExtension}";
                SetEntry(path, PcKinds.CommandPack, pack);
            }

            json["CommandPack"] = path;
            datas[(asset.URI, level)] = new DocumentData(json, JsonDocuments.LinksOf(json).ToList(), path != null ? [path] : null);
        }
    }

    private static bool HasDefaults(JObject json)
    {
        return DefaultValues.Any(name => json[name] is JArray { Count: > 0 } || json[name] is JValue { Type: JTokenType.Integer } value && Convert.ToInt64(value.Value) != 0);
    }

    private List<ObjectContext> ObjectContexts(IReadOnlyList<DocumentContext> documents, IReadOnlyDictionary<(string Uri, string? Level), DocumentData> datas)
    {
        var places = documents.Select((document, index) => (document, index)).ToDictionary(entry => ((string)entry.document.Asset.URI, entry.document.Level), entry => entry.index);
        var assets = documents.Select(document => (string)document.Asset.URI).ToHashSet(StringComparer.Ordinal);
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        return documents.Select(document =>
        {
            var data = datas[(document.Asset.URI, document.Version)];
            var links = data.Links.Select(link => (Link: link, Uri: VersionIn(link, document.Level))).ToList();
            var tokens = links.Select(link => assets.Contains(link.Uri) ? link.Uri : Link(link.Link, document.Level, document.Asset.URI)).ToList();
            return new ObjectContext(document, KeyOf(document, data, tokens, known), _source.Base?.PathOf(document.Asset.URI, document.Level),
                links.Where(link => assets.Contains(link.Uri)).Select(link => (link.Uri, places.TryGetValue((link.Uri, document.Level), out var place) ? place : (int?)null)).ToList());
        }).ToList();
    }

    // The hash of a document with these links, the same one only worked out once
    private static string KeyOf(DocumentContext document, DocumentData data, IReadOnlyList<JToken> links, Dictionary<string, string> known)
    {
        var key = KeyOfLinks(document, links);
        if (!known.TryGetValue(key, out var hash))
        {
            known[key] = hash = ContentStore.ContentOf(BytesOf(data, links)).Hash;
        }

        return hash;
    }

    private void AssignObjects(IReadOnlyList<ObjectContext> contexts, IReadOnlyDictionary<(string Uri, string? Level), DocumentData> datas)
    {
        // Each asset's contexts, and the one that stands for it where a level doesn't have it
        var assets = contexts.Select((context, index) => (context, index)).GroupBy(entry => (string)entry.context.Document.Asset.URI, entry => entry.index, StringComparer.Ordinal)
            .ToDictionary(asset => asset.Key, asset => asset.ToList(), StringComparer.Ordinal);
        var mains = assets.ToDictionary(asset => asset.Key, asset => MainOf(contexts, asset.Value, _ => 0), StringComparer.Ordinal);
        int[] classes = [];
        for (var pass = 0; pass < MostPasses; pass++)
        {
            _cancel.ThrowIfCancellationRequested();
            classes = ClassesOf(contexts, mains);
            var settled = classes;
            var next = assets.ToDictionary(asset => asset.Key, asset => MainOf(contexts, asset.Value, index => settled[index]), StringComparer.Ordinal);
            if (next.All(main => settled[main.Value] == settled[mains[main.Key]]))
            {
                break;
            }

            mains = next;
        }

        var hashes = HashesOf(contexts, classes, mains, datas);
        _book.Assign(contexts.Select((context, index) =>
            ContentOf(context.Document.Asset, context.Document.Level, new Content(hashes[classes[index]], 0), PcKinds.GameObject, PcKinds.JsonExtension)), false, _paths);
        foreach (var (uri, indexes) in assets)
        {
            var paths = indexes.Select(index => (contexts[index].Document.Level, Path: _paths[uri, contexts[index].Document.Level]!)).ToList();
            _paths.Set(uri, null, _paths[uri, contexts[mains[uri]].Document.Level]!);
            foreach (var (level, path) in paths)
            {
                _paths.Set(uri, level, path);
            }
        }
    }

    // The context of an asset's most common class, of the ones that are where the base has the asset as no level does when there are any
    private int MainOf(IReadOnlyList<ObjectContext> contexts, IReadOnlyList<int> asset, Func<int, int> classOf)
    {
        var plain = _source.Base?.PathOf(contexts[asset[0]].Document.Asset.URI, null);
        var those = asset.Where(index => plain != null && contexts[index].BasePath == plain).ToList();
        return (those.Count > 0 ? those : asset).GroupBy(classOf).MaxBy(group => group.Count())!.First();
    }

    // Which contexts are the same: of one asset, with the same data where the base has the same path, linking the same. Classes split while some of one
    // link another class than the rest
    private static int[] ClassesOf(IReadOnlyList<ObjectContext> contexts, IReadOnlyDictionary<string, int> mains)
    {
        var classes = Number(contexts.Select(context => $"{context.Document.Asset.URI}\n{context.BasePath}\n{context.Key}"));
        while (true)
        {
            var known = classes;
            var split = Number(contexts.Select((context, index) => string.Join(' ', context.Links.Select(link => known[link.Context ?? mains[link.Uri]]).Prepend(known[index]))));
            if (split.Distinct().Count() == classes.Distinct().Count())
            {
                return classes;
            }

            classes = split;
        }

        static int[] Number(IEnumerable<string> keys)
        {
            var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
            return keys.Select(key => numbers.TryGetValue(key, out var number) ? number : numbers[key] = numbers.Count).ToArray();
        }
    }

    // What the paths go by, by the class: over a base the class that keeps its path there has what the base has at it
    private Dictionary<int, string> HashesOf(IReadOnlyList<ObjectContext> contexts, int[] classes, IReadOnlyDictionary<string, int> mains,
        IReadOnlyDictionary<(string Uri, string? Level), DocumentData> datas)
    {
        var members = classes.Select((number, index) => (number, index)).ToLookup(entry => entry.number, entry => entry.index);
        var hashes = members.ToDictionary(member => member.Key, member => $"class {member.Key}");
        if (_source.Base is not { } package)
        {
            return hashes;
        }

        var pathOf = members.ToDictionary(member => member.Key, member => contexts[member.First()].BasePath);
        var at = pathOf.Where(entry => entry.Value != null).ToLookup(entry => entry.Value!, entry => entry.Key, StringComparer.Ordinal);
        // Classes with the base's data as long as what they link keeps its path, which another class at the path can have instead
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        var same = members.Where(member => pathOf[member.Key] is { } path && member.Any(index => HashOverBase(index) == package.HashOf(path))).Select(member => member.Key).ToHashSet();
        while (true)
        {
            var gone = same.Where(number => contexts[members[number].First()].Links.Any(link => !Keeps(classes[link.Context ?? mains[link.Uri]]))).ToList();
            if (gone.Count == 0)
            {
                break;
            }

            same.ExceptWith(gone);
        }

        foreach (var number in pathOf.Keys.Where(Keeps))
        {
            hashes[number] = package.HashOf(pathOf[number]!)!;
        }

        return hashes;

        bool Keeps(int number)
        {
            return pathOf[number] is { } path && (same.Contains(number) || !at[path].Any(same.Contains) && at[path].MaxBy(other => members[other].Count()) == number);
        }

        string HashOverBase(int index)
        {
            var document = contexts[index].Document;
            var data = datas[(document.Asset.URI, document.Version)];
            return KeyOf(document, data, data.Links.Select(link =>
            {
                var uri = VersionIn(link, document.Level);
                return mains.ContainsKey(uri) ? package.PathOf(uri, document.Level) is { } path ? path : JValue.CreateNull() : Link(link, document.Level, document.Asset.URI);
            }).ToList(), known);
        }
    }
}
