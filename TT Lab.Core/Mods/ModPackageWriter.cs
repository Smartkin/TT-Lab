using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace TT_Lab.Mods;

// Writes a mod package: manifest.json first, then the files added, each where the manifest's layout has a place for it (ModPackageLayout),
// PNGs stored as they are (they're compressed already), every entry dated when the mod was exported, so the same mod is the same bytes.
// Finish checks the entries the way opening the package does (ModPackageLayout.Check: every file the manifest needs, named exactly); a
// package written without them isn't one TT Lab opens
internal sealed class ModPackageWriter : IDisposable
{
    private static readonly DateTimeOffset EarliestZipTime = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset LatestZipTime = new(2107, 12, 31, 0, 0, 0, TimeSpan.Zero);

    private readonly ModManifest _manifest;
    private readonly ZipArchive _zip;
    private readonly DateTimeOffset _time;
    // Names differing only in their case are one file on Windows: the second is refused as it's added
    private readonly HashSet<string> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _written = [];
    private bool _finished;

    public ModPackageWriter(Stream output, ModManifest manifest, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(manifest);
        var problems = manifest.Validate();
        if (problems.Count > 0)
        {
            throw new ModPackageException("The mod", problems);
        }

        _manifest = manifest;
        // A zip keeps the time of day without a zone, the export's in UTC
        var utc = manifest.Exported.ToUniversalTime();
        _time = utc < EarliestZipTime ? EarliestZipTime : utc > LatestZipTime ? LatestZipTime : utc;
        _zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen);
        Write(ModPackageLayout.ManifestEntry, manifest.ToBytes());
    }

    public void Add(string entry, byte[] content)
    {
        Check(entry);
        Write(entry, content);
    }

    public void Add(string entry, Stream content)
    {
        Check(entry);
        using var stream = Create(entry).Open();
        content.CopyTo(stream);
    }

    public void AddFile(string entry, string path)
    {
        Check(entry);
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var stream = Create(entry).Open();
        source.CopyTo(stream);
    }

    // Writes the zip's directory once the manifest's files are all in. A file the manifest needs added under a name of another case
    // (assets/a.b/A.B.json) is in on Windows but not where opening the package looks for it: it's missing
    public void Finish()
    {
        var problems = ModPackageLayout.Check(_manifest, _written);
        if (problems.Count > 0)
        {
            throw new ModPackageException("The mod", problems);
        }

        _finished = true;
        _zip.Dispose();
    }

    public void Dispose()
    {
        if (!_finished)
        {
            _zip.Dispose();
        }
    }

    private void Check(string entry)
    {
        ObjectDisposedException.ThrowIf(_finished, this);
        if (entry.EndsWith('/') || entry == ModPackageLayout.ManifestEntry)
        {
            throw new ArgumentException($"{entry} isn't a file of the mod to add, the manifest goes in first by itself", nameof(entry));
        }

        if (ModPackageLayout.WhyNot(_manifest, entry) is { } whyNot)
        {
            throw new ArgumentException(whyNot, nameof(entry));
        }

        if (_entries.Contains(entry))
        {
            throw new ArgumentException($"The mod has {entry} already (a name differing in its case is the same file on Windows)", nameof(entry));
        }
    }

    private void Write(string entry, byte[] content)
    {
        using var stream = Create(entry).Open();
        stream.Write(content);
    }

    private ZipArchiveEntry Create(string entry)
    {
        _entries.Add(entry);
        _written.Add(entry);
        var compression = entry.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
        var zipEntry = _zip.CreateEntry(entry, compression);
        zipEntry.LastWriteTime = _time;
        return zipEntry;
    }
}
