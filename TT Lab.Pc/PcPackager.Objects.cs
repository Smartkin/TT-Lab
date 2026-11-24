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

// Game objects. They link each other, so their paths can't be settled in an order: every one starts with its asset's, and where what one links has another
// path in a level (a model with another picture) it's another object there, which makes the ones linking it others too, until nothing changes
internal sealed partial class PcPackager
{
    // What the PS2's chunk files are packed with, nothing of the object's
    private static readonly string[] LeftOut = [nameof(GameObjectData.BehaviourPack), nameof(GameObjectData.ReferencesResources), nameof(GameObjectData.GraphsWithoutStarter)];

    // The values an instance scripts spawn gets
    private static readonly string[] DefaultValues =
        [nameof(GameObjectData.InstanceStateFlags), nameof(GameObjectData.TaggedProperties), nameof(GameObjectData.FloatProperties), nameof(GameObjectData.IntProperties)];

    // An asset's data as a level has it, its links still assets' but for the entries it has the paths of already (an object's commands)
    private sealed record ObjectData(JObject Json, IReadOnlyList<LabURI> Links, IReadOnlyList<string>? Entries = null);

    // An object's data read as a level has it, with its commands. A chunk's copy of an object it has from another chunk lists nothing and holds no commands
    private sealed record ObjectVersion(JObject Json, Content? Pack, bool ListsResources);

    private void MakeObjects()
    {
        var objects = _made.OfType<GameObject>().ToList();
        var read = new ConcurrentDictionary<(string Uri, string? Level), ObjectVersion>();
        ForEach(objects.SelectMany(asset => Versions(asset)).ToList(), "Objects", 0.73, 0.8, version => version.Asset.URI, version =>
        {
            var json = JsonDocuments.DataOf(version.View);
            foreach (var name in LeftOut)
            {
                json.Remove(name);
            }

            var data = version.View.GetData<GameObjectData>();
            var pack = BytesOf(data.GetCompiledPack(_source.Factory).ItemOf<ITwinBehaviourCommandPack>(version.View));
            read[(version.Asset.URI, version.Level?.Path)] = new ObjectVersion(json, IsEmpty(pack) ? null : Add(pack), data.ReferencesResources);
        });
        var datas = new Dictionary<(string Uri, string? Level), ObjectData>();
        foreach (var asset in objects)
        {
            AddObject(asset, read, datas);
        }

        AssignObjects(objects, datas);
    }

    // A pack of no commands is its count alone
    private static bool IsEmpty(byte[] pack) => pack.All(value => value == 0);

    // What the levels have of an object, with the path of its commands. The game's tools kept the values spawned instances get only in the chunks whose
    // scripts spawn the object, and the commands only where the object lists its resources: a version without any takes them from the first that has some,
    // which is all that set most levels' versions apart
    private void AddObject(GameObject asset, ConcurrentDictionary<(string Uri, string? Level), ObjectVersion> read, Dictionary<(string Uri, string? Level), ObjectData> datas)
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
            datas[(asset.URI, level)] = new ObjectData(json, JsonDocuments.LinksOf(json).ToList(), path != null ? [path] : null);
        }
    }

    private static bool HasDefaults(JObject json)
    {
        return DefaultValues.Any(name => json[name] is JArray { Count: > 0 } || json[name] is JValue { Type: JTokenType.Integer } value && Convert.ToInt64(value.Value) != 0);
    }

    private void AssignObjects(IReadOnlyList<GameObject> objects, Dictionary<(string Uri, string? Level), ObjectData> datas)
    {
        var contexts = objects.SelectMany(asset => Contexts(asset, LevelsWith(asset.URI)).Select(context => new DocumentContext(asset, context.Level, context.Version)))
            .Where(context => datas.ContainsKey((context.Asset.URI, context.Version))).ToList();
        foreach (var asset in objects.Where(asset => datas.ContainsKey((asset.URI, null))))
        {
            _paths.Set(asset.URI, null, _source.Base?.PathOf(asset.URI, null) ?? EntryNames.StemOf(asset, PcKinds.GameObject) + PcKinds.JsonExtension);
        }

        var known = new Dictionary<string, (byte[] Bytes, Content Content)>(StringComparer.Ordinal);
        // A round only ever tells more of them apart, so there are no more rounds than objects
        List<WrittenDocument> documents;
        var rounds = contexts.Count + 2;
        do
        {
            _cancel.ThrowIfCancellationRequested();
            documents = WriteDocuments(PcKinds.GameObject, contexts, datas, known);
        }
        while (AssignRound(documents.Select(document => document.Content).ToList()) && --rounds > 0);

        if (rounds == 0)
        {
            Problem("The game objects' links don't settle");
        }

        SetDocuments(PcKinds.GameObject, documents);
    }

    // Gives the objects the paths of these contents, whether any changed
    private bool AssignRound(IReadOnlyList<AssetContent> contents)
    {
        var before = contents.Select(content => _paths[content.Uri, content.Level]).ToList();
        _book.Fork().Assign(contents, false, _paths);
        return contents.Where((content, index) => _paths[content.Uri, content.Level] != before[index]).Any();
    }
}
