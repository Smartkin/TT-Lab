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
    private readonly List<IAsset> _made;
    private readonly Dictionary<string, IAsset> _madeByUri;
    private readonly List<IAsset> _unknown = [];
    private readonly List<LevelSource> _levels;
    // The game's languages by their numbers, none when its executable isn't there
    private readonly IReadOnlyList<string> _languages;
    // What every model draws with, by its URI
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _modelMaterials = new(StringComparer.Ordinal);
    // The paths spoken sounds are linked by
    private readonly Lazy<HashSet<string>> _spoken;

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
        _spoken = new Lazy<HashSet<string>>(() => _made!.Where(asset => PcKinds.LanguageOf(asset.GetType()) != null).Select(asset => LinkPath(asset.URI, null)).OfType<string>().ToHashSet(StringComparer.Ordinal));
        try
        {
            var all = AssetsOf();
            _levels = LevelsOf(all);
            _made = MadeOf(all);
            _madeByUri = _made.ToDictionary(asset => (string)asset.URI, StringComparer.Ordinal);
        }
        catch
        {
            _store.Dispose();
            throw;
        }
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
        foreach (var sequence in _made.OfType<BehaviourCommandsSequence>())
        {
            foreach (var (pack, link) in sequence.BehaviourGraphLinks)
            {
                _commandPacks[link] = (sequence.URI, pack);
            }
        }

        ListLevels();
        ReadModels();
        TakeDefaults();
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
        var levels = MakeLevels();
        return Finish(levels);
    }

    // What the port gets of the project: no bookkeeping or what lives in other assets' files, the enabled packages like a build, the PS2 version alone, in
    // the order of their URIs
    private List<IAsset> AssetsOf()
    {
        var packages = _assets.GetAllAssetsOf<Package>();
        if (packages.FirstOrDefault(package => PcFormat.IsReserved(package.Name)) is { } reserved)
        {
            throw new InvalidOperationException($"The package {reserved.Name} is named like a folder of the PC port's, give it another name");
        }

        var enabled = packages.ToDictionary(package => package.URI, package => package.Enabled);
        var assets = _assets.GetAssets().Where(asset => !asset.IsInternal && !PcKinds.IsNeverMade(asset.GetType()) && enabled.GetValueOrDefault(asset.Package)).ToList();
        var kept = assets.Where(asset => _source.Project.VersionOf(asset) == GamePlatform.PS2).DistinctBy(asset => (string)asset.URI, StringComparer.Ordinal)
            .OrderBy(asset => (string)asset.URI, StringComparer.Ordinal).ToList();
        if (kept.Count < assets.Count)
        {
            Log.WriteLine($"{assets.Count - kept.Count} assets of the Xbox version are left out, only the PS2 version is converted");
        }

        _unknown.AddRange(kept.Where(asset => !PcKinds.Knows(asset.GetType())));
        foreach (var type in _unknown.Select(asset => asset.GetType()).Distinct())
        {
            Warn($"{TypeKeys.KeyOf(type)} assets aren't converted, the port has no format for what only a plugin knows");
        }

        return kept.Where(asset => PcKinds.Knows(asset.GetType())).ToList();
    }

    // What gets entries: not the levels, what's in their files, nor what pictures and fonts are made of
    private List<IAsset> MadeOf(List<IAsset> assets)
    {
        var parts = PartsOfPictures(assets);
        var defaults = _levels.Where(level => level.IsDefault).ToList();
        return assets.Where(asset => !PcKinds.IsLevels(asset.GetType()) && !parts.Contains(asset.URI) &&
                                     !(LevelDocuments.IsElement(asset) && !defaults.Any(level => level.Chunk.Owns(asset)))).ToList();
    }

    // The textures and materials pictures, fonts and single textures are put together of, which are in their PNGs and JSON. What something else uses too has
    // its entries like any other
    private HashSet<LabURI> PartsOfPictures(List<IAsset> assets)
    {
        var read = new ConcurrentBag<HashSet<LabURI>>();
        Parallel.ForEach(assets.Where(IsPicture), new ParallelOptions { CancellationToken = _cancel }, picture =>
        {
            using var scope = new AssetDataScope { IsDryRead = true };
            try
            {
                read.Add(PictureDocuments.PartsOf(picture));
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Told as the picture's own failure once it's made
                Log.WriteLine($"{picture.URI}'s parts can't be read: {exception.Message}", Log.LogType.Warning);
            }
        });

        var parts = read.SelectMany(set => set).ToHashSet();
        var used = assets.Where(asset => !IsPicture(asset) && !parts.Contains(asset.URI)).SelectMany(asset => asset.References)
            .Concat(_levels.SelectMany(level => level.Chunk.Overrides).SelectMany(own => own.GetLinkedAssets()));
        var pending = new Stack<LabURI>(used.Where(parts.Contains));
        while (pending.TryPop(out var uri))
        {
            if (parts.Remove(uri))
            {
                foreach (var link in _assets.GetAsset(uri).References.Where(parts.Contains))
                {
                    pending.Push(link);
                }
            }
        }

        return parts;
    }

    private static bool IsPicture(IAsset asset) => asset is PSM or Font or PTC;

    // The levels by their paths, which the game finds them by: a build writes the first chunk of one
    private List<LevelSource> LevelsOf(IEnumerable<IAsset> assets)
    {
        var levels = new List<LevelSource>();
        foreach (var path in assets.OfType<LevelChunk>().Select(chunk => new LevelSource(chunk)).GroupBy(level => level.Path, StringComparer.OrdinalIgnoreCase))
        {
            var level = path.OrderBy(level => Origin.Of(level.Chunk.URI)).First();
            levels.Add(level);
            foreach (var other in path.Where(other => other != level))
            {
                Warn($"{other.Chunk.URI} is at the path of {level.Chunk.URI}, the game has one level at a path: it's left out");
            }
        }

        return levels.OrderBy(level => level.Path, StringComparer.Ordinal).ToList();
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
    private void Assign(string kind, IReadOnlyList<AssetContent> contents, Func<AssetContent, IReadOnlyList<string>>? links = null)
    {
        _book.Assign(contents, PcKinds.IsShared(kind), _paths);
        foreach (var content in contents)
        {
            SetEntry(_paths[content.Uri, content.Level]!, kind, content.Content, links?.Invoke(content));
        }
    }

    private AssetContent ContentOf(IAsset asset, string? level, Content content, string kind, string extension)
    {
        return new AssetContent(asset.URI, level, content, kind, EntryNames.StemOf(asset, kind, LanguageOf(asset)), extension, Origin.Of(asset.URI));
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

        if (_levels.Find(source => source.Chunk.URI == uri) is { } target)
        {
            return target.File;
        }

        Warn($"{holder} links {uri}, which isn't in the package: the link is left empty");
        return JValue.CreateNull();
    }

    // The path a link has: a spoken sound's leaves the language out
    private string? LinkPath(string uri, string? level)
    {
        var path = _paths[uri, level];
        return path != null && _madeByUri.TryGetValue(uri, out var asset) && LanguageOf(asset) is { } language ? EntryNames.WithoutLanguage(path, language) : path;
    }

    private IEnumerable<LevelSource> LevelsWith(LabURI uri) => _levels.Where(level => level.Has(uri));

    private PcPackage Finish(IReadOnlyDictionary<string, Content> levels)
    {
        Report("Writing the index", 0.97);
        var index = MakeIndex(levels);
        Check(index, levels);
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
            Unknown = _unknown
        };
    }
}
