using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Raw;
using TT_Lab.Assets.Factory;
using TT_Lab.Pc.Documents;
using TT_Lab.Pc.Packaging;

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
        MakePlain(_made.OfType<Texture>().ToList(), "Textures", 0.06, 0.14, PcKinds.Texture, ".png", false, texture => File.ReadAllBytes(((IAsset)texture).FullDataPath));
    }

    // A level's own values of a sound (its rate, its loop) make it another
    private void MakeSounds()
    {
        var made = new ConcurrentDictionary<(string Uri, string? Level), Content>();
        var sounds = _made.OfType<SoundEffect>().ToList();
        ForEach(sounds.SelectMany(sound => Versions(sound)).ToList(), "Sound effects", 0.14, 0.2, version => version.Asset.URI, version =>
        {
            made[(version.Asset.URI, version.Level?.Path)] = Add(SoundDocuments.Bytes(version.View), false);
        });
        Assign(PcKinds.SoundEffect, sounds.SelectMany(sound => Contexts(sound, LevelsWith(sound.URI)).Select(context => (Sound: sound, context.Level, context.Version)))
            .Where(context => made.ContainsKey((context.Sound.URI, context.Version)))
            .Select(context => ContentOf(context.Sound, context.Level, made[(context.Sound.URI, context.Version)], PcKinds.SoundEffect, ".wav")).ToList());
    }

    // The asset as its levels have it, as no level does when none has it: each with the version it is there, its own values' where the level has some
    private static IEnumerable<(string? Level, string? Version)> Contexts(IAsset asset, IEnumerable<LevelSource> levels)
    {
        var has = false;
        foreach (var level in levels)
        {
            has = true;
            yield return (level.Path, level.Values.ContainsKey(asset.URI) ? level.Path : null);
        }

        if (!has)
        {
            yield return (null, null);
        }
    }

    // The asset as it is, and as every level with values of its own of it has it
    private IEnumerable<(IAsset Asset, LevelSource? Level, IAsset View)> Versions(IAsset asset)
    {
        yield return (asset, null, asset);
        foreach (var level in _levels)
        {
            if (level.ViewOf(asset) is { } view)
            {
                yield return (asset, level, view);
            }
        }
    }

    // Materials are what the models and sceneries of the levels draw with
    private void MakeMaterials()
    {
        ReadModels();
        MakeDocuments(PcKinds.Material, _made.OfType<Material>().ToList(), "Materials", 0.22, 0.28, material => _levels.Where(level => level.Materials.Contains(material.URI)));
    }

    private void MakeSurfaces() => MakeDocuments(PcKinds.Surface, _made.OfType<CollisionSurface>().ToList(), "Collision surfaces", 0.28, 0.29, surface => LevelsWith(surface.URI));

    // What every model draws with, and through them the levels
    private void ReadModels()
    {
        var models = _made.Where(asset => PcKinds.IsModel(asset.GetType())).ToList();
        ForEach(models, "Models", 0.2, 0.21, model => model.URI, model =>
        {
            _modelMaterials[model.URI] = ModelDocuments.MaterialsOf(TlmFile.ReadJson(model.FullDataPath)).OfType<string>().Distinct().ToList();
        });
        ForEach(_levels, "Models", 0.21, 0.22, level => level.Chunk.URI, level =>
        {
            foreach (var model in models.Where(model => level.Has(model.URI)))
            {
                level.Materials.UnionWith(_modelMaterials.GetValueOrDefault(model.URI) ?? []);
            }

            foreach (var scenery in level.Chunk.ChunkResources.Where(_assets.DoesAssetExist).Select(_assets.GetAsset).OfType<Scenery>())
            {
                level.Materials.UnionWith(ModelDocuments.MaterialsOf(TlmFile.ReadJson(((IAsset)scenery).FullDataPath)).OfType<string>());
            }
        });
    }

    // Entries of the data's JSON with its links in paths, as the levels have the assets
    private void MakeDocuments<T>(string kind, IReadOnlyList<T> assets, string what, double from, double to, Func<T, IEnumerable<LevelSource>> levelsOf) where T : IAsset
    {
        var datas = new ConcurrentDictionary<(string Uri, string? Level), ObjectData>();
        ForEach(assets.SelectMany(asset => Versions(asset)).ToList(), what, from, to, version => version.Asset.URI, version =>
        {
            var json = JsonDocuments.DataOf(version.View);
            datas[(version.Asset.URI, version.Level?.Path)] = new ObjectData(json, JsonDocuments.LinksOf(json).ToList());
        });
        var contexts = assets.SelectMany(asset => Contexts(asset, levelsOf(asset)).Select(context => new DocumentContext(asset, context.Level, context.Version)))
            .Where(context => datas.ContainsKey((context.Asset.URI, context.Version))).ToList();
        var known = new Dictionary<string, (byte[] Bytes, Content Content)>(StringComparer.Ordinal);
        SetDocuments(kind, WriteDocuments(kind, contexts, datas, known));
    }

    // An asset as a level has it, and the level whose own values that is
    private sealed record DocumentContext(IAsset Asset, string? Level, string? Version);

    private sealed record WrittenDocument(AssetContent Content, byte[] Bytes, IReadOnlyList<string> Links);

    // The documents of the contexts with the paths their links have now. The same document is only written once
    private List<WrittenDocument> WriteDocuments(string kind, IReadOnlyList<DocumentContext> contexts, IReadOnlyDictionary<(string Uri, string? Level), ObjectData> datas,
        Dictionary<string, (byte[] Bytes, Content Content)> known)
    {
        var written = new List<WrittenDocument>(contexts.Count);
        foreach (var context in contexts)
        {
            var data = datas[(context.Asset.URI, context.Version)];
            var links = data.Links.Select(link => Link(link, context.Level, context.Asset.URI)).ToList();
            var key = $"{context.Asset.URI}\n{context.Version}\n{string.Join('\n', links.Select(link => link.ToString(Newtonsoft.Json.Formatting.None)))}";
            if (!known.TryGetValue(key, out var made))
            {
                var next = 0;
                var bytes = JsonDocuments.Bytes(JsonDocuments.WithLinks(data.Json, _ => links[next++]));
                made = (bytes, ContentStore.ContentOf(bytes));
                known[key] = made;
            }

            written.Add(new WrittenDocument(ContentOf(context.Asset, context.Level, made.Content, kind, PcKinds.JsonExtension), made.Bytes,
                links.Select(PathOfLink).OfType<string>().ToList()));
        }

        return written;
    }

    private void SetDocuments(string kind, IReadOnlyList<WrittenDocument> documents)
    {
        _book.Assign(documents.Select(document => document.Content), PcKinds.IsShared(kind), _paths);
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
        var files = _made.Where(asset => asset is GlobalAsset && PcKinds.KindOf(asset.GetType()) == PcKinds.DiscFile && asset is not (PTC or UiSoundLibrary)).ToList();
        MakeFiles(files, 0.29, 0.34, asset =>
        {
            var stem = EntryNames.StemOf(asset, PcKinds.DiscFile);
            return asset switch
            {
                TextFile => new DiscFileEntries($"{stem}.txt", Add(File.ReadAllBytes(asset.FullDataPath)), [], []),
                SaveIcon => new DiscFileEntries(stem + PcKinds.ModelExtension, Add(File.ReadAllBytes(asset.FullDataPath)), [], []),
                PSM => Pictures(stem, PictureDocuments.Psm(asset, stem)),
                _ => Pictures(stem, PictureDocuments.Font(asset, stem))
            };
        });

        DiscFileEntries Pictures(string stem, (JObject Json, IReadOnlyList<(string Path, byte[] Png)> Pictures) made)
        {
            var pictures = made.Pictures.Select(picture => (picture.Path, Add(picture.Png, false))).ToList();
            return new DiscFileEntries(stem + PcKinds.JsonExtension, AddJson(made.Json), pictures.Select(picture => picture.Path).ToList(), pictures);
        }
    }

    // What a file of the disc's is made of: its entry, what that links and the entries next to it
    private sealed record DiscFileEntries(string Path, Content Content, IReadOnlyList<string> Links, IReadOnlyList<(string Path, Content Content)> Others);

    private void MakeFiles(IReadOnlyList<IAsset> files, double from, double to, Func<IAsset, DiscFileEntries> make)
    {
        var made = new DiscFileEntries?[files.Count];
        ForEach(Enumerable.Range(0, files.Count).ToList(), "The disc's files", from, to, index => files[index].URI, index => made[index] = make(files[index]));
        for (var index = 0; index < files.Count; index++)
        {
            if (made[index] is not { } file)
            {
                continue;
            }

            foreach (var (path, content) in file.Others.Prepend((file.Path, file.Content)))
            {
                _book.Take(path);
                SetEntry(path, PcKinds.DiscFile, content, path == file.Path ? file.Links : null);
            }

            _paths.Set(files[index].URI, null, file.Path);
        }
    }

    // The decal's picture and the menus' sounds link what's made before them
    private void MakeOtherDocuments()
    {
        MakeFiles(_made.Where(asset => asset is PTC or UiSoundLibrary).ToList(), 0.83, 0.84, asset =>
        {
            var links = new List<string>();
            var json = JsonDocuments.DataOf(asset);
            JsonDocuments.ReplaceLinks(json, uri =>
            {
                var link = Link(uri, null, asset.URI);
                if (PathOfLink(link) is { } path)
                {
                    links.Add(path);
                }

                return link;
            });
            return new DiscFileEntries(EntryNames.StemOf(asset, PcKinds.DiscFile) + PcKinds.JsonExtension, AddJson(json), links, []);
        });
        MakeDocuments(PcKinds.DefaultParticles, _made.OfType<DefaultParticles>().ToList(), "Default particles", 0.84, 0.85, particles => LevelsWith(particles.URI));
        MakeDocuments(PcKinds.Template, _made.OfType<InstanceTemplate>().ToList(), "Templates", 0.85, 0.86, template => LevelsWith(template.URI));
        // A default chunk's elements, which the game's have none of
        foreach (var kind in _made.Where(asset => LevelDocuments.IsElement(asset)).GroupBy(asset => PcKinds.KindOf(asset.GetType())!))
        {
            MakeDocuments(kind.Key, kind.ToList(), kind.Key, 0.86, 0.86, element => LevelsWith(element.URI));
        }
    }

    // Models: the files with their materials in paths. A level where one of a model's materials is another draws another model
    private void MakeModels()
    {
        foreach (var kind in _made.Where(asset => PcKinds.IsModel(asset.GetType())).GroupBy(asset => PcKinds.KindOf(asset.GetType())!, StringComparer.Ordinal).OrderBy(kind => kind.Key, StringComparer.Ordinal))
        {
            var contents = new ConcurrentDictionary<(string Uri, string? Level), (AssetContent Content, IReadOnlyList<string> Links)>();
            ForEach(kind.ToList(), "Models", 0.34, 0.44, asset => asset.URI, asset =>
            {
                CheckTaken(asset);
                var bytes = File.ReadAllBytes(asset.FullDataPath);
                var materials = _modelMaterials.GetValueOrDefault(asset.URI) ?? [];
                var known = new Dictionary<string, (Content Content, IReadOnlyList<string> Links)>(StringComparer.Ordinal);
                foreach (var (level, _) in Contexts(asset, LevelsWith(asset.URI)))
                {
                    var links = materials.Select(material => _paths[material, level]).ToList();
                    var key = string.Join('\n', links);
                    if (!known.TryGetValue(key, out var content))
                    {
                        content = (Add(ModelDocuments.Bytes(Read(bytes), uri => _paths[uri, level])), links.OfType<string>().Distinct().ToList());
                        known[key] = content;
                        foreach (var missing in materials.Where(material => _paths[material, level] == null).Distinct())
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

    // A model file the add-on wrote that TT Lab hasn't read keeps what Blender made in itself rather than by URIs, and only TT Lab can read it: reading it
    // writes the project, which a package's making never does
    private void CheckTaken(IAsset asset)
    {
        if (_source.IsUsersProject && asset.FullDataPath.EndsWith(PcKinds.ModelExtension, StringComparison.OrdinalIgnoreCase) && TlmFile.ReadJson(asset.FullDataPath)[TlmMaterials.ExportedByKey] != null)
        {
            Warn($"{asset.URI} is a file the Blender add-on wrote that TT Lab hasn't read yet: open the project in TT Lab first, its materials aren't the project's until then");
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
            SetEntry(StarterPathOf(_paths[graph, null]!), PcKinds.Starter, starter);
        }

        MakePlain(_made.OfType<BehaviourCommandsSequence>().ToList(), "Command sequences", 0.72, 0.73, PcKinds.CommandSequence, PcKinds.BinaryExtension, true, sequence =>
        {
            var item = ((IAsset)sequence).GetData<BehaviourCommandsSequenceData>().Export(_source.Factory);
            item.SetID(sequence.ExportTwinID);
            item.Compile();
            return BytesOf(item);
        });
    }

    // The starter's entry is next to its graph's
    private static string StarterPathOf(string graph) => graph[..^PcKinds.BinaryExtension.Length] + PcKinds.StarterExtension;

    private void MakeRawItems()
    {
        MakePlain(_made.OfType<RawItem>().ToList(), "Raw items", 0.86, 0.87, PcKinds.RawItem, PcKinds.BinaryExtension, true, item => ((IAsset)item).GetData<AssetData.RawItemData>().GetBytes());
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
