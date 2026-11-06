using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;
using TT_Lab.Project.Links;
using TT_Lab.Util;

namespace TT_Lab.Assets.Chunks;

/// <summary>
/// A chunk's JSON file as the project reads and writes it, one of it per file (<see cref="ChunkFiles.At"/>): its text taken apart once
/// (<see cref="ChunkDocument"/>) for as long as the file stays the same and something uses it, its elements handed out and taken in
/// </summary>
/// <remarks>
/// Thread-safe: chunks build in parallel, a project's assets are written in parallel. What's changed is written at once, or when the batch on
/// the flow ends (<see cref="ChunkWriteBatch"/>), and read as it is meanwhile whoever reads it. Nothing is kept of a chunk once it's let go of
/// but what the garbage collector hasn't taken yet: a project's chunks parsed for the whole session is what keeping them in one file each
/// shouldn't cost
/// </remarks>
internal sealed class ChunkJsonFile(ChunkFiles files, string path)
{
    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly object _lock = new();
    // What's changed and not written, held for as long as that lasts
    private ChunkDocument? _changed;
    private IAsset? _savedChunk;
    private WeakReference<ChunkDocument>? _kept;
    private long _length = -1;
    private long _ticks;
    private int _keptAt;

    public string Path { get; } = path;

    // The document of what the file is now, none of a file that isn't there. Called in the lock
    private ChunkDocument? Current()
    {
        if (_changed != null)
        {
            return _changed;
        }

        var file = new FileInfo(Path);
        if (!file.Exists)
        {
            _kept = null;
            return null;
        }

        if (_kept != null && file.Length == _length && file.LastWriteTimeUtc.Ticks == _ticks && _kept.TryGetTarget(out var kept))
        {
            if (files.IsDueForKeeping(_keptAt))
            {
                _keptAt = files.Keep(kept);
            }

            return kept;
        }

        var (text, _) = AssetLinks.ReadText(Path, AssetLinks.SharedReading);
        ChunkDocument document;
        try
        {
            document = ChunkDocument.Parse(text);
        }
        catch (InvalidDataException exception)
        {
            throw new InvalidDataException($"{Path} can't be read: {exception.Message}", exception);
        }

        Hold(document, file);
        return document;
    }

    private void Hold(ChunkDocument document, FileInfo file)
    {
        _kept = new WeakReference<ChunkDocument>(document);
        _length = file.Length;
        _ticks = file.LastWriteTimeUtc.Ticks;
        _keptAt = files.Keep(document);
    }

    /// <summary>
    /// Whether it has the chunk's metadata, in the file or waiting to be written
    /// </summary>
    public bool HasHead()
    {
        lock (_lock)
        {
            return Current()?.HasHead == true;
        }
    }

    public ChunkElement? Find(string place)
    {
        lock (_lock)
        {
            return Current()?.Find(place);
        }
    }

    /// <summary>
    /// The chunk's metadata as a JSON object as the file has it and its elements, as they are now: none of a file that isn't there
    /// </summary>
    public (string HeadJson, IReadOnlyList<ChunkElement> Elements)? Contents()
    {
        lock (_lock)
        {
            return Current() is { } document ? (document.HeadJson, [..document.Elements]) : null;
        }
    }

    /// <summary>
    /// Makes the element what's given, written unless it's what the file has: whether it changed
    /// </summary>
    public bool Put(string place, Func<ChunkElement?, ChunkElement> element)
    {
        var changed = false;
        bool isWaiting;
        lock (_lock)
        {
            var document = Current() ?? new ChunkDocument();
            var existing = document.Find(place);
            var made = element(existing);
            if (made != existing)
            {
                document.Put(made);
                _changed = document;
                changed = true;
            }

            isWaiting = _changed != null;
        }

        if (isWaiting)
        {
            Changed();
        }

        return changed;
    }

    /// <summary>
    /// Takes the element out: whether the file had it
    /// </summary>
    public bool Remove(string place)
    {
        bool removed;
        bool isWaiting;
        lock (_lock)
        {
            var document = Current();
            removed = document?.Remove(place) == true;
            if (removed)
            {
                _changed = document;
            }

            isWaiting = _changed != null;
        }

        if (isWaiting)
        {
            Changed();
        }

        return removed;
    }

    /// <summary>
    /// Saves the chunk's metadata, the full list of its resources in it (<see cref="ChunkDocument.SaveChunk"/>)
    /// </summary>
    /// <param name="metadata">The chunk's JSON</param>
    /// <param name="chunk">The chunk, what's recorded of it once the file has other metadata of it (<see cref="LegacyWrites"/>)</param>
    public void SaveChunk(JObject metadata, IAsset chunk)
    {
        lock (_lock)
        {
            var document = Current() ?? new ChunkDocument();
            document.SaveChunk(metadata);
            _changed = document;
            _savedChunk = chunk;
        }

        Changed();
    }

    private void Changed()
    {
        if (ChunkWriteBatch.Current is { } batch)
        {
            batch.Add(this);
        }
        else
        {
            Flush();
        }
    }

    /// <summary>
    /// Writes what's changed, through a file of its own moved into place: a file that doesn't get written whole stays what it was. A file
    /// that has what's written already is left as it is, and what couldn't be written waits for the next save. A file is never written
    /// without the chunk's metadata, which keeps the project from opening: what's saved into a chunk's file that isn't there, of a chunk
    /// that was deleted, goes with a warning
    /// </summary>
    public void Flush()
    {
        lock (_lock)
        {
            if (_changed is not { } document)
            {
                return;
            }

            if (!document.HasHead)
            {
                Log.WriteLine($"What was saved into {Path} is left out: the chunk has no file", Log.LogType.Warning);
                Forget();
                return;
            }

            var text = document.ToText();
            var isSame = File.Exists(Path) && AssetLinks.ReadText(Path, AssetLinks.SharedReading).Text == text;
            if (!isSame)
            {
                // What it's a write of is recorded by what changed of it: every asset of a chunk has its file
                WriteGuard.CheckReadOnly(Path);
                var folder = DirectoryCase.Create(System.IO.Path.GetDirectoryName(Path)!);
                AtomicFile.WriteAllText(System.IO.Path.Combine(folder, System.IO.Path.GetFileName(Path)), text, Utf8);
                AssetFileStamps.Record(Path);
                if (_savedChunk != null && document.ChunkChanged)
                {
                    LegacyWrites.RecordSave(_savedChunk);
                }
            }

            document.NoteWritten();
            _changed = null;
            _savedChunk = null;
            Hold(document, new FileInfo(Path));
            if (isSame)
            {
                return;
            }
        }

        LinkIndex.Written(Path);
    }

    /// <summary>
    /// Something other than this wrote the file, or it went: what's kept of it goes, what was waiting to be written too
    /// </summary>
    public void Forget()
    {
        lock (_lock)
        {
            _changed = null;
            _savedChunk = null;
            _kept = null;
        }
    }
}

/// <summary>
/// The project's chunks' JSON files (<see cref="IProject.ChunkFiles"/>) and the few documents kept alive whatever the garbage collector does
/// </summary>
internal sealed class ChunkFiles
{
    // Builds work on as many chunks as there are cores and read each one's elements one after another
    private const int DocumentsKept = 32;

    private readonly ConcurrentDictionary<string, ChunkJsonFile> _files = new(AssetFileStamps.PathComparer);
    private readonly ChunkDocument?[] _recent = new ChunkDocument?[DocumentsKept];
    private int _next;

    /// <summary>
    /// The file of the path, there or not
    /// </summary>
    public ChunkJsonFile At(string path)
    {
        return _files.GetOrAdd(System.IO.Path.GetFullPath(path), static (full, files) => new ChunkJsonFile(files, full), this);
    }

    /// <summary>
    /// A chunk's file of no project's: a fresh unpack's of the game's packages
    /// </summary>
    public static ChunkJsonFile Elsewhere(string path) => new ChunkFiles().At(path);

    /// <summary>
    /// Whether the path is of a chunk's file the project read or wrote
    /// </summary>
    public bool Knows(string path) => _files.ContainsKey(System.IO.Path.GetFullPath(path));

    // Written over in turn: a document read again and again keeps its place by being kept again before its turn comes
    internal int Keep(ChunkDocument document)
    {
        var at = Interlocked.Increment(ref _next);
        _recent[(int)((uint)at % DocumentsKept)] = document;
        return at;
    }

    internal bool IsDueForKeeping(int keptAt) => Volatile.Read(ref _next) - keptAt > DocumentsKept / 2;

    /// <summary>
    /// The open project's file of the path was written by something else (a move, a link rewritten as text, a file put back): the next read
    /// takes the file. The file's length and time tell it too, unless it's another write as long within a tick of the clock
    /// </summary>
    public static void Forget(string path)
    {
        if (ProjectContext.Current?.ChunkFiles is { } files && files._files.TryGetValue(System.IO.Path.GetFullPath(path), out var file))
        {
            file.Forget();
        }
    }
}

/// <summary>
/// What's saved on the flow until it ends goes into the chunks' files once: saving a chunk's hundreds of resources wrote its file for each, a
/// project's every chunk's. Its files and the overrides of the chunks are written when it's disposed, nested batches by the first one
/// </summary>
internal sealed class ChunkWriteBatch : IDisposable
{
    private static readonly AsyncLocal<ChunkWriteBatch?> Batch = new();

    private readonly ConcurrentDictionary<ChunkJsonFile, byte> _files = new();
    private readonly ConcurrentDictionary<string, IPending> _pending = new(AssetFileStamps.PathComparer);

    private ChunkWriteBatch()
    {
    }

    public static ChunkWriteBatch? Current => Batch.Value;

    /// <summary>
    /// A batch for the flow, none when it's in one already
    /// </summary>
    public static IDisposable? Begin()
    {
        if (Batch.Value != null)
        {
            return null;
        }

        var batch = new ChunkWriteBatch();
        Batch.Value = batch;
        return batch;
    }

    public void Add(ChunkJsonFile file) => _files.TryAdd(file, 0);

    /// <summary>
    /// What's waiting to be written to the file of the path, made the first time it's asked for
    /// </summary>
    public T Pending<T>(string path, Func<T> make) where T : IPending => (T)_pending.GetOrAdd(path, _ => make());

    /// <summary>
    /// What's written when the batch ends
    /// </summary>
    internal interface IPending
    {
        void Write();
    }

    // A file that can't be written leaves the others to be: the first failure is thrown, the others told
    public void Dispose()
    {
        Batch.Value = null;
        Exception? failure = null;
        foreach (var write in _files.Keys.Select(file => (Action)file.Flush).Concat(_pending.Values.Select(pending => (Action)pending.Write)).ToList())
        {
            try
            {
                write();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                if (failure != null)
                {
                    Log.WriteLine(exception.Message, Log.LogType.Error);
                }

                failure ??= exception;
            }
        }

        if (failure != null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
