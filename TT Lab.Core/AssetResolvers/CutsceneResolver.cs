using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Assets;
using TT_Lab.Assets.Cutscenes;
using TT_Lab.Project;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;

namespace TT_Lab.AssetResolvers;

/// <summary>
/// The recorded cutscenes of a version being unpacked: the parts of the disc's <c>CutScene\_nnn_ppp.cts</c> files and the scripts of its
/// chunks that queue them (QueueObjectVideo's word, <see cref="TwinCutsceneWord.Decode"/>), with the objects running each script. Once
/// every chunk is read each number's parts become a cutscene (<see cref="MakeAssets"/>) of the home package of the scripts queuing it (the
/// version's level package, where the objects queuing it and their OGIs are, the global one when only the default chunk's scripts queue it),
/// named after its number and keeping it, in the scripts' scope before they're decompiled so they name it; what it's made of is worked out
/// once the version's other assets are written and merged (<see cref="CutsceneUnpacking"/>). The files are read through the memory gate when
/// they're needed and never held meanwhile
/// </summary>
internal sealed class CutsceneResolver(MemoryGate? gate = null)
{
    private const UInt16 QueueObjectVideo = 180;

    private readonly Dictionary<Int32, SortedDictionary<Int32, Func<Byte[]>>> _parts = new();
    private readonly List<CutsceneQueue> _queues = [];

    /// <summary>
    /// Whether the path of a file of the disc (its folders '\' or '/' between) is a part of a cutscene, its folder whatever its case
    /// </summary>
    public static bool IsPart(string path, out Int32 number, out Int32 part)
    {
        number = 0;
        part = 0;
        var segments = path.Split('\\', '/');
        return segments.Length == 2 && string.Equals(segments[0], TwinCutscene.Folder, StringComparison.OrdinalIgnoreCase)
                                   && TwinCutscene.TryParseFileName(segments[1], out number, out part);
    }

    /// <summary>
    /// The parts in the disc's loose <c>CutScene</c> folder (the Xbox version's), found whatever its case, by their names
    /// </summary>
    public static List<Project.Project.DiscFile> LooseParts(string discPath)
    {
        var folder = TT_Lab.Tools.Pcsx2.DiscPath.Find(discPath, TwinCutscene.Folder);
        if (folder == null || !Directory.Exists(folder))
        {
            return [];
        }

        return Directory.EnumerateFiles(folder).Select(file => (Name: Path.GetFileName(file), File: file))
            .Where(file => TwinCutscene.TryParseFileName(file.Name, out _, out _))
            .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase).ThenBy(file => file.Name, StringComparer.Ordinal)
            .Select(file => new Project.Project.DiscFile($"{TwinCutscene.Folder}\\{file.Name}", () => File.ReadAllBytes(file.File)))
            .ToList();
    }

    /// <summary>
    /// A part of the disc by its path, read when it's needed
    /// </summary>
    public void AddPart(string path, Func<Byte[]> read)
    {
        if (!IsPart(path, out var number, out var part))
        {
            return;
        }

        if (!_parts.TryGetValue(number, out var parts))
        {
            parts = new SortedDictionary<Int32, Func<Byte[]>>();
            _parts[number] = parts;
        }

        // Two files of a name in other cases: the first one
        parts.TryAdd(part, read);
    }

    /// <summary>
    /// The chunk's scripts queuing cutscenes, once its objects are resolved: its graphs' QueueObjectVideo words with each object running the
    /// graph (listing it, a starter of it, a trigger message's, or running it as a state's child), graphs by their IDs and objects by theirs,
    /// then its command sequences' with each object listing a pack of theirs, then the objects' command packs. The chunks in the order they're
    /// unpacked, the default chunk's scripts the global package's
    /// </summary>
    public void AddScripts(string chunkPath, ITwinSection chunk, GameObjectResolver objects, bool isDefault = false)
    {
        var code = chunk.GetItem<ITwinSection>(Constants.LEVEL_CODE_SECTION);
        var behaviours = code.GetItem<ITwinSection>(Constants.CODE_BEHAVIOURS_SECTION);
        var objectSection = code.GetItem<ITwinSection>(Constants.CODE_GAME_OBJECTS_SECTION);
        var graphs = new SortedDictionary<UInt32, ITwinBehaviourGraph>();
        var startedGraphs = new Dictionary<UInt32, UInt32>();
        for (var i = 0; i < behaviours.GetItemsAmount(); i++)
        {
            switch (behaviours.GetItem(i))
            {
                case ITwinBehaviourGraph graph:
                    graphs.TryAdd(graph.GetID(), graph);
                    break;
                case TwinBehaviourStarter starter when UnpackedScripts.GraphOf(starter) is { } started:
                    startedGraphs.TryAdd(starter.GetID(), started);
                    break;
            }
        }

        var gameObjects = Enumerable.Range(0, objectSection.GetItemsAmount()).Select(i => objectSection.GetItem(i)).OfType<ITwinObject>()
            .OrderBy(gameObject => gameObject.GetID()).ToList();
        void Queue(string script, IReadOnlyList<ITwinObject> runners, IEnumerable<Int32> words)
        {
            foreach (var word in words)
            {
                if (runners.Count == 0)
                {
                    _queues.Add(new CutsceneQueue(chunkPath, script, null, null, word, isDefault));
                }

                foreach (var runner in runners)
                {
                    _queues.Add(new CutsceneQueue(chunkPath, script, runner.GetName(), objects.GetResolvedUri(chunk, runner), word, isDefault));
                }
            }
        }

        var queuingGraphs = graphs.Where(graph => WordsOf(graph.Value).Count > 0).ToList();
        if (queuingGraphs.Count > 0)
        {
            var spawned = SpawnScriptsOf(chunk);
            var runs = gameObjects.ToDictionary(gameObject => gameObject,
                gameObject => GraphsRunBy(gameObject, graphs, startedGraphs, spawned.TryGetValue(gameObject.GetID(), out var scripts) ? scripts : []));
            foreach (var (id, graph) in queuingGraphs)
            {
                Queue(graph.GetName(), gameObjects.Where(gameObject => runs[gameObject].Contains(id)).ToList(), WordsOf(graph));
            }
        }

        if (code.ContainsItem((UInt32)Constants.CODE_BEHAVIOUR_COMMANDS_SEQUENCES_SECTION))
        {
            var sequences = code.GetItem<ITwinSection>(Constants.CODE_BEHAVIOUR_COMMANDS_SEQUENCES_SECTION);
            foreach (var sequence in Enumerable.Range(0, sequences.GetItemsAmount()).Select(i => sequences.GetItem(i)).OfType<ITwinBehaviourCommandsSequence>().OrderBy(item => item.GetID()))
            {
                Queue(sequence.GetName(), [], WordsOf(sequence.Commands));
                foreach (var (key, pack) in sequence.BehaviourPacks.OrderBy(pack => pack.Key))
                {
                    var runners = gameObjects.Where(gameObject => gameObject.RefBehaviours.Contains(key) || gameObject.BehaviourSlots.Contains(key)).ToList();
                    Queue($"{sequence.GetName()}'s pack {key}", runners, WordsOf(pack.Commands));
                }
            }
        }

        foreach (var gameObject in gameObjects.Where(gameObject => gameObject.BehaviourPack != null))
        {
            Queue($"{gameObject.GetName()}'s command pack", [gameObject], WordsOf(gameObject.BehaviourPack.Commands));
        }
    }

    /// <summary>
    /// A cutscene for each number whose first part is there, named after its number, keeping it, of the home package of the scripts queuing it
    /// (the global package's when only the default chunk's do, else the level package), holding what the disc has of it until it's written
    /// (<see cref="Cutscene.Unpacked"/>), its music the first script's queuing it already: QueueObjectVideo's word compiles with it
    /// </summary>
    public List<Cutscene> MakeAssets(Package globalPackage, Package levelPackage)
    {
        var cutscenes = new List<Cutscene>();
        foreach (var (number, files) in _parts.OrderBy(entry => entry.Key))
        {
            var name = NameOf(number);
            if (number >= TwinCutsceneWord.MostCutscenes)
            {
                Log.WriteLine($"{TwinCutscene.Folder}\\{TwinCutscene.FileName(number, files.Keys.First())}: no script can queue a cutscene of number {number}, the game's are 0 to {TwinCutsceneWord.MostCutscenes - 1}. Left out",
                    Log.LogType.Warning);
                continue;
            }

            if (Join(number, files) is not { } joined)
            {
                continue;
            }

            var queues = _queues.Where(queue => TwinCutsceneWord.NumberOf(queue.Word) == number).ToList();
            // The first one an object runs, else the first; an object of a name in several chunks (variants the merge makes one) queuing it
            // with the same word is one script
            var queue = queues.FirstOrDefault(candidate => candidate.Object != null) ?? queues.FirstOrDefault();
            var others = queues.Where(other => other.ObjectName != queue?.ObjectName || other.Script != queue?.Script || other.Word != queue?.Word)
                .GroupBy(other => (other.ObjectName, other.Script, other.Word)).Select(other => other.First().Describe()).ToList();
            if (queue != null && others.Count > 0)
            {
                Log.WriteLine($"Cutscene {number} is queued by {queue.Describe()} and {string.Join(", ", others)}: {name} takes the first one's queuing object and music", Log.LogType.Warning);
            }

            var package = queues.Count > 0 && queues.All(candidate => candidate.IsGlobal) ? globalPackage : levelPackage;
            var cutscene = new Cutscene(package.URI, name)
            {
                FolderInPackage = TwinCutscene.Folder,
                KeptNumber = number,
                Unpacked = new UnpackedCutscene(number, joined.Parts, queue, joined.Problem, gate)
            };
            cutscene.RegenerateUri();
            cutscene.SetData(new CutsceneData(cutscene) { Music = CutsceneUnpacking.MusicOf(queue?.Word) });
            cutscenes.Add(cutscene);
        }

        return cutscenes;
    }

    /// <summary>
    /// The name an unpacked cutscene gets: the files name nothing but its number
    /// </summary>
    public static string NameOf(Int32 number) => string.Format(CultureInfo.InvariantCulture, "CUTSCENE_{0:D3}", number);

    // The parts the game reads: the first, then while the one before has 150 frames or more the next one its header names. Parts the game never
    // gets to are left out (warned). A part that doesn't read, a header naming another file than the next part's, other frames or tracks than
    // the first part's: the files are kept as they are, every one from the first on (a cutscene of the disc's parts, warned)
    private Joined? Join(Int32 number, SortedDictionary<Int32, Func<Byte[]>> files)
    {
        var contiguous = new List<Func<Byte[]>>();
        for (var part = 0; files.TryGetValue(part, out var read); part++)
        {
            contiguous.Add(read);
        }

        if (contiguous.Count == 0)
        {
            Log.WriteLine($"{TwinCutscene.Folder} has parts of cutscene {number} but not its first, {TwinCutscene.FileName(number, 0)}: it's left out", Log.LogType.Warning);
            return null;
        }

        TwinCutscene? first = null;
        var reached = 0;
        string? problem = null;
        for (var part = 0; part < contiguous.Count; part++)
        {
            TwinCutscene read;
            try
            {
                read = TwinCutscene.FromBytes(Read(contiguous[part]));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
            {
                problem = $"{FileOf(number, part)} doesn't read ({ex.Message})";
                break;
            }

            first ??= read;
            if (read.Number != number || read.Part != part)
            {
                problem = $"{FileOf(number, part)}'s header is part {read.Part} of cutscene {read.Number}, which the game names the next part after";
                break;
            }

            if (read.Frames != first.Frames || read.Camera.Shots.Count != first.Camera.Shots.Count
                || !read.InstanceTracks.Select(track => track.ModelSlot).SequenceEqual(first.InstanceTracks.Select(track => track.ModelSlot)))
            {
                problem = $"{FileOf(number, part)} has other frames, shots or model slots' tracks than {FileOf(number, 0)}";
                break;
            }

            reached = part + 1;
            if (!read.StreamsNextPart)
            {
                break;
            }
        }

        if (problem == null && first!.Frames == 0)
        {
            problem = $"{FileOf(number, 0)} is a cutscene of no frames";
        }

        if (problem != null)
        {
            return new Joined(contiguous, problem);
        }

        var unread = files.Keys.Where(part => part >= reached).ToList();
        if (unread.Count > 0)
        {
            Log.WriteLine($"The game never reads part {string.Join(", ", unread)} of cutscene {number}, a part before it has fewer than {TwinCutscene.PartLength} frames: left out of it",
                Log.LogType.Warning);
        }

        return new Joined(contiguous.Take(reached).ToList(), null);
    }

    private Byte[] Read(Func<Byte[]> read)
    {
        gate?.Enter();
        try
        {
            return read();
        }
        finally
        {
            gate?.Exit();
        }
    }

    private sealed record Joined(IReadOnlyList<Func<Byte[]>> Parts, string? Problem);

    private static string FileOf(Int32 number, Int32 part) => $"{TwinCutscene.Folder}\\{TwinCutscene.FileName(number, part)}";

    // The graphs an object runs: the ones it lists, starts with its slots, its trigger messages and its starters, the spawn scripts of its
    // instances, and their states' children
    private static HashSet<UInt32> GraphsRunBy(ITwinObject gameObject, IReadOnlyDictionary<UInt32, ITwinBehaviourGraph> graphs, IReadOnlyDictionary<UInt32, UInt32> startedGraphs,
        IReadOnlyCollection<UInt16> spawnScripts)
    {
        UInt32 GraphOf(UInt32 id) => startedGraphs.TryGetValue(id, out var graph) ? graph : id;

        var listed = gameObject.RefBehaviours.Concat(gameObject.BehaviourSlots).Concat(gameObject.TriggerBehaviours.Select(message => message.Starter))
            .Concat(spawnScripts).Select(id => GraphOf(id)).ToList();
        var run = new HashSet<UInt32>();
        var next = new Queue<UInt32>(listed);
        while (next.TryDequeue(out var id))
        {
            if (!run.Add(id) || !graphs.TryGetValue(id, out var graph))
            {
                continue;
            }

            foreach (var state in graph.ScriptStates.Where(state => state.BehaviourIndexOrSlot >= 0))
            {
                if (!state.UsesObjectSlot)
                {
                    next.Enqueue(GraphOf((UInt32)state.BehaviourIndexOrSlot));
                }
                else if (state.BehaviourIndexOrSlot < gameObject.BehaviourSlots.Count)
                {
                    next.Enqueue(GraphOf(gameObject.BehaviourSlots[state.BehaviourIndexOrSlot]));
                }
            }
        }

        return run;
    }

    // The starters the chunk's instances of each object run as they start (a cutscene's queuing instance started at the level's start runs its
    // template so, its object lists none of it: the cutscene had no queuing object)
    private static Dictionary<UInt32, List<UInt16>> SpawnScriptsOf(ITwinSection chunk)
    {
        var spawned = new Dictionary<UInt32, List<UInt16>>();
        for (var layout = Constants.LEVEL_LAYOUT_1_SECTION; layout <= Constants.LEVEL_LAYOUT_8_SECTION; layout++)
        {
            if (!chunk.ContainsItem((UInt32)layout) || chunk.GetItem<ITwinItem>((UInt32)layout) is not ITwinSection layoutSection ||
                !layoutSection.ContainsItem(Constants.LAYOUT_INSTANCES_SECTION) || layoutSection.GetItem<ITwinItem>(Constants.LAYOUT_INSTANCES_SECTION) is not ITwinSection instances)
            {
                continue;
            }

            foreach (var instance in Enumerable.Range(0, instances.GetItemsAmount()).Select(i => instances.GetItem(i)).OfType<ITwinInstance>()
                         .Where(instance => instance.SpawnScriptId != UInt16.MaxValue))
            {
                if (!spawned.TryGetValue(instance.ObjectId, out var scripts))
                {
                    spawned[instance.ObjectId] = scripts = [];
                }

                scripts.Add(instance.SpawnScriptId);
            }
        }

        return spawned;
    }

    private static List<Int32> WordsOf(ITwinBehaviourGraph graph)
    {
        return WordsOf(graph.ScriptStates.SelectMany(state => state.Bodies).SelectMany(body => body.Commands));
    }

    private static List<Int32> WordsOf(IEnumerable<ITwinBehaviourCommand>? commands)
    {
        return (commands ?? []).Where(command => command.CommandIndex == QueueObjectVideo && command.Arguments.Count > 0).Select(command => unchecked((Int32)command.Arguments[0])).ToList();
    }
}

/// <summary>
/// A script of a chunk queuing a cutscene: the chunk's path, the script's name, the object running it (its name and the asset it became,
/// none when no object of the chunk runs it), QueueObjectVideo's word and whether it's the default chunk's, the global package's
/// </summary>
internal sealed record CutsceneQueue(string ChunkPath, string Script, string? ObjectName, LabURI? Object, Int32 Word, bool IsGlobal = false)
{
    public string Describe() => ObjectName == null ? $"{Script} of {ChunkPath}" : $"{Script} of {ObjectName} in {ChunkPath}";
}

/// <summary>
/// What the disc has of a cutscene until it's written: its number, its parts in their order (read through the memory gate when they're
/// needed), the first script queuing it, and why its parts are kept as they are, none when they're the game's parts of one cutscene
/// </summary>
internal sealed class UnpackedCutscene(Int32 number, IReadOnlyList<Func<Byte[]>> parts, CutsceneQueue? queue, string? problem = null, MemoryGate? gate = null)
{
    public Int32 Number { get; } = number;
    public CutsceneQueue? Queue { get; private set; } = queue;
    public string? Problem { get; } = problem;

    /// <summary>
    /// The parts' files, read again for each asking
    /// </summary>
    public List<Byte[]> ReadParts()
    {
        gate?.Enter();
        try
        {
            return parts.Select(read => read()).ToList();
        }
        finally
        {
            gate?.Exit();
        }
    }

    /// <summary>
    /// Its queuing object is the one the merge made of the variant it was found as
    /// </summary>
    public void Redirect(IReadOnlyDictionary<LabURI, LabURI> merged)
    {
        if (Queue is { Object: { } uri } queue && merged.TryGetValue(uri, out var merging))
        {
            Queue = queue with { Object = merging };
        }
    }
}
