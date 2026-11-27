using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Pc.Packaging;

namespace TT_Lab.Pc;

// The package's index and the check of what was made
internal sealed partial class PcPackager
{
    private PackageIndex MakeIndex(IReadOnlyDictionary<string, Content> levels)
    {
        var index = new PackageIndex { ReleaseId = _source.ReleaseId };
        var entries = _entries.ToDictionary(entry => entry.Key, entry => new PackageIndex.Entry(entry.Key, entry.Value.Kind, entry.Value.Content), StringComparer.Ordinal);
        foreach (var (uri, level, path) in _paths.All())
        {
            if (!entries.TryGetValue(path, out var entry) || !_madeByUri.TryGetValue(uri, out var asset))
            {
                continue;
            }

            if (!entry.Uris.TryGetValue(uri, out var inLevels))
            {
                entry.Uris[uri] = inLevels = new SortedSet<string>(StringComparer.Ordinal);
            }

            if (level != null)
            {
                inLevels.Add(level);
            }

            if (IdOf(asset) is { } id)
            {
                entry.Ids.Add(id);
                if (asset is BehaviourGraph && entries.TryGetValue(PcKinds.StarterPathOf(path), out var starter))
                {
                    starter.Uris[uri] = inLevels;
                }
            }
        }

        // Every part of a cutscene is the cutscene's, found by its number
        foreach (var (path, (cutscene, number)) in _cutsceneParts)
        {
            if (entries.TryGetValue(path, out var part))
            {
                part.Uris.TryAdd(cutscene, new SortedSet<string>(StringComparer.Ordinal));
                part.Ids.Add(number);
            }
        }

        foreach (var level in _levels.Where(level => levels.ContainsKey(level.Path)))
        {
            foreach (var path in UsedBy(level))
            {
                if (entries.TryGetValue(path, out var entry))
                {
                    entry.Levels.Add(level.Path);
                }
            }

            index.Levels.Add(new PackageIndex.Level(level.Path, level.Chunk.URI, levels[level.Path]));
        }

        index.Entries.AddRange(entries.Values);
        return index;
    }

    // What the game finds the asset by, none for what nothing finds by an ID
    private static uint? IdOf(IAsset asset) => asset switch
    {
        GameObject or OGI or BehaviourGraph or BehaviourCommandsSequence or SoundEffect => asset.ExportTwinID,
        Texture or Material or Mesh or CollisionSurface or InstanceTemplate => asset.ID,
        _ => null
    };

    private IEnumerable<string> UsedBy(LevelSource level)
    {
        var skydome = level.Chunk.Skydome == LabURI.Empty ? null : _paths[level.Chunk.Skydome, level.Path];
        var starters = level.Listing!.Starters.Select(starter => _paths[starter.Graph, level.Path]).OfType<string>().Select(PcKinds.StarterPathOf);
        var listed = level.Listing.Assets.Select(asset => _paths[asset.URI, level.Path]).OfType<string>().ToList();
        // An object's commands are the object's alone
        var packs = listed.Where(path => _entries.TryGetValue(path, out var entry) && entry.Kind == PcKinds.GameObject)
            .SelectMany(path => _entries[path].Links.Where(link => _entries.TryGetValue(link, out var entry) && entry.Kind == PcKinds.CommandPack));
        return Reached(listed.Append(skydome).Append(level.Collision).Append(level.DynamicScenery).OfType<string>().Concat(level.Meshes)).Concat(starters).Concat(packs).Distinct();
    }

    // Every link of every entry and level leads to an entry, a level's file to one that was made
    private void Check(IReadOnlyDictionary<string, Content> levels)
    {
        var spoken = _spokenPaths.All().Select(sound => sound.Path).ToHashSet(StringComparer.Ordinal);
        foreach (var (path, entry) in _entries.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            foreach (var link in entry.Links.Where(link => !IsThere(link)).Distinct())
            {
                Problem($"{path} links {link}, which isn't in the package");
            }
        }

        foreach (var (path, content) in levels.OrderBy(level => level.Key, StringComparer.Ordinal))
        {
            var json = JObject.Parse(System.Text.Encoding.UTF8.GetString(_store.Read(content)));
            foreach (var link in json.Descendants().OfType<JValue>().Where(value => value.Type == JTokenType.String).Select(value => (string)value.Value!)
                         .Where(IsPath).Distinct().Where(link => !IsThere(link)))
            {
                Problem($"The level {path} uses {link}, which isn't in the package");
            }
        }

        // What the executable names that the disc doesn't have
        foreach (var picture in PicturesOf(_source.Tables).Where(picture => !_entries.ContainsKey(picture)))
        {
            Warn($"{PcFormat.TablesEntry} has {picture}, which isn't in the package");
        }

        bool IsThere(string path) => _entries.ContainsKey(path) || spoken.Contains(path) || LevelOfFile(path) is { } level && levels.ContainsKey(level);
    }

    // The pictures the tables have, every language's
    private IEnumerable<string> PicturesOf(JObject? tables)
    {
        var pictures = tables?.Descendants().OfType<JProperty>().Where(property => property is { Name: "Picture", Value.Type: JTokenType.String }) ?? [];
        return pictures.SelectMany(picture => _languages.Select(language => ((string)picture.Value!).Replace(PcKinds.LanguageInPath, language, StringComparison.Ordinal))).Distinct();
    }

    private static string? LevelOfFile(string path)
    {
        const string folder = $"{PcFormat.LevelsFolder}/";
        return path.StartsWith(folder, StringComparison.Ordinal) && path.EndsWith(PcKinds.JsonExtension, StringComparison.Ordinal) ? path[folder.Length..^PcKinds.JsonExtension.Length] : null;
    }

    // Texts of the levels that are paths: the elements' names aren't
    private static bool IsPath(string text)
    {
        return text.Contains('/') && (text.EndsWith(PcKinds.JsonExtension, StringComparison.Ordinal) || text.EndsWith(PcKinds.ModelExtension, StringComparison.Ordinal) ||
                                      text.EndsWith(PcKinds.BinaryExtension, StringComparison.Ordinal) || text.EndsWith(".png", StringComparison.Ordinal) || text.EndsWith(".wav", StringComparison.Ordinal));
    }
}
