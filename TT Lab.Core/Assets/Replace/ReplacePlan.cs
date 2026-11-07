using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Links;

namespace TT_Lab.Assets.Replace;

/// <summary>
/// Why a link isn't replaced
/// </summary>
internal enum ReplaceSkip
{
    None,

    /// <summary>
    /// What the link's field takes doesn't take the replacement (<see cref="ReplaceUsage.Check"/>)
    /// </summary>
    Rule,

    /// <summary>
    /// An editor has unsaved changes of what holds the link: they're saved or let go of first
    /// </summary>
    UnsavedChanges,

    /// <summary>
    /// What holds the link changed since it was looked at
    /// </summary>
    Changed,

    /// <summary>
    /// TT Lab doesn't replace links kept there
    /// </summary>
    Unsupported,
}

/// <summary>
/// A link to what's replaced, where its holder keeps it, and whether it's replaced: what's written in its place (a URI, a pack's alias of
/// the replacement, a name finding it from a script) or why not
/// </summary>
internal sealed record ReplaceUsage(LinkUsage Usage, string Key)
{
    public string Holder => Usage.Holder;

    /// <summary>
    /// The URI or the name written in place of the link's text, quoted the way its file has them; none when it isn't replaced
    /// </summary>
    public string? Written { get; init; }

    public ReplaceSkip Skip { get; init; }

    /// <summary>
    /// For a link whose field doesn't take the replacement, the rule it failed
    /// </summary>
    public LinkChecks Check { get; init; }

    public string? Reason { get; init; }

    public bool IsAllowed => Skip == ReplaceSkip.None;
}

/// <summary>
/// What replacing an asset with another everywhere does: every link to it the link index finds (<see cref="LinkIndex.UsagesOf"/>), each
/// replaced or skipped with the reason (what its field takes, unsaved changes of its holder, what TT Lab can't write). See
/// <see cref="ReplaceExecutor"/>
/// </summary>
internal sealed class ReplacePlan
{
    private ReplacePlan(LabURI target, LabURI replacement, IReadOnlyList<ReplaceUsage> usages)
    {
        Target = target;
        Replacement = replacement;
        Usages = usages;
    }

    public LabURI Target { get; }

    public LabURI Replacement { get; }

    public IReadOnlyList<ReplaceUsage> Usages { get; }

    public IEnumerable<ReplaceUsage> Allowed => Usages.Where(usage => usage.IsAllowed);

    /// <summary>
    /// Why the candidate can't replace the asset everywhere, none when it can: an asset of the same type, the same version's for what only
    /// its version uses (and a chunk), an instance of the same chunk for a chunk's instance, a command sequence with every behaviour pack the
    /// asset has
    /// </summary>
    public static string? WhyNotReplacement(LabURI target, LabURI candidate)
    {
        if (WhyNotOfTheSameKind(target, candidate) is { } why)
        {
            return why;
        }

        var assets = AssetManager.Get();
        if (assets.GetAsset(target) is BehaviourCommandsSequence sequence && assets.GetAsset(candidate) is BehaviourCommandsSequence other
                                                                       && sequence.BehaviourGraphLinks.Keys.Where(key => !other.BehaviourGraphLinks.ContainsKey(key)).ToList() is [var missing, ..])
        {
            return $"{other.Alias} has no behaviour pack {missing:X}, which {sequence.Alias} has";
        }

        return null;
    }

    // An asset of the same type, of the same version for what only its version uses, of the same chunk for a chunk's instance (its chunk's
    // resources and instances are what links to it): a link through a pack the candidate hasn't got is left as it is (ReplaceSkip.Rule)
    private static string? WhyNotOfTheSameKind(LabURI target, LabURI candidate)
    {
        var assets = AssetManager.Get();
        if (target == candidate)
        {
            return "It's what's replaced";
        }

        if (!assets.DoesAssetExist(target) || !assets.DoesAssetExist(candidate))
        {
            return "The project hasn't got it";
        }

        var replaced = assets.GetAsset(target);
        var replacement = assets.GetAsset(candidate);
        if (replacement.GetType() != replaced.GetType() || replacement.URI != candidate)
        {
            return $"{replacement.Alias} isn't a {replaced.GetType().Name} like {replaced.Alias}";
        }

        if (replaced is Instance.SerializableInstance { Chunk: { } chunk } && (replacement is not Instance.SerializableInstance { Chunk: { } other } || other != chunk
                || replacement.HomePackage() != replaced.HomePackage()))
        {
            return $"{replacement.Alias} isn't an instance of {replaced.Alias}'s chunk";
        }

        if ((AssetVersions.IsVersionBound(replaced) || replaced is LevelChunk) && ProjectContext.Current is TT_Lab.Project.Project project
                                                                            && project.VersionOf(replaced) != project.VersionOf(replacement))
        {
            return $"{replacement.Alias} is the {AssetVersions.Describe(project.VersionOf(replacement))} version's, {replaced.Alias} the {AssetVersions.Describe(project.VersionOf(replaced))} version's";
        }

        return null;
    }

    /// <summary>
    /// What can replace the asset everywhere (<see cref="WhyNotReplacement"/>)
    /// </summary>
    public static List<LabURI> Candidates(LabURI target)
    {
        var assets = AssetManager.Get();
        if (!assets.DoesAssetExist(target))
        {
            return [];
        }

        return assets.GetAllAssetUrisOf(assets.GetAsset(target).GetType()).Distinct().Where(candidate => WhyNotReplacement(target, candidate) == null
                                                                                                        && assets.GetAsset(candidate) is not SerializableAsset { IsHiddenUntilSaved: true }).ToList();
    }

    /// <summary>
    /// Every link to the target, the holders' files read again where they changed, and what replacing it with the replacement does to each
    /// </summary>
    public static async Task<ReplacePlan> MakeAsync(LabURI target, LabURI replacement, CancellationToken cancel = default)
    {
        if (WhyNotOfTheSameKind(target, replacement) is { } why)
        {
            throw new ArgumentException(why, nameof(replacement));
        }

        var index = LinkIndex.Current ?? throw new InvalidOperationException("No project is open");
        var usages = await index.UsagesOf([target], cancel);
        var unsaved = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var plan = new List<ReplaceUsage>();
        foreach (var usage in usages.OrderBy(usage => usage.Holder, StringComparer.Ordinal).ThenBy(usage => usage.Location.File, StringComparer.Ordinal)
                     .ThenBy(usage => usage.Location.Span?.Start ?? 0).ThenBy(usage => usage.Location.Path, StringComparer.Ordinal))
        {
            var location = usage.Location;
            var identity = $"{usage.Holder}|{location.Kind}|{location.File}|{location.Path}|{location.Text}";
            occurrences[identity] = occurrences.GetValueOrDefault(identity) + 1;
            var planned = Judge(new ReplaceUsage(usage, $"{identity}|{occurrences[identity]}"), target, replacement);
            if (planned.IsAllowed && !LinkHolder.IsFileKey(usage.Holder) && UnsavedEditorsOf(usage.Holder, unsaved) is { Count: > 0 } editors)
            {
                planned = planned with { Written = null, Skip = ReplaceSkip.UnsavedChanges, Reason = $"Unsaved changes in {string.Join(", ", editors)}: save them first" };
            }

            plan.Add(planned);
        }

        return new ReplacePlan(target, replacement, plan);
    }

    private static IReadOnlyList<string> UnsavedEditorsOf(string holder, Dictionary<string, IReadOnlyList<string>> known)
    {
        if (!known.TryGetValue(holder, out var editors))
        {
            editors = EditorHost.Current?.UnsavedEditorsReferencing(new HashSet<LabURI> { new(holder) }) ?? [];
            known[holder] = editors;
        }

        return editors;
    }

    // What's written in place of the link, or why it isn't replaced
    private static ReplaceUsage Judge(ReplaceUsage usage, LabURI target, LabURI replacement)
    {
        var location = usage.Usage.Location;
        // A plugin's format is written by its extractor's rewriter, any asset of the target's kind
        if (location.Kind is not (LinkExtractors.Metadata or LinkExtractors.Data or LinkExtractors.Model or LinkExtractors.Prefab or LinkExtractors.Profile)
            && !LinkExtractors.IsScriptKind(location.Kind) && PluginLinks.RewriterOf(location.Kind) == null)
        {
            return Skipped(usage, ReplaceSkip.Unsupported, PluginLinks.IsPlugins(location.Kind) ? PluginLinks.CantRewrite(location.Kind) : $"TT Lab doesn't replace the links of the kind {location.Kind}");
        }

        var assets = AssetManager.Get();
        var holder = LinkHolder.AssetOf(usage.Holder);
        if (holder == null && !LinkHolder.IsFileKey(usage.Holder))
        {
            return Skipped(usage, ReplaceSkip.Changed, "It isn't in the project any more");
        }

        if (LinkExtractors.IsScriptKind(location.Kind))
        {
            return JudgeScript(usage, holder!, replacement);
        }

        if (location.Kind == LinkExtractors.Metadata && location.Path is { } path && path.StartsWith($"{nameof(IAsset.Parameters)}.", StringComparison.Ordinal))
        {
            return Skipped(usage, ReplaceSkip.Unsupported, "It's which model Blender made it for, not a link to replace");
        }

        // A pack's alias is replaced with the replacement's pack of the same key. Its field takes behaviours, the pack goes by its own rule of
        // what it is and by the field's of the rest
        var (rule, context) = RuleOf(usage.Usage, holder, target);
        var candidate = replacement;
        var checks = LinkChecks.All;
        if (usage.Usage.Flags.HasFlag(LinkFlags.PackAlias))
        {
            if (!LinkRules.IsPackAlias(new LabURI(location.Text), out _, out var key))
            {
                return Skipped(usage, ReplaceSkip.Changed, $"{location.Text} isn't a behaviour pack any more");
            }

            if (LinkRules.PackAlias(key).WhyNot(context, replacement, LinkChecks.Exists | LinkChecks.Kind) is { } wrongPack)
            {
                return Skipped(usage, ReplaceSkip.Rule, wrongPack.Reason, wrongPack.Check);
            }

            candidate = LinkRules.PackAliasIn((BehaviourCommandsSequence)assets.GetAsset(replacement), key);
            checks &= ~LinkChecks.Kind;
        }

        if (rule.WhyNot(context, candidate, checks) is { } refusal)
        {
            return Skipped(usage, ReplaceSkip.Rule, refusal.Reason, refusal.Check);
        }

        if (holder is LevelChunk chunk && location.Kind == LinkExtractors.Metadata && WhyNotInChunk(chunk, location.Path, candidate) is { } twice)
        {
            return Skipped(usage, ReplaceSkip.Rule, twice, LinkChecks.Scope);
        }

        return usage with { Written = candidate.ToString() };
    }

    // A script's reference (a graph's or sequence's script, an object's command pack, a chunk's own value of one) by the rule of what it
    // refers to, of its holder's version: a name needs what replaces it in the holder's scope ("<package> doesn't depend on <package>") and is
    // written by the name finding it from there, else its URI; a URI only needs the kind and version and stays one. Either compiles to the ID
    // the build gives the replacement, which the place has to take as one (not its none or any, an object's ID within its low 15 bits). A
    // particle system is named among the default chunk's systems, and what a script that doesn't parse (or a string of no reference's place)
    // refers to nobody can tell
    private static ReplaceUsage JudgeScript(ReplaceUsage usage, IAsset holder, LabURI replacement)
    {
        var location = usage.Usage.Location;
        if (LinkExtractors.ReferenceKindOf(location.Kind) is not { } kind)
        {
            return Skipped(usage, ReplaceSkip.Unsupported, $"What {ScriptHolders.Describe(holder)} refers to there can't be told: it doesn't parse, or the string isn't where a " +
                                                           "command, condition or state refers to something");
        }

        if (kind == Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem)
        {
            return Skipped(usage, ReplaceSkip.Unsupported, "Scripts name particle systems among the default chunk's: replacing the default chunk's particles names no other " +
                                                           "system (renaming a system takes the scripts naming it along)");
        }

        var version = ProjectContext.Current is TT_Lab.Project.Project project ? project.VersionOf(holder) : TT_Lab.Project.Project.GamePlatform.PS2;
        var rule = LinkRules.ScriptRule(kind, version)!;
        var checks = location.IsName ? LinkChecks.All : LinkChecks.Exists | LinkChecks.Kind | LinkChecks.Version | LinkChecks.Excluded;
        if (rule.WhyNot(HolderContext.Of(holder), replacement, checks) is { } refusal)
        {
            return Skipped(usage, ReplaceSkip.Rule, refusal.Reason, refusal.Check);
        }

        var replacing = AssetManager.Get().GetAsset(replacement);
        if (location.Spec is { } spec && WhyNotValue(spec, replacing) is { } wrongValue)
        {
            return Skipped(usage, ReplaceSkip.Rule, wrongValue, LinkChecks.Excluded);
        }

        var written = location.IsName ? ScriptReferences.ReferenceTo(holder, kind, replacing) : replacement.ToString();
        return usage with { Written = written };
    }

    // Why the place of a script's reference can't take what the build gives the asset as a name's value, none when it can (the compiler's
    // rule, AgentLabFormat.IsNamed)
    private static string? WhyNotValue(Twinsanity.AgentLab.AgentLabReferenceSpec spec, IAsset asset)
    {
        var value = asset.ExportTwinID;
        if (Twinsanity.AgentLab.Syntax.AgentLabFormat.IsNamed(spec, value))
        {
            return null;
        }

        var id = spec.Kind == Twinsanity.AgentLab.AgentLabReferenceKind.CollisionSurface ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"0x{value:X}";
        bool IsSame(long? special) => special != null && unchecked((UInt32)special.Value) == value;
        if (IsSame(spec.None) || IsSame(spec.Any))
        {
            return $"{asset.Alias} has the ID {id}, which the place reads as {(IsSame(spec.None) ? "none" : "any")}";
        }

        return spec.Kind switch
        {
            Twinsanity.AgentLab.AgentLabReferenceKind.Object => $"{asset.Alias} has the ID {id}, past 0x7FFF: the game tells objects apart by their IDs' low 15 bits",
            Twinsanity.AgentLab.AgentLabReferenceKind.Behaviour => $"{asset.Alias} has the ID {id}, which a state's child behaviour can't hold",
            _ => $"{asset.Alias} has the ID {id}, which the place can't hold"
        };
    }

    private static ReplaceUsage Skipped(ReplaceUsage usage, ReplaceSkip skip, string reason, LinkChecks check = LinkChecks.None) =>
        usage with { Written = null, Skip = skip, Reason = reason, Check = check };

    // A chunk lists a resource, a version and the assets it has values of once
    private static string? WhyNotInChunk(LevelChunk chunk, string? path, LabURI candidate)
    {
        var segments = path == null ? [] : AssetOverrides.Segments(path);
        return segments switch
        {
            [$".{nameof(LevelChunk.ChunkResources)}", _] when chunk.ChunkResources.Contains(candidate) => $"It's one of {chunk.Alias}'s resources already",
            [$".{nameof(LevelChunk.ItemVersions)}", _] when chunk.ItemVersions.Contains(candidate) => $"{chunk.Alias} has a version of it already",
            [$".{nameof(LevelChunk.Overrides)}", _, $".{nameof(AssetOverride.Asset)}"] when chunk.Overrides.Any(own => own.Asset == candidate) =>
                $"{chunk.Alias} has values of its own of it already",
            _ => null
        };
    }

    // The rule of the field the link is kept in, where it is: a field of the holder's metadata or data, of a chunk's own values the asset
    // they're of, the rules of what's kept outside assets' data, any asset of the target's kind where the types don't tell
    private static (FieldRule Rule, HolderContext Context) RuleOf(LinkUsage usage, IAsset? holder, LabURI target)
    {
        var location = usage.Location;
        var context = holder != null ? HolderContext.Of(holder) : HolderContext.None;
        var targetAsset = AssetManager.Get().GetAsset(target);
        FieldRule? rule = location.Kind switch
        {
            LinkExtractors.Metadata when holder != null => MetadataRule(holder, location.Path),
            LinkExtractors.Data when holder != null => FieldOf(AssetFiles.DataTypeOf(holder), location.Path),
            LinkExtractors.Model => targetAsset switch
            {
                Graphics.Material => LinkRules.ModelMaterial,
                Instance.CollisionSurface => LinkRules.ModelSurface,
                _ => null
            },
            LinkExtractors.Profile when ProjectContext.Current is TT_Lab.Project.Project project => LinkRules.ProfileChunk(project.VersionOf(targetAsset)),
            _ => null
        };

        return ((rule ?? FieldRule.Any).ForValue(target), context);
    }

    private static FieldRule? MetadataRule(IAsset holder, string? path)
    {
        var assets = AssetManager.Get();
        if (holder is LevelChunk chunk && path != null && LinkPlaces.ChunkValueOf(chunk, path) is var (overridden, within) && assets.DoesAssetExist(overridden))
        {
            var asset = assets.GetAsset(overridden);
            return AssetOverrides.IsDataPath(within)
                ? FieldOf(AssetFiles.DataTypeOf(asset), within.Length == AssetOverrides.DataProperty.Length ? string.Empty : within[(AssetOverrides.DataProperty.Length + 1)..])
                : FieldOf(asset.GetType(), within);
        }

        return FieldOf(holder.GetType(), path);
    }

    private static FieldRule? FieldOf(Type? root, string? path) => LinkPlaces.PropertyOf(root, path) is var (owner, property) ? FieldRule.For(owner, property) : null;
}
