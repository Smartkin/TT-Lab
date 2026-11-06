using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project.Links;
using TT_Lab.Project;

namespace TT_Lab.Mods.Export;

// How an export names the project's packages after the mod (the mods design's 2.3): the project's own package is the mod's ID, each user
// package exported <id>.<package>. A URI is renamed only when its package (what's before its first '/') is one of them exactly, so Mine never
// matches Mine2, and the game's packages, the mods' and TT Lab's own keep theirs. What a file is renamed by depends on its kind: metadata and
// JSON data as text (URIs as values and as keys), a package's file and what has an ID of its URI given their new names and IDs, an override
// file through OverrideFile (its values, its paths' keys and its lists' keys, its sidecars as they are), a model file's JSON, a script's
// references, and the references of the command packs kept as strings (an object's data, a chunk's own values, an override's values):
// decision 19, a script or pack taking the place of the game's or a mod's names what isn't the game's by its URI, of every kind but particle
// systems (named among the default chunk's)
internal sealed class PackageRenamer
{
    private readonly Dictionary<string, string> _names;
    private readonly HashSet<string> _dropped;
    private string? _key;

    // By the packages' names, what they're named in the mod; the packages left out, whose links package files drop
    public PackageRenamer(IReadOnlyDictionary<string, string> names, IEnumerable<string>? leftOut = null)
    {
        _names = new Dictionary<string, string>(names, StringComparer.Ordinal);
        _dropped = new HashSet<string>(leftOut ?? [], StringComparer.Ordinal);
    }

    // The project's own package named after the mod, the user packages exported after it
    public static PackageRenamer For(string modId, string projectPackage, IEnumerable<string> userPackages, IEnumerable<string>? leftOut = null)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal) { [projectPackage] = modId };
        foreach (var package in userPackages)
        {
            names[package] = $"{modId}.{package}";
        }

        return new PackageRenamer(names, leftOut);
    }

    // What the mod the info describes names the project's packages: its own package and the user packages (UserPackagesOf) but the ones it
    // leaves out
    public static PackageRenamer Of(IProject project, ModInfo info) => Of(project, info, UserPackagesOf(project));

    internal static PackageRenamer Of(IProject project, ModInfo info, IReadOnlyList<Package> userPackages)
    {
        var excluded = info.ExcludedPackages.ToHashSet(StringComparer.Ordinal);
        return For(info.Id, project.BasePackage.Name, userPackages.Where(package => !excluded.Contains(package.Name)).Select(package => package.Name),
            userPackages.Where(package => excluded.Contains(package.Name)).Select(package => package.Name));
    }

    // The project's packages besides its own that aren't the game's or a mod's, by their names
    internal static List<Package> UserPackagesOf(IProject project)
    {
        return project.AssetManager.GetAllAssetsOf<Package>()
            .Where(package => !RetailPackages.IsRetail(package.URI) && package.URI != project.BasePackage.URI && project.ModOf(package.URI) == null)
            .OrderBy(package => package.Name, StringComparer.Ordinal).ToList();
    }

    public IReadOnlyDictionary<string, string> Names => _names;

    public IReadOnlySet<string> LeftOut => _dropped;

    // What it names, the same text for renamers naming the same packages the same: the names a data hash was made with (ModNames)
    public string Key => _key ??= string.Join("\n", _names.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value}"));

    // The URI with its package renamed, none for a URI of a package the export doesn't rename
    public string? Rename(string uri)
    {
        if (!uri.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var rest = uri.AsSpan(AssetLinks.UriPrefix.Length);
        var slash = rest.IndexOf('/');
        var package = (slash < 0 ? rest : rest[..slash]).ToString();
        if (!_names.TryGetValue(package, out var renamed))
        {
            return null;
        }

        return slash < 0 ? AssetLinks.UriPrefix + renamed : AssetLinks.UriPrefix + renamed + rest[slash..].ToString();
    }

    // Whether the URI is of a package the export renames: one left in what's written wasn't renamed
    public bool IsRenamed(string uri) => Rename(uri) != null;

    // A file of a package's folder as the mod has it: assets/<new name>/<its place in the folder>, the package's own file <new name>.json
    public string EntryOf(string package, string pathInPackage)
    {
        var renamed = _names[package];
        var path = pathInPackage.Replace('\\', '/');
        if (path == $"{package}.json")
        {
            path = $"{renamed}.json";
        }

        return $"{ModPackageLayout.AssetsFolder}{renamed}/{path}";
    }

    // JSON with its URIs renamed as text (Newtonsoft's quoting, which TT Lab's JSON is written with), the rest as it was; the command packs it
    // keeps as strings (an object's data, a chunk's own values) with their references' URIs renamed, their names found from the holder
    public string RenameJson(string json, IAsset? holder = null)
    {
        var renamed = AssetLinks.Remap(json, Rename, AssetLinks.QuoteNewtonsoft) ?? json;
        return holder == null ? renamed : RenamePacks(renamed, holder);
    }

    // The command packs of a JSON text renamed in place (the strings of a pack's property, ScriptHolders' places), the rest as it was
    private string RenamePacks(string json, IAsset holder)
    {
        foreach (var path in PackPaths(json))
        {
            if (JsonLinkSpots.StringAt(json, path) is not var (start, end, pack) || RenameScript(pack, holder, null, true) is not { } renamed)
            {
                continue;
            }

            json = string.Concat(json.AsSpan(0, start), AssetLinks.QuoteNewtonsoft(renamed), json.AsSpan(end));
        }

        return json;
    }

    // The paths of the strings a JSON text keeps command packs in: an object's data's BehaviourPack, a chunk's own value of one
    internal static List<string> PackPaths(string json)
    {
        var paths = new List<string>();
        try
        {
            using var reader = new JsonTextReader(new System.IO.StringReader(json)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Decimal };
            string? property = null;
            while (reader.Read())
            {
                if (reader.TokenType == JsonToken.PropertyName)
                {
                    property = reader.Value as string;
                    continue;
                }

                if (reader.TokenType == JsonToken.String && property != null && IsPackProperty(property))
                {
                    paths.Add(reader.Path);
                }

                property = null;
            }
        }
        catch (JsonException)
        {
            // What was read before the text stopped being JSON keeps its paths
        }

        return paths;
    }

    // A property a command pack is kept under: an object's data's, a chunk's own value of it, an override's change of either
    private static bool IsPackProperty(string name)
    {
        return name == ScriptHolders.PackProperty || name == ScriptHolders.ChunkPackKey || name.EndsWith($".{ScriptHolders.PackProperty}", StringComparison.Ordinal)
               || name.EndsWith($"['{ScriptHolders.ChunkPackKey}']", StringComparison.Ordinal);
    }

    // The URIs the command packs of a JSON text refer to, the strings a script writes them as: what an export checks it renamed
    internal static IEnumerable<string> UrisInPacks(string json)
    {
        foreach (var path in PackPaths(json))
        {
            if (JsonLinkSpots.StringAt(json, path) is not var (_, _, pack))
            {
                continue;
            }

            foreach (var reference in BehaviourScriptLinks.FindLexically(pack).Where(reference => reference.IsUri))
            {
                yield return reference.Text;
            }
        }
    }

    // A model file's bytes with its JSON's URIs renamed, its binary data as it was
    public byte[] RenameModel(byte[] bytes) => AssetLinks.RemapModelBytes(bytes, Rename) ?? bytes;

    // A file of a plugin's format of the holder with its links renamed by the plugins' extractors' rewriters, the rest as it was (a plugin
    // without a rewriter leaves its links, which the export's gate refuses)
    public byte[] RenamePluginFile(LinkHolder holder, string path)
    {
        var content = System.IO.File.ReadAllBytes(path);
        return PluginLinks.RemapFile(holder, path, content, Rename) ?? content;
    }

    // An asset's metadata: its URIs renamed; an ID made of its URI made of the new one (packages, chunks, the game's files outside of chunks);
    // a package's file named after its new name with its alias given and its links to packages left out dropped. Written indented like an
    // asset's save writes it when anything but its URIs changed
    public string RenameMetadata(string text, string? packageAlias = null)
    {
        var original = AssetFiles.ParseObject(text);
        var oldUri = LinkOf(original["URI"]);
        var type = original["Type"] is JValue { Type: JTokenType.String } key ? TypeKeys.ResolveAsset((string)key!) : null;
        var isPackage = type == typeof(Package);
        var idOfUri = oldUri != null && (isPackage || type != null && (typeof(LevelChunk).IsAssignableFrom(type) || typeof(GlobalAsset).IsAssignableFrom(type)) ||
                                         original["ID"] is { Type: JTokenType.Integer } id && (long)id == SerializableAsset.HashOf(oldUri));
        var holder = oldUri != null && AssetManager.Get().DoesAssetExist(new LabURI(oldUri)) ? AssetManager.Get().GetAsset(new LabURI(oldUri)) : null;
        var renamed = RenameJson(text, holder is LevelChunk ? holder : null);
        var newUri = oldUri == null ? null : Rename(oldUri);
        if (newUri == null || !idOfUri && !isPackage)
        {
            return renamed;
        }

        var json = AssetFiles.ParseObject(renamed);
        json["ID"] = SerializableAsset.HashOf(newUri);
        if (isPackage)
        {
            json["InvariantName"] = newUri[AssetLinks.UriPrefix.Length..];
            json["Variation"] = string.Empty;
            if (packageAlias != null)
            {
                json["Alias"] = packageAlias;
            }

            if (json["Dependencies"] is JArray dependencies)
            {
                foreach (var dependency in dependencies.Where(dependency => LinkOf(dependency) is { } uri && _dropped.Contains(new LabURI(uri).GetPackageName())).ToList())
                {
                    dependency.Remove();
                }
            }
        }

        return json.ToString(Formatting.Indented);
    }

    // An override with its values, its paths' keys and its lists' keys renamed, its data file dropped when asked (it's what it replaces), its
    // sidecars' changes as they are: their paths are the sidecar's own JSON's, which has no links
    public OverrideFile RenameOverride(OverrideFile file, bool dropData)
    {
        // Its command packs take the place of the asset's own: names of what isn't the game's are written as URIs (decision 19)
        var assets = AssetManager.Get();
        var owner = assets.DoesAssetExist(file.Asset) ? assets.GetAsset(file.Asset) : null;
        return new OverrideFile
        {
            Format = file.Format,
            Asset = Rename(file.Asset.ToString()) is { } asset ? new LabURI(asset) : file.Asset,
            Type = file.Type,
            Delta = RenameDelta(file.Delta, owner),
            Data = dropData ? null : file.Data,
            Sidecars = file.Sidecars,
            Resources = new SortedDictionary<string, OverrideFile>(file.Resources.ToDictionary(resource => Rename(resource.Key) ?? resource.Key, resource => RenameOverride(resource.Value, false)),
                StringComparer.Ordinal),
            Added = file.Added.Select(element => element with
            {
                Uri = Rename(element.Uri.ToString()) is { } uri ? new LabURI(uri) : element.Uri,
                Package = Rename(element.Package.ToString()) is { } package ? new LabURI(package) : element.Package,
                Extends = Rename(element.Extends.ToString()) is { } extended ? new LabURI(extended) : element.Extends,
                Parameters = element.Parameters == null ? null : RenameToken(element.Parameters, owner),
                Data = element.Data == null ? null : RenameToken(element.Data, owner)
            }).ToList()
        };
    }

    // A script with its references renamed: a URI string gets the new URI, quoted again; in a script taking the place of the game's or a mod's
    // (layeredOwner, the asset it's of), a name that finds what isn't the game's from there names it by its new URI, since the mods' packages a
    // project the mod goes into composes aren't that script's to name (the mods design's decision 19), of every kind but particle systems,
    // which are the default chunk's names. Other names stay names. Its references are found with the definitions of the asset it's of. None
    // when nothing changed
    public string? RenameScript(string script, IAsset? holder, IAsset? layeredOwner, bool commandsOnly = false)
    {
        var of = layeredOwner ?? holder;
        var definitions = of == null ? null : TT_Lab.Project.Project.GetActionDefinitionsFile(of);
        var replacements = new List<(BehaviourScriptLinks.Reference Reference, string Text)>();
        foreach (var reference in BehaviourScriptLinks.Find(script, definitions, commandsOnly).References)
        {
            if (reference.IsUri)
            {
                if (Rename(reference.Text) is { } renamed)
                {
                    replacements.Add((reference, BehaviourScriptLinks.Quote(renamed)));
                }

                continue;
            }

            if (layeredOwner == null || !reference.IsName || reference.Kind is not { } kind || kind == Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem
                || ScriptReferences.Lookup(layeredOwner, kind, reference.Text, true).Target is not { } target || RetailPackages.IsRetail(target.Asset.URI))
            {
                continue;
            }

            var uri = target.Asset.URI.ToString();
            replacements.Add((reference, BehaviourScriptLinks.Quote(Rename(uri) ?? uri)));
        }

        return replacements.Count == 0 ? null : BehaviourScriptLinks.Replace(script, replacements);
    }

    private OverrideDelta RenameDelta(OverrideDelta delta, IAsset? owner)
    {
        var renamed = new OverrideDelta();
        foreach (var (path, value) in delta.Set)
        {
            renamed.Set[RenamePath(path)] = IsPackPath(path) && value is JValue { Type: JTokenType.String } pack
                ? new JValue(RenameScript((string)pack!, owner, owner, true) ?? (string)pack!)
                : RenameToken(value, owner);
        }

        foreach (var path in delta.Unset)
        {
            renamed.Unset.Add(RenamePath(path));
        }

        foreach (var (path, list) in delta.Lists)
        {
            var renamedList = new ListDelta();
            foreach (var key in list.Remove)
            {
                renamedList.Remove.Add(Rename(key) ?? key);
            }

            renamedList.Add.AddRange(list.Add.Select(token => RenameToken(token, owner)));
            foreach (var (key, change) in list.Change)
            {
                renamedList.Change[Rename(key) ?? key] = RenameDelta(change, owner);
            }

            renamed.Lists[RenamePath(path)] = renamedList;
        }

        return renamed;
    }

    // A path whose names are keys that are URIs (a chunk's own values of an asset, a dictionary keyed by what it links to) with them renamed
    private string RenamePath(string path)
    {
        List<string> segments;
        try
        {
            segments = AssetOverrides.Segments(path);
        }
        catch (FormatException)
        {
            return path;
        }

        if (!segments.Any(segment => segment.StartsWith('.') && IsRenamed(segment[1..])))
        {
            return path;
        }

        var renamed = string.Empty;
        foreach (var segment in segments)
        {
            renamed = segment.StartsWith('.') && Rename(segment[1..]) is { } name ? JsonPaths.Property(renamed, name) : JsonPaths.Append(renamed, segment);
        }

        return renamed;
    }

    // A path whose last name keeps a command pack: an object's data's, a chunk's own value of one
    private static bool IsPackPath(string path)
    {
        try
        {
            return AssetOverrides.Segments(path) is [.., var last] && last.StartsWith('.') && IsPackProperty(last[1..]);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    // A value's strings and property names that are URIs renamed, a copy; a key isn't renamed where its object has the new one too. The
    // command packs it keeps (a chunk's own values of objects added whole) get their references renamed, names found from the owner
    private JToken RenameToken(JToken token, IAsset? owner = null)
    {
        var copy = token.DeepClone();
        var tokens = copy is JContainer container ? container.DescendantsAndSelf().ToList() : [copy];
        foreach (var value in tokens.OfType<JValue>().Where(value => value.Type == JTokenType.String).ToList())
        {
            if (Rename((string)value.Value!) is { } renamed)
            {
                value.Value = renamed;
            }
            else if (value.Parent is JProperty property && IsPackProperty(property.Name) && RenameScript((string)value.Value!, owner, owner, true) is { } script)
            {
                value.Value = script;
            }
        }

        // The deepest first: a property takes a copy of its value
        foreach (var property in tokens.OfType<JProperty>().Reverse().ToList())
        {
            if (Rename(property.Name) is { } renamed && property.Parent is JObject keyed && !keyed.ContainsKey(renamed))
            {
                property.Replace(new JProperty(renamed, property.Value));
            }
        }

        return copy;
    }

    private static string? LinkOf(JToken? token)
    {
        return token switch
        {
            JObject link when link["_uri"] is JValue { Type: JTokenType.String } uri => (string?)uri,
            JValue { Type: JTokenType.String } text => (string?)text,
            _ => null
        };
    }
}
