using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Global;
using TT_Lab.AssetData.Graphics.TlModel;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Global;
using TT_Lab.Assets.Instance;
using TT_Lab.Pc.Documents;
using TT_Lab.Pc.Packaging;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Pc;

// Makes the PC port's package and levels of a project's PS2 version: every different content once, at a path of its own, and the levels saying what
// they use of it. Contents come kind by kind in the order of what links to what, so a link's path is known when what has it is made: an asset is made as
// no level has it, and again as a level does where it has values of its own or links what it has otherwise. Assets are read in parallel, each in a data
// scope that only reads. What goes wrong with one is told and the others go on
internal sealed partial class PcPackager
{
    private const int ProblemsKept = 200;

    private readonly PcPackageSource _source;
    private readonly MemoryGate _gate;
    private readonly IProgress<PcProgress>? _progress;
    private readonly CancellationToken _cancel;
    private readonly AssetManager _assets;
    private readonly ContentStore _store;
    private readonly PackagePaths _paths = new();
    private readonly PathBook _book;
    private readonly ConcurrentDictionary<string, EntryData> _entries = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _problems = new();
    private readonly ConcurrentQueue<string> _warnings = new();
    // Objects' behaviour slots link a pack of a command sequence by a URI of its own, which has no entry: the sequence's has it
    private readonly Dictionary<string, (LabURI Sequence, uint Pack)> _commandPacks = new(StringComparer.Ordinal);
    // Every asset the port can have a file of, whichever package it's in, and the ones that get entries
    private readonly Dictionary<string, IAsset> _known = new(StringComparer.Ordinal);
    private readonly List<IAsset> _made = [];
    private readonly Dictionary<string, IAsset> _madeByUri = new(StringComparer.Ordinal);
    private readonly HashSet<string> _noPath = new(StringComparer.Ordinal);
    private readonly List<LevelSource> _levels = [];
    private readonly Dictionary<string, LevelSource> _levelsByPath = new(StringComparer.Ordinal);
    // The file a link to a chunk leads to: one that's left out is another level's
    private readonly Dictionary<string, string> _levelFiles = new(StringComparer.Ordinal);
    private LevelSource? _default;
    // The game's languages by their numbers, none when its executable isn't there
    private readonly IReadOnlyList<string> _languages;
    // What the startup's files link, whether or not the default chunk has it
    private readonly HashSet<LabURI> _startupLinks = [];
    // What every model draws with, by its URI
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _modelMaterials = new(StringComparer.Ordinal);
    private ConcurrentDictionary<(string Uri, string? Level), DocumentData> _materials = new();
    private readonly ConcurrentQueue<IAsset> _untaken = new();
    private readonly List<IAsset> _unknown = [];
    // Every cutscene's parts by their paths, with the cutscene and its number
    private readonly Dictionary<string, (string Cutscene, uint Number)> _cutsceneParts = new(StringComparer.Ordinal);

    // An entry's kind, what it holds and the entries it's drawn or played with
    private sealed record EntryData(string Kind, Content Content, IReadOnlyList<string> Links);

    private PcPackager(PcPackageSource source, MemoryGate gate, IProgress<PcProgress>? progress, CancellationToken cancel)
    {
        _source = source;
        _gate = gate;
        _progress = progress;
        _cancel = cancel;
        _assets = source.Project.AssetManager;
        _store = new ContentStore(source.SpoolFile);
        _book = new PathBook(source.Base);
        _languages = (source.Tables?["Languages"] as JArray)?.Values<string>().OfType<string>().ToList() ?? [];
    }

    // Runs on the caller's thread with parallel work, the build's IDs (ModIds) used by the caller
    public static PcPackage Make(PcPackageSource source, MemoryGate gate, IProgress<PcProgress>? progress = null, CancellationToken cancel = default)
    {
        var packager = new PcPackager(source, gate, progress, cancel);
        try
        {
            return packager.Make();
        }
        catch
        {
            packager._store.Dispose();
            throw;
        }
    }

    private PcPackage Make()
    {
        FindAssets();
        ListLevels();
        ReadFrontEnd();
        ReadModels();
        TakeDefaults();
        ReadMaterials();
        LeaveOutPictureParts();
        TellUntaken();
        foreach (var sequence in _made.OfType<BehaviourCommandsSequence>())
        {
            foreach (var (pack, link) in sequence.BehaviourGraphLinks)
            {
                _commandPacks[link] = (sequence.URI, pack);
            }
        }

        MakeTextures();
        MakeSounds();
        MakeMaterials();
        MakeDiscFiles();
        MakeSurfaces();
        MakeModels();
        MakeSceneries();
        MakeScripts();
        MakeObjects();
        MakeOtherDocuments();
        MakeRawItems();
        MakeCutscenes();
        var levels = MakeLevels();
        return Finish(levels);
    }

    private static IReadOnlyList<string> Kept(IReadOnlyList<string> problems)
    {
        return problems.Count <= ProblemsKept ? problems : [..problems.Take(ProblemsKept), $"{problems.Count - ProblemsKept} more"];
    }

    private void Warn(string warning)
    {
        Log.WriteLine(warning, Log.LogType.Warning);
        _warnings.Enqueue(warning);
    }

    private void Problem(string problem, Exception? exception = null)
    {
        _problems.Enqueue(problem);
        Log.WriteLine(exception == null ? problem : $"{problem}\n{exception}", Log.LogType.Debug);
    }

    // Work of every item on many threads, each in a data scope that only reads. The share of the whole the work is of the progress
    private void ForEach<T>(IReadOnlyList<T> items, string what, double from, double to, Func<T, string> nameOf, Action<T> work)
    {
        var done = 0;
        Report(what, from);
        var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = _cancel };
        Parallel.ForEach(Partitioner.Create(items, EnumerablePartitionerOptions.NoBuffering), options, item =>
        {
            _gate.Enter();
            try
            {
                _cancel.ThrowIfCancellationRequested();
                using var scope = new AssetDataScope { IsDryRead = true };
                work(item);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Problem($"{nameOf(item)}: {exception.Message}", exception);
            }
            finally
            {
                _gate.Exit();
            }

            var finished = Interlocked.Increment(ref done);
            if (finished % 32 == 0 || finished == items.Count)
            {
                Report($"{what}: {finished} of {items.Count}", from + (to - from) * finished / items.Count);
            }
        });
    }

    private void Report(string message, double fraction) => _progress?.Report(new PcProgress(message, fraction));

    private Content Add(byte[] bytes, bool deflate = true) => _store.Add(bytes, deflate);

    private Content AddJson(JToken json) => Add(JsonDocuments.Bytes(json));

    // An entry of a path, the same however often it's made
    private void SetEntry(string path, string kind, Content content, IReadOnlyList<string>? links = null)
    {
        _entries[path] = new EntryData(kind, content, links ?? []);
    }

    // The paths of contents of a kind, then their entries. links gives what an asset as a level has it links, by paths
    private void Assign(string kind, IReadOnlyList<AssetContent> contents, Func<AssetContent, IReadOnlyList<string>>? links = null, IBasePaths? over = null)
    {
        _book.Assign(contents, PcKinds.IsShared(kind), _paths, over);
        foreach (var content in contents)
        {
            SetEntry(_paths[content.Uri, content.Level]!, kind, content.Content, links?.Invoke(content));
        }
    }

    private AssetContent ContentOf(IAsset asset, string? level, Content content, string kind, string extension)
    {
        var made = new AssetContent(asset.URI, level, content, kind, EntryNames.StemOf(asset, kind), extension, Origin.Of(asset.URI));
        return kind == PcKinds.Behaviour ? made with { Beside = path => [PcKinds.StarterPathOf(path)] } : made;
    }

    // The folder of a spoken sound's language, what the game calls it: English is the release's only language, when it has another name (American)
    private string? LanguageOf(IAsset asset)
    {
        var language = PcKinds.LanguageOf(asset.GetType());
        return language == PcKinds.English && _languages.Count > 0 && !_languages.Contains(language) ? _languages[0] : language;
    }

    // A link as a level's entries and files have it: the entry's path, null for none, a pack of a command sequence, a level's file
    private JToken Link(LabURI uri, string? level, string holder)
    {
        if (uri == LabURI.Empty || uri.IsBuiltIn())
        {
            return JValue.CreateNull();
        }

        if (_commandPacks.TryGetValue(uri, out var pack))
        {
            return new JObject { ["Sequence"] = _paths[pack.Sequence, level], ["Pack"] = pack.Pack };
        }

        if (LinkPath(uri, level) is { } path)
        {
            return path;
        }

        if (_levelFiles.TryGetValue(uri, out var file))
        {
            return file;
        }

        Warn($"{holder} links {uri}, which isn't in the package: the link is left empty");
        return JValue.CreateNull();
    }

    // The path a link has: the level's own version of what it links, and a spoken sound's leaves the language out
    private string? LinkPath(string uri, string? level)
    {
        var linked = VersionIn(uri, level);
        return _spokenUnits.TryGetValue(linked, out var unit) ? _spokenPaths[unit, level] : _paths[linked, level];
    }

    // What a link leads to in a level: the level's own of the type and ID when it lists one (LevelChunk.ItemVersions), like a build's
    private string VersionIn(string uri, string? level)
    {
        return level != null && _levelsByPath.TryGetValue(level, out var source) && _known.TryGetValue(uri, out var asset) ? source.ItemOf(asset) : uri;
    }

    private IEnumerable<LevelSource> LevelsWith(LabURI uri) => _levels.Where(level => IsIn(level, uri));

    private bool IsIn(LevelSource level, LabURI uri) => level.Has(uri) || level.IsDefault && _startupLinks.Contains(uri);

    private PcPackage Finish(IReadOnlyDictionary<string, Content> levels)
    {
        Report("Writing the index", 0.97);
        var index = MakeIndex(levels);
        Check(levels);
        var entries = _entries.ToDictionary(entry => entry.Key, entry => entry.Value.Content, StringComparer.Ordinal);
        if (_source.Tables != null)
        {
            entries[PcFormat.TablesEntry] = AddJson(_source.Tables);
        }

        entries[PcFormat.IndexEntry] = AddJson(index.ToJson());
        var counts = _entries.Values.GroupBy(entry => entry.Kind).ToDictionary(kind => kind.Key, kind => kind.Count(), StringComparer.Ordinal);
        counts["Level"] = levels.Count;
        return new PcPackage
        {
            Store = _store,
            Index = index,
            Entries = entries,
            Levels = levels,
            Counts = counts,
            Problems = Kept(_problems.Order(StringComparer.Ordinal).ToList()),
            Warnings = _warnings.Distinct().Order(StringComparer.Ordinal).ToList(),
            Unknown = _unknown,
            Untaken = _untaken.DistinctBy(model => (string)model.URI).OrderBy(model => (string)model.URI, StringComparer.Ordinal).ToList()
        };
    }
}
