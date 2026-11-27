using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets.Instance;
using TT_Lab.Project;
using Twinsanity.AgentLab;
using Twinsanity.AgentLab.Syntax;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Assets.Code;

/// <summary>
/// What a reference of a script finds: a behaviour graph, a game object, a collision surface or a cutscene of the project, or a particle
/// system of the default chunk (its particles and the system's index), with the value it compiles to
/// </summary>
/// <param name="Kind">What the reference names</param>
/// <param name="Asset">The asset found, the default chunk's particles for a particle system</param>
/// <param name="SystemIndex">A particle system's index among the default chunk's, none for the other kinds</param>
/// <param name="Value">What the reference compiles to: the asset's ID as the build writes it, a particle system's index, a cutscene's
/// QueueObjectVideo word (its number and music, <see cref="Cutscenes.CutsceneNumbers"/>)</param>
internal sealed record ScriptTarget(AgentLabReferenceKind Kind, IAsset Asset, int? SystemIndex, long Value)
{
    /// <summary>
    /// A particle system's name, none for the other kinds
    /// </summary>
    public string? SystemName { get; init; }

    /// <summary>
    /// What a script names it by: a particle system's name, else its asset's
    /// </summary>
    public string Name => SystemName ?? Asset.InvariantName;
}

/// <summary>
/// A reference looked up: what it finds, or why it finds nothing, and what may be wrong with what it found
/// </summary>
internal readonly record struct ScriptLookup(ScriptTarget? Target, string? Error, string? Warning)
{
    public static ScriptLookup Found(ScriptTarget target, string? warning = null) => new(target, null, warning);

    public static ScriptLookup NotFound(string error) => new(null, error, null);
}

/// <summary>
/// What a script's references name, the targets of each kind in the order they were first looked up: what a build brings into the chunks the
/// script runs in (the graphs it runs, the objects it makes instances of), and what its file depends on
/// </summary>
internal sealed class ScriptReferenceSet
{
    public static ScriptReferenceSet Empty { get; } = new([], []);

    private ScriptReferenceSet(IReadOnlyList<ScriptTarget> targets, IReadOnlyList<LabURI> spawnedObjects)
    {
        Targets = targets;
        Objects = UrisOf(AgentLabReferenceKind.Object);
        SpawnedObjects = spawnedObjects;
        Graphs = UrisOf(AgentLabReferenceKind.Behaviour);
        Surfaces = UrisOf(AgentLabReferenceKind.CollisionSurface);
        ParticleSystems = targets.Where(target => target.Kind == AgentLabReferenceKind.ParticleSystem).ToList();
    }

    /// <summary>
    /// Every target, each once
    /// </summary>
    public IReadOnlyList<ScriptTarget> Targets { get; }

    /// <summary>
    /// Every object named
    /// </summary>
    public IReadOnlyList<LabURI> Objects { get; }

    /// <summary>
    /// The objects named where the game makes instances of them (the definitions' spawns: SpawnResidentAgent, AttachSpring's end,
    /// CreateCrateContents, Shoot), in the order first named there: what a chunk running the script needs, which a build brings in where
    /// the game didn't arrange it (<see cref="TT_Lab.Assets.Factory.ScriptChunkResources"/>). The game only compares the IDs of the others
    /// </summary>
    public IReadOnlyList<LabURI> SpawnedObjects { get; }

    public IReadOnlyList<LabURI> Graphs { get; }

    public IReadOnlyList<LabURI> Surfaces { get; }

    public IReadOnlyList<ScriptTarget> ParticleSystems { get; }

    /// <param name="targets">What the references found</param>
    /// <param name="spawned">What of them was found where the game makes an instance of the object</param>
    public static ScriptReferenceSet Of(IEnumerable<ScriptTarget> targets, IEnumerable<ScriptTarget>? spawned = null)
    {
        var distinct = targets.DistinctBy(target => (target.Kind, target.Asset.URI, target.SystemIndex)).ToList();
        if (distinct.Count == 0)
        {
            return Empty;
        }

        var spawnedObjects = (spawned ?? []).Where(target => target.Kind == AgentLabReferenceKind.Object).Select(target => target.Asset.URI).Distinct().ToList();
        return new ScriptReferenceSet(distinct, spawnedObjects);
    }

    private IReadOnlyList<LabURI> UrisOf(AgentLabReferenceKind kind) => Targets.Where(target => target.Kind == kind).Select(target => target.Asset.URI).ToList();
}

/// <summary>
/// The references scripts write, for every kind (Q35): a state's child behaviour and the objects, collision surfaces and particle systems of
/// commands and conditions, looked up, named and described for a requester (the script's asset, an object for its command pack). A name finds
/// what the requester's scope has of it (its package and the packages it depends on, its version alone, its chunk's variants: the asset
/// manager's <see cref="AssetManager.FindByName{T}"/>), a URI what it names of the kind and version (out of the scope only a warning),
/// collision surfaces only the default chunk's of the version, particle systems the default chunk's of the version by their names
/// (<see cref="DefaultParticleSystems"/>). The build writes what the build gives assets (<see cref="IAsset.ExportTwinID"/>), a particle
/// system's index. Names are found through an index per scope, made again once assets of the kind come or go
/// </summary>
internal static class ScriptReferences
{
    private const string UriPrefix = AgentLabReferenceSite.UriPrefix;

    /// <summary>
    /// The build cache's key of a collision surface a chunk's scripts name: its ID, after the prefix its URI
    /// </summary>
    public const string SurfaceKeyPrefix = "ref:surface:";

    /// <summary>
    /// The build cache's key of a default particle system a chunk's scripts name: its index, after the prefix the default particles' URI, ':'
    /// and the name
    /// </summary>
    public const string ParticleKeyPrefix = "ref:particle:";

    /// <summary>
    /// The build cache's key of an object a chunk's scripts name that isn't in the chunk (one the game only compares, or one it makes
    /// instances of that the game keeps elsewhere): its ID, after the prefix its URI
    /// </summary>
    public const string ObjectKeyPrefix = "ref:object:";

    /// <summary>
    /// The build cache's key of a cutscene a chunk's scripts queue: QueueObjectVideo's word of it (its number and its music), after the
    /// prefix its URI
    /// </summary>
    public const string CutsceneKeyPrefix = "ref:cutscene:";

    private static readonly ConditionalWeakTable<AssetManager, ScopeIndexes> Indexes = new();

    /// <summary>
    /// What the reference finds from the requester's script
    /// </summary>
    /// <param name="requester">The script's asset, null to look among everything of no variation of the project</param>
    /// <param name="kind">What the place it's written in names</param>
    /// <param name="text">The name, or the string without its quotes</param>
    /// <param name="isName">Whether the text is a name (bare, or a string that isn't a URI), else a URI</param>
    public static ScriptLookup Lookup(IAsset? requester, AgentLabReferenceKind kind, string text, bool isName)
    {
        if (kind == AgentLabReferenceKind.ParticleSystem)
        {
            return LookupParticleSystem(requester, text, isName);
        }

        var assets = AssetManager.Get();
        return isName ? LookupName(assets, requester, kind, text) : LookupUri(assets, requester, kind, text);
    }

    /// <summary>
    /// The name or URI the decompiler writes a value by from the requester's script, null when it writes the number
    /// (<see cref="Twinsanity.AgentLab.Resolvers.Interfaces.Decompiler.IReferenceNameResolver"/>)
    /// </summary>
    public static string? NameOf(IAsset? requester, AgentLabReferenceKind kind, long value) => Name(requester, kind, value).Name;

    /// <summary>
    /// What a reference written as a number finds, none when nothing has the value
    /// </summary>
    public static ScriptTarget? TargetOf(IAsset? requester, AgentLabReferenceKind kind, long value)
    {
        if (kind == AgentLabReferenceKind.ParticleSystem)
        {
            var systems = DefaultParticleSystems.Of(VersionOf(requester));
            return systems == null || value < 0 || value >= systems.Count
                ? null
                : new ScriptTarget(kind, systems.Asset, (int)value, value) { SystemName = systems.Names[(int)value] };
        }

        if (kind == AgentLabReferenceKind.Cutscene)
        {
            return CutsceneOf(requester, value) is { } cutscene ? TargetOf(kind, cutscene) : null;
        }

        if (value is < 0 or > UInt32.MaxValue)
        {
            return null;
        }

        var assets = AssetManager.Get();
        return FindById(assets, requester, kind, (UInt32)value) is { } found ? TargetOf(kind, found) : null;
    }

    /// <summary>
    /// What may be wrong with a reference written as a number, null for nothing: nothing has the value, an index past the default chunk's
    /// particle systems
    /// </summary>
    public static string? CheckNumber(IAsset? requester, AgentLabReferenceKind kind, long value)
    {
        if (kind == AgentLabReferenceKind.ParticleSystem)
        {
            var version = VersionOf(requester);
            var systems = DefaultParticleSystems.Of(version);
            if (systems == null || value < systems.Count)
            {
                return null;
            }

            return FormattableString.Invariant($"The default chunk of the {AssetVersions.Describe(version)} version has {systems.Count} particle systems, {value} is past them: the game plays whichever level's system loaded there");
        }

        if (TargetOf(requester, kind, value) != null || (kind == AgentLabReferenceKind.Behaviour && IsLinearBehaviour(AssetManager.Get(), requester, value)))
        {
            return null;
        }

        if (kind == AgentLabReferenceKind.Cutscene)
        {
            return FormattableString.Invariant($"No cutscene of the {AssetVersions.Describe(VersionOf(requester))} version has the number {CutsceneNumberOf(value)}");
        }

        return FormattableString.Invariant($"No {Noun(kind)} has the ID {value} in {ScopeName(AssetManager.Get(), requester, kind)}");
    }

    /// <summary>
    /// How the requester's script refers to what was found, ready to be written into it: its name when that finds it from there (bare when
    /// it's an identifier, else quoted), else its URI quoted (a particle system's index); its URI when asked (a particle system has none)
    /// </summary>
    public static string Write(IAsset requester, ScriptTarget target, bool asUri = false)
    {
        if (target.Kind == AgentLabReferenceKind.ParticleSystem)
        {
            var systems = DefaultParticleSystems.Of(VersionOf(requester));
            var index = target.SystemIndex ?? (int)target.Value;
            return systems?.UniqueNameOf(index) is { } name && AgentLabFormat.CanBeReference(name) ? AgentLabFormat.Reference(name) : index.ToString(CultureInfo.InvariantCulture);
        }

        return AgentLabFormat.Reference(asUri ? target.Asset.URI.ToString() : ReferenceTo(requester, target.Kind, target.Asset));
    }

    /// <summary>
    /// How the requester's script refers to an asset of the kind (a behaviour, an object, a collision surface), before it's quoted: its name
    /// when that finds it from there and a script can write it, else its URI
    /// </summary>
    public static string ReferenceTo(IAsset requester, AgentLabReferenceKind kind, IAsset asset) => NameOrUri(AssetManager.Get(), requester, kind, asset, asset);

    /// <summary>
    /// A suggestion for everything the requester's scripts can refer to of the kind: what a name finds by its name, what several have the
    /// name of by their URIs, a particle system whose name repeats by its index
    /// </summary>
    public static IReadOnlyList<AgentLabCompletionItem> GetCompletionItems(IAsset requester, AgentLabReferenceKind kind)
    {
        var completionKind = AgentLabCompletion.CompletionKindOf(kind);
        if (kind == AgentLabReferenceKind.ParticleSystem)
        {
            var systems = DefaultParticleSystems.Of(VersionOf(requester));
            if (systems == null)
            {
                return [];
            }

            return Enumerable.Range(0, systems.Count)
                .Select(index => (Index: index, Name: systems.Names[index]))
                .OrderBy(system => system.Name, StringComparer.OrdinalIgnoreCase).ThenBy(system => system.Index)
                .Select(system => systems.UniqueNameOf(system.Index) is { } name && AgentLabFormat.CanBeReference(name)
                    ? new AgentLabCompletionItem(name, completionKind, $"particle system {name} of the default chunk, index {system.Index}", AgentLabFormat.Reference(name))
                    : new AgentLabCompletionItem(system.Name, completionKind, $"particle system {system.Name} of the default chunk, index {system.Index}: the name repeats, it's written as the index",
                        system.Index.ToString(CultureInfo.InvariantCulture)))
                .ToList();
        }

        var assets = AssetManager.Get();
        var index = IndexOf(assets, requester, kind);
        var items = new List<AgentLabCompletionItem>();
        foreach (var (name, _) in index.ByName.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            var matches = Candidates(index, requester, name, out var all);
            if (matches.Count == 1 && AgentLabFormat.CanBeReference(name))
            {
                items.Add(new AgentLabCompletionItem(name, completionKind, DescriptionOf(assets, kind, matches[0]), AgentLabFormat.Reference(name)));
                continue;
            }

            items.AddRange(all.Select(asset => new AgentLabCompletionItem(name, completionKind, $"{DescriptionOf(assets, kind, asset)}, {asset.URI}: the name finds more than one",
                AgentLabFormat.Reference(asset.URI.ToString()))));
        }

        return items;
    }

    /// <summary>
    /// What the reference at a place of the requester's script is, for its hover: what it finds (its URI, ID or index and version) or why
    /// nothing, what none and any are there, who has a number or that nothing does
    /// </summary>
    public static string Describe(IAsset? requester, AgentLabReference reference)
    {
        switch (reference.Form)
        {
            case AgentLabReferenceForm.None or AgentLabReferenceForm.Any:
                var special = reference.Form == AgentLabReferenceForm.None ? "none" : "any";
                var meaning = reference.Form == AgentLabReferenceForm.None ? "nothing" : "every one";
                return reference.Value is { } specialValue
                    ? FormattableString.Invariant($"{special}, the value {specialValue}: {reference.Place} reads it as {meaning}")
                    : $"{char.ToUpperInvariant(reference.Place[0])}{reference.Place[1..]} takes no {special}";
            case AgentLabReferenceForm.Number:
                if (reference.Value is not { } number)
                {
                    return string.Empty;
                }

                if (TargetOf(requester, reference.Kind, number) is { } numbered)
                {
                    return $"{DescribeTarget(requester, numbered)}\nCtrl+click or F12 opens it";
                }

                return reference.Kind == AgentLabReferenceKind.Behaviour && IsLinearBehaviour(AssetManager.Get(), requester, number)
                    ? FormattableString.Invariant($"Linear behaviour {number} of a command sequence")
                    : CheckNumber(requester, reference.Kind, number) ?? FormattableString.Invariant($"Nothing has the value {number}");
        }

        var lookup = Lookup(requester, reference.Kind, reference.Reference, reference.IsName);
        if (lookup.Target is not { } target)
        {
            return lookup.Error!;
        }

        var description = $"{DescribeTarget(requester, target)}\nCtrl+click or F12 opens it";
        return lookup.Warning == null ? description : $"{description}\n{lookup.Warning}";
    }

    /// <summary>
    /// What the reference at a place of the requester's script finds, for opening it: none for none and any, and for what finds nothing
    /// </summary>
    public static ScriptTarget? Find(IAsset? requester, AgentLabReference reference)
    {
        return reference.Form switch
        {
            AgentLabReferenceForm.None or AgentLabReferenceForm.Any => null,
            AgentLabReferenceForm.Number => reference.Value is { } number ? TargetOf(requester, reference.Kind, number) : null,
            _ => Lookup(requester, reference.Kind, reference.Reference, reference.IsName).Target
        };
    }

    /// <summary>
    /// What the scripts of a holder refer to: a behaviour graph's script, a command sequence's, a game object's command pack. Their references
    /// are found the way the compiler binds them (<see cref="AgentLabReferences.Find(string, string, bool)"/>), names and strings looked up
    /// and numbers taken for what has them; what finds nothing is left out
    /// </summary>
    public static IReadOnlyList<ScriptTarget> TargetsIn(IAsset holder)
    {
        var (script, commandsOnly) = holder switch
        {
            BehaviourGraph => (holder.GetData<BehaviourGraphData>().Graph, false),
            BehaviourCommandsSequence => (holder.GetData<BehaviourCommandsSequenceData>().Code, false),
            GameObject => (holder.GetData<GameObjectData>().BehaviourPack, true),
            _ => (null, false)
        };
        if (string.IsNullOrEmpty(script))
        {
            return [];
        }

        var targets = new List<ScriptTarget>();
        foreach (var site in AgentLabReferences.Find(script, TT_Lab.Project.Project.GetActionDefinitionsFile(holder), commandsOnly))
        {
            var target = site.Form switch
            {
                AgentLabReferenceForm.Name or AgentLabReferenceForm.String => Lookup(holder, site.Kind, site.Text, site.IsName).Target,
                AgentLabReferenceForm.Number => AgentLabReferenceDef.TryParseValue(site.Text, out var number) ? TargetOf(holder, site.Kind, number) : null,
                _ => null
            };
            if (target != null)
            {
                targets.Add(target);
            }
        }

        return ScriptReferenceSet.Of(targets).Targets;
    }

    /// <summary>
    /// The name of the package as an asset has it, its URI's when the project hasn't got it
    /// </summary>
    public static string PackageName(AssetManager assets, LabURI? package)
    {
        if (package == null)
        {
            return "no package";
        }

        return assets.DoesAssetExist(package) ? assets.GetAsset(package).Name : package.GetPackageName();
    }

    /// <summary>
    /// The build cache's value key of what a script found and its value, none for a graph (an ordinary dependency, which a chunk's file
    /// depends on as an asset): a collision surface's ID, a default particle system's index and an object's ID, which only change the file
    /// when they change. An object in the chunk is an ordinary dependency too, whose key the chunk leaves out
    /// (<see cref="TT_Lab.Assets.Factory.ChunkResolution.ReferenceValues"/>)
    /// </summary>
    internal static KeyValuePair<string, string>? CacheValueOf(ScriptTarget target)
    {
        return target.Kind switch
        {
            AgentLabReferenceKind.Object => new(ObjectKeyPrefix + target.Asset.URI, target.Value.ToString(CultureInfo.InvariantCulture)),
            AgentLabReferenceKind.CollisionSurface => new(SurfaceKeyPrefix + target.Asset.URI, target.Value.ToString(CultureInfo.InvariantCulture)),
            AgentLabReferenceKind.ParticleSystem when target.SystemName != null => new($"{ParticleKeyPrefix}{target.Asset.URI}:{target.SystemName}",
                target.Value.ToString(CultureInfo.InvariantCulture)),
            AgentLabReferenceKind.Cutscene => new(CutsceneKeyPrefix + target.Asset.URI, target.Value.ToString(CultureInfo.InvariantCulture)),
            _ => null
        };
    }

    /// <summary>
    /// Makes the cache take the value keys of what scripts named (<see cref="CacheValueOf"/>) for what they are now, and the legacy mode
    /// that decided what the chunk's objects make (<see cref="Factory.ScriptChunkResources.LegacyModeKey"/>)
    /// </summary>
    internal static void TrackValues(BuildCache cache)
    {
        cache.TrackValues(SurfaceKeyPrefix, CurrentIdOf<CollisionSurface>);
        cache.TrackValues(ParticleKeyPrefix, CurrentParticleValue);
        cache.TrackValues(ObjectKeyPrefix, CurrentIdOf<GameObject>);
        cache.TrackValues(CutsceneKeyPrefix, CurrentWordOf);
        cache.TrackValues(Factory.ScriptChunkResources.LegacyModeKey, _ => Factory.ScriptChunkResources.CurrentLegacyModeValue());
    }

    /// <summary>
    /// What a value key of a collision surface's or an object's URI is now: its ID as builds write it, none once it's gone (or the URI is
    /// another kind's)
    /// </summary>
    internal static string? CurrentIdOf<T>(string uri) where T : IAsset
    {
        var assets = AssetManager.Get();
        using (assets.Unrecorded())
        {
            var labUri = new LabURI(uri);
            return assets.DoesAssetExist(labUri) && assets.GetAsset(labUri) is T asset ? asset.ExportTwinID.ToString(CultureInfo.InvariantCulture) : null;
        }
    }

    /// <summary>
    /// What a value key of a cutscene's URI is now: QueueObjectVideo's word of it (its number and its music), none once it's gone or has no
    /// number
    /// </summary>
    internal static string? CurrentWordOf(string uri)
    {
        var assets = AssetManager.Get();
        Cutscenes.Cutscene? cutscene;
        using (assets.Unrecorded())
        {
            var labUri = new LabURI(uri);
            cutscene = assets.DoesAssetExist(labUri) ? assets.GetAsset(labUri) as Cutscenes.Cutscene : null;
        }

        return cutscene != null && WordOf(cutscene) is { } word ? word.ToString(CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// What a value key of a default particle system is now (its default particles' URI, ':' and its name): its index while the name is
    /// that system's alone, none otherwise
    /// </summary>
    internal static string? CurrentParticleValue(string key)
    {
        var schemeEnd = key.IndexOf("://", StringComparison.Ordinal);
        var separator = schemeEnd < 0 ? -1 : key.IndexOf(':', schemeEnd + 3);
        if (separator < 0)
        {
            return null;
        }

        var assets = AssetManager.Get();
        DefaultParticles? particles;
        using (assets.Unrecorded())
        {
            var uri = new LabURI(key[..separator]);
            particles = assets.DoesAssetExist(uri) ? assets.GetAsset(uri) as DefaultParticles : null;
        }

        if (particles == null)
        {
            return null;
        }

        var indexes = DefaultParticleSystems.Of(particles).IndexesOf(key[(separator + 1)..]);
        return indexes.Count == 1 ? indexes[0].ToString(CultureInfo.InvariantCulture) : null;
    }

    // What the decompiler is given for a value: the name or URI written for it (null for the number), and whether anything has it (else
    // it's what the unpack warns about); a behaviour of a command sequence and a particle system whose name repeats have no name, but
    // something has them
    internal readonly record struct NameAnswer(string? Name, bool HasValue);

    // A graph being unpacked names its chunk's own graph of an ID (ownGraphs) before what it finds of the ID: the game reuses graph IDs for
    // other scripts in other chunks, and a graph of no variation only finds the first chunk's
    internal static NameAnswer Name(IAsset? requester, AgentLabReferenceKind kind, long value, Func<UInt32, LabURI?>? ownGraphs = null)
    {
        if (kind == AgentLabReferenceKind.ParticleSystem)
        {
            var systems = DefaultParticleSystems.Of(VersionOf(requester));
            if (systems == null || value < 0 || value >= systems.Count)
            {
                return new NameAnswer(null, false);
            }

            return new NameAnswer(systems.UniqueNameOf(value) is { } name && AgentLabFormat.CanBeReference(name) ? name : null, true);
        }

        if (kind == AgentLabReferenceKind.Cutscene)
        {
            return CutsceneOf(requester, value) is { } cutscene ? new NameAnswer(NameOrUri(AssetManager.Get(), requester, kind, cutscene, cutscene), true) : new NameAnswer(null, false);
        }

        if (value is < 0 or > UInt32.MaxValue)
        {
            return new NameAnswer(null, false);
        }

        var assets = AssetManager.Get();
        var own = kind == AgentLabReferenceKind.Behaviour ? OwnGraph(assets, ownGraphs, (UInt32)value) : null;
        if ((own ?? FindById(assets, requester, kind, (UInt32)value)) is not { } found)
        {
            return new NameAnswer(null, kind == AgentLabReferenceKind.Behaviour && IsLinearBehaviour(assets, requester, value));
        }

        // A chunk's variant of an object is merged into the object of no variation once the disc's assets are written, its name and URI go
        // then: what a script finds of it is named by that object's, which has its ID. A chunk's behaviour of other code is never merged (only
        // values are): it's the chunk's own, named by its own name or URI
        var named = found;
        if (kind == AgentLabReferenceKind.Object && !assets.HasNoVariation(found))
        {
            named = IndexOf(assets, requester, kind).ById[(UInt32)value].FirstOrDefault(assets.HasNoVariation) ?? found;
        }

        return new NameAnswer(NameOrUri(assets, requester, kind, named, found), true);
    }

    private static ScriptLookup LookupName(AssetManager assets, IAsset? requester, AgentLabReferenceKind kind, string name)
    {
        var index = IndexOf(assets, requester, kind);
        var matches = Candidates(index, requester, name, out var all);
        if (matches.Count == 1)
        {
            return WhyNotQueued(kind, matches[0]) is { } unnumbered ? ScriptLookup.NotFound(unnumbered) : ScriptLookup.Found(Found(assets, kind, matches[0]));
        }

        if (all.Count == 0)
        {
            return ScriptLookup.NotFound($"{name} isn't {Article(kind)} of {ScopeName(assets, requester, kind)}");
        }

        var named = matches.Count > 1 ? matches : all;
        return ScriptLookup.NotFound($"{name} names {named.Count} {Noun(kind)}s ({string.Join(", ", named.Select(asset => asset.URI))}): write one's URI");
    }

    private static ScriptLookup LookupUri(AssetManager assets, IAsset? requester, AgentLabReferenceKind kind, string text)
    {
        if (!text.StartsWith(UriPrefix, StringComparison.Ordinal))
        {
            return ScriptLookup.NotFound($"{text} isn't a URI");
        }

        var uri = new LabURI(text);
        IAsset asset;
        using (assets.Unrecorded())
        {
            if (!assets.DoesAssetExist(uri))
            {
                return ScriptLookup.NotFound($"{text} isn't an asset of the project");
            }

            asset = assets.GetAsset(uri);
        }

        if (!TypeOf(kind).IsInstanceOfType(asset))
        {
            return ScriptLookup.NotFound($"{text} isn't {Article(kind)}");
        }

        if (kind == AgentLabReferenceKind.CollisionSurface && !DefaultChunksOf(assets).Any(chunk => chunk.Owns(asset)))
        {
            return ScriptLookup.NotFound($"{text} isn't a collision surface of the default chunk, the only ones the game finds by their IDs");
        }

        if (requester != null && ProjectContext.Current is TT_Lab.Project.Project project)
        {
            var user = project.VersionOf(requester);
            var own = project.VersionOf(asset);
            if (user != own)
            {
                return ScriptLookup.NotFound($"{text} is {Article(kind)} of the {AssetVersions.Describe(own)} version, this script is the {AssetVersions.Describe(user)} version's");
            }
        }

        if (WhyNotQueued(kind, asset) is { } unnumbered)
        {
            return ScriptLookup.NotFound(unnumbered);
        }

        var warning = requester != null && !assets.IsInScopeOf(requester, asset)
            ? $"{text} is {Article(kind)} of {PackageName(assets, asset.HomePackage())}, which {PackageName(assets, requester.Package)} doesn't depend on"
            : null;
        return ScriptLookup.Found(Found(assets, kind, asset), warning);
    }

    private static ScriptLookup LookupParticleSystem(IAsset? requester, string text, bool isName)
    {
        var version = VersionOf(requester);
        if (!isName)
        {
            return ScriptLookup.NotFound($"{text} is a URI: a particle system of the default chunk is named by its name or written as its index");
        }

        if (DefaultParticleSystems.Of(version) is not { } systems)
        {
            return ScriptLookup.NotFound($"The project has no default chunk's particles of the {AssetVersions.Describe(version)} version, {text} names nothing");
        }

        var indexes = systems.IndexesOf(text);
        if (indexes.Count == 0)
        {
            return ScriptLookup.NotFound($"{text} isn't a particle system of the {AssetVersions.Describe(version)} version's default chunk");
        }

        if (indexes.Count > 1)
        {
            return ScriptLookup.NotFound($"{text} names {indexes.Count} particle systems of the default chunk (indexes {string.Join(", ", indexes)}): write one's index");
        }

        return ScriptLookup.Found(new ScriptTarget(AgentLabReferenceKind.ParticleSystem, systems.Asset, indexes[0], indexes[0]) { SystemName = text });
    }

    // What a name or URI found. A build depends on the graphs its scripts name like on any asset it reads, on an object or a collision
    // surface by its ID alone (a value key): the objects a chunk gets of what its scripts make instances of are read by their resolution
    // (ScriptChunkResources)
    private static ScriptTarget Found(AssetManager assets, AgentLabReferenceKind kind, IAsset asset)
    {
        if (kind == AgentLabReferenceKind.Behaviour)
        {
            assets.GetAsset(asset.URI);
        }

        return TargetOf(kind, asset);
    }

    // A cutscene past the numbers a version has can't be queued, nor one no build writes: the game would ask for a file it hasn't got
    private static string? WhyNotQueued(AgentLabReferenceKind kind, IAsset asset)
    {
        if (kind != AgentLabReferenceKind.Cutscene || asset is not Cutscenes.Cutscene cutscene)
        {
            return null;
        }

        if (Cutscenes.CutsceneNumbers.NumberOf(cutscene) == null)
        {
            return FormattableString.Invariant($"{asset.InvariantName} has no number: a version numbers {Twinsanity.TwinsanityInterchange.Common.Cutscenes.TwinCutsceneWord.MostCutscenes} cutscenes");
        }

        return ProjectContext.Current is TT_Lab.Project.Project project ? Cutscenes.CutsceneFiles.WhyNotBuilt(project, cutscene) : null;
    }

    private static ScriptTarget TargetOf(AgentLabReferenceKind kind, IAsset asset) =>
        new(kind, asset, null, kind == AgentLabReferenceKind.Cutscene ? WordOf((Cutscenes.Cutscene)asset) ?? 0 : asset.ExportTwinID);

    // QueueObjectVideo's word of the cutscene: its number among its version's and its music, none past the numbers a version has
    private static long? WordOf(Cutscenes.Cutscene cutscene)
    {
        if (Cutscenes.CutsceneNumbers.NumberOf(cutscene) is not { } number)
        {
            return null;
        }

        // Read in a scope of its own: loaded data of no editor counts as changed for every build from then on (BuildCache.LoadedData), and the
        // cutscene would be baked again by every build
        using (AssetManager.Get().Unrecorded())
        using (new AssetDataScope())
        {
            return ((IAsset)cutscene).GetData<AssetData.Cutscenes.CutsceneData>().WordOf(number);
        }
    }

    // The number a word queues, TT Lab's or the retail game's
    private static long CutsceneNumberOf(long value) => Twinsanity.TwinsanityInterchange.Common.Cutscenes.TwinCutsceneWord.NumberOf(unchecked((Int32)value));

    // The requester's version's cutscene of the number the word queues (TT Lab's word or the retail game's), none for a word of no 32 bits
    private static Cutscenes.Cutscene? CutsceneOf(IAsset? requester, long value)
    {
        if (value is < Int32.MinValue or > UInt32.MaxValue)
        {
            return null;
        }

        return Cutscenes.CutsceneNumbers.WithNumber(VersionOf(requester), (Int32)CutsceneNumberOf(value));
    }

    // The name of what's named when that finds it, or what was found by the value (a variant of the same ID), from the requester's script,
    // else its URI
    private static string NameOrUri(AssetManager assets, IAsset? requester, AgentLabReferenceKind kind, IAsset named, IAsset found)
    {
        var name = named.InvariantName;
        if (AgentLabFormat.CanBeReference(name))
        {
            var matches = Candidates(IndexOf(assets, requester, kind), requester, name, out _);
            if (matches.Count == 1 && (ReferenceEquals(matches[0], named) || ReferenceEquals(matches[0], found)))
            {
                return name;
            }
        }

        return named.URI;
    }

    // What has the ID for the requester the way the asset manager finds IDs (its own scope first, the packages depending on it last), a
    // collision surface among the default chunk's of its scope
    private static IAsset? FindById(AssetManager assets, IAsset? requester, AgentLabReferenceKind kind, UInt32 id)
    {
        if (requester == null || kind == AgentLabReferenceKind.CollisionSurface)
        {
            return IndexOf(assets, requester, kind).ById[id].FirstOrDefault();
        }

        using (assets.Unrecorded())
        {
            var uri = kind == AgentLabReferenceKind.Object ? assets.GetUriByTwinId<GameObject>(requester, id) : assets.GetUriByTwinId<BehaviourGraph>(requester, id);
            return uri == LabURI.Empty ? null : assets.GetAsset(uri);
        }
    }

    // The script's chunk's own graph of the ID, none without one
    private static IAsset? OwnGraph(AssetManager assets, Func<UInt32, LabURI?>? ownGraphs, UInt32 id)
    {
        if (ownGraphs?.Invoke(id) is not { } uri)
        {
            return null;
        }

        using (assets.Unrecorded())
        {
            return assets.DoesAssetExist(uri) ? assets.GetAsset(uri) : null;
        }
    }

    // A state's child of a command sequence's pack: a linear behaviour, which has no name of its own
    private static bool IsLinearBehaviour(AssetManager assets, IAsset? requester, long value)
    {
        if (value is < 0 or > UInt32.MaxValue)
        {
            return false;
        }

        using (assets.Unrecorded())
        {
            var sequences = requester == null ? assets.GetAllAssetsOf<BehaviourCommandsSequence>() : assets.GetRelatedAssetsOf<BehaviourCommandsSequence>(requester.HomePackage());
            return sequences.Any(sequence => sequence.BehaviourGraphLinks.ContainsKey((UInt32)value));
        }
    }

    // What a name finds of the index: the one of the name, else the requester's own package's of it. The others of the name in all
    private static IReadOnlyList<IAsset> Candidates(ScopeIndex index, IAsset? requester, string name, out IReadOnlyList<IAsset> all)
    {
        if (!index.ByName.TryGetValue(name, out var matches))
        {
            all = [];
            return [];
        }

        all = matches;
        if (matches.Count <= 1 || requester == null)
        {
            return matches;
        }

        var home = requester.HomePackage();
        return matches.Where(asset => asset.HomePackage() == home).ToList();
    }

    private static string DescribeTarget(IAsset? requester, ScriptTarget target)
    {
        var assets = AssetManager.Get();
        var version = ProjectContext.Current is TT_Lab.Project.Project project ? AssetVersions.Describe(project.VersionOf(target.Asset)) : null;
        var of = version == null ? string.Empty : $", the {version} version's";
        return target.Kind == AgentLabReferenceKind.ParticleSystem
            ? $"Particle system {target.SystemName} of the default chunk, index {target.SystemIndex}{of}"
            : $"{DescriptionOf(assets, target.Kind, target.Asset)}{of}\n{target.Asset.URI}";
    }

    private static string DescriptionOf(AssetManager assets, AgentLabReferenceKind kind, IAsset asset)
    {
        if (kind == AgentLabReferenceKind.Cutscene)
        {
            var number = asset is Cutscenes.Cutscene cutscene ? Cutscenes.CutsceneNumbers.NumberOf(cutscene) : null;
            return $"{Noun(kind)} {asset.InvariantName} of {PackageName(assets, asset.HomePackage())}, {(number is { } given ? FormattableString.Invariant($"number {given}") : "no number")}";
        }

        var id = kind == AgentLabReferenceKind.CollisionSurface ? asset.ID.ToString(CultureInfo.InvariantCulture) : $"0x{asset.ID:X}";
        return $"{Noun(kind)} {asset.InvariantName} of {PackageName(assets, asset.HomePackage())}, ID {id}";
    }

    private static string ScopeName(AssetManager assets, IAsset? requester, AgentLabReferenceKind kind)
    {
        var version = VersionOf(requester);
        if (kind == AgentLabReferenceKind.CollisionSurface)
        {
            return $"the {AssetVersions.Describe(version)} version's default chunk";
        }

        return requester == null ? "the project" : $"{PackageName(assets, requester.Package)} or the packages it depends on";
    }

    private static GamePlatform VersionOf(IAsset? requester)
    {
        return requester != null && ProjectContext.Current is TT_Lab.Project.Project project ? project.VersionOf(requester) : GamePlatform.PS2;
    }

    private static Type TypeOf(AgentLabReferenceKind kind)
    {
        return kind switch
        {
            AgentLabReferenceKind.Object => typeof(GameObject),
            AgentLabReferenceKind.CollisionSurface => typeof(CollisionSurface),
            AgentLabReferenceKind.Cutscene => typeof(Cutscenes.Cutscene),
            _ => typeof(BehaviourGraph)
        };
    }

    internal static string Noun(AgentLabReferenceKind kind)
    {
        return kind switch
        {
            AgentLabReferenceKind.Object => "object",
            AgentLabReferenceKind.CollisionSurface => "collision surface",
            AgentLabReferenceKind.ParticleSystem => "particle system",
            AgentLabReferenceKind.Cutscene => "cutscene",
            _ => "behaviour"
        };
    }

    private static string Article(AgentLabReferenceKind kind) => kind == AgentLabReferenceKind.Object ? "an object" : $"a {Noun(kind)}";

    // The version's default chunks (one a version), whose collision surfaces the game finds by their IDs
    private static List<LevelChunk> DefaultChunksOf(AssetManager assets)
    {
        using (assets.Unrecorded())
        {
            return assets.GetAllAssetsOf<LevelChunk>().Where(chunk => chunk.IsGlobalDefaultChunk).ToList();
        }
    }

    private static ScopeIndex IndexOf(AssetManager assets, IAsset? requester, AgentLabReferenceKind kind)
    {
        return Indexes.GetValue(assets, manager => new ScopeIndexes(manager)).Of(requester, kind);
    }

    // What a scope has of a kind: the assets of each name it finds (the best of the name for it, the asset manager's ranking) and by their IDs
    private sealed class ScopeIndex
    {
        public required Dictionary<string, List<IAsset>> ByName { get; init; }
        public required ILookup<UInt32, IAsset> ById { get; init; }
    }

    // The indexes of an asset manager by kind and scope, a kind's let go of together once assets of it, or packages, come or go (a chunk for
    // the surfaces, which are the default chunk's)
    private sealed class ScopeIndexes
    {
        private static readonly object NoRequester = new();

        private readonly AssetManager _assets;
        private readonly ConcurrentDictionary<object, Lazy<ScopeIndex>>[] _byKind;

        public ScopeIndexes(AssetManager assets)
        {
            _assets = assets;
            _byKind = Enumerable.Range(0, 4).Select(_ => new ConcurrentDictionary<object, Lazy<ScopeIndex>>()).ToArray();
            assets.Added += (_, asset) => Changed(asset);
            assets.Removed += (_, asset) => Changed(asset);
        }

        public ScopeIndex Of(IAsset? requester, AgentLabReferenceKind kind)
        {
            var slot = SlotOf(kind);
            var scopes = Volatile.Read(ref _byKind[slot]);
            var key = requester == null ? NoRequester : _assets.ScopeContentKeyOf(requester);
            return scopes.GetOrAdd(key, _ => new Lazy<ScopeIndex>(() => Build(requester, kind))).Value;
        }

        private static int SlotOf(AgentLabReferenceKind kind)
        {
            return kind switch
            {
                AgentLabReferenceKind.Object => 1,
                AgentLabReferenceKind.CollisionSurface => 2,
                AgentLabReferenceKind.Cutscene => 3,
                _ => 0
            };
        }

        private void Changed(IAsset asset)
        {
            switch (asset)
            {
                case Package:
                    for (var slot = 0; slot < _byKind.Length; slot++)
                    {
                        Drop(slot);
                    }

                    break;
                case BehaviourGraph:
                    Drop(SlotOf(AgentLabReferenceKind.Behaviour));
                    break;
                case GameObject:
                    Drop(SlotOf(AgentLabReferenceKind.Object));
                    break;
                case CollisionSurface or LevelChunk:
                    Drop(SlotOf(AgentLabReferenceKind.CollisionSurface));
                    break;
                case Cutscenes.Cutscene:
                    Drop(SlotOf(AgentLabReferenceKind.Cutscene));
                    break;
            }
        }

        // Lookups that started before keep the index they took
        private void Drop(int slot) => Interlocked.Exchange(ref _byKind[slot], new ConcurrentDictionary<object, Lazy<ScopeIndex>>());

        private ScopeIndex Build(IAsset? requester, AgentLabReferenceKind kind)
        {
            using (_assets.Unrecorded())
            {
                IEnumerable<IAsset> assets = kind switch
                {
                    AgentLabReferenceKind.Object => InScope<GameObject>(requester),
                    AgentLabReferenceKind.CollisionSurface => InScope<CollisionSurface>(requester),
                    AgentLabReferenceKind.Cutscene => InScope<Cutscenes.Cutscene>(requester),
                    _ => InScope<BehaviourGraph>(requester)
                };
                if (kind == AgentLabReferenceKind.CollisionSurface)
                {
                    var defaults = DefaultChunksOf(_assets);
                    assets = assets.Where(surface => defaults.Any(chunk => chunk.Owns(surface)));
                }

                var ordered = assets.OrderBy(asset => asset.URI.ToString(), StringComparer.Ordinal).ToList();
                return new ScopeIndex
                {
                    ByName = ordered.GroupBy(asset => asset.InvariantName, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal),
                    ById = ordered.ToLookup(asset => asset.ID)
                };
            }
        }

        // What the requester's scope has (the asset manager's ranking), or everything of no variation without one
        private IEnumerable<IAsset> InScope<T>(IAsset? requester) where T : class, IAsset
        {
            return requester == null
                ? _assets.GetAllAssetsOf<T>().Where(asset => _assets.HasNoVariation(asset))
                : _assets.GetAssetsInScopeOf<T>(requester);
        }
    }
}
