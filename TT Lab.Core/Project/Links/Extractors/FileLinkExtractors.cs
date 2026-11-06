using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Project.Build;
using TT_Lab.Project.Prefabs;
using Twinsanity.AgentLab.Syntax;
using Path = System.IO.Path;

namespace TT_Lab.Project.Links;

// The links of an asset's data kept as JSON: every string that's a URI, a link object's ({"_uri": ...}) included. A game's asset's data with
// values in its overrides is read with them (OverrideLinkExtractor.EffectiveData): what they link to is linked, what they set over isn't. Its
// links have their paths in the data, no place in a file
internal sealed class JsonDataLinkExtractor : ILinkExtractor
{
    public bool Reads(LinkHolder holder) => holder.Asset is { } asset and not (LevelChunk or Package) && AssetLinks.IsJsonFile(asset.Data);

    public void Extract(LinkHolder holder, LinkSink sink)
    {
        sink.File(holder.DataFile!);
        if (AssetFiles.DataTextOf(holder.Asset!) is not { } text)
        {
            return;
        }

        var links = OverrideLinkExtractor.EffectiveData(holder) is { } effective
            ? OverrideLinkExtractor.LinksIn(effective).Select(link => link.Uri)
            : AssetLinks.UrisIn(text);
        foreach (var uri in links)
        {
            sink.Link(uri);
        }
    }

    // An asset a chunk's file keeps has its links' places in its data's text, not the file's
    public IEnumerable<LinkLocation> Locate(LinkHolder holder)
    {
        var path = holder.DataFile!;
        if (AssetFiles.DataTextOf(holder.Asset!) is not { } text)
        {
            return [];
        }

        return OverrideLinkExtractor.EffectiveData(holder) is { } effective
            ? OverrideLinkExtractor.Locate(LinkExtractors.Data, holder.RelativePathOf(path), effective)
            : FileLinks.InJson(LinkExtractors.Data, holder.RelativePathOf(path), text);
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

// What a behaviour graph's or command sequence's script refers to (Q35, BehaviourScriptLinks.Find with the script's definitions): the names its
// scope finds (a state's child, the objects, collision surfaces and particle systems of its commands and conditions, a name that isn't an
// identifier quoted) as names of the reference's kind (ScriptLinks), its URIs as links of that kind, a particle system written as its number
// as the name '#' and its index; a script that doesn't parse has its children and URIs alone (the lexer's) and is partial. The definitions it's
// read with are a value of its stamps: other definitions (an engine's additions) read it again
internal sealed class ScriptLinkExtractor : ILinkExtractor
{
    private const string ScriptExtension = ".lab";

    static ScriptLinkExtractor()
    {
        LinkStamp.RegisterValue(ScriptLinks.DefinitionsValue, holder => holder.Asset is { } asset ? TT_Lab.Project.Project.GetActionDefinitionsFile(asset) : null);
    }

    public IReadOnlyCollection<string> SourceKinds => LinkExtractors.ScriptKinds;

    public bool Reads(LinkHolder holder) => holder.Asset is { } asset && asset.Data.EndsWith(ScriptExtension, StringComparison.OrdinalIgnoreCase);

    public void Extract(LinkHolder holder, LinkSink sink)
    {
        var path = holder.DataFile!;
        sink.File(path);
        sink.Value(ScriptLinks.DefinitionsValue, TT_Lab.Project.Project.GetActionDefinitionsFile(holder.Asset!));
        foreach (var script in ScriptHolders.Read(holder.Asset!, AssetLinks.SharedReading))
        {
            ScriptLinks.Extract(script, sink);
        }
    }

    public IEnumerable<LinkLocation> Locate(LinkHolder holder)
    {
        return ScriptHolders.Read(holder.Asset!, AssetLinks.SharedReading).SelectMany(script => ScriptLinks.Locate(holder, script)).ToList();
    }

    public string? ResolveName(LinkHolder holder, string name, string kind, LinkNameCache cache) => ScriptLinks.Resolve(holder, name, kind, cache);

    public IEnumerable<string> NamesOf(IAsset asset) => ScriptLinks.NamesOf(asset);
}

// What game objects' command packs refer to, like scripts (ScriptLinks): an object's own pack as its data has it (a game's object with its
// layers' values), and the packs a chunk keeps values of its own of (a level's version of a global object's), whose names the chunk's scope
// finds. Their places are the JSON path of the string in the file and a span in the string
internal sealed class ObjectPackLinkExtractor : ILinkExtractor
{
    public IReadOnlyCollection<string> SourceKinds => LinkExtractors.ScriptKinds;

    public bool Reads(LinkHolder holder) => holder.Asset is GameObject or LevelChunk;

    // What has no pack (most objects, every chunk without own values of one) isn't read again for other definitions
    public void Extract(LinkHolder holder, LinkSink sink)
    {
        var asset = holder.Asset!;
        if (asset is GameObject)
        {
            sink.File(holder.DataFile!);
        }

        var scripts = ScriptHolders.Read(asset, AssetLinks.SharedReading);
        if (scripts.Count > 0)
        {
            sink.Value(ScriptLinks.DefinitionsValue, TT_Lab.Project.Project.GetActionDefinitionsFile(asset));
        }

        foreach (var script in scripts)
        {
            ScriptLinks.Extract(script, sink);
        }
    }

    public IEnumerable<LinkLocation> Locate(LinkHolder holder)
    {
        return ScriptHolders.Read(holder.Asset!, AssetLinks.SharedReading).SelectMany(script => ScriptLinks.Locate(holder, script)).ToList();
    }

    public string? ResolveName(LinkHolder holder, string name, string kind, LinkNameCache cache) => ScriptLinks.Resolve(holder, name, kind, cache);
}

// What scripts' and packs' extractors share: a reference's link or name, where it is, and what a name finds from its holder
internal static class ScriptLinks
{
    public const string DefinitionsValue = "definitions";
    public const string IndexPrefix = "#";

    public static void Extract(ScriptText script, LinkSink sink)
    {
        var links = script.Find();
        if (links.IsPartial)
        {
            sink.Partial();
        }

        foreach (var reference in links.References)
        {
            var kind = LinkExtractors.KindOf(reference.Kind);
            if (reference.IsUri)
            {
                sink.Link(reference.Text, kind);
            }
            else if (NameOf(reference) is { } name)
            {
                sink.Name(name, kind);
            }
        }
    }

    public static IEnumerable<LinkLocation> Locate(LinkHolder holder, ScriptText script)
    {
        var file = script.Place == ScriptPlace.ChunkPack ? holder.RelativePathOf(holder.PrimaryFile) : holder.RelativePathOf(script.Holder.FullDataPath);
        var inString = script.Place != ScriptPlace.File;
        foreach (var reference in script.Find().References)
        {
            var name = reference.IsUri ? null : NameOf(reference);
            if (!reference.IsUri && name == null)
            {
                continue;
            }

            yield return new LinkLocation(LinkExtractors.KindOf(reference.Kind), file, inString ? script.Path : null, reference.Span, reference.Text, name != null)
            {
                SubKey = reference.Kind == Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem ? name : null,
                InString = inString,
                Spec = reference.Spec
            };
        }
    }

    // What a reference names by and the index keeps it under: a name or a string that isn't a URI, a particle system's number as '#' and the
    // number; none for none and any, and for numbers of what's found by its ID (no name of it is written)
    public static string? NameOf(BehaviourScriptLinks.Reference reference)
    {
        if (reference.IsName && reference.Kind != null)
        {
            return reference.Text;
        }

        return reference.Form == Twinsanity.AgentLab.AgentLabReferenceForm.Number && reference.Kind == Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem
               && Twinsanity.TwinsanityInterchange.Common.AgentLab.AgentLabReferenceDef.TryParseValue(reference.Text, out var index)
            ? IndexPrefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : null;
    }

    // What a name finds from the holder's scope (ScriptReferences, which keeps an index per scope): a particle system's name or index the
    // default chunk's particles of the holder's version (ResolveParticleSystem)
    public static string? Resolve(LinkHolder holder, string name, string kind, LinkNameCache cache)
    {
        if (holder.Asset is not { } requester || LinkExtractors.ReferenceKindOf(kind) is not { } reference)
        {
            return null;
        }

        return reference == Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem
            ? ResolveParticleSystem(requester, name, cache)
            : ScriptReferences.Lookup(requester, reference, name, true).Target?.Asset.URI.ToString();
    }

    // A particle system's reference links to the default chunk's particles of its holder's version under its sub-key (the name as written, or
    // '#' and the number), whatever system that finds: Find usages of a system looks for its keys (UsagesCommands.KeysOf), so a name only a
    // document's unsaved data has is a usage too, which a resolution by the saved file's names left out (the index hears of saves alone). A
    // number past the saved file's systems is a level's system (the game plays whichever loaded there), found again once a save changes that
    private static string? ResolveParticleSystem(IAsset requester, string name, LinkNameCache cache)
    {
        if (ProjectContext.Current is not TT_Lab.Project.Project project)
        {
            return null;
        }

        var version = project.VersionOf(requester);
        if (cache.GetOrAdd((nameof(DefaultParticleSystems.Saved), version), () => new SavedParticleSystems(DefaultParticleSystems.AssetOf(version) is { } particles
                ? DefaultParticleSystems.Saved(particles)
                : null)).Systems is not { } saved)
        {
            return null;
        }

        var found = !name.StartsWith(IndexPrefix, StringComparison.Ordinal)
                    || long.TryParse(name.AsSpan(IndexPrefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index)
                    && index < saved.Count;
        return found ? saved.Asset.URI.ToString() : null;
    }

    // A version's saved default particle systems in a batch's cache, none when the project has none
    private sealed record SavedParticleSystems(DefaultParticleSystems? Systems);

    // The names what's added, taken out or saved is found by: a behaviour's, an object's and a collision surface's own, the default chunk's
    // particles' systems by their names and indexes
    public static IEnumerable<string> NamesOf(IAsset asset)
    {
        switch (asset)
        {
            case BehaviourGraph or GameObject or CollisionSurface:
                return [asset.InvariantName];
            case DefaultParticles particles when DefaultParticleSystems.Of(particles) is { } systems:
                return systems.Names.Distinct(StringComparer.Ordinal)
                    .Concat(Enumerable.Range(0, systems.Count).Select(index => IndexPrefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToList();
            default:
                return [];
        }
    }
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
