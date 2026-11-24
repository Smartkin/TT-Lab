using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.Assets;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Pc.Documents;
using TT_Lab.Pc.Packaging;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Pc;

// Which assets get entries: the ones of the packages a build takes levels of, and whatever else the levels, their models and their materials use, whichever
// package that's in. Not what pictures are put together of, unless something else uses it too
internal sealed partial class PcPackager
{
    private void FindAssets()
    {
        var packages = _assets.GetAllAssetsOf<Package>();
        if (packages.FirstOrDefault(package => PcFormat.IsReserved(package.Name)) is { } reserved)
        {
            throw new InvalidOperationException($"The package {reserved.Name} is named like a folder of the PC port's, give it another name");
        }

        var taken = TakenPackages();
        var all = _assets.GetAssets().Where(asset => !asset.IsInternal && !PcKinds.IsNeverMade(asset.GetType())).DistinctBy(asset => (string)asset.URI, StringComparer.Ordinal)
            .OrderBy(asset => (string)asset.URI, StringComparer.Ordinal).ToList();
        foreach (var asset in all.Where(asset => PcKinds.Knows(asset.GetType())))
        {
            _known[asset.URI] = asset;
        }

        var wanted = all.Where(asset => taken.Contains(asset.Package)).ToList();
        _unknown.AddRange(wanted.Where(asset => !PcKinds.Knows(asset.GetType())));
        foreach (var type in _unknown.Select(asset => asset.GetType()).Distinct())
        {
            Warn($"{TypeKeys.KeyOf(type)} assets aren't converted, the port has no format for what only a plugin knows");
        }

        FindLevels(wanted.OfType<LevelChunk>().OrderBy(chunk => taken.IndexOf(chunk.Package)));
        Include(wanted.Select(asset => (string)asset.URI));
        if (_made.Count + _levels.Count < all.Count)
        {
            Log.WriteLine($"{all.Count} assets, {_made.Count} of the PS2 version's packages with entries of their own and {_levels.Count} levels", Log.LogType.Debug);
        }
    }

    // The packages a build takes levels of, in its order: the ones the project's own depends on and that one, enabled and of the PS2 version
    private List<LabURI> TakenPackages()
    {
        var project = _source.Project;
        return project.BasePackage.Dependencies.Append(project.BasePackage.URI).Distinct()
            .Where(package => project.GetPlatform(package) == GamePlatform.PS2 && _assets.DoesAssetExist(package) && _assets.GetAsset(package) is Package { Enabled: true }).ToList();
    }

    // The levels by their paths, which the game finds them by: a build writes the first chunk of one, in its packages' order. The default chunk's is its own
    private void FindLevels(IEnumerable<LevelChunk> chunks)
    {
        var levels = new List<LevelSource>();
        foreach (var chunk in chunks)
        {
            if (!LevelSource.IsLevel(chunk))
            {
                Warn($"{chunk.URI} isn't in a levels folder, where a build takes levels from: it's left out");
            }
            else if (!LevelSource.HasPath(chunk))
            {
                Problem($"{chunk.URI}: {chunk.AdditionalPath} can't be a level's path");
            }
            else
            {
                levels.Add(new LevelSource(chunk));
            }
        }

        foreach (var path in levels.GroupBy(level => level.Path, StringComparer.OrdinalIgnoreCase))
        {
            var level = path.FirstOrDefault(level => level.IsDefault) ?? path.First();
            _levels.Add(level);
            foreach (var other in path)
            {
                _levelFiles[other.Chunk.URI] = level.File;
                if (other != level)
                {
                    Warn($"{other.Chunk.URI} would be {level.File}, which {level.Chunk.URI} is: it's left out");
                }
            }
        }

        _levels.Sort((first, second) => string.CompareOrdinal(first.Path, second.Path));
        foreach (var level in _levels)
        {
            _levelsByPath[level.Path] = level;
        }

        _default = _levels.Find(level => level.IsDefault);
        if (_default == null)
        {
            Warn("There's no default chunk: the package has nothing of the startup");
        }
    }

    // Puts the assets among what gets entries, the ones that aren't yet and can have one: a level and what's in its file don't
    private void Include(IEnumerable<string> uris)
    {
        foreach (var uri in uris)
        {
            if (_madeByUri.ContainsKey(uri) || !_known.TryGetValue(uri, out var asset) || PcKinds.IsLevels(asset.GetType()) || _noPath.Contains(uri))
            {
                continue;
            }

            if (EntryNames.WhyNotPath(uri) is { } why)
            {
                _noPath.Add(uri);
                Problem($"{uri}: {why}");
                continue;
            }

            _madeByUri[uri] = asset;
            _made.Add(asset);
        }
    }

    // What the models draw with, and through them the levels. A file the Blender add-on wrote that TT Lab hasn't read can keep materials in itself
    private void ReadModels()
    {
        var models = _made.Where(asset => PcKinds.IsModel(asset.GetType())).ToList();
        ForEach(models, "Models", 0.05, 0.06, model => model.URI, model => _modelMaterials[model.URI] = Read(model));
        ForEach(_levels, "Models", 0.06, 0.07, level => level.Chunk.URI, level =>
        {
            foreach (var model in models.Where(model => level.Has(model.URI) && (level.IsDefault || _default?.Has(model.URI) != true)))
            {
                level.Materials.UnionWith(_modelMaterials.GetValueOrDefault(model.URI) ?? []);
            }

            foreach (var scenery in level.Chunk.ChunkResources.Where(_assets.DoesAssetExist).Select(_assets.GetAsset).OfType<Scenery>())
            {
                level.Materials.UnionWith(Read(scenery));
            }
        });
        Include(_modelMaterials.Values.SelectMany(materials => materials).Concat(_levels.SelectMany(level => level.Materials)).Distinct().Order(StringComparer.Ordinal));

        IReadOnlyList<string> Read(IAsset model)
        {
            var json = TlmFile.ReadJson(model.FullDataPath);
            if (json[TlmMaterials.ExportedByKey] != null)
            {
                _untaken.Enqueue(model);
            }

            return ModelDocuments.MaterialsOf(json).OfType<string>().Distinct().ToList();
        }
    }

    // A model file the add-on wrote that TT Lab hasn't read keeps what Blender made in itself rather than by URIs, and only TT Lab can read it: reading it
    // writes the project, which a package's making never does
    private void TellUntaken()
    {
        foreach (var model in _untaken.DistinctBy(model => (string)model.URI))
        {
            Warn($"{model.URI} is a file the Blender add-on wrote that TT Lab hasn't read yet: open the project in TT Lab first, its materials aren't the project's until then");
        }
    }

    // The materials' data, whose textures get entries whichever package they're in
    private void ReadMaterials()
    {
        _materials = ReadDocuments(_made.OfType<Material>().ToList(), "Materials", 0.07, 0.11);
        Include(_materials.Values.SelectMany(data => data.Links).Select(link => (string)link).Distinct().Where(uri => _known.GetValueOrDefault(uri) is Texture).Order(StringComparer.Ordinal));
    }

    // The textures and materials pictures, fonts and single textures are put together of, which are in their PNGs and JSON. What something else uses too has
    // its entries like any other
    private void LeaveOutPictureParts()
    {
        var read = new ConcurrentBag<HashSet<LabURI>>();
        Parallel.ForEach(_made.Where(IsPicture), new ParallelOptions { CancellationToken = _cancel }, picture =>
        {
            using var scope = new AssetDataScope { IsDryRead = true };
            try
            {
                read.Add(PictureDocuments.PartsOf(picture));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Told as the picture's own failure once it's made
                Log.WriteLine($"{picture.URI}'s parts can't be read: {exception.Message}", Log.LogType.Warning);
            }
        });

        var parts = read.SelectMany(set => set).Select(uri => (string)uri).ToHashSet(StringComparer.Ordinal);
        var linked = _materials.ToLookup(material => material.Key.Uri, material => material.Value.Links, StringComparer.Ordinal);
        var used = _modelMaterials.Values.SelectMany(materials => materials)
            .Concat(_levels.SelectMany(level => level.Materials))
            .Concat(_levels.Where(level => level.Listing != null).SelectMany(level => level.Listing!.Assets).Select(asset => (string)asset.URI))
            .Concat(_levels.SelectMany(level => level.Chunk.Overrides).SelectMany(own => own.GetLinkedAssets()).Select(uri => (string)uri))
            .Concat(linked.Where(material => !parts.Contains(material.Key)).SelectMany(material => material.SelectMany(links => links)).Select(uri => (string)uri));
        var pending = new Stack<string>(used.Where(parts.Contains));
        while (pending.TryPop(out var uri))
        {
            if (parts.Remove(uri))
            {
                foreach (var link in linked[uri].SelectMany(links => links).Select(link => (string)link).Where(parts.Contains))
                {
                    pending.Push(link);
                }
            }
        }

        _made.RemoveAll(asset => parts.Contains(asset.URI));
        foreach (var uri in parts)
        {
            _madeByUri.Remove(uri);
        }
    }

    private static bool IsPicture(IAsset asset) => asset is PSM or Font or PTC;
}
