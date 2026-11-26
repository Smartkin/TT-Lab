using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Raw;
using TT_Lab.Assets.Factory;
using TT_Lab.Pc.Documents;
using TT_Lab.Pc.Packaging;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Pc;

// What the assets' entries hold, kind by kind
internal sealed partial class PcPackager
{
    // The bytes of contents that are the same in every level, of assets of a kind
    private void MakePlain<T>(IReadOnlyList<T> assets, string what, double from, double to, string kind, string extension, bool deflate, Func<T, byte[]> bytesOf) where T : IAsset
    {
        var contents = new AssetContent?[assets.Count];
        ForEach(Enumerable.Range(0, assets.Count).ToList(), what, from, to, index => assets[index].URI, index =>
        {
            var asset = assets[index];
            contents[index] = ContentOf(asset, null, Add(bytesOf(asset), deflate), kind, extension);
        });
        Assign(kind, contents.OfType<AssetContent>().ToList());
    }

    private void MakeTextures()
    {
        MakePlain(_made.OfType<Texture>().ToList(), "Textures", 0.07, 0.14, PcKinds.Texture, ".png", false, texture => File.ReadAllBytes(((IAsset)texture).FullDataPath));
    }

    // The asset as its levels have it, as no level does when none has it: each with the level whose values of it that is
    private static IEnumerable<(string? Level, string? Version)> Contexts(IAsset asset, IEnumerable<LevelSource> levels)
    {
        var has = false;
        foreach (var level in levels)
        {
            has = true;
            yield return (level.Path, level.VersionOf(asset.URI));
        }

        if (!has)
        {
            yield return (null, null);
        }
    }

    // The asset as it is, and in every level with values of its own of it
    private IEnumerable<(IAsset Asset, LevelSource? Level)> Versions(IAsset asset)
    {
        yield return (asset, null);
        foreach (var level in _levels.Where(level => level.VersionOf(asset.URI) == level.Path))
        {
            yield return (asset, level);
        }
    }

    private static IAsset ViewOf((IAsset Asset, LevelSource? Level) version) => version.Level?.ViewOf(version.Asset) ?? version.Asset;

    // Materials are what the models and sceneries of the levels draw with, and what a level has of its own (the default chunk's particles' pages)
    private void MakeMaterials()
    {
        AssignDocuments(PcKinds.Material, _made.OfType<Material>().ToList(), _materials,
            material => _levels.Where(level => level.Materials.Contains(material.URI) || level.Has(material.URI)));
    }

    private void MakeSurfaces()
    {
        MakeDocuments(PcKinds.Surface, _made.OfType<CollisionSurface>().ToList(), "Collision surfaces", 0.28, 0.29, surface => LevelsWith(surface.URI));
    }

    // Entries of the data's JSON with its links in paths, as the levels have the assets
    private void MakeDocuments<T>(string kind, IReadOnlyList<T> assets, string what, double from, double to, Func<T, IEnumerable<LevelSource>> levelsOf) where T : IAsset
    {
        AssignDocuments(kind, assets, ReadDocuments(assets, what, from, to), levelsOf);
    }

    // The assets' data as they are and as the levels have them
    private ConcurrentDictionary<(string Uri, string? Level), DocumentData> ReadDocuments<T>(IReadOnlyList<T> assets, string what, double from, double to) where T : IAsset
    {
        var datas = new ConcurrentDictionary<(string Uri, string? Level), DocumentData>();
        ForEach(assets.SelectMany(asset => Versions(asset)).ToList(), what, from, to, version => version.Asset.URI, version =>
        {
            var json = JsonDocuments.DataOf(ViewOf(version));
            datas[(version.Asset.URI, version.Level?.Path)] = new DocumentData(json, JsonDocuments.LinksOf(json).ToList());
        });
        return datas;
    }

    private void AssignDocuments<T>(string kind, IReadOnlyList<T> assets, IReadOnlyDictionary<(string Uri, string? Level), DocumentData> datas, Func<T, IEnumerable<LevelSource>> levelsOf)
        where T : IAsset
    {
        var documents = WriteDocuments(kind, ContextsOf(assets, levelsOf, datas), datas);
        _book.Assign(documents.Select(document => document.Content), PcKinds.IsShared(kind), _paths);
        SetDocuments(kind, documents);
    }

    // The assets as their levels have them, the ones whose data could be read
    private static List<DocumentContext> ContextsOf<T>(IReadOnlyList<T> assets, Func<T, IEnumerable<LevelSource>> levelsOf,
        IReadOnlyDictionary<(string Uri, string? Level), DocumentData> datas) where T : IAsset
    {
        return assets.SelectMany(asset => Contexts(asset, levelsOf(asset)).Select(context => new DocumentContext(asset, context.Level, context.Version)))
            .Where(context => datas.ContainsKey((context.Asset.URI, context.Version))).ToList();
    }

    // An asset's data as a level has it, its links still assets' but for the entries it has the paths of already (an object's commands)
    private sealed record DocumentData(JObject Json, IReadOnlyList<LabURI> Links, IReadOnlyList<string>? Entries = null);

    // An asset as a level has it, and the level whose own values that is
    private sealed record DocumentContext(IAsset Asset, string? Level, string? Version);

    private sealed record WrittenDocument(AssetContent Content, byte[] Bytes, IReadOnlyList<string> Links);

    // The documents of the contexts with the paths their links have. The same document is only written once
    private List<WrittenDocument> WriteDocuments(string kind, IReadOnlyList<DocumentContext> contexts, IReadOnlyDictionary<(string Uri, string? Level), DocumentData> datas)
    {
        var known = new Dictionary<string, (byte[] Bytes, Content Content)>(StringComparer.Ordinal);
        var written = new List<WrittenDocument>(contexts.Count);
        foreach (var context in contexts)
        {
            var data = datas[(context.Asset.URI, context.Version)];
            var links = data.Links.Select(link => Link(link, context.Level, context.Asset.URI)).ToList();
            var key = KeyOfLinks(context, links);
            if (!known.TryGetValue(key, out var made))
            {
                var bytes = BytesOf(data, links);
                made = (bytes, ContentStore.ContentOf(bytes));
                known[key] = made;
            }

            written.Add(new WrittenDocument(ContentOf(context.Asset, context.Level, made.Content, kind, PcKinds.JsonExtension), made.Bytes,
                links.Select(PathOfLink).OfType<string>().Concat(data.Entries ?? []).ToList()));
        }

        return written;
    }

    private static string KeyOfLinks(DocumentContext context, IReadOnlyList<JToken> links)
    {
        return $"{context.Asset.URI}\n{context.Version}\n{string.Join('\n', links.Select(link => link.ToString(Newtonsoft.Json.Formatting.None)))}";
    }

    private static byte[] BytesOf(DocumentData data, IReadOnlyList<JToken> links)
    {
        var next = 0;
        return JsonDocuments.Bytes(JsonDocuments.WithLinks(data.Json, _ => links[next++]));
    }

    // The entries of documents whose paths are given
    private void SetDocuments(string kind, IReadOnlyList<WrittenDocument> documents)
    {
        foreach (var document in documents)
        {
            SetEntry(_paths[document.Content.Uri, document.Content.Level]!, kind, Add(document.Bytes), document.Links);
        }
    }

    private static string? PathOfLink(JToken link) => link switch
    {
        JValue { Value: string path } => path,
        JObject json => (string?)json["Sequence"],
        _ => null
    };

    // The disc's own files, at their paths on it
    private void MakeDiscFiles()
    {
        var files = _made.Where(asset => PcKinds.KindOf(asset.GetType()) == PcKinds.DiscFile).ToList();
        var made = new DiscFileEntries?[files.Count];
        ForEach(Enumerable.Range(0, files.Count).ToList(), "The disc's files", 0.29, 0.34, index => files[index].URI, index =>
        {
            var asset = files[index];
            var stem = EntryNames.StemOf(asset, PcKinds.DiscFile);
            made[index] = asset switch
            {
                // The bytes a build writes, whatever another program saved the file as
                TextFile => new DiscFileEntries($"{stem}.txt", Add(Encoding.Latin1.GetBytes(asset.GetData<TextFileData>().Text)), [], []),
                SaveIcon => new DiscFileEntries(stem + PcKinds.ModelExtension, Add(File.ReadAllBytes(asset.FullDataPath)), [], []),
                UiSoundLibrary => SoundLibrary(asset, stem),
                _ => Picture(asset, stem)
            };
        });
        for (var index = 0; index < files.Count; index++)
        {
            if (made[index] is not { } file)
            {
                continue;
            }

            if (file.Others.Select(other => other.Path).Prepend(file.Path).Select(path => _book.Take(path)).OfType<string>().FirstOrDefault() is { } taken)
            {
                Problem($"{files[index].URI}: {taken} is another file's");
                continue;
            }

            foreach (var (path, content) in file.Others.Prepend((file.Path, file.Content)))
            {
                SetEntry(path, PcKinds.DiscFile, content, path == file.Path ? file.Links : null);
            }

            _paths.Set(files[index].URI, null, file.Path);
        }
    }

    private DiscFileEntries SoundLibrary(IAsset asset, string stem)
    {
        var links = new List<string>();
        var json = JsonDocuments.DataOf(asset);
        JsonDocuments.ReplaceLinks(json, uri => LinkOf(asset, uri, links));
        return new DiscFileEntries(stem + PcKinds.JsonExtension, AddJson(json), links, []);
    }

    private DiscFileEntries Picture(IAsset asset, string stem)
    {
        var picture = $"{stem}.png";
        var links = new List<string> { picture };
        var document = PictureDocuments.Of(asset, picture, uri => LinkOf(asset, uri, links), Warn);
        return new DiscFileEntries(stem + PcKinds.JsonExtension, AddJson(document.Json), links, [(picture, Add(document.Png, false))]);
    }

    // A link as the startup has it, its path put into the list
    private JToken LinkOf(IAsset asset, LabURI uri, List<string> links)
    {
        var link = Link(uri, _default?.Path, asset.URI);
        if (PathOfLink(link) is { } path)
        {
            links.Add(path);
        }

        return link;
    }

    // What a file of the disc's is made of: its entry, what that links and the entries next to it
    private sealed record DiscFileEntries(string Path, Content Content, IReadOnlyList<string> Links, IReadOnlyList<(string Path, Content Content)> Others);

    private void MakeOtherDocuments()
    {
        MakeDocuments(PcKinds.DefaultParticles, _made.OfType<DefaultParticles>().ToList(), "Default particles", 0.83, 0.85, particles => LevelsWith(particles.URI));
        MakeDocuments(PcKinds.Template, _made.OfType<InstanceTemplate>().ToList(), "Templates", 0.85, 0.86, template => LevelsWith(template.URI));
    }

    // Models: the files with their materials in paths. A level where one of a model's materials is another draws another model, but for a model the default
    // chunk has: the game skips the level's copy of it, whatever the level has of its materials
    private void MakeModels()
    {
        foreach (var kind in _made.Where(asset => PcKinds.IsModel(asset.GetType())).GroupBy(asset => PcKinds.KindOf(asset.GetType())!, StringComparer.Ordinal).OrderBy(kind => kind.Key, StringComparer.Ordinal))
        {
            var contents = new ConcurrentDictionary<(string Uri, string? Level), (AssetContent Content, IReadOnlyList<string> Links)>();
            ForEach(kind.ToList(), "Models", 0.34, 0.44, asset => asset.URI, asset =>
            {
                var bytes = File.ReadAllBytes(asset.FullDataPath);
                var materials = _modelMaterials.GetValueOrDefault(asset.URI) ?? [];
                var known = new Dictionary<string, (Content Content, IReadOnlyList<string> Links)>(StringComparer.Ordinal);
                foreach (var (level, _) in Contexts(asset, LevelsWith(asset.URI)))
                {
                    var drawnIn = _default?.Has(asset.URI) == true ? _default.Path : level;
                    var links = materials.Select(material => _paths[material, drawnIn]).ToList();
                    var key = string.Join('\n', links);
                    if (!known.TryGetValue(key, out var content))
                    {
                        content = (Add(ModelDocuments.Bytes(Read(bytes), uri => _paths[uri, drawnIn])), links.OfType<string>().Distinct().ToList());
                        known[key] = content;
                        foreach (var missing in materials.Where(material => _paths[material, drawnIn] == null).Distinct())
                        {
                            Warn($"{asset.URI} draws with {missing}, which isn't in the package");
                        }
                    }

                    contents[(asset.URI, level)] = (ContentOf(asset, level, content.Content, kind.Key, PcKinds.ModelExtension), content.Links);
                }
            });
            Assign(kind.Key, contents.Values.Select(content => content.Content).ToList(), content => contents[(content.Uri, content.Level)].Links);
        }

        static TlmFile Read(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            return TlmFile.Read(stream);
        }
    }

    // The game's bytecode, compiled the way a build compiles it
    private void MakeScripts()
    {
        var starters = new ConcurrentDictionary<string, Content>(StringComparer.Ordinal);
        MakePlain(_made.OfType<BehaviourGraph>().ToList(), "Behaviours", 0.64, 0.72, PcKinds.Behaviour, PcKinds.BinaryExtension, true, graph =>
        {
            var compile = ((IAsset)graph).GetData<BehaviourGraphData>().GetCompiledBehaviour(_source.Factory);
            var item = compile.ItemOf<ITwinBehaviourGraph>(graph);
            item.SetID(graph.ExportTwinID);
            item.Compile();
            if (compile.Contains<TwinBehaviourStarter>())
            {
                starters[graph.URI] = Add(BytesOf(compile.Get<TwinBehaviourStarter>()));
            }

            return BytesOf(item);
        });
        foreach (var (graph, starter) in starters.Where(starter => _paths[starter.Key, null] != null))
        {
            SetEntry(PcKinds.StarterPathOf(_paths[graph, null]!), PcKinds.Starter, starter);
        }

        MakePlain(_made.OfType<BehaviourCommandsSequence>().ToList(), "Command sequences", 0.72, 0.73, PcKinds.CommandSequence, PcKinds.BinaryExtension, true, sequence =>
        {
            var item = ((IAsset)sequence).GetData<BehaviourCommandsSequenceData>().Export(_source.Factory);
            item.SetID(sequence.ExportTwinID);
            item.Compile();
            return BytesOf(item);
        });
    }

    private void MakeRawItems()
    {
        MakePlain(_made.OfType<RawItem>().ToList(), "Raw items", 0.86, 0.87, PcKinds.RawItem, PcKinds.BinaryExtension, true, item => ((IAsset)item).GetData<AssetData.RawItemData>().GetBytes());
    }

    // A cutscene's parts at the game's paths of its number (CutScene/_nnn_ppp.cts), the bytes a build of the PS2 version writes: the port's player reads
    // them by the number QueueObjectVideo's word queues
    private void MakeCutscenes()
    {
        var cutscenes = _made.OfType<Cutscene>().ToList();
        if (cutscenes.Count == 0)
        {
            return;
        }

        var numbers = CutsceneNumbers.Of(GamePlatform.PS2);
        var made = new (int Number, IReadOnlyList<byte[]> Parts)?[cutscenes.Count];
        ForEach(Enumerable.Range(0, cutscenes.Count).ToList(), "Cutscenes", 0.87, 0.88, index => cutscenes[index].URI, index =>
        {
            var cutscene = cutscenes[index];
            var number = numbers.GetValueOrDefault(cutscene)
                         ?? throw new InvalidOperationException($"the PS2 version has numbers for {TwinCutsceneWord.MostCutscenes} cutscenes, the cutscenes past them have none");
            made[index] = (number, CutsceneBaker.PartFiles(((IAsset)cutscene).GetData<CutsceneData>(), number));
        });
        for (var index = 0; index < cutscenes.Count; index++)
        {
            if (made[index] is not var (number, parts))
            {
                continue;
            }

            var paths = parts.Select((_, part) => $"{TwinCutscene.Folder}/{TwinCutscene.FileName(number, part)}").ToList();
            if (paths.Select(path => _book.Take(path)).OfType<string>().FirstOrDefault() is { } taken)
            {
                Problem($"{cutscenes[index].URI}: {taken} is another file's");
                continue;
            }

            for (var part = 0; part < parts.Count; part++)
            {
                SetEntry(paths[part], PcKinds.Cutscene, Add(parts[part]));
                _cutsceneParts[paths[part]] = (cutscenes[index].URI, (uint)number);
            }

            _paths.Set(cutscenes[index].URI, null, paths[0]);
        }
    }

    // Read the way the build writes them
    private static byte[] BytesOf(ITwinSerializable item)
    {
        using var stream = new MemoryStream(item.GetLength());
        using var writer = new BinaryWriter(stream);
        item.Write(writer);
        writer.Flush();
        return stream.ToArray();
    }
}
