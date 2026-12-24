using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.Util;

namespace TT_Lab.Assets;

/// <summary>
/// What a change of the project's files did to them, taken back when it fails (<see cref="Rollback"/>) or later (a replace undone): files
/// moved, files and folders made, and files written over, deleted or made by a write with what they were before it
/// (<see cref="Overwrite"/>). Once it's done, what every file it touched is (<see cref="Seal"/>) tells whether anything changed them since
/// (<see cref="ChangedSince"/>). It can be kept in a folder of its own and read back (<see cref="Persist"/>, <see cref="Load"/>), its paths
/// relative to the project's folder so the project can move meanwhile
/// </summary>
internal sealed class FileJournal
{
    private const string ManifestName = "journal.json";
    private const string BeforeFolder = "before";

    private readonly List<(string From, string To, bool IsDirectory)> _moves = [];
    private readonly List<string> _createdDirectories = [];
    private readonly List<string> _createdFiles = [];
    // A file's bytes before the journal's first write of it, none for a file that wasn't there: held while the journal is made, read from
    // where a kept journal has them when it's taken back
    private readonly List<Written> _overwritten = [];
    private readonly HashSet<string> _overwrittenPaths = new(AssetFileStamps.PathComparer);
    private readonly List<FileState> _after = [];
    // What it did in the order it did it, by the list and the place in it: taken back the other way round, a file written before its folder
    // moved goes back once the folder did
    private readonly List<(Step Kind, int Index)> _steps = [];

    private enum Step
    {
        Written,
        Created,
        Moved,
    }

    private sealed record Written(string Path, bool Existed, byte[]? Bytes, string? KeptAt)
    {
        public byte[] Before => Bytes ?? File.ReadAllBytes(KeptAt!);
    }

    /// <summary>
    /// What a file is after the change: none for one that isn't there
    /// </summary>
    internal sealed record FileState(string Path, long Length, long Ticks, string? Sha256)
    {
        public static FileState Of(string path)
        {
            var file = new FileInfo(path);
            return file.Exists ? new FileState(path, file.Length, file.LastWriteTimeUtc.Ticks, FileListing.Sha256OfFile(path)) : new FileState(path, -1, 0, null);
        }

        // The same file: no other length, and the same bytes, which going by the time takes a file of the same write time to have
        public bool Holds(bool byTime)
        {
            var file = new FileInfo(Path);
            if (!file.Exists || Sha256 == null)
            {
                return !file.Exists && Sha256 == null;
            }

            return file.Length == Length && (byTime && file.LastWriteTimeUtc.Ticks == Ticks || FileListing.Sha256OfFile(Path) == Sha256);
        }
    }

    /// <summary>
    /// The files the journal wrote, made or moved to, as they were once it was sealed
    /// </summary>
    public IReadOnlyList<FileState> After => _after;

    public bool IsEmpty => _moves.Count == 0 && _createdDirectories.Count == 0 && _createdFiles.Count == 0 && _overwritten.Count == 0;

    public void CreateDirectory(string path)
    {
        var missing = new Stack<string>();
        for (var directory = path; !string.IsNullOrEmpty(directory) && !Directory.Exists(directory); directory = Path.GetDirectoryName(directory))
        {
            missing.Push(directory);
        }

        while (missing.Count > 0)
        {
            var directory = missing.Pop();
            WriteGuard.CheckReadOnly(directory);
            Directory.CreateDirectory(directory);
            _createdDirectories.Add(directory);
        }
    }

    // Nothing moves into or out of a read-only package, in legacy mode what moves out of the game's packages is recorded
    public void MoveDirectory(string from, string to)
    {
        WriteGuard.CheckReadOnly(from);
        WriteGuard.CheckReadOnly(to);
        CreateDirectory(Path.GetDirectoryName(to)!);
        Directory.Move(from, to);
        AddMove(from, to, true);
    }

    public void MoveFile(string from, string to)
    {
        using var leaving = WriteGuard.Check(from);
        using var arriving = WriteGuard.Check(to);
        CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to);
        AddMove(from, to, false);
    }

    private void AddMove(string from, string to, bool isDirectory)
    {
        _moves.Add((from, to, isDirectory));
        _steps.Add((Step.Moved, _moves.Count - 1));
    }

    public void Created(string file)
    {
        _createdFiles.Add(file);
        _steps.Add((Step.Created, _createdFiles.Count - 1));
    }

    /// <summary>
    /// Keeps what the file is before it's first written, deleted or made, by whatever writes it: taking the journal back puts it back
    /// </summary>
    public void Overwrite(string path)
    {
        path = Path.GetFullPath(path);
        if (_overwrittenPaths.Add(path))
        {
            var existed = File.Exists(path);
            _overwritten.Add(new Written(path, existed, existed ? File.ReadAllBytes(path) : null, null));
            _steps.Add((Step.Written, _overwritten.Count - 1));
        }
    }

    /// <summary>
    /// Writes the file the way TT Lab writes its own (the write guard asked, its stamp recorded, the link index told), what it was kept first
    /// </summary>
    public void WriteBytes(string path, byte[] bytes)
    {
        Overwrite(path);
        CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using (WriteGuard.Check(path))
        {
            AtomicFile.WriteAllBytes(path, bytes);
        }

        Chunks.ChunkFiles.Forget(path);
        AssetFileStamps.Record(path);
        LinkIndex.Written(path);
    }

    public void WriteText(string path, string text, bool bom) => WriteBytes(path, Encode(text, bom));

    private static byte[] Encode(string text, bool bom) => new UTF8Encoding(bom).GetPreamble().Concat(new UTF8Encoding(false).GetBytes(text)).ToArray();

    /// <summary>
    /// Deletes the file the way TT Lab deletes its own, what it was kept first
    /// </summary>
    public void Delete(string path)
    {
        Overwrite(path);
        if (!File.Exists(path))
        {
            return;
        }

        using (WriteGuard.Check(path))
        {
            File.Delete(path);
        }

        Chunks.ChunkFiles.Forget(path);
        AssetFileStamps.RecordDeleted(path);
        LinkIndex.Written(path);
    }

    /// <summary>
    /// Keeps what saving the asset writes before it's saved: its metadata file, where its folder is whatever its case, and with the data its
    /// data file and sidecars; for a game's asset saved into the project's override of it, the override's file and data file
    /// (<see cref="KeepOverrideOf"/>)
    /// </summary>
    public void KeepSaveOf(IAsset asset, bool withData)
    {
        if (OverrideWriter.Takes(asset))
        {
            KeepOverrideOf(asset);
            return;
        }

        if (asset is SerializableAsset { IsEmbedded: true } embedded)
        {
            Overwrite(embedded.MetadataFile);
            return;
        }

        var folder = DirectoryCase.Resolve(asset.FullPath);
        Overwrite(Path.Combine(folder, $"{asset.Name}.json"));
        if (withData)
        {
            Overwrite(Path.Combine(folder, asset.Data));
            foreach (var extension in asset.SidecarExtensions)
            {
                Overwrite(Path.Combine(folder, $"{asset.Name}{extension}"));
            }
        }
    }

    /// <summary>
    /// Keeps the project's override of the game's asset and its data file before the writer writes them, there or not, in the folder the
    /// writer writes them in (a folder named in another case when there's one), the folder made through the journal
    /// </summary>
    public void KeepOverrideOf(IAsset asset)
    {
        var store = ProjectContext.Current?.Overrides ?? throw new InvalidOperationException($"{asset.Alias}'s override can't be kept without a project");
        var own = store.ProjectOverrideOf(asset);
        var path = own?.FilePath ?? OverrideStore.PathOf(store.Layers.Last(layer => layer.IsWritable), asset);
        path = Path.Combine(DirectoryCase.Resolve(Path.GetDirectoryName(path)!), Path.GetFileName(path));
        CreateDirectory(Path.GetDirectoryName(path)!);
        Overwrite(path);
        if (asset is not SerializableAsset { IsEmbedded: true })
        {
            Overwrite(own?.ReplacementPath ?? Path.Combine(Path.GetDirectoryName(path)!, asset.Data));
        }
    }

    /// <summary>
    /// Every path the journal took a file to or wrote, what it holds now: what a later change of them is told by
    /// </summary>
    public void Seal()
    {
        _after.Clear();
        var paths = new List<string>();
        paths.AddRange(_overwritten.Select(written => written.Path));
        paths.AddRange(_createdFiles.Select(Path.GetFullPath));
        paths.AddRange(_moves.Where(move => !move.IsDirectory).Select(move => Path.GetFullPath(move.To)));
        foreach (var path in paths.Distinct(AssetFileStamps.PathComparer))
        {
            _after.Add(FileState.Of(path));
        }
    }

    /// <summary>
    /// The files that aren't what sealing the journal found any more. Going by the time doesn't read the ones of the same length and write
    /// time, for a menu: one written again in the same tick of the file system's clock with as many bytes isn't told
    /// </summary>
    public IReadOnlyList<string> ChangedSince(bool byTime = false) => _after.Where(state => !state.Holds(byTime)).Select(state => state.Path).ToList();

    /// <summary>
    /// Takes back what the journal did, the last first: written files get their bytes back (the ones that weren't there go), made files go
    /// and moves go back, then made folders go while they're empty. What can't be put back is logged and the rest goes on
    /// </summary>
    public void Rollback()
    {
        foreach (var (kind, index) in Enumerable.Reverse(_steps))
        {
            switch (kind)
            {
                case Step.Written:
                    PutBack(_overwritten[index]);
                    break;
                case Step.Created:
                {
                    var file = _createdFiles[index];
                    TryUndo(() => File.Delete(file), file);
                    break;
                }
                case Step.Moved:
                {
                    var (from, to, isDirectory) = _moves[index];
                    TryUndo(() =>
                    {
                        if (isDirectory)
                        {
                            Directory.Move(to, from);
                        }
                        else
                        {
                            File.Move(to, from);
                        }
                    }, to);
                    break;
                }
            }
        }

        foreach (var directory in Enumerable.Reverse(_createdDirectories))
        {
            TryUndo(() =>
            {
                if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory);
                }
            }, directory);
        }
    }

    private static void PutBack(Written written)
    {
        var path = written.Path;
        TryUndo(() =>
        {
            if (!written.Existed)
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                AtomicFile.WriteAllBytes(path, written.Before);
            }

            Chunks.ChunkFiles.Forget(path);
            AssetFileStamps.Record(path);
            LinkIndex.Written(path);
        }, path);
    }

    /// <summary>
    /// The override files it wrote, made or moved: what's read again once it's done or taken back (<see cref="OverrideStore.ReadRewritten"/>)
    /// </summary>
    public IReadOnlyCollection<string> OverrideFiles => Paths.Where(path => path.EndsWith(OverrideFile.Extension, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>
    /// Every file and folder the journal knows of: what was written, made and moved
    /// </summary>
    public IEnumerable<string> Paths => _overwritten.Select(written => written.Path).Concat(_createdFiles).Concat(_moves.SelectMany(move => new[] { move.From, move.To }))
        .Concat(_createdDirectories);

    private static void TryUndo(Action undo, string path)
    {
        try
        {
            undo();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"Couldn't put {path} back: {exception.Message}", Log.LogType.Error);
        }
    }

    /// <summary>
    /// Keeps the journal in the folder in place of what's there: its manifest and the bytes written over, paths relative to the root
    /// </summary>
    public void Persist(string folder, string root)
    {
        var temporary = $"{Path.TrimEndingDirectorySeparator(folder)}.writing";
        if (Directory.Exists(temporary))
        {
            Directory.Delete(temporary, true);
        }

        Directory.CreateDirectory(Path.Combine(temporary, BeforeFolder));
        var manifest = new Manifest();
        for (var i = 0; i < _overwritten.Count; i++)
        {
            var written = _overwritten[i];
            string? kept = null;
            if (written.Existed)
            {
                kept = $"{i:D5}.bin";
                File.WriteAllBytes(Path.Combine(temporary, BeforeFolder, kept), written.Before);
            }

            manifest.Overwritten.Add(new ManifestFile { Path = Relative(root, written.Path), Before = kept });
        }

        manifest.Created.AddRange(_createdFiles.Select(file => Relative(root, file)));
        manifest.Directories.AddRange(_createdDirectories.Select(directory => Relative(root, directory)));
        manifest.Moves.AddRange(_moves.Select(move => new ManifestMove { From = Relative(root, move.From), To = Relative(root, move.To), IsDirectory = move.IsDirectory }));
        manifest.Steps.AddRange(_steps.Select(step => new ManifestStep { Kind = step.Kind.ToString(), Index = step.Index }));
        manifest.After.AddRange(_after.Select(state => new ManifestState { Path = Relative(root, state.Path), Length = state.Length, Ticks = state.Ticks, Sha256 = state.Sha256 }));
        File.WriteAllText(Path.Combine(temporary, ManifestName), JsonConvert.SerializeObject(manifest, Formatting.Indented));
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }

        Directory.Move(temporary, folder);
    }

    /// <summary>
    /// The journal kept in the folder, none when there's none or it doesn't read
    /// </summary>
    public static FileJournal? Load(string folder, string root)
    {
        var path = Path.Combine(folder, ManifestName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var manifest = JsonConvert.DeserializeObject<Manifest>(File.ReadAllText(path)) ?? throw new InvalidDataException("The journal is empty");
            var journal = new FileJournal();
            foreach (var file in manifest.Overwritten)
            {
                var full = Full(root, file.Path);
                var kept = file.Before == null ? null : Path.Combine(folder, BeforeFolder, Path.GetFileName(file.Before));
                if (kept != null && !File.Exists(kept))
                {
                    throw new InvalidDataException($"The journal lost what {file.Path} was");
                }

                journal._overwrittenPaths.Add(full);
                journal._overwritten.Add(new Written(full, kept != null, null, kept));
            }

            journal._createdFiles.AddRange(manifest.Created.Select(file => Full(root, file)));
            journal._createdDirectories.AddRange(manifest.Directories.Select(directory => Full(root, directory)));
            journal._moves.AddRange(manifest.Moves.Select(move => (Full(root, move.From), Full(root, move.To), move.IsDirectory)));
            journal._after.AddRange(manifest.After.Select(state => new FileState(Full(root, state.Path), state.Length, state.Ticks, state.Sha256)));
            journal._steps.AddRange(StepsOf(manifest, journal));
            return journal;
        }
        catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Log.WriteLine($"The journal in {folder} couldn't be read: {exception.Message}", Log.LogType.Warning);
            return null;
        }
    }

    // The steps in the order they were made, every one of them once
    private static List<(Step Kind, int Index)> StepsOf(Manifest manifest, FileJournal journal)
    {
        var steps = new List<(Step Kind, int Index)>();
        foreach (var step in manifest.Steps)
        {
            var made = Enum.TryParse<Step>(step.Kind, out var kind) && Enum.IsDefined(kind) ? kind switch
            {
                Step.Written => journal._overwritten.Count,
                Step.Created => journal._createdFiles.Count,
                _ => journal._moves.Count
            } : 0;
            if (step.Index < 0 || step.Index >= made)
            {
                throw new InvalidDataException($"The journal has a step {step.Kind} {step.Index} it didn't make");
            }

            steps.Add((kind, step.Index));
        }

        if (steps.Distinct().Count() != steps.Count || steps.Count != journal._overwritten.Count + journal._createdFiles.Count + journal._moves.Count)
        {
            throw new InvalidDataException("The journal's steps aren't the ones it made");
        }

        return steps;
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, Path.GetFullPath(path)).Replace('\\', '/');

    // A path that leads out of the root is no journal's
    private static string Full(string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(top, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidDataException($"The journal names {relative}, which isn't in the project");
        }

        return full;
    }

    private sealed class Manifest
    {
        public List<ManifestFile> Overwritten { get; set; } = [];
        public List<string> Created { get; set; } = [];
        public List<string> Directories { get; set; } = [];
        public List<ManifestMove> Moves { get; set; } = [];
        public List<ManifestState> After { get; set; } = [];
        public List<ManifestStep> Steps { get; set; } = [];
    }

    private sealed class ManifestStep
    {
        public string Kind { get; set; } = string.Empty;
        public int Index { get; set; }
    }

    private sealed class ManifestFile
    {
        public string Path { get; set; } = string.Empty;
        public string? Before { get; set; }
    }

    private sealed class ManifestMove
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public bool IsDirectory { get; set; }
    }

    private sealed class ManifestState
    {
        public string Path { get; set; } = string.Empty;
        public long Length { get; set; }
        public long Ticks { get; set; }
        public string? Sha256 { get; set; }
    }
}
