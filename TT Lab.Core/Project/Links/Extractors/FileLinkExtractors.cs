using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Project.Build;
using TT_Lab.Project.Prefabs;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Project.Links;

// The links of an asset's data kept as JSON: every string that's a URI, a link object's ({"_uri": ...}) included. A game's asset's data with
// values in its overrides is read with them (OverrideLinkExtractor.EffectiveData): what they link to is linked, what they set over isn't. Its
// links have their paths in the data, no place in a file
internal sealed class JsonDataLinkExtractor : ILinkExtractor
{
    public bool Reads(LinkHolder holder) => holder.Asset is { } asset and not (LevelChunk or Package) && AssetLinks.IsJsonFile(asset.Data);

    public void Extract(LinkHolder holder, LinkSink sink)
    {
        var path = holder.DataFile!;
        sink.File(path);
        if (!File.Exists(path))
        {
            return;
        }

        var links = OverrideLinkExtractor.EffectiveData(holder) is { } effective
            ? OverrideLinkExtractor.LinksIn(effective).Select(link => link.Uri)
            : AssetLinks.UrisIn(FileLinks.ReadText(path));
        foreach (var uri in links)
        {
            sink.Link(uri);
        }
    }

    public IEnumerable<LinkLocation> Locate(LinkHolder holder)
    {
        var path = holder.DataFile!;
        if (!File.Exists(path))
        {
            return [];
        }

        return OverrideLinkExtractor.EffectiveData(holder) is { } effective
            ? OverrideLinkExtractor.Locate(LinkExtractors.Data, holder.RelativePathOf(path), effective)
            : FileLinks.InJson(LinkExtractors.Data, holder.RelativePathOf(path), FileLinks.ReadText(path));
    }
}

// The links of a TT Lab model file's JSON (its materials, pictures and collision surfaces), read without its binary data
internal sealed class ModelFileLinkExtractor : ILinkExtractor
{
    public bool Reads(LinkHolder holder) => holder.Asset is { } asset && AssetLinks.IsModelFile(asset.Data);

    public void Extract(LinkHolder holder, LinkSink sink)
    {
        var path = holder.DataFile!;
        sink.File(path);
        if (File.Exists(path))
        {
            foreach (var uri in AssetLinks.UrisInModelFile(path, AssetLinks.SharedReading))
            {
                sink.Link(uri);
            }
        }
    }

    public IEnumerable<LinkLocation> Locate(LinkHolder holder)
    {
        var path = holder.DataFile!;
        return File.Exists(path) && AssetLinks.ReadModelJson(path, AssetLinks.SharedReading) is { } json ? FileLinks.InJson(LinkExtractors.Model, holder.RelativePathOf(path), json) : [];
    }
}

// The behaviours a script names: a state's child by its name, which the script's scope finds (BehaviourReferences; a name that isn't an
// identifier is quoted), and every string that's a URI (a child written as its URI, the old GlobalObjectId = "res://...")
internal sealed class ScriptLinkExtractor : ILinkExtractor
{
    private const string ScriptExtension = ".lab";

    public bool Reads(LinkHolder holder) => holder.Asset is { } asset && asset.Data.EndsWith(ScriptExtension, StringComparison.OrdinalIgnoreCase);

    public void Extract(LinkHolder holder, LinkSink sink)
    {
        var path = holder.DataFile!;
        sink.File(path);
        if (!File.Exists(path))
        {
            return;
        }

        foreach (var reference in BehaviourScriptLinks.Find(FileLinks.ReadText(path)))
        {
            if (IsName(reference))
            {
                sink.Name(reference.Text);
            }
            else if (BehaviourReferences.IsUri(reference.Text))
            {
                sink.Link(reference.Text);
            }
        }
    }

    // A child the compiler looks up by name (BehaviourReferences.Find), a URI by its URI
    private static bool IsName(BehaviourScriptLinks.Reference reference) => reference.IsChild && !BehaviourReferences.IsUri(reference.Text);

    public IEnumerable<LinkLocation> Locate(LinkHolder holder)
    {
        var path = holder.DataFile!;
        if (!File.Exists(path))
        {
            return [];
        }

        var file = holder.RelativePathOf(path);
        return BehaviourScriptLinks.Find(FileLinks.ReadText(path))
            .Where(reference => IsName(reference) || BehaviourReferences.IsUri(reference.Text))
            .Select(reference => new LinkLocation(LinkExtractors.Script, file, null, TextSpan.FromBounds(reference.Start, reference.End), reference.Text, IsName(reference)))
            .ToList();
    }

    // What a name finds is what the requester's scope has of the name (AssetManager.FindByName): every graph of the scope is listed once per
    // scope, a name only one graph of it has finds that one, the rest is left to the lookup itself
    public string? ResolveName(LinkHolder holder, string name, LinkNameCache cache)
    {
        if (holder.Asset is not { } requester)
        {
            return null;
        }

        var scope = cache.GetOrAdd((nameof(BehaviourGraph), AssetManager.Get().ScopeKeyOf(requester)), () =>
            AssetManager.Get().GetAssetsInScopeOf<BehaviourGraph>(requester).GroupBy(graph => graph.InvariantName, StringComparer.Ordinal)
                .ToDictionary(graphs => graphs.Key, graphs => graphs.ToList(), StringComparer.Ordinal));
        if (!scope.TryGetValue(name, out var graphs))
        {
            return null;
        }

        return graphs.Count == 1 ? graphs[0].URI.ToString() : BehaviourReferences.Find(requester, name)?.URI.ToString();
    }

    public IEnumerable<string> NamesOf(IAsset asset) => asset is BehaviourGraph graph ? [graph.InvariantName] : [];
}

// The links of the project's prefabs (prefabs/**/*.json): the package, the data and a group's instances' data, and the model file of a
// scenery prefab's meshes next to it
internal sealed class PrefabLinkExtractor : ILinkExtractor
{
    private static readonly string[] LinkingProperties = [nameof(Prefab.Package), nameof(Prefab.Data), nameof(Prefab.Items)];

    public bool Reads(LinkHolder holder) => holder.File is { } file && file.StartsWith($"{PrefabLibrary.FolderName}/", StringComparison.Ordinal)
                                                                && file.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

    public IEnumerable<string> FileHolders(string projectPath)
    {
        var folder = Path.Combine(projectPath, PrefabLibrary.FolderName);
        return Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Select(file => LinkHolder.NormalizePath(Path.GetRelativePath(projectPath, file))).ToList()
            : [];
    }

    public void Extract(LinkHolder holder, LinkSink sink)
    {
        var path = holder.PrimaryFile;
        var model = ModelPathOf(path);
        sink.File(path);
        sink.File(model);
        if (File.Exists(path))
        {
            foreach (var spot in JsonLinkSpots.Find(FileLinks.ReadText(path)).Where(spot => IsLinking(spot.Path)))
            {
                sink.Link(spot.Value);
            }
        }

        if (File.Exists(model))
        {
            foreach (var uri in AssetLinks.UrisInModelFile(model, AssetLinks.SharedReading))
            {
                sink.Link(uri);
            }
        }
    }

    public IEnumerable<LinkLocation> Locate(LinkHolder holder)
    {
        var path = holder.PrimaryFile;
        var model = ModelPathOf(path);
        var locations = new List<LinkLocation>();
        if (File.Exists(path))
        {
            locations.AddRange(FileLinks.InJson(LinkExtractors.Prefab, holder.File, FileLinks.ReadText(path)).Where(location => IsLinking(location.Path)));
        }

        if (File.Exists(model) && AssetLinks.ReadModelJson(model, AssetLinks.SharedReading) is { } json)
        {
            locations.AddRange(FileLinks.InJson(LinkExtractors.Prefab, holder.RelativePathOf(model), json));
        }

        return locations;
    }

    private static string ModelPathOf(string path) => Path.ChangeExtension(path, ".tlm");

    // A path the reader couldn't give counts, a prefab's file that doesn't read is read the way moving reads it
    private static bool IsLinking(string? path) => path == null || LinkingProperties.Any(property => JsonPathStartsWith(path, property));

    internal static bool JsonPathStartsWith(string path, string property)
    {
        return path.StartsWith(property, StringComparison.Ordinal) && (path.Length == property.Length || path[property.Length] is '.' or '[');
    }
}

// The chunks the project's build profiles leave out (profiles/*.json)
internal sealed class ProfileLinkExtractor : ILinkExtractor
{
    public bool Reads(LinkHolder holder) => holder.File is { } file && file.StartsWith($"{BuildProfileLibrary.FolderName}/", StringComparison.Ordinal)
                                                                && file.IndexOf('/', BuildProfileLibrary.FolderName.Length + 1) < 0
                                                                && file.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

    public IEnumerable<string> FileHolders(string projectPath)
    {
        var folder = Path.Combine(projectPath, BuildProfileLibrary.FolderName);
        return Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.json").Select(file => LinkHolder.NormalizePath(Path.GetRelativePath(projectPath, file))).ToList()
            : [];
    }

    public void Extract(LinkHolder holder, LinkSink sink)
    {
        var path = holder.PrimaryFile;
        sink.File(path);
        if (!File.Exists(path))
        {
            return;
        }

        foreach (var spot in JsonLinkSpots.Find(FileLinks.ReadText(path)).Where(spot => IsExcludedChunk(spot.Path)))
        {
            sink.Link(spot.Value);
        }
    }

    public IEnumerable<LinkLocation> Locate(LinkHolder holder)
    {
        var path = holder.PrimaryFile;
        return File.Exists(path)
            ? FileLinks.InJson(LinkExtractors.Profile, holder.File, FileLinks.ReadText(path)).Where(location => IsExcludedChunk(location.Path)).ToList()
            : [];
    }

    private static bool IsExcludedChunk(string? path) => path == null || PrefabLinkExtractor.JsonPathStartsWith(path, nameof(BuildProfile.ExcludedChunks));
}

internal static class FileLinks
{
    // Read in the background: TT Lab's saves and other programs' writes go on meanwhile, the file's stamp tells what changed under the read
    public static string ReadText(string path) => AssetLinks.ReadText(path, AssetLinks.SharedReading).Text;

    public static List<LinkLocation> InJson(string kind, string? file, string json)
    {
        return JsonLinkSpots.Find(json).Select(spot => new LinkLocation(kind, file, spot.Path, TextSpan.FromBounds(spot.Start, spot.End), spot.Value)).ToList();
    }
}
