using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Assets;
using TT_Lab.Assets.Cutscenes;
using Twinsanity.TwinsanityInterchange.Common.AgentLab;
using Twinsanity.TwinsanityInterchange.Common.Cutscenes;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Code.AgentLab;

namespace TT_Lab.AssetResolvers;

/// <summary>
/// The recorded cutscenes of a version being unpacked: the parts of the disc's <c>CutScene\_nnn_ppp.cts</c> files and the scripts of its
/// chunks that queue them (QueueObjectVideo's word, <see cref="TwinCutsceneWord.Decode"/>), with the objects running each script. Once
/// every chunk is read each number's parts become a cutscene of the version's level package (<see cref="MakeAssets"/>, where the objects
/// queuing it and their OGIs are), named after its
/// number and keeping it, in the scripts' scope before they're decompiled so they name it; what it's made of is worked out once the
/// version's other assets are written and merged (<see cref="CutsceneUnpacking"/>)
/// </summary>
internal sealed class CutsceneResolver
{
    private const UInt16 QueueObjectVideo = 180;

    private readonly Dictionary<Int32, SortedDictionary<Int32, Byte[]>> _parts = new();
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

    public void AddPart(string path, Byte[] bytes)
    {
        if (!IsPart(path, out var number, out var part))
        {
            return;
        }

        if (!_parts.TryGetValue(number, out var parts))
        {
            parts = new SortedDictionary<Int32, Byte[]>();
            _parts[number] = parts;
        }

        // Two files of a name in other cases: the first one read
        parts.TryAdd(part, bytes);
    }

    /// <summary>
    /// The chunk's scripts queuing cutscenes, once its objects are resolved: its graphs' QueueObjectVideo words with each object running the
    /// graph (listing it, a starter of it, a trigger message's, or running it as a state's child), graphs by their IDs and objects by theirs,
    /// then the objects' command packs. The chunks in the order they're unpacked
    /// </summary>
    public void AddScripts(string chunkPath, ITwinSection chunk, GameObjectResolver objects)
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
        var queuingGraphs = graphs.Where(graph => WordsOf(graph.Value).Count > 0).ToList();
        if (queuingGraphs.Count > 0)
        {
            var runs = gameObjects.ToDictionary(gameObject => gameObject, gameObject => GraphsRunBy(gameObject, graphs, startedGraphs));
            foreach (var (id, graph) in queuingGraphs)
            {
                var runners = gameObjects.Where(gameObject => runs[gameObject].Contains(id)).ToList();
                foreach (var word in WordsOf(graph))
                {
                    if (runners.Count == 0)
                    {
                        _queues.Add(new CutsceneQueue(chunkPath, graph.GetName(), null, null, word));
                    }

                    foreach (var runner in runners)
                    {
                        _queues.Add(new CutsceneQueue(chunkPath, graph.GetName(), runner.GetName(), objects.GetResolvedUri(chunk, runner), word));
                    }
                }
            }
        }

        foreach (var gameObject in gameObjects.Where(gameObject => gameObject.BehaviourPack != null))
        {
            foreach (var word in WordsOf(gameObject.BehaviourPack.Commands))
            {
                _queues.Add(new CutsceneQueue(chunkPath, $"{gameObject.GetName()}'s command pack", gameObject.GetName(), objects.GetResolvedUri(chunk, gameObject), word));
            }
        }
    }

    /// <summary>
    /// A cutscene of the package (the version's level package) for each number whose parts join, named after its number, keeping it, holding what the disc has of it
    /// until it's written (<see cref="Cutscene.Unpacked"/>), its music the first script's queuing it already: QueueObjectVideo's word compiles
    /// with it
    /// </summary>
    public List<Cutscene> MakeAssets(Package package)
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

            if (Join(number, files) is not { } parts)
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

            var cutscene = new Cutscene(package.URI, name)
            {
                FolderInPackage = TwinCutscene.Folder,
                KeptNumber = number,
                Unpacked = new UnpackedCutscene(number, parts, queue)
            };
            cutscene.RegenerateUri();
            var data = new CutsceneData(cutscene) { Music = CutsceneUnpacking.MusicOf(queue?.Word) };
            data.Kept = new CutsceneKeptFile { Parts = parts };
            cutscene.SetData(data);
            cutscenes.Add(cutscene);
        }

        return cutscenes;
    }

    /// <summary>
    /// The name an unpacked cutscene gets: the files name nothing but its number
    /// </summary>
    public static string NameOf(Int32 number) => string.Format(CultureInfo.InvariantCulture, "CUTSCENE_{0:D3}", number);

    // The parts the game plays one after another: from the first, each one streaming the next (150 frames or more), all of the cutscene's
    // frames and tracks. Parts the game never gets to are left out, a cutscene whose parts don't join is
    private static List<Byte[]>? Join(Int32 number, SortedDictionary<Int32, Byte[]> files)
    {
        var parts = new List<Byte[]>();
        TwinCutscene? first = null;
        for (var part = 0; files.TryGetValue(part, out var bytes); part++)
        {
            TwinCutscene read;
            try
            {
                read = TwinCutscene.FromBytes(bytes);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                Log.WriteLine($"{FileOf(number, part)} doesn't read ({ex.Message}): cutscene {number} is left out", Log.LogType.Warning);
                return null;
            }

            first ??= read;
            if (read.Frames != first.Frames || read.InstanceTracks.Count != first.InstanceTracks.Count || read.Camera.Shots.Count != first.Camera.Shots.Count)
            {
                Log.WriteLine($"{FileOf(number, part)} isn't a part of the cutscene {FileOf(number, 0)} begins (its frames or tracks differ): cutscene {number} is left out", Log.LogType.Warning);
                return null;
            }

            parts.Add(bytes);
            if (!read.StreamsNextPart || part * TwinCutscene.PartLength + read.PartFrames >= read.Frames)
            {
                break;
            }
        }

        if (first == null)
        {
            Log.WriteLine($"{TwinCutscene.Folder} has parts of cutscene {number} but not its first, {TwinCutscene.FileName(number, 0)}: it's left out", Log.LogType.Warning);
            return null;
        }

        if (first.Frames == 0)
        {
            Log.WriteLine($"{FileOf(number, 0)} is a cutscene of no frames: it's left out", Log.LogType.Warning);
            return null;
        }

        var unread = files.Keys.Where(part => part >= parts.Count).ToList();
        if (unread.Count > 0)
        {
            Log.WriteLine($"The game never plays part {string.Join(", ", unread)} of cutscene {number}, which ends before: left out of it", Log.LogType.Warning);
        }

        return parts;
    }

    private static string FileOf(Int32 number, Int32 part) => $"{TwinCutscene.Folder}\\{TwinCutscene.FileName(number, part)}";

    // The graphs an object runs: the ones it lists, starts with its slots, its trigger messages and its starters, and their states' children
    private static HashSet<UInt32> GraphsRunBy(ITwinObject gameObject, IReadOnlyDictionary<UInt32, ITwinBehaviourGraph> graphs, IReadOnlyDictionary<UInt32, UInt32> startedGraphs)
    {
        UInt32 GraphOf(UInt32 id) => startedGraphs.TryGetValue(id, out var graph) ? graph : id;

        var listed = gameObject.RefBehaviours.Concat(gameObject.BehaviourSlots).Concat(gameObject.TriggerBehaviours.Select(message => message.Starter))
            .Select(id => GraphOf(id)).ToList();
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

    private static List<Int32> WordsOf(ITwinBehaviourGraph graph)
    {
        return WordsOf(graph.ScriptStates.SelectMany(state => state.Bodies).SelectMany(body => body.Commands));
    }

    private static List<Int32> WordsOf(IEnumerable<ITwinBehaviourCommand> commands)
    {
        return commands.Where(command => command.CommandIndex == QueueObjectVideo && command.Arguments.Count > 0).Select(command => unchecked((Int32)command.Arguments[0])).ToList();
    }
}

/// <summary>
/// A script of a chunk queuing a cutscene: the chunk's path, the script's name, the object running it (its name and the asset it became,
/// none when no object of the chunk runs it) and QueueObjectVideo's word
/// </summary>
internal sealed record CutsceneQueue(string ChunkPath, string Script, string? ObjectName, LabURI? Object, Int32 Word)
{
    public string Describe() => ObjectName == null ? $"{Script} of {ChunkPath}" : $"{Script} of {ObjectName} in {ChunkPath}";
}

/// <summary>
/// What the disc has of a cutscene until it's written: its number, its parts' files in their order and the first script queuing it
/// </summary>
internal sealed class UnpackedCutscene(Int32 number, IReadOnlyList<Byte[]> parts, CutsceneQueue? queue)
{
    public Int32 Number { get; } = number;
    public IReadOnlyList<Byte[]> Parts { get; } = parts;
    public CutsceneQueue? Queue { get; private set; } = queue;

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
