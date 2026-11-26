using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Attributes;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Assets;

/// <summary>
/// The rules a link goes by, of which a check only asks for some (<see cref="FieldRule.WhyNot"/>)
/// </summary>
[Flags]
internal enum LinkChecks
{
    None = 0,
    // The project has the asset, an empty link only goes where the field takes none
    Exists = 0x1,
    Kind = 0x2,
    // Game objects, their instances and behaviours of the other version (AssetVersions), and anything of another version than the rule's
    Version = 0x4,
    // The field's scope: the assets of the chunk the link is in, of its document
    Scope = 0x8,
    // The chunk the link is in, which a chunk's links leave out
    OwnerChunk = 0x10,
    // What the field's condition is true of (EditorParams.BrowseExcludeWhen)
    Excluded = 0x20,
    // The package keeping the value depends on the asset's, adding the dependency fixes it
    Dependency = 0x40,
    // What the field takes: what its browser offers
    Takes = Exists | Kind | Version | Scope | OwnerChunk | Excluded,
    All = Takes | Dependency,
}

/// <summary>
/// Why a link can't take an asset: the check it failed and what to tell
/// </summary>
internal sealed record LinkRefusal(LinkChecks Check, string Reason)
{
    /// <summary>
    /// For a missing dependency, the package keeping the value, which depending on <see cref="Dependency"/> fixes it
    /// </summary>
    public Package? Keeping { get; init; }

    public Package? Dependency { get; init; }

    public bool CanAddDependency => Keeping != null && Dependency != null;
}

/// <summary>
/// What a link field takes, read off the parameters its data gives its editors (<see cref="EditorParams"/>): the kind of asset, where
/// they're looked for, what's left out and whether it takes none
/// </summary>
internal sealed record FieldRule
{
    private static readonly ConcurrentDictionary<(Type Owner, PropertyInfo Property), FieldRule> Rules = new();

    /// <summary>
    /// A link of no particular kind, which takes any asset of the project
    /// </summary>
    public static FieldRule Any { get; } = new();

    public Type Kind { get; init; } = typeof(IAsset);
    public LinkScope Scope { get; init; } = LinkScope.Project;

    /// <summary>
    /// A boolean property of the linked assets, the ones it's true of aren't taken
    /// </summary>
    public string? ExcludeWhen { get; init; }

    /// <summary>
    /// The chunk the link is in isn't taken (a chunk's links to other chunks)
    /// </summary>
    public bool ExcludesOwnerChunk { get; init; }

    /// <summary>
    /// The link can be empty, the game takes none there
    /// </summary>
    public bool IncludesEmpty { get; init; }

    /// <summary>
    /// The version of the game every asset the link takes is of, whatever its kind (a build profile's chunks)
    /// </summary>
    public GamePlatform? Version { get; init; }

    /// <summary>
    /// A pack alias (<see cref="LinkRules.IsPackAlias"/>) takes a command sequence with a pack of the key
    /// </summary>
    public UInt32? PackKey { get; init; }

    /// <summary>
    /// Why the link doesn't take an asset of its kind, none when it does (a script's collision surface: the default chunk's alone), what the
    /// <see cref="LinkChecks.Excluded"/> check asks
    /// </summary>
    public Func<IAsset, string?>? WhyNotTaken { get; init; }

    /// <summary>
    /// The rule of the property as the owner type has it, from its editor parameters
    /// </summary>
    public static FieldRule For(Type ownerType, PropertyInfo property)
    {
        ArgumentNullException.ThrowIfNull(ownerType);
        ArgumentNullException.ThrowIfNull(property);
        return Rules.GetOrAdd((ownerType, property), static key =>
        {
            // An overriding property's own parameters come before the ones it inherits
            var parameters = new Dictionary<string, object>();
            foreach (var parameter in DeclarationFor(key.Owner, key.Property).GetCustomAttributes<EditorParamAttribute>())
            {
                parameters.TryAdd(parameter.Param, parameter.Value);
            }

            return Of(parameters);
        });
    }

    /// <summary>
    /// The rule of a link editor's parameters
    /// </summary>
    public static FieldRule Of(IReadOnlyDictionary<string, object>? parameters)
    {
        if (parameters == null || parameters.Count == 0)
        {
            return Any;
        }

        return new FieldRule
        {
            Kind = parameters.TryGetValue(EditorParams.BrowseType, out var kind) && kind is Type type && type.IsAssignableTo(typeof(IAsset)) ? type : typeof(IAsset),
            Scope = parameters.TryGetValue(EditorParams.BrowseScope, out var scope) && scope is LinkScope linkScope ? linkScope : LinkScope.Project,
            ExcludeWhen = parameters.TryGetValue(EditorParams.BrowseExcludeWhen, out var condition) ? condition as string : null,
            ExcludesOwnerChunk = parameters.TryGetValue(EditorParams.BrowseExcludeOwnerChunk, out var ownerChunk) && ownerChunk is true,
            IncludesEmpty = parameters.TryGetValue(EditorParams.IncludeEmpty, out var empty) && empty is true,
        };
    }

    // A subclass declaring the property again gives its parameters
    private static PropertyInfo DeclarationFor(Type ownerType, PropertyInfo property)
    {
        const BindingFlags OwnProperties = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (var type = ownerType; type != null && type != property.DeclaringType; type = type.BaseType)
        {
            if (type.GetProperties(OwnProperties).FirstOrDefault(declared => declared.Name == property.Name) is { } own)
            {
                return own;
            }
        }

        return property;
    }

    /// <summary>
    /// The kind a link holding the value takes: a link of no particular kind takes its value's
    /// </summary>
    public Type KindFor(LabURI? value)
    {
        if (Kind != typeof(IAsset) || value == null || value == LabURI.Empty)
        {
            return Kind;
        }

        var assets = AssetManager.Get();
        return assets.DoesAssetExist(value) ? assets.GetAsset(value).GetType() : Kind;
    }

    /// <summary>
    /// The rule of a link holding the value, of the value's kind when the field has none (<see cref="KindFor"/>)
    /// </summary>
    public FieldRule ForValue(LabURI? value)
    {
        var kind = KindFor(value);
        return kind == Kind ? this : this with { Kind = kind };
    }

    /// <summary>
    /// What the link's browser offers: the assets of its kind in its scope that it takes, then Empty when it takes none
    /// </summary>
    public List<LabURI> Candidates(HolderContext context)
    {
        var assets = AssetManager.Get();
        IEnumerable<LabURI> found = Scope switch
        {
            LinkScope.Document => context.DocumentAssets ?? [],
            // A link of no particular kind offers everything, the browser tells the kinds apart
            LinkScope.Project when Kind == typeof(IAsset) => assets.GetAllAssetUris(),
            _ => assets.GetAllAssetUrisOf(Kind),
        };
        // The project's lists have an asset once per URI it's kept under, a command sequence's pack aliases too
        var candidates = found.Distinct().Where(uri => uri != LabURI.Empty && WhyNot(context, uri, LinkChecks.Takes) == null
                                                       // What Blender made has no file until it's synced
                                                       && assets.GetAsset(uri) is not SerializableAsset { IsHiddenUntilSaved: true }).ToList();
        if (IncludesEmpty)
        {
            candidates.Add(LabURI.Empty);
        }

        return candidates;
    }

    /// <summary>
    /// Why the link can't take the candidate, none when it can. Only the checks asked for are made, in the order of their flags
    /// </summary>
    public LinkRefusal? WhyNot(HolderContext context, LabURI candidate, LinkChecks checks = LinkChecks.All)
    {
        if (candidate == LabURI.Empty)
        {
            return !IncludesEmpty && checks.HasFlag(LinkChecks.Exists) ? new LinkRefusal(LinkChecks.Exists, "The link takes an asset, it can't be empty") : null;
        }

        var assets = AssetManager.Get();
        if (!assets.DoesAssetExist(candidate))
        {
            return checks.HasFlag(LinkChecks.Exists) ? new LinkRefusal(LinkChecks.Exists, $"The project has no asset {candidate}") : null;
        }

        var asset = assets.GetAsset(candidate);
        return (checks.HasFlag(LinkChecks.Kind) ? WhyNotOfKind(asset) : null)
               ?? (checks.HasFlag(LinkChecks.Version) ? WhyNotOfVersion(context, asset) : null)
               ?? (checks.HasFlag(LinkChecks.Scope) ? WhyNotInScope(context, candidate, asset) : null)
               ?? (checks.HasFlag(LinkChecks.OwnerChunk) && ExcludesOwnerChunk && candidate == context.OwnerChunk
                   ? new LinkRefusal(LinkChecks.OwnerChunk, $"{asset.Alias} is the chunk the link is in, a chunk can't link itself")
                   : null)
               ?? (checks.HasFlag(LinkChecks.Excluded) ? WhyExcluded(asset) : null)
               ?? (checks.HasFlag(LinkChecks.Dependency) ? WhyNotDependedOn(context, asset) : null);
    }

    private LinkRefusal? WhyNotOfKind(IAsset asset)
    {
        if (!Kind.IsInstanceOfType(asset))
        {
            return new LinkRefusal(LinkChecks.Kind, $"{asset.Alias} ({asset.GetType().Name}) isn't one of the {Kind.Name} assets the link takes");
        }

        if (PackKey is { } key && (asset is not BehaviourCommandsSequence sequence || !sequence.BehaviourGraphLinks.ContainsKey(key)))
        {
            return new LinkRefusal(LinkChecks.Kind, $"{asset.Alias} has no behaviour pack {key:X}, the link is to the pack of that key");
        }

        return null;
    }

    private LinkRefusal? WhyNotOfVersion(HolderContext context, IAsset asset)
    {
        if (AssetVersions.WhyNotUsableBy(context.VersionPackage ?? context.KeepingPackage?.URI, asset) is { } why)
        {
            return new LinkRefusal(LinkChecks.Version, why);
        }

        if (Version is not { } version || ProjectContext.Current is not TT_Lab.Project.Project project)
        {
            return null;
        }

        var own = project.VersionOf(asset);
        return own == version
            ? null
            : new LinkRefusal(LinkChecks.Version, $"{asset.Alias} is the {AssetVersions.Describe(own)} version's, the link takes the {AssetVersions.Describe(version)} version's");
    }

    private LinkRefusal? WhyNotInScope(HolderContext context, LabURI candidate, IAsset asset)
    {
        switch (Scope)
        {
            case LinkScope.Chunk when asset is not SerializableInstance instance || instance.HomePackage() != context.ChunkPackage || instance.Chunk != context.ChunkPath:
                return new LinkRefusal(LinkChecks.Scope, context.ChunkPath is { } path
                    ? $"{asset.Alias} isn't in {path}, the chunk the link is in"
                    : $"{asset.Alias} isn't in the chunk the link is in");
            // A game's chunk lists what it has: what the project took out of it is still of its path and package
            case LinkScope.Chunk when context.OwnerChunkAsset is { } chunk && PackageAccess.IsLayered(chunk) && !chunk.ChunkResources.Contains(candidate):
                return new LinkRefusal(LinkChecks.Scope, $"{asset.Alias} isn't one of {chunk.Alias}'s resources");
            case LinkScope.Document when context.DocumentAssets is { } document && !document.Contains(candidate):
                return new LinkRefusal(LinkChecks.Scope, $"{asset.Alias} isn't one of the document's assets");
            default:
                return null;
        }
    }

    private LinkRefusal? WhyExcluded(IAsset asset)
    {
        if (WhyNotTaken?.Invoke(asset) is { } reason)
        {
            return new LinkRefusal(LinkChecks.Excluded, reason);
        }

        if (ExcludeWhen is not { } condition)
        {
            return null;
        }

        var property = asset.GetType().GetProperty(condition, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return property?.GetValue(asset) is true ? new LinkRefusal(LinkChecks.Excluded, $"The link doesn't take {asset.Alias} ({condition})") : null;
    }

    private static LinkRefusal? WhyNotDependedOn(HolderContext context, IAsset asset)
    {
        var assets = AssetManager.Get();
        if (asset is Package || asset.Package is not { } package || context.KeepingPackage is not { } keeping || assets.IsOwnOrDependency(keeping.URI, package)
            || !assets.DoesAssetExist(package) || assets.GetAsset(package) is not Package dependency)
        {
            return null;
        }

        return new LinkRefusal(LinkChecks.Dependency, $"{keeping.Alias} doesn't depend on {dependency.Alias}") { Keeping = keeping, Dependency = dependency };
    }
}

/// <summary>
/// Where a link is kept, which the rules of what it takes go by: the asset holding it, the package keeping its value and the chunk it's in
/// </summary>
internal sealed class HolderContext
{
    private readonly LevelChunk? _chunk;
    private readonly SerializableInstance? _instance;
    private LabURI? _ownerChunk;

    private HolderContext(IAsset? holder, Package? keepingPackage, LabURI? versionPackage, LevelChunk? chunk, SerializableInstance? instance,
        IReadOnlyCollection<LabURI>? documentAssets)
    {
        Holder = holder;
        KeepingPackage = keepingPackage;
        VersionPackage = versionPackage;
        _chunk = chunk;
        _instance = instance;
        DocumentAssets = documentAssets;
    }

    /// <summary>
    /// A link kept nowhere in particular: no package or chunk rules it
    /// </summary>
    public static HolderContext None { get; } = new(null, null, null, null, null, null);

    /// <summary>
    /// The asset the link's value is in, a chunk's view of an asset it shares included
    /// </summary>
    public IAsset? Holder { get; }

    /// <summary>
    /// The package the value is kept in (<see cref="LinkRules.PackageKeeping"/>)
    /// </summary>
    public Package? KeepingPackage { get; }

    /// <summary>
    /// The package whose version of the game the holder is of: its home package, a chunk's view's chunk's. The package keeping a game's
    /// asset's value is the project's own, which is the PS2 version's whatever the asset is
    /// </summary>
    public LabURI? VersionPackage { get; }

    /// <summary>
    /// The home package of the chunk the holder belongs to: the chunk itself, or the instance's chunk
    /// </summary>
    public LabURI? ChunkPackage => _chunk != null ? _chunk.HomePackage() : _instance?.HomePackage();

    /// <summary>
    /// That chunk's path
    /// </summary>
    public string? ChunkPath => _chunk != null ? _chunk.AdditionalPath : _instance?.Chunk;

    /// <summary>
    /// That chunk, Empty when the project has none at its path
    /// </summary>
    public LabURI OwnerChunk => _ownerChunk ??= _chunk?.URI ?? (_instance != null ? LevelChunk.Owning(_instance)?.URI : null) ?? LabURI.Empty;

    internal LevelChunk? OwnerChunkAsset => _chunk ?? (OwnerChunk != LabURI.Empty && AssetManager.Get().DoesAssetExist(OwnerChunk) ? AssetManager.Get().GetAsset(OwnerChunk) as LevelChunk : null);

    /// <summary>
    /// The assets of the document the link is edited in, which a link of the document's scope takes. None outside an editor
    /// </summary>
    public IReadOnlyCollection<LabURI>? DocumentAssets { get; }

    public HolderContext WithDocumentAssets(IReadOnlyCollection<LabURI>? documentAssets) => new(Holder, KeepingPackage, VersionPackage, _chunk, _instance, documentAssets);

    /// <summary>
    /// A link the holder keeps
    /// </summary>
    /// <param name="overrides">The views the holder can be one of, a chunk's document's</param>
    public static HolderContext Of(IAsset holder, ChunkOverrideSession? overrides = null) => Of([holder], overrides);

    /// <summary>
    /// A link in what's held by the targets, from the one nearest to the link out: the holder is the first asset, the chunk the first
    /// chunk or instance of one
    /// </summary>
    /// <param name="overrides">The views of the chunk's document the targets are in</param>
    public static HolderContext Of(IEnumerable<object?> targets, ChunkOverrideSession? overrides = null)
    {
        IAsset? holder = null;
        LevelChunk? chunk = null;
        SerializableInstance? instance = null;
        foreach (var target in targets)
        {
            holder ??= target as IAsset;
            if (chunk == null && instance == null)
            {
                switch (target)
                {
                    case LevelChunk found:
                        chunk = found;
                        break;
                    case SerializableInstance { Chunk: not null } found:
                        instance = found;
                        break;
                }
            }

            if (holder != null && (chunk != null || instance != null))
            {
                break;
            }
        }

        var version = holder is SerializableAsset { OverriddenAsset: not null } && overrides != null ? overrides.Chunk.HomePackage() : holder?.HomePackage();
        return new HolderContext(holder, holder == null ? null : LinkRules.PackageKeeping(holder, overrides), version, chunk, instance, null);
    }
}

/// <summary>
/// What links take: the field rules of assets' data (<see cref="FieldRule.For"/>), the rules of the links kept elsewhere, and the
/// package a link's value is kept in
/// </summary>
internal static class LinkRules
{
    /// <summary>
    /// A state's child behaviour in a script
    /// </summary>
    public static FieldRule ScriptChild { get; } = new() { Kind = typeof(BehaviourGraph) };

    /// <summary>
    /// An object a script's command or condition refers to
    /// </summary>
    public static FieldRule ScriptObject { get; } = new() { Kind = typeof(GameObject) };

    /// <summary>
    /// A collision surface a script's command refers to: the default chunk's alone, which the game finds by their IDs
    /// </summary>
    public static FieldRule ScriptSurface { get; } = new()
    {
        Kind = typeof(CollisionSurface),
        WhyNotTaken = surface => AssetManager.Get().GetAllAssetsOf<LevelChunk>().Any(chunk => chunk.IsGlobalDefaultChunk && chunk.Owns(surface))
            ? null
            : $"{surface.Alias} isn't a collision surface of the default chunk, the only ones the game finds by their IDs"
    };

    /// <summary>
    /// A cutscene a script queues (QueueObjectVideo), of the script's version: a version numbers its own
    /// </summary>
    public static FieldRule ScriptCutscene { get; } = new() { Kind = typeof(Cutscenes.Cutscene) };

    /// <summary>
    /// What a script's reference of the kind takes, of the version of the game of the script's asset (a script runs on its own version's
    /// commands): none for a particle system, which is named among the default chunk's systems, not an asset
    /// </summary>
    public static FieldRule? ScriptRule(Twinsanity.AgentLab.AgentLabReferenceKind kind, GamePlatform version)
    {
        var rule = kind switch
        {
            Twinsanity.AgentLab.AgentLabReferenceKind.Behaviour => ScriptChild,
            Twinsanity.AgentLab.AgentLabReferenceKind.Object => ScriptObject,
            Twinsanity.AgentLab.AgentLabReferenceKind.CollisionSurface => ScriptSurface,
            Twinsanity.AgentLab.AgentLabReferenceKind.Cutscene => ScriptCutscene,
            _ => null
        };
        return rule == null ? null : rule with { Version = version };
    }

    /// <summary>
    /// A material a model file's parts draw with
    /// </summary>
    public static FieldRule ModelMaterial { get; } = new() { Kind = typeof(Material) };

    /// <summary>
    /// A collision surface of a model file's collision
    /// </summary>
    public static FieldRule ModelSurface { get; } = new() { Kind = typeof(CollisionSurface) };

    /// <summary>
    /// A chunk a build profile leaves out: a chunk of the profile's version, never the default chunk, which every build has
    /// </summary>
    public static FieldRule ProfileChunk(GamePlatform platform) => new()
    {
        Kind = typeof(LevelChunk),
        Version = platform,
        ExcludeWhen = nameof(LevelChunk.IsGlobalDefaultChunk)
    };

    /// <summary>
    /// What replaces a pack alias, a link to one of a command sequence's packs: a sequence with a pack of the same key, linked by that
    /// pack's alias (<see cref="PackAliasIn"/>)
    /// </summary>
    public static FieldRule PackAlias(UInt32 key) => new() { Kind = typeof(BehaviourCommandsSequence), PackKey = key };

    /// <summary>
    /// Whether the link is a pack alias, one of the URIs a command sequence is also known by, one per pack (objects' behaviour slots link
    /// to those), and the pack's key
    /// </summary>
    public static bool IsPackAlias(LabURI link, [NotNullWhen(true)] out BehaviourCommandsSequence? sequence, out UInt32 key)
    {
        sequence = null;
        key = 0;
        var assets = AssetManager.Get();
        if (link == LabURI.Empty || !assets.DoesAssetExist(link) || assets.GetAsset(link) is not BehaviourCommandsSequence found || found.URI == link)
        {
            return false;
        }

        foreach (var (packKey, uri) in found.BehaviourGraphLinks)
        {
            if (uri == link)
            {
                sequence = found;
                key = packKey;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The alias of the sequence's pack of the key, Empty when it has no such pack
    /// </summary>
    public static LabURI PackAliasIn(BehaviourCommandsSequence sequence, UInt32 key) => sequence.BehaviourGraphLinks.TryGetValue(key, out var alias) ? alias : LabURI.Empty;

    /// <summary>
    /// The package a link's value is kept in: its asset's, or for a chunk's view of an asset it shares the chunk's, which keeps the value
    /// as its own; the project's own for a game's asset or chunk saved into the project's override of it
    /// (<see cref="PackageAccess.KeepingPackage"/>), never a read-only package. None when the project doesn't have it
    /// </summary>
    /// <param name="overrides">The views of the chunk's document the holder can be one of</param>
    public static Package? PackageKeeping(IAsset holder, ChunkOverrideSession? overrides = null)
    {
        var keeper = holder is SerializableAsset { OverriddenAsset: not null } && overrides != null ? overrides.Chunk : holder;
        var package = PackageAccess.KeepingPackage(keeper, ProjectContext.Current);
        var assets = AssetManager.Get();
        return package != null && assets.DoesAssetExist(package) && assets.GetAsset(package) is Package found ? found : null;
    }
}
