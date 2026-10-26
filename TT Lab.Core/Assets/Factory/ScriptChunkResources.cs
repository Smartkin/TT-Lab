using System;
using System.Collections.Generic;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Assets.Factory;

/// <summary>
/// What scripts bring into the chunk being built, worked through until nothing new turns up: the objects given and the ones the scripts of
/// the behaviours given make instances of (a graph's, the graphs it runs and a command sequence's; <see cref="ScriptReferenceSet.SpawnedObjects"/>),
/// each resolved into the chunk with its own references followed by its own resolution. The objects scripts name where the game only
/// compares their IDs stay out: the chunk depends on the IDs of what isn't in it alone (<see cref="ChunkResolution.ReferenceValues"/>)
/// </summary>
/// <remarks>
/// An object listing its resources gets its behaviours resolved into the chunk and takes what every object it brings in refers to into its
/// own lists (<see cref="MergesReferences"/>); a startup object's copy in a level only brings the objects its commands and behaviours make
/// instances of, its behaviours stay in the startup chunk; a template's graphs come with what they run. The objects come in the order the
/// game's resolution of an object had them, the ones the scripts make instances of after them in the order they're found, and an object
/// already in the lists isn't added again. What the game makes instances of where the disc had it stays as the game arranged it
/// (<see cref="MakesWhatTheGameArranged"/>)
/// </remarks>
internal sealed class ScriptChunkResources
{
    private readonly ITwinItemFactory _factory;
    private readonly AssetManager _assets = AssetManager.Get();
    private readonly ITwinSection _objectsSection;
    private readonly ITwinSection _behavioursSection;
    private readonly LabURI? _owner;
    private readonly bool _ownerAsOnTheDisc;
    private readonly List<LabURI> _pendingObjects = [];
    private readonly Stack<LabURI> _pendingBehaviours = new();
    private readonly HashSet<LabURI> _knownBehaviours = [];

    /// <param name="factory">The chunk's factory</param>
    /// <param name="codeSection">The chunk's code section, which has the objects' and behaviours' sections</param>
    /// <param name="owner">The object whose resources these are, never one of its own objects</param>
    /// <param name="resolvesBehaviours">Whether the behaviours go into the chunk, else only what they name of objects does</param>
    /// <param name="mergesReferences">Whether what each object brought in refers to is taken into these lists, the objects then resolved last
    /// found first (what's under an object right after it), else in the order they're found</param>
    public ScriptChunkResources(ITwinItemFactory factory, ITwinSection codeSection, LabURI? owner, bool resolvesBehaviours, bool mergesReferences)
    {
        _factory = factory;
        _objectsSection = codeSection.GetItem<ITwinSection>(Constants.CODE_GAME_OBJECTS_SECTION);
        _behavioursSection = codeSection.GetItem<ITwinSection>(Constants.CODE_BEHAVIOURS_SECTION);
        _owner = owner;
        _ownerAsOnTheDisc = owner != null && _assets.DoesAssetExist(owner) && IsTheDiscsObjectOfTheChunk(factory, _assets.GetAsset(owner));
        ResolvesBehaviours = resolvesBehaviours;
        MergesReferences = mergesReferences;
    }

    public bool ResolvesBehaviours { get; }

    public bool MergesReferences { get; }

    /// <summary>
    /// The objects brought in, in the order they were found
    /// </summary>
    public List<LabURI> Objects { get; } = [];

    /// <summary>
    /// The behaviours given and found: graphs, and command sequences by their pack aliases
    /// </summary>
    public List<LabURI> Behaviours { get; } = [];

    /// <summary>
    /// The command sequences among the behaviours, by the sequences' own URIs
    /// </summary>
    public List<LabURI> Sequences { get; } = [];

    /// <summary>
    /// What the objects brought in refer to of models, animations and sounds, taken in while references are merged
    /// </summary>
    public List<LabURI> Ogis { get; } = [];

    public List<UInt16> Animations { get; } = [];

    public List<LabURI> Sounds { get; } = [];

    /// <param name="objects">The objects</param>
    /// <param name="keepsOwner">Whether the owner is one of them too: an object listing its resources lists itself when one of its own
    /// slots names it, like it did before scripts brought objects in</param>
    public void AddObjects(IEnumerable<LabURI> objects, bool keepsOwner = false)
    {
        foreach (var uri in objects)
        {
            if (uri == LabURI.Empty || (uri == _owner && !keepsOwner) || Objects.Contains(uri))
            {
                continue;
            }

            Objects.Add(uri);
            _pendingObjects.Add(uri);
        }
    }

    public void AddBehaviours(IEnumerable<LabURI> behaviours)
    {
        foreach (var uri in behaviours)
        {
            if (uri == LabURI.Empty || !_knownBehaviours.Add(uri))
            {
                continue;
            }

            Behaviours.Add(uri);
            _pendingBehaviours.Push(uri);
        }
    }

    /// <summary>
    /// What a script brings in: the objects it makes instances of (but what the game arranged for them) and the graphs it runs
    /// </summary>
    /// <param name="references">What the script names</param>
    /// <param name="script">Whose script it is: a graph, a command sequence, an object for its commands</param>
    public void AddReferences(ScriptReferenceSet references, IAsset script)
    {
        if (!MakesWhatTheGameArranged(script))
        {
            AddObjects(references.SpawnedObjects);
        }

        AddBehaviours(references.Graphs);
    }

    /// <summary>
    /// Whether the objects the owner's script makes instances of are where the game arranged them: the owner is an object the disc had in the
    /// chunk being built (its item versions, <see cref="ITwinItemFactory.ChunkVersions"/>) and both are the game's as the disc had them. The
    /// game's own spawning relies on what the game put in its slots, in the chunks it loads along and in the default chunk, or happens only
    /// where the object is there (coreent's blast door makes its lock for instances of other subtypes alone), and its objects list none of
    /// it. What the project and mods made or changed, and the game's objects in a chunk the disc didn't have them in, bring it in
    /// </summary>
    private bool MakesWhatTheGameArranged(IAsset script) => _ownerAsOnTheDisc && IsAsOnTheDisc(script);

    // An object the disc had in the chunk being built, as the disc had it
    private static bool IsTheDiscsObjectOfTheChunk(ITwinItemFactory factory, IAsset gameObject)
    {
        return factory.ChunkVersions != null && factory.ChunkVersions.TryGetValue((typeof(GameObject), gameObject.ID), out var version) && version == gameObject.URI
               && IsAsOnTheDisc(gameObject);
    }

    // Of the game's packages with nothing over it: no layer of the project's or a mod's, not written in place in legacy mode
    private static bool IsAsOnTheDisc(IAsset asset)
    {
        if (!RetailPackages.IsRetail(asset.Package))
        {
            return false;
        }

        return ProjectContext.Current is not { } project || (project.Overrides.LayersOf(asset.URI, asset.GetType()).Count == 0 && !LegacyWrites.Has(project, asset.URI));
    }

    /// <summary>
    /// Resolves the objects found so far into the chunk, and what they bring in while references are merged
    /// </summary>
    public void ResolveObjects()
    {
        while (_pendingObjects.Count > 0)
        {
            LabURI uri;
            if (MergesReferences)
            {
                uri = _pendingObjects[^1];
                _pendingObjects.RemoveAt(_pendingObjects.Count - 1);
            }
            else
            {
                uri = _pendingObjects[0];
                _pendingObjects.RemoveAt(0);
            }

            var gameObject = _assets.GetAsset<GameObject>(uri);
            gameObject.ResolveChunkResources(_factory, _objectsSection);
            // Objects being resolved further up refer back to this one, theirs aren't known yet
            if (!MergesReferences || !_factory.Resolution.ObjectReferences.TryGetValue(gameObject.URI, out var references))
            {
                continue;
            }

            AddObjects(references.RefObjects);
            AddBehaviours(references.RefBehaviours);
            AddNew(Animations, references.RefAnimations);
            AddNew(Ogis, references.RefOgis);
            AddNew(Sounds, references.RefSounds);
        }
    }

    /// <summary>
    /// Goes through the behaviours found so far, the last found first: a graph resolved into the chunk when behaviours are, what its script
    /// brings in taken in; a command sequence the objects its commands make instances of
    /// </summary>
    public void ResolveBehaviours()
    {
        while (_pendingBehaviours.Count > 0)
        {
            // A link to nothing is left to the object's export
            var uri = _pendingBehaviours.Pop();
            if (!_assets.DoesAssetExist(uri))
            {
                continue;
            }

            var behaviour = _assets.GetAsset(uri);
            if (behaviour is BehaviourCommandsSequence sequence)
            {
                if (!Sequences.Contains(sequence.URI))
                {
                    Sequences.Add(sequence.URI);
                    var references = Known(sequence) ?? ((IAsset)sequence).GetData<BehaviourCommandsSequenceData>().GetReferences(_factory);
                    if (!MakesWhatTheGameArranged(sequence))
                    {
                        AddObjects(references.SpawnedObjects);
                    }
                }

                continue;
            }

            if (ResolvesBehaviours)
            {
                behaviour.ResolveChunkResources(_factory, _behavioursSection);
            }

            if (behaviour is BehaviourGraph)
            {
                AddReferences(Known(behaviour) ?? behaviour.GetData<BehaviourGraphData>().GetReferences(_factory), behaviour);
            }
        }
    }

    // What the chunk took of the script already (resolving it compiled it, then let go of its data)
    private ScriptReferenceSet? Known(IAsset holder) => _factory.Resolution.ScriptReferences.GetValueOrDefault(holder.URI);

    /// <summary>
    /// The behaviours, then the objects found, until neither finds anything new
    /// </summary>
    public void Run()
    {
        do
        {
            ResolveBehaviours();
            ResolveObjects();
        } while (_pendingBehaviours.Count > 0);
    }

    public static void AddNew<T>(List<T> list, IEnumerable<T> items)
    {
        foreach (var item in items)
        {
            if (!list.Contains(item))
            {
                list.Add(item);
            }
        }
    }
}
