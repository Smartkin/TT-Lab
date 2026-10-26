using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.IO;
using Splat;
using TT_Lab.AssetData.Instance;
using TT_Lab.AssetData.Instance.Particle;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.ViewModels.Editors.Instance;

// Emitters name the particle system they play, their chunk's own or the default chunk's, so a renamed system takes its emitters along:
// the ones in the same particles as part of the rename's step, and once a renamed system of the default chunk is saved, every other
// chunk's of the version playing it, off the UI thread and logged when done (collision surfaces keep the default chunk's systems by their
// index). Scripts and command packs naming the default chunk's systems (Q35) follow a rename in the same pass, found through the link index's
// names, and the ones naming a system taken out of it, or writing the index of one past it, are told. A system put into a list gets a name no
// other system of its chunk has, nor a default system's for a level's: it would be played in that one's place. A pasted one keeps its name, a
// level's own version of a default system
internal sealed class ParticleSystemLinks
{
    private readonly PropertyGraph.PropertyGraph _graph;
    // The default chunk's systems renamed since the document was last saved, with the name they had then
    private readonly Dictionary<ParticleSystem, (string Saved, IAsset Owner)> _renamed = new(ReferenceEqualityComparer.Instance);
    // The default chunk's systems taken out since the document was last saved, with their name and place
    private readonly Dictionary<ParticleSystem, (string Name, int Index, IAsset Owner)> _removed = new(ReferenceEqualityComparer.Instance);
    // The default chunk's systems put in since the document was last saved: nothing saved names them
    private readonly HashSet<ParticleSystem> _added = new(ReferenceEqualityComparer.Instance);

    // The default chunk's particles' systems with their names as their saved file has them, kept at the first change of their names or list,
    // whichever document made it (the particles' editor and the default chunk's scene show the same data), and kept as they're saved by any
    // save of the data, whichever document's (DefaultParticles.DataSaved: a save by the other one left them as they were before): what scripts
    // naming them or writing their indexes were written against, the default chunk's four XXX told apart by their places. Kept with the data,
    // so its systems' saved places outlive the data being discarded (its lists emptied) or let go of, which Find again looks for a system by.
    // Data read again is other data
    private static readonly ConditionalWeakTable<DefaultParticleData, SavedSystem[]> SavedSystems = new();

    private readonly record struct SavedSystem(ParticleSystem System, string Name);

    static ParticleSystemLinks()
    {
        DefaultParticles.DataSaved += KeepAsSaved;
    }

    // What's kept of data whose systems changed is what its save wrote; data whose systems never changed is saved as it is
    private static void KeepAsSaved(DefaultParticleData data, IReadOnlyList<(ParticleSystem System, string Name)> systems)
    {
        if (SavedSystems.TryGetValue(data, out _))
        {
            SavedSystems.AddOrUpdate(data, systems.Select(saved => new SavedSystem(saved.System, saved.Name)).ToArray());
        }
    }

    public ParticleSystemLinks(PropertyGraph.PropertyGraph graph)
    {
        _graph = graph;
        graph.Changed += OnChanged;
    }

    /// <summary>
    /// The name and the place a default chunk's system has in its particles' saved file, what the scripts naming it or writing its index were
    /// written against: none for one put in since they were saved, nor for one of data discarded whose systems' names and list never changed
    /// (its list emptied, the place it had is the one it was saved at)
    /// </summary>
    public static (string Name, int Index)? SavedPlaceOf(DefaultParticleData data, ParticleSystem system)
    {
        var saved = SavedSystemsOf(data);
        var index = Array.FindIndex(saved, entry => ReferenceEquals(entry.System, system));
        return index < 0 ? null : (saved[index].Name, index);
    }

    /// <summary>
    /// The system the particles' saved file has under the name at the place, or at the name's only place there when the file changed past it
    /// (<see cref="PlaceAmong"/>): what a system saved there is in data read since. None for neither
    /// </summary>
    public static ParticleSystem? SystemSavedAt(DefaultParticleData data, string name, int index)
    {
        var saved = SavedSystemsOf(data);
        var place = PlaceAmong(saved.Select(entry => entry.Name).ToList(), name, index);
        return place < 0 ? null : saved[place].System;
    }

    /// <summary>
    /// Where the system saved under the name at the index is among the names: that index while the name is there, else the name's only place
    /// among them (the names changed past it), -1 for neither
    /// </summary>
    public static int PlaceAmong(IReadOnlyList<string> names, string name, int index)
    {
        if (index >= 0 && index < names.Count && names[index] == name)
        {
            return index;
        }

        var only = -1;
        for (var place = 0; place < names.Count; place++)
        {
            if (names[place] != name)
            {
                continue;
            }

            if (only >= 0)
            {
                return -1;
            }

            only = place;
        }

        return only;
    }

    // The data's systems as their saved file has them: what was kept of them, else they are (their names and list never changed)
    private static SavedSystem[] SavedSystemsOf(DefaultParticleData data)
    {
        return SavedSystems.TryGetValue(data, out var saved) ? saved : SystemsOf(data);
    }

    private static SavedSystem[] SystemsOf(DefaultParticleData data) => data.ParticleSystems.Select(system => new SavedSystem(system, system.Name)).ToArray();

    // The renames of the document made again over the same data, its systems are the same objects
    public void TakeOver(ParticleSystemLinks other)
    {
        foreach (var (system, renamed) in other._renamed)
        {
            _renamed.TryAdd(system, renamed);
        }

        foreach (var (system, removed) in other._removed)
        {
            _removed.TryAdd(system, removed);
        }

        _added.UnionWith(other._added);
    }

    private void OnChanged(PropertyChange change)
    {
        KeepSavedSystems(change);
        if (change.IsConsequence)
        {
            return;
        }

        if (change is { Kind: PropertyChangeKind.Value, Node: { Target: ParticleSystem system, Metadata.PropertyInfo.Name: nameof(ParticleSystem.Name) } })
        {
            Renamed(change.Node, system, change.OldValue as string ?? string.Empty, change.NewValue as string ?? string.Empty);
        }
        else if (change is { Kind: PropertyChangeKind.Insert, NewValue: ParticleSystem added })
        {
            // Put back, it's not taken out any more; else it's new
            if (!_removed.Remove(added) && change.Node.Parent?.GetValue() is DefaultParticleData)
            {
                _added.Add(added);
            }

            if (!_graph.IsReplaying)
            {
                NameAdded(change.Node.Children[change.Index], added);
            }
        }
        else if (change is { Kind: PropertyChangeKind.Remove, OldValue: ParticleSystem taken } && change.Node.Parent?.GetValue() is DefaultParticleData data
                 && !_added.Remove(taken))
        {
            _removed.TryAdd(taken, (taken.Name, change.Index, data.GetOwner()));
        }
    }

    // The first change of a default chunk's particles' systems keeps them as they were before it, an undo's too: as they were saved, which
    // what's kept stays from then on (a save keeps them as it saved them)
    private static void KeepSavedSystems(PropertyChange change)
    {
        var data = change switch
        {
            { Kind: PropertyChangeKind.Value, Node: { Target: ParticleSystem, Metadata.PropertyInfo.Name: nameof(ParticleSystem.Name) } } => DataNodeOf(change.Node)?.GetValue(),
            { Kind: PropertyChangeKind.Insert, NewValue: ParticleSystem } or { Kind: PropertyChangeKind.Remove, OldValue: ParticleSystem } => change.Node.Parent?.GetValue(),
            _ => null
        };
        if (data is not DefaultParticleData particles || SavedSystems.TryGetValue(particles, out _))
        {
            return;
        }

        var saved = SystemsOf(particles).ToList();
        switch (change.Kind)
        {
            case PropertyChangeKind.Insert:
                saved.RemoveAt(change.Index);
                break;
            case PropertyChangeKind.Remove:
                var taken = (ParticleSystem)change.OldValue!;
                saved.Insert(change.Index, new SavedSystem(taken, taken.Name));
                break;
            default:
                var renamed = saved.FindIndex(entry => ReferenceEquals(entry.System, change.Node.Target));
                if (renamed >= 0)
                {
                    saved[renamed] = saved[renamed] with { Name = change.OldValue as string ?? string.Empty };
                }

                break;
        }

        SavedSystems.AddOrUpdate(particles, saved.ToArray());
    }

    private void Renamed(PropertyNode node, ParticleSystem system, string from, string to)
    {
        if (DataNodeOf(node) is not { } dataNode || dataNode.GetValue() is not ParticleData data)
        {
            return;
        }

        if (data is DefaultParticleData)
        {
            _renamed.TryAdd(system, (from, data.GetOwner()));
        }

        // Undo and redo put the emitters back with the name
        if (_graph.IsReplaying)
        {
            return;
        }

        // Emitters play the first system of their name, a system of the same name after it had none of them
        var played = data.ParticleSystems.FirstOrDefault(other => ReferenceEquals(other, system) || other.Name == from);
        if (!ReferenceEquals(played, system) || dataNode.FindChild($".{nameof(ParticleData.ParticleInstances)}") is not { } emitters)
        {
            return;
        }

        _graph.BeginConsequences();
        try
        {
            foreach (var emitter in emitters.Children)
            {
                if (emitter.FindChild($".{nameof(ParticleSystemInstance.Name)}") is { } name && name.GetValue() as string == from)
                {
                    name.SetValue(to);
                }
            }
        }
        finally
        {
            _graph.EndConsequences();
        }
    }

    private void NameAdded(PropertyNode element, ParticleSystem added)
    {
        // A paste names what it puts in itself
        if (_graph.IsPastedOver(element) || DataNodeOf(element) is not { } dataNode || dataNode.GetValue() is not ParticleData data
            || element.FindChild($".{nameof(ParticleSystem.Name)}") is not { } name)
        {
            return;
        }

        var unique = ParticleSystemNames.MakeUnique(added.Name, data.GetOwner(), added, avoidsDefaults: true);
        if (unique == added.Name)
        {
            return;
        }

        _graph.BeginConsequences();
        try
        {
            name.SetValue(unique);
        }
        finally
        {
            _graph.EndConsequences();
        }
    }

    // The node the particles are the value of, above the system's
    private static PropertyNode? DataNodeOf(PropertyNode node)
    {
        for (var current = node.Parent; current != null; current = current.Parent)
        {
            if (current.GetValue() is ParticleData)
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>
    /// The document got saved: the other chunks' emitters of the default chunk's renamed systems follow them
    /// </summary>
    public void Saved()
    {
        // A system renamed and then taken out is named by its saved name in scripts
        var removed = _removed.Select(pair => (Name: _renamed.TryGetValue(pair.Key, out var renaming) ? renaming.Saved : pair.Value.Name, pair.Value.Index, pair.Value.Owner)).ToList();
        var renamed = _renamed.Where(pair => pair.Key.Name != pair.Value.Saved && !_removed.ContainsKey(pair.Key) && !_added.Contains(pair.Key)).GroupBy(pair => pair.Value.Owner)
            .Select(group => (Defaults: group.Key, Renames: group.ToDictionary(pair => pair.Value.Saved, pair => pair.Key.Name))).ToList();
        _renamed.Clear();
        _removed.Clear();
        _added.Clear();
        foreach (var (defaults, renames) in renamed)
        {
            _ = RenameEverywhereAsync(defaults, renames);
        }

        foreach (var group in removed.GroupBy(entry => entry.Owner))
        {
            _ = TellScriptsOfRemovedAsync(group.Key, group.Select(entry => (entry.Name, entry.Index)).ToList());
        }
    }

    private static async Task RenameEverywhereAsync(IAsset defaults, IReadOnlyDictionary<string, string> renames)
    {
        await RenameInOtherChunksAsync(defaults, renames);
        try
        {
            await RenameInScriptsAsync(defaults, renames);
        }
        catch (Exception ex)
        {
            Log.WriteLine($"Renaming the particle systems in scripts failed: {ex.Message}", Log.LogType.Error);
        }
    }

    /// <summary>
    /// The scripts and command packs of the default chunk's version naming its renamed systems by their old names name them by the new ones
    /// (by their index when the new name repeats), found through the link index's names. What's in memory is renamed on the UI thread: a
    /// script an open editor shows in the text its document has, its unsaved edits kept, and the chunks' own packs, an open chunk's in its
    /// document's views of the objects (the document's to save and undo). The files of the rest are written off the UI thread the way their
    /// assets keep them, and the editors showing them follow. Logged when done. How many references were renamed
    /// </summary>
    internal static async Task<int> RenameInScriptsAsync(IAsset defaults, IReadOnlyDictionary<string, string> renames)
    {
        if (Locator.Current.GetService<ProjectManager>()?.OpenedProject is not TT_Lab.Project.Project project || LinkIndex.Current is not { } index || index.Project != project
            || defaults is not DefaultParticles particles)
        {
            return 0;
        }

        var version = project.VersionOf(defaults);
        var holders = new HashSet<IAsset>();
        try
        {
            foreach (var name in renames.Keys)
            {
                foreach (var link in await index.HoldersOfName(name))
                {
                    if (link.Kind == LinkExtractors.ScriptParticle && LinkHolder.AssetOf(link.Holder) is { } holder && project.VersionOf(holder) == version)
                    {
                        holders.Add(holder);
                    }
                }
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
            Log.WriteLine($"The scripts naming the renamed particle systems couldn't be found: {exception.Message}", Log.LogType.Warning);
            return 0;
        }

        if (holders.Count == 0)
        {
            return 0;
        }

        var systems = DefaultParticleSystems.Of(particles);
        var written = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (from, to) in renames)
        {
            var indexes = systems.IndexesOf(to);
            if (indexes.Count == 1)
            {
                written[from] = AgentLabFormat.CanBeReference(to) ? AgentLabFormat.Reference(to) : indexes[0].ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            else
            {
                Log.WriteLine($"Scripts naming the particle system {from} keep its old name: {indexes.Count} systems of the default chunk are named {to} now, a script " +
                              "writes one of them by its index", Log.LogType.Warning);
            }
        }

        // Told apart before anything's renamed: writing a loaded holder's file lets go of its data, and it would be renamed again with the rest
        var inMemory = holders.Where(holder => holder.IsLoaded || holder is LevelChunk).ToList();
        var onDisk = holders.Except(inMemory).ToList();
        var rename = new ScriptRename(written, $"Renamed the default particle systems {string.Join(", ", renames.Select(pair => $"{pair.Key} to {pair.Value}"))}");
        foreach (var holder in inMemory)
        {
            if (holder is LevelChunk chunk)
            {
                RenameChunkPacks(chunk, rename);
            }
            else
            {
                RenameLoadedScript(holder, rename);
            }
        }

        var onDiskRename = new ScriptRename(written, rename.Step);
        await Task.Run(() =>
        {
            foreach (var holder in onDisk)
            {
                RenameScriptFiles(holder, onDiskRename);
            }
        });
        rename.Take(onDiskRename);
        // The open chunks' views of what was written take its new packs where they have none of their own: a pack edited there went into the
        // chunk's values with the old names otherwise
        var changed = rename.Changed.Distinct().ToList();
        if (changed.Count > 0)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                foreach (var holder in changed)
                {
                    DocumentViewModel.TellChanged(holder);
                }
            });
        }

        Log.WriteLine($"Renamed the default chunk's particle systems in {rename.Renamed} references of {holders.Count} scripts and command packs");
        foreach (var holder in rename.Skipped.Distinct())
        {
            Log.WriteLine($"{holder} keep the old names of the renamed particle systems: the chunk's open editor doesn't show their objects, rename them there",
                Log.LogType.Warning);
        }

        return rename.Renamed;
    }

    // What a pass of renaming in scripts writes for the old names, the step it is in open documents, how many references it renamed, the
    // holders whose files it wrote and the open chunks it left as they were
    private sealed class ScriptRename(IReadOnlyDictionary<string, string> written, string step)
    {
        public IReadOnlyDictionary<string, string> Written => written;
        public string Step => step;
        public int Renamed { get; set; }
        public List<IAsset> Changed { get; } = [];
        public List<string> Skipped { get; } = [];

        public void Take(ScriptRename other)
        {
            Renamed += other.Renamed;
            Changed.AddRange(other.Changed);
            Skipped.AddRange(other.Skipped);
        }
    }

    // The script with its references naming the old names written as the new ones, and how many, none when it names none of them
    private static (string Text, int Count)? RenamedText(ScriptText script, IReadOnlyDictionary<string, string> written)
    {
        var replacements = script.Find().References
            .Where(reference => reference is { Kind: Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem, IsName: true } && written.ContainsKey(reference.Text))
            .Select(reference => (reference, written[reference.Text])).ToList();
        return replacements.Count == 0 ? null : (BehaviourScriptLinks.Replace(script.Text, replacements), replacements.Count);
    }

    // A loaded holder's script as an open editor's document has it, its unsaved edits kept, renamed there; without one its files'
    private static void RenameLoadedScript(IAsset holder, ScriptRename rename)
    {
        if (ScriptNodeOf(holder) is not var (document, node))
        {
            RenameScriptFiles(holder, rename);
            return;
        }

        var shown = new ScriptText(holder, holder is GameObject ? ScriptPlace.Pack : ScriptPlace.File, node.GetValue() as string ?? string.Empty);
        SetInDocument(document, node, shown, rename);
    }

    // The holder's scripts as its files keep them, written the way its asset keeps them
    private static void RenameScriptFiles(IAsset holder, ScriptRename rename)
    {
        foreach (var script in ScriptHolders.Read(holder))
        {
            RenameAndWrite(script, rename);
        }
    }

    // A chunk's own packs are kept with its metadata, in memory. An open chunk's are its document's views of the objects until it's saved,
    // which writes them over the chunk's values (and writes what else it has unsaved): renamed there with the edits they have, one its document
    // has no view of (or a chunk whose editor is still loading) left with the old names and told. The others are written with the chunk
    private static void RenameChunkPacks(LevelChunk chunk, ScriptRename rename)
    {
        var document = DocumentViewModel.OpenDocumentOf(chunk);
        var isOpen = document != null || Locator.Current.GetService<EditorsViewModel>()?.AllTabs.Any(tab => tab.EditableResource == chunk.URI) == true;
        foreach (var script in ScriptHolders.Read(chunk))
        {
            if (!isOpen)
            {
                RenameAndWrite(script, rename);
            }
            else if (document != null && ViewPackNode(document, script) is { } node)
            {
                SetInDocument(document, node, script with { Text = node.GetValue() as string ?? string.Empty }, rename);
            }
            else if (RenamedText(script, rename.Written) != null)
            {
                rename.Skipped.Add(ScriptHolders.Describe(chunk));
            }
        }
    }

    // What the open chunks' views follow is told written, a chunk's own values are no view's
    private static void RenameAndWrite(ScriptText script, ScriptRename rename)
    {
        if (RenamedText(script, rename.Written) is not var (text, count) || !TryWrite(script, text))
        {
            return;
        }

        rename.Renamed += count;
        if (script.Place != ScriptPlace.ChunkPack)
        {
            rename.Changed.Add(script.Holder);
        }
    }

    // The rename is a step of the document's own, never a part of the typing before it
    private static void SetInDocument(DocumentViewModel document, PropertyNode node, ScriptText shown, ScriptRename rename)
    {
        if (RenamedText(shown, rename.Written) is not var (text, count))
        {
            return;
        }

        document.History.CloseStep();
        using (document.History.BeginGroup(rename.Step))
        {
            node.SetValue(text);
        }

        rename.Renamed += count;
    }

    private static bool TryWrite(ScriptText script, string text)
    {
        try
        {
            ScriptHolders.Write(script, text);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ReadOnlyPackageException)
        {
            Log.WriteLine($"{ScriptHolders.Describe(script.Holder)} couldn't name the renamed particle systems: {exception.Message}", Log.LogType.Warning);
            return false;
        }
    }

    // The node of the holder's script in an open editor's document: its own data's, which a chunk's view of a behaviour shares too
    private static (DocumentViewModel Document, PropertyNode Node)? ScriptNodeOf(IAsset holder)
    {
        if (holder is not SerializableAsset { AssetData: { } data })
        {
            return null;
        }

        var property = holder switch
        {
            GameObject => ScriptHolders.PackProperty,
            BehaviourGraph => nameof(AssetData.Code.Behaviour.BehaviourGraphData.Graph),
            BehaviourCommandsSequence => nameof(AssetData.Code.Behaviour.BehaviourCommandsSequenceData.Code),
            _ => null
        };
        if (property == null)
        {
            return null;
        }

        foreach (var document in OpenDocuments())
        {
            if (FindNode(document.PropertyGraph.Root, data, property) is { } node)
            {
                return (document, node);
            }
        }

        return null;
    }

    // The node of the open chunk's view of the object a chunk's own pack is of
    private static PropertyNode? ViewPackNode(DocumentViewModel document, ScriptText script)
    {
        var assets = AssetManager.Get();
        if (document.PropertyGraph.Overrides is not { } session || script.Object is not { } uri || !assets.DoesAssetExist(uri)
            || session.ViewOf(assets.GetAsset(uri)) is not { AssetData: { } view })
        {
            return null;
        }

        return FindNode(document.PropertyGraph.Root, view, ScriptHolders.PackProperty);
    }

    private static IEnumerable<DocumentViewModel> OpenDocuments()
    {
        return Locator.Current.GetService<EditorsViewModel>()?.AllTabs.Select(tab => tab.Document).OfType<DocumentViewModel>() ?? [];
    }

    private static PropertyNode? FindNode(PropertyNode node, object target, string property)
    {
        if (ReferenceEquals(node.Target, target) && node.Metadata?.PropertyInfo.Name == property)
        {
            return node;
        }

        foreach (var child in node.Children)
        {
            if (FindNode(child, target, property) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Tells the scripts and command packs of the default chunk's version that name its systems taken out (keeping their names, which find
    /// nothing now) and that write the index of one past where a system was taken out (another system's now). How many were told
    /// </summary>
    internal static async Task<int> TellScriptsOfRemovedAsync(IAsset defaults, IReadOnlyList<(string Name, int Index)> removed)
    {
        if (Locator.Current.GetService<ProjectManager>()?.OpenedProject is not TT_Lab.Project.Project project || LinkIndex.Current is not { } index || index.Project != project
            || removed.Count == 0)
        {
            return 0;
        }

        var version = project.VersionOf(defaults);
        var first = removed.Min(entry => entry.Index);
        var told = new List<string>();
        try
        {
            foreach (var (name, _) in removed)
            {
                foreach (var holder in await ScriptsNamingAsync(index, project, version, name))
                {
                    told.Add($"{ScriptHolders.Describe(holder)} names the particle system {name}, which the default chunk doesn't have any more");
                }
            }

            // A script writing an index past the first taken out refers to another system now: up to the indexes the systems had
            var count = (DefaultParticleSystems.Of(version)?.Count ?? 0) + removed.Count;
            for (var shifted = first; shifted < count; shifted++)
            {
                foreach (var holder in await ScriptsNamingAsync(index, project, version, $"#{shifted}"))
                {
                    told.Add($"{ScriptHolders.Describe(holder)} writes the default chunk's particle system {shifted} by its index, another system since one before it was taken out");
                }
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
            Log.WriteLine($"The scripts naming the particle systems taken out couldn't be found: {exception.Message}", Log.LogType.Warning);
            return 0;
        }

        foreach (var line in told.Distinct())
        {
            Log.WriteLine(line, Log.LogType.Warning);
        }

        return told.Distinct().Count();
    }

    private static async Task<List<IAsset>> ScriptsNamingAsync(LinkIndex index, TT_Lab.Project.Project project, TT_Lab.Project.Project.GamePlatform version, string name)
    {
        return (await index.HoldersOfName(name)).Where(link => link.Kind == LinkExtractors.ScriptParticle).Select(link => LinkHolder.AssetOf(link.Holder))
            .OfType<IAsset>().Where(holder => project.VersionOf(holder) == version).Distinct().ToList();
    }

    internal static async Task<int> RenameInOtherChunksAsync(IAsset defaults, IReadOnlyDictionary<string, string> renames)
    {
        if (Locator.Current.GetService<ProjectManager>()?.OpenedProject is not TT_Lab.Project.Project project)
        {
            return 0;
        }

        var described = string.Join(", ", renames.Select(rename => $"{rename.Key} to {rename.Value}"));
        Log.WriteLine($"Renaming the emitters of the default chunk's particle systems {described} in every chunk...");
        var watch = Stopwatch.StartNew();
        var chunks = ParticleSystemNames.ParticleAssets(project, project.VersionOf(defaults)).Where(asset => asset is not DefaultParticles).ToList();
        var emitters = 0;
        var changed = 0;
        // Chunks with a system of their own of a new name, whose renamed emitters play that one in the default chunk's place
        var playOwn = new List<(string Chunk, string Name)>();
        try
        {
            // An editor's data is changed on the UI thread, through its document when it has one open
            foreach (var asset in chunks.Where(asset => asset.IsLoaded))
            {
                var count = RenameInLoaded(asset, renames, name => playOwn.Add((asset.Alias, name)));
                emitters += count;
                changed += count > 0 ? 1 : 0;
            }

            var unloaded = chunks.Where(asset => !asset.IsLoaded).ToList();
            var (fileEmitters, fileChanged, filesPlayingOwn) = await Task.Run(() =>
            {
                var (renamedEmitters, changedFiles, ownPlayed) = (0, 0, new List<(string Chunk, string Name)>());
                foreach (var asset in unloaded)
                {
                    // Read and saved the way the asset is, a game's into the project's override of it, in a scope of its own: an editor
                    // opening the chunk meanwhile reads its own
                    using var scope = new AssetDataScope();
                    var data = ((IAsset)asset).GetData<ParticleData>();
                    var count = RenameEmitters(data, renames, (emitter, name) => emitter.Name = name, name => ownPlayed.Add((asset.Alias, name)));
                    if (count == 0)
                    {
                        continue;
                    }

                    asset.Serialize(SerializationFlags.SaveData);
                    renamedEmitters += count;
                    changedFiles++;
                }

                return (renamedEmitters, changedFiles, ownPlayed);
            });
            emitters += fileEmitters;
            changed += fileChanged;
            playOwn.AddRange(filesPlayingOwn);
            Log.WriteLine($"Renamed the default chunk's particle systems {described} in {emitters} emitters of {changed} chunks ({watch.Elapsed.TotalSeconds:F1} s)");
            foreach (var chunk in playOwn.Distinct().GroupBy(entry => entry.Chunk))
            {
                Log.WriteLine($"{chunk.Key} has particle systems of its own named {string.Join(", ", chunk.Select(entry => entry.Name))}: its renamed emitters play those " +
                              "in place of the default chunk's", Log.LogType.Warning);
            }
        }
        catch (Exception ex)
        {
            Log.WriteLine($"Renaming the emitters of {described} failed: {ex.Message}", Log.LogType.Error);
        }

        return emitters;
    }

    private static int RenameInLoaded(SerializableAsset asset, IReadOnlyDictionary<string, string> renames, Action<string> playsOwn)
    {
        if (asset.AssetData is not ParticleData data)
        {
            return 0;
        }

        var nodes = FindEmitterNameNodes(data);
        var count = RenameEmitters(data, renames, (emitter, name) =>
        {
            if (nodes.TryGetValue(emitter, out var node))
            {
                node.SetValue(name);
                return;
            }

            emitter.Name = name;
        }, playsOwn);
        if (count > 0 && nodes.Count == 0)
        {
            asset.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
        }

        return count;
    }

    // An emitter plays its chunk's own system of its name before the default chunk's: one of the old name stays, one of the new name gets
    // played in the renamed one's place
    private static int RenameEmitters(ParticleData data, IReadOnlyDictionary<string, string> renames, Action<ParticleSystemInstance, string> rename, Action<string> playsOwn)
    {
        var own = data.ParticleSystems.Select(system => system.Name).ToHashSet();
        var count = 0;
        foreach (var emitter in data.ParticleInstances.ToList())
        {
            if (own.Contains(emitter.Name) || !renames.TryGetValue(emitter.Name, out var name))
            {
                continue;
            }

            rename(emitter, name);
            count++;
            if (own.Contains(name))
            {
                playsOwn(name);
            }
        }

        return count;
    }

    // The name nodes of the data's emitters in the open documents, a change there is the document's to save and undo
    private static Dictionary<ParticleSystemInstance, PropertyNode> FindEmitterNameNodes(ParticleData data)
    {
        var nodes = new Dictionary<ParticleSystemInstance, PropertyNode>(ReferenceEqualityComparer.Instance);
        var emitters = data.ParticleInstances.ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var document in OpenDocuments())
        {
            Collect(document.PropertyGraph.Root);
            if (nodes.Count > 0)
            {
                break;
            }
        }

        return nodes;

        void Collect(PropertyNode node)
        {
            if (node is { Target: ParticleSystemInstance emitter, Metadata.PropertyInfo.Name: nameof(ParticleSystemInstance.Name) } && emitters.Contains(emitter))
            {
                nodes.TryAdd(emitter, node);
                return;
            }

            foreach (var child in node.Children)
            {
                Collect(child);
            }
        }
    }
}
