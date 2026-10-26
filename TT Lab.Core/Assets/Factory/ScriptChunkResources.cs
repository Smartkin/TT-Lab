using System;
using System.Collections.Generic;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets.Code;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Assets.Factory;

/// <summary>
/// What scripts bring into the chunk being built, worked through until nothing new turns up: the objects given and the ones the scripts of
/// the behaviours given name (a graph's, the graphs it runs and a command sequence's), each resolved into the chunk with its own references
/// followed by its own resolution
/// </summary>
/// <remarks>
/// An object listing its resources gets its behaviours resolved into the chunk and takes what every object it brings in refers to into its
/// own lists (<see cref="MergesReferences"/>); a startup object's copy in a level only brings the objects its commands and behaviours name,
/// its behaviours stay in the startup chunk; a template's graphs come with what they run. The objects come in the order the game's
/// resolution of an object had them, the ones the scripts name after them in the order they're found
/// </remarks>
internal sealed class ScriptChunkResources
{
    private readonly ITwinItemFactory _factory;
    private readonly AssetManager _assets = AssetManager.Get();
    private readonly ITwinSection _objectsSection;
    private readonly ITwinSection _behavioursSection;
    private readonly LabURI? _owner;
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
    /// What a script names: its objects and the graphs it runs
    /// </summary>
    public void AddReferences(ScriptReferenceSet references)
    {
        AddObjects(references.Objects);
        AddBehaviours(references.Graphs);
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
    /// names taken in; a command sequence what its commands name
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
                    AddObjects((Known(sequence) ?? ((IAsset)sequence).GetData<BehaviourCommandsSequenceData>().GetReferences(_factory)).Objects);
                }

                continue;
            }

            if (ResolvesBehaviours)
            {
                behaviour.ResolveChunkResources(_factory, _behavioursSection);
            }

            if (behaviour is BehaviourGraph)
            {
                AddReferences(Known(behaviour) ?? behaviour.GetData<BehaviourGraphData>().GetReferences(_factory));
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
