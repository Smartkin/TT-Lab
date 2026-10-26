using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.Tools.Engine;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods.Export;

// What keeps the project from being exported as a mod, and what the export is told it leaves out (the mods design's 2.2). Errors: the game's
// packages not what unpacking made of them (RetailState: legacy mode, what it wrote, changed files, orphan overrides, of the game's assets and of
// the assets a mod no longer has); an ID, name, version or range that isn't one, a range not taking the version the project has; editors with
// unsaved changes; a version of the game without a release record, a mod of other releases than the project's; links of the exported files to
// what the mod won't have (an asset of a package left out, one the project doesn't have, a package of nothing, a name left of a package the
// export renames; not what assets keep in their parameters, which model Blender made a material for); chunks at a path one of the mods it
// depends on has; plugins whose core parts can't go in; the engine's changes; entries the package can't have (longer than 200 characters among
// them); a package named like the mod's; links of a plugin's format the plugin can't rewrite into the mod's names. Warnings: a version that
// isn't past the last exported one, data files skipped as identical, packages' own overrides left out, packages left out or empty, versions
// with something exported that the mod names no release for, references naming what the mod won't have (not the parts a model file is made
// into), the project's new assets of an ID one of the mods' has (builds give them other IDs)
public static class ExportGate
{
    // So many links in a message, the rest counted
    private const int NamedLinks = 6;

    public static async Task<IReadOnlyList<ExportProblem>> CheckAsync(ExportPlan plan, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var project = plan.Project;
        var info = plan.Info;
        var problems = new List<ExportProblem>();
        plan.Retail ??= new RetailCheck(await RetailState.WhyNotExportableAsync(project, progress, cancel).ConfigureAwait(false));
        if (plan.Retail.Problem is { } retail)
        {
            problems.Add(ExportProblem.Error(retail));
        }

        cancel.ThrowIfCancellationRequested();
        var releaseErrors = CheckReleases(plan, problems);
        CheckIdentity(plan, problems, releaseErrors);
        CheckUnsavedEditors(plan, problems);
        CheckEngine(plan, problems);
        CheckPlugins(plan, problems);
        CheckEntries(plan, problems);
        CheckCollisions(plan, problems, cancel);
        CheckPluginFormats(plan, problems);
        problems.AddRange(await CheckLinksAsync(plan, cancel).ConfigureAwait(false));
        AddWarnings(plan, problems, info);
        return problems;
    }

    // Every version it names has the project's release, every mod the project depends on was made from the same releases; whether a version
    // without a record was refused
    private static bool CheckReleases(ExportPlan plan, List<ExportProblem> problems)
    {
        var project = plan.Project;
        var refused = false;
        if (plan.Platforms.Count == 0)
        {
            problems.Add(ExportProblem.Error("The mod names no version of the game it installs on: tick the versions it's for"));
            refused = true;
        }

        foreach (var platform in plan.Platforms.Where(platform => ReleaseOf(project, platform) == null))
        {
            problems.Add(ExportProblem.Error($"The project has no release recorded for its {platform} version: its game files are of no release TT Lab knows, " +
                                             "so the mod couldn't tell players which disc it installs on (create the project again from the game's files)"));
            refused = true;
        }

        foreach (var mod in project.LoadedMods)
        {
            foreach (var release in mod.Manifest.Releases)
            {
                if (ReleaseOf(project, release.Platform) is not { } own || release.Matches(own))
                {
                    continue;
                }

                problems.Add(ExportProblem.Error(release.IsSameRelease(own)
                    ? $"{mod.Manifest.Name} was made from other game files of {release.Name} than the project's (a modified disc or a bad dump)"
                    : $"{mod.Manifest.Name} is made for {release.Name}, the project's {release.Platform} version is {own.Name}"));
            }
        }

        return refused;
    }

    // The manifest the mod would have checked like reading it checks it, the ranges taking the versions of the mods the project has, the
    // packages' new names none of the project's other packages has
    private static void CheckIdentity(ExportPlan plan, List<ExportProblem> problems, bool releasesRefused)
    {
        var project = plan.Project;
        var info = plan.Info;
        var told = new HashSet<string>(problems.Select(problem => problem.Message), StringComparer.Ordinal);
        foreach (var problem in plan.ManifestAt(DateTimeOffset.UnixEpoch).Validate())
        {
            // A version without its release is said already
            if (releasesRefused && problem.StartsWith("The mod names no release", StringComparison.Ordinal) || !told.Add(problem))
            {
                continue;
            }

            problems.Add(ExportProblem.Error(problem));
        }

        foreach (var mod in project.LoadedMods)
        {
            if (info.Dependencies.TryGetValue(mod.Id, out var text) && VersionRange.TryParse(text, out var range) && SemVer.TryParse(mod.Manifest.Version, out var version) &&
                !range.Contains(version))
            {
                problems.Add(ExportProblem.Error($"The range {text} of {mod.Manifest.Name} doesn't take {mod.Manifest.Version}, the version the project has"));
            }
        }

        if (!ModId.IsValid(info.Id))
        {
            return;
        }

        // Folders of packages named alike but for their case are one folder on Windows
        var renamed = plan.Renamer.Names;
        foreach (var package in project.AssetManager.GetAllAssetsOf<Package>())
        {
            var clash = renamed.FirstOrDefault(pair => pair.Key != package.Name && string.Equals(pair.Value, package.Name, StringComparison.OrdinalIgnoreCase));
            if (clash.Key != null)
            {
                problems.Add(ExportProblem.Error($"The project has a package named {package.Name}, what the export names {clash.Key}: rename the package or pick another ID"));
            }
        }
    }

    // The export is made of what's saved: the editors with unsaved changes of what it exports, or of the game's and mods' assets, whose changes
    // would be the project's overrides, are named
    private static void CheckUnsavedEditors(ExportPlan plan, List<ExportProblem> problems)
    {
        if (EditorHost.Current is not { } editors)
        {
            return;
        }

        var leftOut = plan.LeftOutPackages.Select(package => new LabURI($"{AssetLinks.UriPrefix}{package}")).ToHashSet();
        var assets = plan.Project.AssetManager.GetAssets().Where(asset => !leftOut.Contains(asset.Package) && !leftOut.Contains(asset.URI)).Select(asset => asset.URI).ToHashSet();
        var unsaved = MainThread.Current.Invoke(() => editors.UnsavedEditorsReferencing(assets));
        if (unsaved.Count > 0)
        {
            problems.Add(ExportProblem.Error($"Editors have unsaved changes ({Named(unsaved.Distinct().ToList())}): save them first, the mod is made of what's saved"));
        }
    }

    private static void CheckEngine(ExportPlan plan, List<ExportProblem> problems)
    {
        var project = plan.Project;
        if (EngineFolder.OfProject(project) == null)
        {
            return;
        }

        if (ModProviders.EngineChanges is not { } engine)
        {
            problems.Add(ExportProblem.Error("The project has engine sources, and this TT Lab can't put engine changes into a mod"));
            return;
        }

        if (engine.WhyNotExportable(project) is { } reason)
        {
            problems.Add(ExportProblem.Error(reason));
        }

        if (!plan.Platforms.Contains(GamePlatform.PS2))
        {
            problems.Add(ExportProblem.Error("The project's engine changes install on the PS2 version's PAL 1.01 release: tick the PS2 version"));
        }
    }

    // The plugins the project needs have core parts the mod can carry; without the plugins' catalog (P9) none can be carried yet
    private static void CheckPlugins(ExportPlan plan, List<ExportProblem> problems)
    {
        if (ModProviders.PluginParts is { } parts)
        {
            foreach (var (id, version) in parts.Required(plan.Project))
            {
                if (parts.Find(id, version) == null)
                {
                    problems.Add(ExportProblem.Error($"The project needs the plugin {id} {version}, whose core part TT Lab doesn't have to put into the mod"));
                }
            }

            return;
        }

        if (plan.Project is TT_Lab.Project.Project { Plugins.Count: > 0 } own)
        {
            problems.Add(ExportProblem.Error($"The project needs plugins ({string.Join(", ", own.Plugins.Select(plugin => $"{plugin.Name} {plugin.Version}"))}), whose core parts " +
                                             "this TT Lab can't put into a mod yet"));
        }
    }

    // Every entry is one a mod package can have: a name Windows extracts, no longer than 200 characters, of one of its packages
    private static void CheckEntries(ExportPlan plan, List<ExportProblem> problems)
    {
        var manifest = plan.ManifestAt(DateTimeOffset.UnixEpoch);
        var refused = plan.Files.Select(file => ModPackageLayout.WhyNot(manifest, file.Entry)).OfType<string>().ToList();
        refused.AddRange(plan.Files.GroupBy(file => file.Entry, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1)
            .Select(group => $"The entries {string.Join(" and ", group.Select(file => file.Entry).Distinct())} are one file on Windows"));
        if (refused.Count > 0)
        {
            problems.Add(ExportProblem.Error($"The mod package can't have {Counted(refused.Count, "entry", "entries")}: {Named(refused)}"));
        }
    }

    // Chunks of its own at a path one of the mods it depends on has: the game tells them apart by their paths alone (ModConflicts, the mods
    // design's 3.6). Its new assets of an ID one of theirs has are told: builds give them other IDs (M12), the mod keeps their own
    private static void CheckCollisions(ExportPlan plan, List<ExportProblem> problems, CancellationToken cancel)
    {
        if (plan.Project is not TT_Lab.Project.Project project || project.LoadedMods.Count == 0)
        {
            return;
        }

        var report = ModConflicts.Compute(project, null, cancel);
        bool IsOwn(LayerAsset asset) => asset.Mod == null && !RetailPackages.IsRetail(asset.Asset);
        foreach (var given in report.NewIds.Where(given => IsOwn(given.Asset)))
        {
            problems.Add(ExportProblem.Warning($"{given.Description} (the mod keeps its own ID, installs give it another)"));
        }

        foreach (var collision in report.ChunkPaths.Where(collision => collision.Chunks.Any(IsOwn)))
        {
            problems.Add(ExportProblem.Error($"{collision.Description}: the build writes one of them"));
        }
    }

    // The files of a plugin's format the export renames the links of (ILinkRewriter): a plugin without a rewriter would leave the project's
    // packages' names in what the mod has
    private static void CheckPluginFormats(ExportPlan plan, List<ExportProblem> problems)
    {
        var project = plan.Project;
        var left = plan.ExportedAssets.Concat(plan.OverriddenAssets).Distinct().Where(project.AssetManager.DoesAssetExist)
            .SelectMany(uri => PluginLinks.Unwritable(LinkHolder.Of(project.AssetManager.GetAsset(uri), project.ProjectPath, project.Overrides), plan.Renamer.Rename)).ToList();
        if (left.Count > 0)
        {
            problems.Add(ExportProblem.Error($"Links the mod would have under the project's packages' names: {Named(left)}"));
        }
    }

    // What the exported files link to that the mod won't have: through the project's link index once it's built, else read off the files.
    // What an asset keeps among its parameters (which model Blender made a material or picture for) isn't a link it needs, the way moving and
    // deleting see it (AssetLinks.MetadataLinks): the model deleted or in a package left out keeps nothing from being exported
    private static async Task<IReadOnlyList<ExportProblem>> CheckLinksAsync(ExportPlan plan, CancellationToken cancel)
    {
        var project = plan.Project;
        var broken = new List<(string Holder, string Target, string Why)>();
        if (LinkIndex.Current is { } index && ReferenceEquals(index.Project, project) && index.Ready.IsCompletedSuccessfully)
        {
            var links = await index.KnownLinksAsync(cancel).ConfigureAwait(false);
            var found = new List<(string Holder, string Target, string Why)>();
            foreach (var uri in plan.ExportedAssets)
            {
                if (links.TryGetValue(uri.ToString(), out var targets))
                {
                    found.AddRange(targets.Select(target => (Holder: uri.ToString(), Target: target, Why: WhyBroken(plan, target, false))).Where(link => link.Why != null)!);
                }
            }

            foreach (var uri in plan.OverriddenAssets)
            {
                if (links.TryGetValue(uri.ToString(), out var targets))
                {
                    // The game's asset's own links are the game's, what its override links to isn't told apart from them
                    found.AddRange(targets.Select(target => (Holder: uri.ToString(), Target: target, Why: WhyBroken(plan, target, true))).Where(link => link.Why != null)!);
                }
            }

            broken.AddRange(await WithoutParameterLinksAsync(project, index, found, cancel).ConfigureAwait(false));
        }
        else
        {
            foreach (var file in plan.Files)
            {
                cancel.ThrowIfCancellationRequested();
                var holder = file.Asset?.URI.ToString() ?? file.Entry;
                foreach (var target in LinksOf(plan, file))
                {
                    if (WhyBroken(plan, target, file.Kind == ExportFileKind.Override) is { } why)
                    {
                        broken.Add((holder, target, why));
                    }
                }
            }
        }

        // A package's dependencies are links of its file the index doesn't keep
        foreach (var package in plan.Renamer.Names.Keys.Select(name => project.AssetManager.DoesAssetExist(new LabURI($"{AssetLinks.UriPrefix}{name}"))
                     ? project.AssetManager.GetAsset(new LabURI($"{AssetLinks.UriPrefix}{name}"))
                     : null).OfType<Package>())
        {
            foreach (var dependency in package.Dependencies.Where(dependency => !plan.Renamer.LeftOut.Contains(dependency.GetPackageName())))
            {
                if (WhyBroken(plan, dependency.ToString(), false) is { } why)
                {
                    broken.Add((package.URI.ToString(), dependency.ToString(), why));
                }
            }
        }

        var problems = new List<ExportProblem>();
        var distinct = broken.Distinct().ToList();
        if (distinct.Count > 0)
        {
            problems.Add(ExportProblem.Error($"{Counted(distinct.Count, "link", "links")} of what's exported lead to what the mod won't have: " +
                                             Named(distinct.Select(link => $"{NameOf(project, link.Holder)} links to {link.Target}, {link.Why}").ToList())));
        }

        // References are worked out of the data: the parts a model file is made into are the project's only while their owner's data is read
        var dangling = new List<string>();
        foreach (var uri in plan.ExportedAssets)
        {
            var asset = project.AssetManager.GetAsset(uri);
            foreach (var reference in asset.References.Where(reference => !IsInternalPart(project, asset, reference)))
            {
                if (WhyBroken(plan, reference.ToString(), false) is { } why)
                {
                    dangling.Add($"{asset.Alias}'s references name {reference}, {why}");
                }
            }
        }

        if (dangling.Count > 0)
        {
            problems.Add(ExportProblem.Warning($"{Counted(dangling.Count, "reference", "references")} {(dangling.Count == 1 ? "names" : "name")} what the mod won't have: " +
                                               Named(dangling)));
        }

        return problems;
    }

    // One of the parts the holder's model file is made into (its rigid models, skin, blend skin, meshes, collision, dynamic scenery), assets of
    // the holder's package while its data is read and gone with it: the mod carries the file, whose own links are checked with the files'
    private static bool IsInternalPart(IProject project, IAsset holder, LabURI reference)
    {
        if (project.AssetManager.DoesAssetExist(reference))
        {
            return project.AssetManager.GetAsset(reference).IsInternal;
        }

        return AssetLinks.IsModelFile(holder.Data) && reference.GetPackageName() == holder.Package.GetPackageName();
    }

    // The index keeps what a holder links to, not where: the links found to a URI their holder keeps among its parameters are looked up where
    // the holder has them, and left out when that's only there
    private static async Task<IEnumerable<(string Holder, string Target, string Why)>> WithoutParameterLinksAsync(IProject project, LinkIndex index,
        List<(string Holder, string Target, string Why)> links, CancellationToken cancel)
    {
        var parameters = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var suspects = new HashSet<(string Holder, string Target)>();
        foreach (var (holder, target, _) in links)
        {
            if (!parameters.TryGetValue(holder, out var uris))
            {
                uris = parameters[holder] = ParameterLinksOf(project, holder);
            }

            if (uris.Contains(target))
            {
                suspects.Add((holder, target));
            }
        }

        if (suspects.Count == 0)
        {
            return links;
        }

        var usages = await index.UsagesOf(suspects.Select(link => new LabURI(link.Target)).Distinct().ToList(), cancel).ConfigureAwait(false);
        var elsewhere = usages.Where(usage => !IsParameter(usage.Location)).Select(usage => (usage.Holder, usage.Target.ToString())).ToHashSet();
        return links.Where(link => !suspects.Contains((link.Holder, link.Target)) || elsewhere.Contains((link.Holder, link.Target)));
    }

    // The URIs an asset keeps among its parameters, read like the index's metadata extractor reads them
    private static HashSet<string> ParameterLinksOf(IProject project, string holder)
    {
        if (!holder.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal) || !project.AssetManager.DoesAssetExist(new LabURI(holder)))
        {
            return [];
        }

        return MetadataLinkExtractor.Walk(project.AssetManager.GetAsset(new LabURI(holder))).Where(link => IsParameterPath(link.Path)).Select(link => link.Uri)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static bool IsParameter(LinkLocation location) => location.Kind == LinkExtractors.Metadata && location.Path is { } path && IsParameterPath(path);

    private static bool IsParameterPath(string path) => path == nameof(IAsset.Parameters) || JsonPaths.IsUnder(path, nameof(IAsset.Parameters));

    // Why the mod won't have what the URI names, none when it will: TT Lab's own, an asset of a package the export renames, the game's or a
    // mod's the project has. For an override (gameLinks) the game's own links aren't the export's to check
    private static string? WhyBroken(ExportPlan plan, string target, bool gameLinks)
    {
        if (target == LabURI.Empty.ToString() || target.StartsWith($"{AssetLinks.UriPrefix}__GLOBAL__/", StringComparison.Ordinal) ||
            target.StartsWith($"{AssetLinks.UriPrefix}__GLOBAL_FOLDER__/", StringComparison.Ordinal) || !target.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var project = plan.Project;
        var uri = new LabURI(target);
        var package = uri.GetPackageName();
        var exists = project.AssetManager.DoesAssetExist(uri);
        if (plan.Renamer.IsRenamed(target))
        {
            return exists ? null : "which the project doesn't have";
        }

        if (plan.Renamer.LeftOut.Contains(package))
        {
            return $"an asset of the package {package}, which the export leaves out";
        }

        if (RetailPackages.IsRetail(uri))
        {
            return gameLinks || exists ? null : "which the game's packages don't have";
        }

        if (project.ModOf(uri) is { } mod)
        {
            return exists ? null : $"which {mod.Manifest.Name} doesn't have";
        }

        return $"of a package the project doesn't have ({package})";
    }

    // The URIs a file names as it is in the project, the references of its scripts and command packs by what they find: a metadata file's
    // References and parameters apart, an override's changes of the parameters too
    private static IEnumerable<string> LinksOf(ExportPlan plan, ExportFile file)
    {
        try
        {
            var requester = file.LayeredOwner ?? file.Asset;
            switch (file.Kind)
            {
                case ExportFileKind.Metadata:
                case ExportFileKind.PackageFile:
                    var text = File.ReadAllText(file.Source);
                    var metadata = AssetFiles.ParseObject(text);
                    metadata.Remove(nameof(IAsset.References));
                    metadata.Remove(nameof(IAsset.Parameters));
                    if (file.Kind == ExportFileKind.PackageFile)
                    {
                        metadata.Remove(nameof(Package.Dependencies));
                    }

                    return UrisIn(metadata).Concat(PackLinksOf(text, requester)).ToList();
                case ExportFileKind.Json:
                    var json = AssetLinks.ReadText(file.Source).Text;
                    return AssetLinks.UrisIn(json).Concat(PackLinksOf(json, requester)).ToList();
                case ExportFileKind.Override:
                    var overrideText = AssetLinks.ReadText(file.Source).Text;
                    var changes = AssetFiles.ParseObject(overrideText);
                    // An override file's sections of values and lists are keyed by their paths in the asset's document
                    foreach (var section in new[] { "Set", "Lists" })
                    {
                        foreach (var property in (changes[section] as JObject)?.Properties().Where(property => IsParameterPath(property.Name)).ToList() ?? [])
                        {
                            property.Remove();
                        }
                    }

                    return UrisIn(changes).Concat(PackLinksOf(overrideText, requester)).ToList();
                case ExportFileKind.Model:
                    return AssetLinks.UrisInModelBytes(File.ReadAllBytes(file.Source));
                case ExportFileKind.Script:
                    return requester == null ? [] : ScriptLinksOf(AssetLinks.ReadText(file.Source).Text, requester, false);
                default:
                    return [];
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    // What a script refers to of the project's: its URIs, and what its names find from the asset it's of (not the default chunk's particle
    // systems, named among its particles)
    private static List<string> ScriptLinksOf(string script, IAsset requester, bool commandsOnly)
    {
        var uris = new List<string>();
        foreach (var reference in BehaviourScriptLinks.Find(script, TT_Lab.Project.Project.GetActionDefinitionsFile(requester), commandsOnly).References)
        {
            if (reference.IsUri)
            {
                uris.Add(reference.Text);
            }
            else if (reference is { IsName: true, Kind: { } kind } && kind != Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem
                     && ScriptReferences.Lookup(requester, kind, reference.Text, true).Target is { } target)
            {
                uris.Add(target.Asset.URI.ToString());
            }
        }

        return uris;
    }

    // What the command packs a JSON text keeps refer to (an object's data, a chunk's own values, an override's changes of them)
    private static IEnumerable<string> PackLinksOf(string json, IAsset? requester)
    {
        if (requester == null)
        {
            return [];
        }

        return PackageRenamer.PackPaths(json).Select(path => JsonLinkSpots.StringAt(json, path)?.Value).OfType<string>()
            .SelectMany(pack => ScriptLinksOf(pack, requester, true)).ToList();
    }

    private static IEnumerable<string> UrisIn(JToken token)
    {
        var tokens = token is JContainer container ? container.DescendantsAndSelf() : [token];
        foreach (var item in tokens)
        {
            switch (item)
            {
                case JValue { Type: JTokenType.String, Value: string text } when text.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal):
                    yield return text;
                    break;
                case JProperty property when property.Name.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal):
                    yield return property.Name;
                    break;
            }
        }
    }

    private static void AddWarnings(ExportPlan plan, List<ExportProblem> problems, ModInfo info)
    {
        if (info.LastVersion != null && SemVer.TryParse(info.LastVersion, out var last) && SemVer.TryParse(info.Version, out var version) && version <= last)
        {
            problems.Add(ExportProblem.Warning($"The version {info.Version} isn't past {info.LastVersion}, the one exported last: players and the mods depending on it " +
                                               "won't tell the two apart"));
        }

        if (plan.IdenticalReplacements > 0)
        {
            problems.Add(ExportProblem.Warning($"{Counted(plan.IdenticalReplacements, "data file", "data files")} of the project's overrides {(plan.IdenticalReplacements == 1 ? "is" : "are")} " +
                                               "what they take the place of, the mod goes without them"));
        }

        if (plan.PackageOverrides > 0)
        {
            problems.Add(ExportProblem.Warning($"The project's settings of {Counted(plan.PackageOverrides, "package", "packages")} of the game or of mods (whether they're enabled) " +
                                               "are its own and aren't exported"));
        }

        if (plan.LeftOutPackages.Count > 0)
        {
            problems.Add(ExportProblem.Warning($"The packages {string.Join(", ", plan.LeftOutPackages)} are left out"));
        }

        if (plan.EmptyPackages.Count > 0)
        {
            problems.Add(ExportProblem.Warning($"The packages {string.Join(", ", plan.EmptyPackages)} have no assets"));
        }

        foreach (var platform in plan.ContentPlatforms.Where(platform => !plan.Platforms.Contains(platform)))
        {
            problems.Add(ExportProblem.Warning($"The mod has something of the {platform} version and names no release of it: it doesn't install on it"));
        }
    }

    private static ReleaseRecord? ReleaseOf(IProject project, GamePlatform platform) => ReleaseOf(project, platform.ToString());

    private static ReleaseRecord? ReleaseOf(IProject project, string platform)
    {
        return project is TT_Lab.Project.Project own ? own.Releases.FirstOrDefault(release => release.Platform == platform) : null;
    }

    private static string NameOf(IProject project, string holder)
    {
        return holder.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal) && project.AssetManager.DoesAssetExist(new LabURI(holder))
            ? project.AssetManager.GetAsset(new LabURI(holder)).Alias
            : holder;
    }

    private static string Counted(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count} {many}";

    private static string Named(IReadOnlyList<string> names)
    {
        var named = string.Join("; ", names.Take(NamedLinks));
        return names.Count > NamedLinks ? $"{named} and {names.Count - NamedLinks} more" : named;
    }
}
