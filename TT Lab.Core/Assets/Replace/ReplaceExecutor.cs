using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Project.Links;

namespace TT_Lab.Assets.Replace;

/// <summary>
/// What replacing an asset everywhere did: the links replaced, the ones ticked that were left as they were (they changed or their holder
/// got unsaved changes while the editors closed), and whether it was cancelled
/// </summary>
internal sealed record ReplaceResult(int Replaced, IReadOnlyList<ReplaceUsage> Left, bool Cancelled)
{
    public static ReplaceResult Cancel { get; } = new(0, [], true);
}

/// <summary>
/// Replaces an asset with another in the links a plan ticked (<see cref="ReplacePlan"/>), on the files the way moving does: the editors of
/// what holds them close first (asking about their unsaved changes) and the plan is made again, the user's packages' files are written over
/// where the links are (a JSON's link by its path, a model file's, a script's, a prefab's and a build profile's by their spans, a plugin's
/// format by its extractor's rewriter, <see cref="ILinkRewriter"/>), the game's assets get them in the project's overrides of them (the
/// effective document written as the override, a model file, script or plugin's format as its data file), in legacy mode one the project
/// doesn't override in place. Every file goes through a journal, which takes everything back when a write fails and is kept as the last
/// replace, which can be undone while nothing changed its files (<see cref="ReplaceJournal"/>)
/// </summary>
internal static class ReplaceExecutor
{
    /// <summary>
    /// The assets whose links were replaced, or put back by undoing it (the Prefabs panel reads the prefabs again, the Blender link tells)
    /// </summary>
    public static event Action<IReadOnlyCollection<IAsset>>? Replaced;

    // Run before each holder is written, tests make it fail
    internal static Action<string>? BeforeWrite { get; set; }

    public static async Task<ReplaceResult> RunAsync(ReplacePlan plan, IEnumerable<ReplaceUsage> ticked, CancellationToken cancel = default)
    {
        var project = ProjectContext.Current ?? throw new InvalidOperationException("No project is open");
        if (ProjectContext.Manager is { WorkableProject: false })
        {
            throw new InvalidOperationException("The project is busy, a build or something else is working on it. Try again once it's done.");
        }

        var wanted = ticked.Where(usage => usage.IsAllowed).Select(usage => usage.Key).ToHashSet(StringComparer.Ordinal);
        var editors = EditorHost.Current;
        if (editors != null && !await editors.CloseEditorsReferencing(AssetsOf(plan.Usages.Where(usage => wanted.Contains(usage.Key)))))
        {
            Log.WriteLine($"Replacing {plan.Target} was cancelled");
            return ReplaceResult.Cancel;
        }

        // What closing the editors saved or let go of is part of it now, and what a linked Blender changed meanwhile isn't written over
        var again = await ReplacePlan.MakeAsync(plan.Target, plan.Replacement, cancel);
        var toDo = again.Usages.Where(usage => usage.IsAllowed && wanted.Contains(usage.Key)).ToList();
        var left = again.Usages.Where(usage => !usage.IsAllowed && wanted.Contains(usage.Key)).ToList();
        left.AddRange(plan.Usages.Where(usage => wanted.Contains(usage.Key) && again.Usages.All(other => other.Key != usage.Key))
            .Select(usage => usage with { Written = null, Skip = ReplaceSkip.Changed, Reason = "It changed since it was looked at" }));
        // The holders' documents of no tab (a linked Blender's) go once the plan skipped the ones with unsaved changes, which would go with them
        editors?.ReleaseLinkedDocuments(AssetsOf(toDo));
        var holders = toDo.Select(usage => usage.Holder).Distinct().ToList();
        var journal = new FileJournal();
        var changed = new List<IAsset>();
        var wroteFiles = false;
        try
        {
            // The holders of a chunk's file go into it together, each written alone was the whole file for each. What's in it is theirs once it's
            // written, they're read again then
            var written = new List<IAsset>();
            using (Chunks.ChunkWriteBatch.Begin())
            {
                foreach (var group in toDo.GroupBy(usage => usage.Holder))
                {
                    BeforeWrite?.Invoke(group.Key);
                    if (LinkHolder.IsFileKey(group.Key))
                    {
                        WriteFile(project, group.ToList(), journal);
                        wroteFiles = true;
                        continue;
                    }

                    var asset = project.AssetManager.GetAsset(new LabURI(group.Key));
                    changed.Add(asset);
                    var replaced = group.Select(usage => usage.Key).ToHashSet(StringComparer.Ordinal);
                    var remaining = again.Usages.Where(usage => usage.Holder == group.Key && !replaced.Contains(usage.Key)).ToList();
                    if (OverrideWriter.Takes(asset))
                    {
                        WriteOverride((SerializableAsset)asset, group.ToList(), journal);
                        written.Add(asset);
                    }
                    else if (WriteInPlace(project, asset, group.ToList(), remaining, again.Replacement, journal))
                    {
                        written.Add(asset);
                    }
                }
            }

            foreach (var asset in written.OfType<SerializableAsset>())
            {
                asset.ReadSaved();
                if (asset.IsLoaded)
                {
                    asset.UnloadData();
                }
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            journal.Rollback();
            ReadAgain(project, changed, journal);
            throw new IOException($"Replacing {plan.Target} with {plan.Replacement} failed, everything is as it was: {exception.Message}", exception);
        }

        journal.Seal();
        if (!journal.IsEmpty)
        {
            new ReplaceJournal(plan.Target, plan.Replacement, holders, journal).Persist(project);
        }

        Tell(changed, wroteFiles);
        Log.WriteLine($"Replaced {plan.Target} with {plan.Replacement} in {(toDo.Count == 1 ? "1 link" : $"{toDo.Count} links")} of {(holders.Count == 1 ? "1 asset or file" : $"{holders.Count} assets and files")}" +
                      (left.Count > 0 ? $", {left.Count} left as they were" : string.Empty));
        return new ReplaceResult(toDo.Count, left, false);
    }

    private static HashSet<LabURI> AssetsOf(IEnumerable<ReplaceUsage> usages)
    {
        return usages.Select(usage => usage.Holder).Where(holder => !LinkHolder.IsFileKey(holder)).Select(holder => new LabURI(holder)).ToHashSet();
    }

    // The links of a file of the project's: a prefab's and its model file's, a build profile's, a plugin's format's by its rewriter
    private static void WriteFile(IProject project, List<ReplaceUsage> usages, FileJournal journal)
    {
        foreach (var file in usages.GroupBy(usage => (usage.Usage.Location.File, Way: WayOf(usage.Usage.Location))))
        {
            var path = PathOf(project, file.Key.File);
            var edits = file.ToList();
            if (PluginLinks.RewriterOf(file.Key.Way) is { } rewriter)
            {
                var holder = LinkHolder.OfFile(edits[0].Holder[LinkHolder.FilePrefix.Length..], project.ProjectPath);
                journal.WriteBytes(path, rewriter.Rewrite(holder, path, File.ReadAllBytes(path), RewritesOf(edits)));
            }
            else if (AssetLinks.IsModelFile(path))
            {
                journal.WriteBytes(path, EditModel(File.ReadAllBytes(path), edits));
            }
            else
            {
                var (text, bom) = AssetLinks.ReadText(path);
                journal.WriteText(path, EditJson(text, edits, AssetLinks.QuoteNewtonsoft), bom);
            }
        }
    }

    // How a file's links are written: TT Lab's ways (a model file's JSON, a script's text, a command pack's string of JSON, JSON), a plugin's
    // format by its kind
    private const string ModelWay = "model";
    private const string ScriptWay = "script";
    private const string PackWay = "pack";
    private const string JsonWay = "json";

    private static string WayOf(LinkLocation location) => location.Kind switch
    {
        LinkExtractors.Model => ModelWay,
        var kind when LinkExtractors.IsScriptKind(kind) => location.InString ? PackWay : ScriptWay,
        var kind when PluginLinks.IsPlugins(kind) => kind,
        _ => JsonWay
    };

    private static List<LinkRewrite> RewritesOf(IEnumerable<ReplaceUsage> usages) => usages.Select(usage => new LinkRewrite(usage.Usage.Location, usage.Written!)).ToList();

    // A user's asset, or a game's one legacy mode writes in place: its files written over where the links are (an object's command pack in its
    // data's string), its metadata (its links, a chunk's own values of objects' packs, and its references, which say what its data links to)
    // written the way saving it writes it and read again into it. Whether it's for the batch writing a chunk's file to read it again
    private static bool WriteInPlace(IProject project, IAsset asset, List<ReplaceUsage> usages, List<ReplaceUsage> remaining, LabURI replacement, FileJournal journal)
    {
        var dataChanged = false;
        // A file's links of each way of writing them apart: an object's data has its links and its command pack's references. The packs' last:
        // their strings are found again by their paths in what the spans' edits leave, the spans are where they were in the file's text
        foreach (var file in usages.Where(usage => usage.Usage.Location.Kind != LinkExtractors.Metadata && !IsInMetadata(usage, asset))
                     .GroupBy(usage => (usage.Usage.Location.File, Way: WayOf(usage.Usage.Location)))
                     .OrderBy(file => file.Key.Way == PackWay))
        {
            var path = PathOf(project, file.Key.File);
            var edits = file.ToList();
            switch (file.Key.Way)
            {
                case ModelWay:
                    journal.WriteBytes(path, EditModel(File.ReadAllBytes(path), edits));
                    break;
                case ScriptWay:
                {
                    var (text, bom) = AssetLinks.ReadText(path);
                    journal.WriteText(path, EditScript(text, edits, asset, false), bom);
                    break;
                }
                case PackWay:
                {
                    var (text, bom) = AssetLinks.ReadText(path);
                    journal.WriteText(path, EditScriptStrings(text, edits, asset), bom);
                    break;
                }
                case JsonWay when asset is SerializableAsset { IsEmbedded: true } embedded:
                    journal.Overwrite(path);
                    Assets.Chunks.EmbeddedAssets.SaveDataText(embedded, EditJson(Assets.Chunks.EmbeddedAssets.DataOf(embedded)!, edits, AssetLinks.QuoteNewtonsoft));
                    break;
                case JsonWay:
                {
                    var (text, bom) = AssetLinks.ReadText(path);
                    journal.WriteText(path, EditJson(text, edits, AssetLinks.QuoteNewtonsoft), bom);
                    break;
                }
                default:
                    var rewriter = PluginLinks.RewriterOf(file.Key.Way) ?? throw new IOException(PluginLinks.CantRewrite(file.Key.Way));
                    journal.WriteBytes(path, rewriter.Rewrite(LinkHolder.Of(asset, project.ProjectPath, project.Overrides), path, File.ReadAllBytes(path), RewritesOf(edits)));
                    break;
            }

            dataChanged = true;
        }

        // A chunk's file keeps nothing that links of what it keeps but in its data, its references are worked out of that
        if (asset is SerializableAsset { IsEmbedded: true })
        {
            return true;
        }

        var metadata = AssetFiles.ParseObject(JsonConvert.SerializeObject(asset, Formatting.Indented));
        var before = metadata.ToString(Formatting.Indented);
        foreach (var usage in usages.Where(usage => usage.Usage.Location.Kind == LinkExtractors.Metadata))
        {
            if (!LinkEdits.ReplaceAt(metadata, usage.Usage.Location.Path, usage.Usage.Location.Text, usage.Written!))
            {
                throw new IOException($"{asset.Alias} doesn't link to {usage.Usage.Location.Text} at {usage.Usage.Location.Path} any more");
            }
        }

        EditScriptValues(metadata, usages.Where(usage => IsInMetadata(usage, asset)).ToList(), asset, string.Empty);
        if (dataChanged)
        {
            // What a command pack's string refers to is no reference of the object's, its data's links are
            ReplaceReferences(metadata, usages.Where(usage => !usage.Usage.Location.InString).ToList(), remaining.Where(usage => !usage.Usage.Location.InString).ToList(), replacement);
        }

        if (metadata.ToString(Formatting.Indented) is var after && after != before)
        {
            if (asset is LevelChunk { KeepsElements: true } chunk)
            {
                // What it lists is in its file, which keeps the assets it has
                journal.Overwrite(chunk.MetadataFile);
                project.ChunkFiles.At(chunk.MetadataFile).SaveChunk(metadata, chunk);
                return true;
            }

            journal.WriteText(asset.MetadataFile, after, false);
            if (asset is SerializableAsset serializable)
            {
                serializable.ReadSaved();
            }
        }

        if (dataChanged && asset.IsLoaded)
        {
            asset.UnloadData();
        }

        return false;
    }

    // What an asset links to (its references, which say what its data links to): what's written is linked, what's written over isn't once
    // nothing else of the asset links to it. A name links what it finds
    private static void ReplaceReferences(JObject metadata, List<ReplaceUsage> usages, List<ReplaceUsage> remaining, LabURI replacement)
    {
        if (metadata[nameof(IAsset.References)] is not JArray references)
        {
            return;
        }

        static string Linked(ReplaceUsage usage) => usage.Usage.Flags.HasFlag(LinkFlags.Name) ? usage.Usage.Target.ToString() : usage.Usage.Location.Text;

        var kept = remaining.Select(Linked).ToHashSet(StringComparer.Ordinal);
        foreach (var old in usages.Select(Linked).Distinct().Where(old => !kept.Contains(old)))
        {
            foreach (var reference in references.OfType<JObject>().Where(link => (string?)link["_uri"] == old).ToList())
            {
                reference.Remove();
            }
        }

        foreach (var written in usages.Select(usage => usage.Usage.Flags.HasFlag(LinkFlags.Name) ? replacement.ToString() : usage.Written!).Distinct())
        {
            if (references.OfType<JObject>().All(link => (string?)link["_uri"] != written))
            {
                references.Add(new JObject { ["_uri"] = written });
            }
        }
    }

    // A game's asset gets the links in the project's override of it: its metadata and JSON data as the document the override is worked out
    // of (an object's command pack and a chunk's own values of packs as strings of it), a model file or script as the override's data file
    // made of the data it has now. The override's files kept in the journal first
    private static void WriteOverride(SerializableAsset asset, List<ReplaceUsage> usages, FileJournal journal)
    {
        var packUsages = usages.Where(usage => usage.Usage.Location.InString && !IsInMetadata(usage, asset)).ToList();
        var dataUsages = usages.Where(usage => usage.Usage.Location.Kind == LinkExtractors.Data).ToList();
        var data = dataUsages.Count > 0 || packUsages.Count > 0 ? asset.GetData() : null;
        var document = OverrideDocuments.Package(asset, data);
        foreach (var usage in usages.Where(usage => usage.Usage.Location.Kind is LinkExtractors.Metadata or LinkExtractors.Data))
        {
            var location = usage.Usage.Location;
            var path = location.Kind == LinkExtractors.Data ? JsonPaths.Join(AssetOverrides.DataProperty, location.Path ?? string.Empty) : location.Path;
            if (!LinkEdits.ReplaceAt(document, path, location.Text, usage.Written!))
            {
                throw new IOException($"{asset.Alias} doesn't link to {location.Text} at {location.Path} any more");
            }
        }

        EditScriptValues(document, packUsages, asset, AssetOverrides.DataProperty);
        EditScriptValues(document, usages.Where(usage => IsInMetadata(usage, asset)).ToList(), asset, string.Empty);
        byte[]? bytes = null;
        var fileUsages = usages.Where(usage => WayOf(usage.Usage.Location) is not (PackWay or JsonWay)).ToList();
        if (fileUsages.Count > 0)
        {
            var source = asset.FullDataPath;
            var way = WayOf(fileUsages[0].Usage.Location);
            bytes = way switch
            {
                ModelWay => EditModel(File.ReadAllBytes(source), fileUsages),
                ScriptWay => System.Text.Encoding.UTF8.GetBytes(EditScript(AssetLinks.ReadText(source).Text, fileUsages, asset, false)),
                _ => (PluginLinks.RewriterOf(way) ?? throw new IOException(PluginLinks.CantRewrite(way)))
                    .Rewrite(LinkHolder.Of(asset, ProjectContext.Current!.ProjectPath, ProjectContext.Current.Overrides), source, File.ReadAllBytes(source), RewritesOf(fileUsages))
            };
        }

        journal.KeepOverrideOf(asset);
        OverrideWriter.SaveEdited(asset, document, bytes);
    }

    private static string EditJson(string text, List<ReplaceUsage> usages, Func<string, string> quote)
    {
        var links = JsonLinkSpots.Find(text).ToDictionary(spot => spot.Start, spot => (spot.End, spot.Value));
        return Spans(text, usages, links, usage => quote(usage.Written!));
    }

    private static byte[] EditModel(byte[] bytes, List<ReplaceUsage> usages)
    {
        return AssetLinks.EditModelJson(bytes, json =>
        {
            var links = JsonLinkSpots.Find(json).ToDictionary(spot => spot.Start, spot => (spot.End, spot.Value));
            return Spans(json, usages, links, usage => AssetLinks.QuoteSystemText(usage.Written!));
        }) ?? throw new IOException("It isn't a model file any more");
    }

    // What the plan worked out is written the way scripts write references: a name finding the replacement from the script bare when it's
    // an identifier, else quoted, a URI quoted. The script's references are found with its holder's definitions, like the index found them
    private static string EditScript(string text, List<ReplaceUsage> usages, IAsset holder, bool commandsOnly)
    {
        var links = BehaviourScriptLinks.Find(text, TT_Lab.Project.Project.GetActionDefinitionsFile(holder), commandsOnly).References
            .ToDictionary(reference => reference.Start, reference => (reference.End, reference.Text));
        return Spans(text, usages, links, usage => Twinsanity.AgentLab.Syntax.AgentLabFormat.Reference(usage.Written!));
    }

    // A reference of a chunk's own value of an object's command pack is in the chunk's metadata, an object's own pack's in its data
    private static bool IsInMetadata(ReplaceUsage usage, IAsset holder) => usage.Usage.Location.InString && holder is LevelChunk;

    // Command packs kept as strings of a JSON text (an object's data file) written over at their references' spans, the rest of the text as
    // it was
    private static string EditScriptStrings(string json, List<ReplaceUsage> usages, IAsset holder)
    {
        foreach (var packs in usages.GroupBy(usage => usage.Usage.Location.Path))
        {
            var path = packs.Key ?? throw new IOException("A command pack's reference without its place can't be replaced");
            if (JsonLinkSpots.StringAt(json, path) is not var (start, end, pack))
            {
                throw new IOException($"{holder.Alias} has no command pack at {path} any more");
            }

            json = string.Concat(json.AsSpan(0, start), AssetLinks.QuoteNewtonsoft(EditScript(pack, packs.ToList(), holder, true)), json.AsSpan(end));
        }

        return json;
    }

    // Command packs kept as strings of a document (an asset's metadata, a package document's data under its property) written over at their
    // references' spans
    private static void EditScriptValues(JObject document, List<ReplaceUsage> usages, IAsset holder, string under)
    {
        foreach (var packs in usages.GroupBy(usage => usage.Usage.Location.Path))
        {
            var path = packs.Key == null ? null : under.Length == 0 ? packs.Key : JsonPaths.Join(under, packs.Key);
            if (path == null || JsonPaths.Find(document, path) is not JValue { Type: JTokenType.String } pack)
            {
                throw new IOException($"{holder.Alias} has no command pack at {packs.Key} any more");
            }

            pack.Value = EditScript((string)pack.Value!, packs.ToList(), holder, true);
        }
    }

    private static string Spans(string text, List<ReplaceUsage> usages, IReadOnlyDictionary<int, (int End, string Value)> links, Func<ReplaceUsage, string> written)
    {
        var edits = usages.Select(usage => (usage.Usage.Location.Span ?? throw new IOException($"{usage.Usage.Location.Text} has no place in its file"), usage.Usage.Location.Text, written(usage)));
        return LinkEdits.ReplaceSpans(text, edits, links) ?? throw new IOException("Its links aren't where they were any more");
    }

    private static string PathOf(IProject project, string? relative)
    {
        return Path.Combine(project.ProjectPath, (relative ?? throw new IOException("A link without its file can't be replaced")).Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// What the project has of the assets whose files the journal changed back read again: the overrides' files, every asset's metadata
    /// (with its layers' values) and data (let go of, the next read takes the files)
    /// </summary>
    internal static void ReadAgain(IProject project, IEnumerable<IAsset> assets, FileJournal journal)
    {
        project.Overrides.ReadRewritten(journal.OverrideFiles);
        foreach (var asset in assets.Distinct())
        {
            if (asset is SerializableAsset serializable && AssetFiles.HasMetadata(asset))
            {
                serializable.ReadSaved();
            }

            if (asset.IsLoaded)
            {
                asset.UnloadData();
            }
        }
    }

    // What shows the assets follows them: the editors that drew them (a scene drawing a material), the Prefabs panel, the Blender link
    internal static void Tell(IReadOnlyCollection<IAsset> assets, bool filesChanged)
    {
        if (filesChanged)
        {
            LinkIndex.FilesChanged();
        }

        Replaced?.Invoke(assets);
        if (EditorHost.Current is { } editors && assets.Count > 0)
        {
            MainThread.Current.Post(() => _ = editors.ShowChangedAssets(assets));
        }
    }
}
