using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;

namespace TT_Lab.Converter.Converting;

// index.json: game IDs to URIs, by the kinds of items the game finds by ID. The game reuses IDs: a chunk's own version of a behaviour or a
// language's sound has the ID of another asset, so an ID has a list of URIs. Textures and materials are kept by the folder they're in, a chunk
// or a package, where the game's chunks reuse their IDs for other pictures
internal sealed class ConvertIndex
{
    public const string Objects = "Objects";
    public const string Behaviours = "Behaviours";
    public const string Starters = "Starters";
    public const string CommandSequences = "CommandSequences";
    public const string Sounds = "Sounds";
    public const string Models = "Models";
    public const string CollisionSurfaces = "CollisionSurfaces";
    public const string Textures = "Textures";
    public const string Materials = "Materials";

    public const int Format = 1;

    private static readonly string[] Kinds = [Objects, Behaviours, Starters, CommandSequences, Sounds, Models, CollisionSurfaces];

    private readonly ConcurrentBag<(string Kind, string? Folder, uint Id, string Uri)> _entries = [];
    private readonly ConcurrentDictionary<string, JObject> _commandPacks = new(System.StringComparer.Ordinal);

    // Objects' behaviour slots link a pack of a command sequence by a URI of its own, which has no file: the sequence's file holds it
    public void AddCommandPack(LabURI link, LabURI sequence, uint pack)
    {
        _commandPacks[link.ToString()] = new JObject { ["Sequence"] = sequence.ToString(), ["Pack"] = pack };
    }

    public void Add(string kind, uint id, LabURI uri) => _entries.Add((kind, null, id, uri.ToString()));

    public void AddInFolder(string kind, uint id, LabURI uri)
    {
        var text = uri.ToString();
        // Its type's folder and its name off the URI
        var parts = text.Split('/');
        _entries.Add((kind, string.Join('/', parts[..^2]), id, text));
    }

    public JObject ToJson()
    {
        var json = new JObject { ["Format"] = Format };
        foreach (var kind in Kinds)
        {
            json[kind] = ByIds(_entries.Where(entry => entry.Kind == kind));
        }

        foreach (var kind in new[] { Textures, Materials })
        {
            var folders = new JObject();
            foreach (var folder in _entries.Where(entry => entry.Kind == kind).GroupBy(entry => entry.Folder!).OrderBy(group => group.Key, System.StringComparer.Ordinal))
            {
                folders[folder.Key] = ByIds(folder);
            }

            json[kind] = folders;
        }

        var packs = new JObject();
        foreach (var (link, pack) in _commandPacks.OrderBy(pair => pair.Key, System.StringComparer.Ordinal))
        {
            packs[link] = pack;
        }

        json["CommandPacks"] = packs;
        return json;
    }

    private static JObject ByIds(IEnumerable<(string Kind, string? Folder, uint Id, string Uri)> entries)
    {
        var ids = new JObject();
        foreach (var id in entries.GroupBy(entry => entry.Id).OrderBy(group => group.Key))
        {
            ids[id.Key.ToString(CultureInfo.InvariantCulture)] = new JArray(id.Select(entry => entry.Uri).Order(System.StringComparer.Ordinal).Cast<object>().ToArray());
        }

        return ids;
    }
}
