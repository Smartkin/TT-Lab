using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using TT_Lab.Pc.Documents;
using TT_Lab.Pc.Packaging;

namespace TT_Lab.Pc;

// The levels' files: the table of what each uses, where a game ID leads in the level and nowhere else, and what's the level's own
internal sealed partial class PcPackager
{
    private void ListLevels()
    {
        ForEach(_levels, "What the levels use", 0, 0.05, level => level.Chunk.URI, level => level.SetListing(_source.Project.ListChunk(level.Chunk, _source.Factory)));
        // What a build puts into a level gets its entries whichever package it's in
        Include(_levels.SelectMany(level => level.Assets).Select(uri => (string)uri).Distinct().Order(StringComparer.Ordinal));
    }

    // What the default chunk has the game has loaded before any level, and skips a level's copy of its ID
    private void TakeDefaults()
    {
        if (_default != null)
        {
            ForEach(_levels.Where(level => !level.IsDefault).ToList(), "What the startup has", 0.07, 0.07, level => level.Chunk.URI, level => level.TakeFrom(_default, uri => IsSameItem(uri, level)));
        }
    }

    // A build gives a material the ID of what it is, the disc's while it's one of the disc's: a level's own is the default chunk's item when both have one ID,
    // which a project's own values aren't
    private bool IsSameItem(LabURI uri, LevelSource level)
    {
        return _known.GetValueOrDefault(uri) is not Material material || IdIn(level) == IdIn(_default!);

        uint IdIn(LevelSource source) => (source.ViewOf(material) ?? material).ExportTwinID;
    }

    // The sounds the front end plays are the startup's, which the default chunk needn't have
    private void ReadFrontEnd()
    {
        foreach (var library in _made.OfType<UiSoundLibrary>())
        {
            using var scope = new AssetDataScope { IsDryRead = true };
            try
            {
                _startupLinks.UnionWith(JsonDocuments.LinksOf(JsonDocuments.DataOf(library)));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Told as the library's own failure once it's made
                Log.WriteLine($"{library.URI}'s sounds can't be read: {exception.Message}", Log.LogType.Warning);
            }
        }

        Include(_startupLinks.Select(uri => (string)uri).Order(StringComparer.Ordinal));
    }

    private IReadOnlyDictionary<string, Content> MakeLevels()
    {
        var levels = new ConcurrentDictionary<string, Content>(StringComparer.Ordinal);
        ForEach(_levels, "Levels", 0.87, 0.97, level => level.Chunk.URI, level =>
        {
            if (level.Listing != null)
            {
                levels[level.Path] = AddJson(Document(level));
            }
        });
        return levels;
    }

    private JObject Document(LevelSource level)
    {
        var chunk = level.Chunk;
        var resources = chunk.ChunkResources.Where(uri => Exists(chunk, uri)).Distinct().Select(_assets.GetAsset).ToList();
        using var indexes = new LayoutIndexes(chunk.Alias, resources).Use();
        var json = new JObject { ["ID"] = chunk.ExportTwinID, ["Name"] = chunk.Name, ["Path"] = level.Path, ["Resources"] = Table(level) };
        // The game's default chunk has none of it
        if (level.IsDefault && !LevelDocuments.HasElements(resources))
        {
            return json;
        }

        var places = LevelDocuments.Places(resources);
        json["Scenery"] = level.Scenery ?? (JToken)JValue.CreateNull();
        LevelDocuments.WriteElements(json, resources, (uri, holder) => places.TryGetValue(uri, out var place) ? place.DeepClone() : Link(uri, level.Path, holder));
        return json;
    }

    // What the level uses, by kind: what the game finds by an ID by its ID in this level, what's drawn by its path alone
    private JObject Table(LevelSource level)
    {
        var listed = level.Listing!.Assets;
        var table = new JObject
        {
            ["Objects"] = ById(level, listed.OfType<GameObject>()),
            ["Models"] = ById(level, listed.OfType<OGI>()),
            ["Behaviours"] = ById(level, listed.OfType<BehaviourGraph>()),
            ["Starters"] = Starters(level),
            ["CommandSequences"] = ById(level, listed.OfType<BehaviourCommandsSequence>()),
            ["Sounds"] = Sounds(level, listed.OfType<SoundEffect>()),
            ["CollisionSurfaces"] = ById(level, listed.OfType<CollisionSurface>()),
            ["Templates"] = ById(level, listed.OfType<InstanceTemplate>()),
            // The default chunk's, whose hard-coded IDs a build gives them too
            ["CodeMeshes"] = ById(level, listed.OfType<Mesh>(), mesh => mesh.ID)
        };
        var codeMeshes = ((JObject)table["CodeMeshes"]!).PropertyValues().Select(path => (string)path!).ToHashSet(StringComparer.Ordinal);
        var skydome = level.Chunk.Skydome == LabURI.Empty ? null : _paths[level.Chunk.Skydome, level.Path];
        var roots = listed.Select(asset => _paths[asset.URI, level.Path]).Append(skydome).Append(level.Collision).Append(level.DynamicScenery).OfType<string>().Concat(level.Meshes);
        var reached = Reached(roots);
        table["Materials"] = OfKind(reached, PcKinds.Material);
        table["Textures"] = OfKind(reached, PcKinds.Texture);
        var meshes = level.Meshes.Concat(OfKind(reached, PcKinds.Mesh).Values<string>().OfType<string>());
        table["Meshes"] = new JArray(meshes.Except(codeMeshes).Order(StringComparer.Ordinal).Cast<object>().ToArray());
        table["Other"] = new JArray(Others(level, listed).Cast<object>().ToArray());
        table["Skydome"] = skydome;
        table["Collision"] = level.Collision;
        table["DynamicScenery"] = level.DynamicScenery;
        return table;
    }

    private JObject ById<T>(LevelSource level, IEnumerable<T> assets, Func<T, uint>? idOf = null) where T : IAsset
    {
        var json = new JObject();
        idOf ??= asset => asset.ExportTwinID;
        foreach (var asset in assets.OrderBy(idOf))
        {
            if (_paths[asset.URI, level.Path] is not { } path)
            {
                Warn($"{level.Chunk.Alias} uses {asset.URI}, which isn't in the package");
                continue;
            }

            var id = idOf(asset).ToString(CultureInfo.InvariantCulture);
            if (json[id] is { } other && (string?)other != path)
            {
                Problem($"{level.Chunk.Alias} has two assets of the ID {id}: {other} and {path}");
                continue;
            }

            json[id] = path;
        }

        return json;
    }

    private JObject Starters(LevelSource level)
    {
        var json = new JObject();
        foreach (var (id, graph) in level.Listing!.Starters.OrderBy(starter => starter.Id))
        {
            if (_paths[graph, level.Path] is { } path && _entries.ContainsKey(PcKinds.StarterPathOf(path)))
            {
                json[id.ToString(CultureInfo.InvariantCulture)] = PcKinds.StarterPathOf(path);
            }
        }

        return json;
    }

    // A spoken sound has a path for every language's
    private JObject Sounds(LevelSource level, IEnumerable<SoundEffect> sounds)
    {
        var json = new JObject();
        foreach (var sound in sounds.GroupBy(sound => sound.ExportTwinID).OrderBy(group => group.Key))
        {
            var id = sound.Key.ToString(CultureInfo.InvariantCulture);
            foreach (var asset in sound.OrderBy(LanguageOf, StringComparer.Ordinal))
            {
                if (_paths[asset.URI, level.Path] is not { } path)
                {
                    Warn($"{level.Chunk.Alias} uses {asset.URI}, which isn't in the package");
                    continue;
                }

                if (LanguageOf(asset) is not { } language)
                {
                    json[id] = path;
                }
                else
                {
                    if (json[id] is not JObject languages)
                    {
                        json[id] = languages = new JObject();
                    }

                    languages[language] = path;
                }
            }
        }

        return json;
    }

    // What the level has that no other list of its table does: default particles, raw items, a plugin's kinds
    private IEnumerable<string> Others(LevelSource level, IEnumerable<IAsset> listed)
    {
        return listed.Where(asset => asset is not (GameObject or OGI or BehaviourGraph or BehaviourCommandsSequence or SoundEffect or CollisionSurface or InstanceTemplate or Scenery)
                                     && !LevelDocuments.IsElement(asset))
            .Select(asset => _paths[asset.URI, level.Path]).OfType<string>()
            .Where(path => _entries.TryGetValue(path, out var entry) && entry.Kind is not (PcKinds.Material or PcKinds.Texture or PcKinds.Mesh or PcKinds.Skydome))
            .Distinct().Order(StringComparer.Ordinal);
    }

    // The entries and everything they link, and so on
    private HashSet<string> Reached(IEnumerable<string> roots)
    {
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(roots);
        while (pending.TryPop(out var path))
        {
            // An object's links are in the level's lists already, the ones of another level's version aren't the level's
            if (!reached.Add(path) || !_entries.TryGetValue(path, out var entry) || entry.Kind == PcKinds.GameObject)
            {
                continue;
            }

            foreach (var link in entry.Links)
            {
                pending.Push(link);
            }
        }

        return reached;
    }

    private JArray OfKind(IEnumerable<string> paths, string kind)
    {
        return new JArray(paths.Where(path => _entries.TryGetValue(path, out var entry) && entry.Kind == kind).Order(StringComparer.Ordinal).Cast<object>().ToArray());
    }

    private bool Exists(LevelChunk chunk, LabURI uri)
    {
        if (uri == LabURI.Empty)
        {
            return false;
        }

        if (_assets.DoesAssetExist(uri))
        {
            return true;
        }

        Warn($"{chunk.Alias} names {uri}, which isn't in the project: it's left out");
        return false;
    }
}
