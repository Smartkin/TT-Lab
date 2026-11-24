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
        var contents = new ConcurrentBag<AssetContent>();
        var work = _made.OfType<SoundEffect>().SelectMany(sound => Contexts(sound)).ToList();
        ForEach(work, "Sound effects", 0.14, 0.2, context => context.Asset.URI, context =>
        {
            contents.Add(ContentOf(context.Asset, context.Level?.Path, Add(SoundDocuments.Bytes(context.View), false), PcKinds.SoundEffect, ".wav"));
        });
        Assign(PcKinds.SoundEffect, contents.ToList());
    }

    // The asset as no level has it, and as every level with values of its own of it does
    private IEnumerable<(IAsset Asset, LevelSource? Level, IAsset View)> Contexts(IAsset asset)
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

    private void MakeMaterials() => MakeDocuments(PcKinds.Material, _made.OfType<Material>().ToList(), "Materials", 0.2, 0.28);

    private void MakeSurfaces() => MakeDocuments(PcKinds.Surface, _made.OfType<CollisionSurface>().ToList(), "Collision surfaces", 0.28, 0.29);

    // Entries of the data's JSON with its links in paths, as no level has the asset and as the levels with values of their own of it do
    private void MakeDocuments(string kind, IReadOnlyList<IAsset> assets, string what, double from, double to)
    {
        var contents = new ConcurrentDictionary<(string Uri, string? Level), (AssetContent Content, IReadOnlyList<string> Links)>();
        var work = assets.SelectMany(asset => Contexts(asset)).ToList();
        ForEach(work, what, from, to, context => context.Asset.URI, context =>
        {
            var level = context.Level?.Path;
            var links = new List<string>();
            var json = JsonDocuments.DataOf(context.View);
            JsonDocuments.ReplaceLinks(json, uri => Note(Link(uri, level, context.Asset.URI), links));
            contents[(context.Asset.URI, level)] = (ContentOf(context.Asset, level, AddJson(json), kind, PcKinds.JsonExtension), links);
        });
        Assign(kind, contents.Values.Select(content => content.Content).ToList(), content => contents[(content.Uri, content.Level)].Links);
    }

    private static JToken Note(JToken link, List<string> links)
    {
        if (link is JValue { Value: string path })
        {
            links.Add(path);
        }

        return link;
    }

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
            JsonDocuments.ReplaceLinks(json, uri => Note(Link(uri, null, asset.URI), links));
            return new DiscFileEntries(EntryNames.StemOf(asset, PcKinds.DiscFile) + PcKinds.JsonExtension, AddJson(json), links, []);
        });
        MakeDocuments(PcKinds.DefaultParticles, _made.OfType<DefaultParticles>().ToList(), "Default particles", 0.84, 0.85);
        MakeDocuments(PcKinds.Template, _made.OfType<InstanceTemplate>().ToList(), "Templates", 0.85, 0.86);
        // A default chunk's elements, which the game's have none of
        foreach (var kind in _made.Where(asset => LevelDocuments.IsElement(asset)).GroupBy(asset => PcKinds.KindOf(asset.GetType())!))
        {
            MakeDocuments(kind.Key, kind.ToList(), kind.Key, 0.86, 0.86);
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
                var materials = ModelDocuments.MaterialsOf(Read(bytes).Json).OfType<string>().ToList();
                var known = new Dictionary<string, (Content Content, IReadOnlyList<string> Links)>(StringComparer.Ordinal);
                foreach (var level in LevelsWith(asset.URI).Select(source => (string?)source.Path).Prepend(null))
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
        foreach (var (graph, starter) in starters)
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
