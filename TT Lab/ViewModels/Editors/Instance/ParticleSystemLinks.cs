using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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

    public ParticleSystemLinks(PropertyGraph.PropertyGraph graph)
    {
        _graph = graph;
        graph.Changed += OnChanged;
    }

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
        await RenameInScriptsAsync(defaults, renames);
    }

    /// <summary>
    /// The scripts and command packs of the default chunk's version naming its renamed systems by their old names name them by the new ones
    /// (by their index when the new name repeats), found through the link index's names: an open editor's through its document, the rest's
    /// files off the UI thread the way their assets keep them, logged when done. How many references were renamed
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

        var renamed = 0;
        var skipped = new List<string>();
        // What's loaded goes through its editors' documents on the UI thread, the rest is written in the background
        foreach (var holder in holders.Where(holder => holder.IsLoaded).ToList())
        {
            foreach (var script in ScriptHolders.Read(holder))
            {
                if (RenamedText(script, written) is not var (text, count))
                {
                    continue;
                }

                if (!SetThroughDocument(holder, script, text))
                {
                    if (script.Place == ScriptPlace.ChunkPack)
                    {
                        skipped.Add(ScriptHolders.Describe(holder));
                        continue;
                    }

                    ScriptHolders.Write(script, text);
                }

                renamed += count;
            }
        }

        var unloaded = holders.Where(holder => !holder.IsLoaded).ToList();
        renamed += await Task.Run(() =>
        {
            var count = 0;
            foreach (var holder in unloaded)
            {
                foreach (var script in ScriptHolders.Read(holder))
                {
                    if (RenamedText(script, written) is not var (text, references))
                    {
                        continue;
                    }

                    try
                    {
                        ScriptHolders.Write(script, text);
                        count += references;
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ReadOnlyPackageException)
                    {
                        Log.WriteLine($"{ScriptHolders.Describe(holder)} couldn't name the renamed particle systems: {exception.Message}", Log.LogType.Warning);
                    }
                }
            }

            return count;
        });
        Log.WriteLine($"Renamed the default chunk's particle systems in {renamed} references of {holders.Count} scripts and command packs");
        foreach (var holder in skipped.Distinct())
        {
            Log.WriteLine($"{holder} keep the old names of the renamed particle systems: the chunk is open in an editor, rename them there", Log.LogType.Warning);
        }

        return renamed;
    }

    // The script with its references naming the old names written as the new ones, and how many, none when it names none of them
    private static (string Text, int Count)? RenamedText(ScriptText script, IReadOnlyDictionary<string, string> written)
    {
        var replacements = script.Find().References
            .Where(reference => reference is { Kind: Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem, IsName: true } && written.ContainsKey(reference.Text))
            .Select(reference => (reference, written[reference.Text])).ToList();
        return replacements.Count == 0 ? null : (BehaviourScriptLinks.Replace(script.Text, replacements), replacements.Count);
    }

    // The script's node of an open document of the holder's data, set there: the document's change to save and undo. False when no
    // document shows the holder's own data
    private static bool SetThroughDocument(IAsset holder, ScriptText script, string text)
    {
        if (holder is not SerializableAsset { AssetData: { } data } || Locator.Current.GetService<EditorsViewModel>() is not { } editors)
        {
            return false;
        }

        var property = script.Place switch
        {
            ScriptPlace.Pack => ScriptHolders.PackProperty,
            ScriptPlace.File when holder is BehaviourGraph => nameof(AssetData.Code.Behaviour.BehaviourGraphData.Graph),
            ScriptPlace.File => nameof(AssetData.Code.Behaviour.BehaviourCommandsSequenceData.Code),
            _ => null
        };
        if (property == null)
        {
            return false;
        }

        var documents = editors.ScenesEditorsViewModel.Tabs.Concat(editors.ResourcesEditorsViewModel.Tabs).Select(tab => tab.Document).OfType<DocumentViewModel>();
        foreach (var document in documents)
        {
            if (Find(document.PropertyGraph.Root) is { } node)
            {
                node.SetValue(text);
                return true;
            }
        }

        return false;

        PropertyNode? Find(PropertyNode node)
        {
            if (ReferenceEquals(node.Target, data) && node.Metadata?.PropertyInfo.Name == property)
            {
                return node;
            }

            foreach (var child in node.Children)
            {
                if (Find(child) is { } found)
                {
                    return found;
                }
            }

            return null;
        }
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
        if (Locator.Current.GetService<EditorsViewModel>() is not { } editors)
        {
            return nodes;
        }

        var emitters = data.ParticleInstances.ToHashSet(ReferenceEqualityComparer.Instance);
        var documents = editors.ScenesEditorsViewModel.Tabs.Concat(editors.ResourcesEditorsViewModel.Tabs).Select(tab => tab.Document).OfType<DocumentViewModel>();
        foreach (var document in documents)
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
