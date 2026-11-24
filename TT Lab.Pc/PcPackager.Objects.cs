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
    private const int MostRounds = 64;

    // What the PS2's chunk files are packed with, nothing of the object's
    private static readonly string[] LeftOut = [nameof(GameObjectData.BehaviourPack), nameof(GameObjectData.ReferencesResources), nameof(GameObjectData.GraphsWithoutStarter)];

    // The values an instance scripts spawn gets
    private static readonly string[] DefaultValues =
        [nameof(GameObjectData.InstanceStateFlags), nameof(GameObjectData.TaggedProperties), nameof(GameObjectData.FloatProperties), nameof(GameObjectData.IntProperties)];

    // An object's data as a level has it, its links still assets'
    private sealed record ObjectData(JObject Json, IReadOnlyList<LabURI> Links)
    {
        public bool HasDefaults => DefaultValues.Any(name => Json[name] is JArray { Count: > 0 } || Json[name] is JValue { Type: JTokenType.Integer } value && Convert.ToInt64(value.Value) != 0);
    }

    private void MakeObjects()
    {
        var objects = _made.OfType<GameObject>().ToList();
        var read = new ConcurrentDictionary<(string Uri, string? Level), (JObject Json, Content? Pack)>();
        ForEach(objects.SelectMany(asset => Contexts(asset)).ToList(), "Objects", 0.73, 0.8, context => context.Asset.URI, context =>
        {
            var data = context.View.GetData<GameObjectData>();
            var json = JsonDocuments.DataOf(context.View);
            foreach (var name in LeftOut)
            {
                json.Remove(name);
            }

            // A level's own values never change the commands: the pack is the asset's
            var pack = BytesOf(((IAsset)context.Asset).GetData<GameObjectData>().GetCompiledPack(_source.Factory).ItemOf<ITwinBehaviourCommandPack>(context.Asset));
            read[(context.Asset.URI, context.Level?.Path)] = (json, IsEmpty(pack) ? null : Add(pack));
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
    // scripts spawn the object: a version without any takes them from the first that has some, which is all that set most levels' versions apart
    private void AddObject(GameObject asset, ConcurrentDictionary<(string Uri, string? Level), (JObject Json, Content? Pack)> read,
        Dictionary<(string Uri, string? Level), ObjectData> datas)
    {
        var versions = _levels.Select(level => (string?)level.Path).Prepend(null).Where(level => read.ContainsKey((asset.URI, level))).ToList();
        var donor = versions.Select(level => new ObjectData(read[(asset.URI, level)].Json, [])).FirstOrDefault(data => data.HasDefaults)?.Json;
        foreach (var level in versions)
        {
            var (json, pack) = read[(asset.URI, level)];
            if (donor != null && !new ObjectData(json, []).HasDefaults)
            {
                foreach (var name in DefaultValues)
                {
                    json[name] = donor[name]!.DeepClone();
                }
            }

            string? path = null;
            if (pack != null)
            {
                path = $"{PcKinds.CommandPack}/{pack.Hash[..HashLength]}{PcKinds.BinaryExtension}";
                SetEntry(path, PcKinds.CommandPack, pack);
            }

            json["CommandPack"] = path;
            datas[(asset.URI, level)] = new ObjectData(json, JsonDocuments.LinksOf(json).ToList());
        }
    }

    private void AssignObjects(IReadOnlyList<GameObject> objects, Dictionary<(string Uri, string? Level), ObjectData> datas)
    {
        // As no level has them, and as every level having them does
        var contexts = objects.Where(asset => datas.ContainsKey((asset.URI, null)))
            .SelectMany(asset => _levels.Where(level => level.Has(asset.URI)).Select(level => (string?)level.Path).Prepend(null).Select(level => (Asset: asset, Level: level))).ToList();
        foreach (var asset in objects.Where(asset => datas.ContainsKey((asset.URI, null))))
        {
            _paths.Set(asset.URI, null, _source.Base?.PathOf(asset.URI, null) ?? EntryNames.StemOf(asset, PcKinds.GameObject) + PcKinds.JsonExtension);
        }

        var known = new Dictionary<string, (byte[] Bytes, Content Content)>(StringComparer.Ordinal);
        List<AssetContent> contents = [];
        var bytes = new Dictionary<AssetContent, (byte[] Bytes, IReadOnlyList<string> Links)>(ReferenceEqualityComparer.Instance);
        for (var round = 0; round < MostRounds; round++)
        {
            _cancel.ThrowIfCancellationRequested();
            contents = [];
            bytes.Clear();
            foreach (var (asset, level) in contexts)
            {
                var version = level != null && datas.ContainsKey((asset.URI, level)) ? level : null;
                var data = datas[(asset.URI, version)];
                var links = data.Links.Select(link => ObjectLink(link, level, asset)).ToList();
                var key = $"{asset.URI}\n{version}\n{string.Join('\n', links.Select(link => link.ToString(Newtonsoft.Json.Formatting.None)))}";
                if (!known.TryGetValue(key, out var made))
                {
                    var next = 0;
                    var written = JsonDocuments.Bytes(JsonDocuments.WithLinks(data.Json, _ => links[next++]));
                    made = (written, ContentStore.ContentOf(written));
                    known[key] = made;
                }

                var content = ContentOf(asset, level, made.Content, PcKinds.GameObject, PcKinds.JsonExtension);
                contents.Add(content);
                bytes[content] = (made.Bytes, links.OfType<JValue>().Select(link => link.Value).OfType<string>().ToList());
            }

            if (!AssignRound(contents))
            {
                break;
            }
        }

        _book.Assign(contents, false, _paths);
        foreach (var content in contents)
        {
            SetEntry(_paths[content.Uri, content.Level]!, PcKinds.GameObject, Add(bytes[content].Bytes), bytes[content].Links);
        }
    }

    // Gives the objects the paths of these contents, whether any changed
    private bool AssignRound(IReadOnlyList<AssetContent> contents)
    {
        var before = contents.Select(content => _paths[content.Uri, content.Level]).ToList();
        _book.Fork().Assign(contents, false, _paths);
        return contents.Where((content, index) => _paths[content.Uri, content.Level] != before[index]).Any();
    }

    private JToken ObjectLink(LabURI link, string? level, GameObject holder) => Link(link, level, holder.URI);
}
