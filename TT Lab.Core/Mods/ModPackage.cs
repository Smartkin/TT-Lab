using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using TT_Lab.Util;

namespace TT_Lab.Mods;

// A mod package (.ttmod) read: a zip whose manifest is valid and whose entries are laid out as it says (ModPackageLayout), refused otherwise
// with every problem found (ModPackageException). Mods are anyone's files: extracting one goes through SafeExtraction within Limits, and
// reading an entry without extracting it is bounded too. Not to be used from two threads at once
internal sealed class ModPackage : IDisposable
{
    public const string Extension = ".ttmod";
    public const long MostManifestBytes = 4 << 20;

    // 200,000 entries, 8 GB, and an entry or the whole package inflating at most 200 times its compressed bytes
    public static readonly ExtractionLimits Limits = new(200_000, 8L << 30, 200);

    private readonly Stream _stream;
    private readonly ZipArchive _zip;
    private readonly bool _leaveOpen;

    private ModPackage(Stream stream, ZipArchive zip, bool leaveOpen, ModManifest manifest, IReadOnlyList<string> entries)
    {
        _stream = stream;
        _zip = zip;
        _leaveOpen = leaveOpen;
        Manifest = manifest;
        Entries = entries;
    }

    public ModManifest Manifest { get; }

    public IReadOnlyList<string> Entries { get; }

    public static ModPackage Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            return Open(stream, false, Path.GetFileName(path));
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    // The stream has to seek: a zip's directory is at its end
    public static ModPackage Open(Stream stream, bool leaveOpen = false) => Open(stream, leaveOpen, "The mod package");

    // Just the manifest of a package, checked like opening it checks it
    public static ModManifest ReadManifest(string path)
    {
        using var package = Open(path);
        return package.Manifest;
    }

    private static ModPackage Open(Stream stream, bool leaveOpen, string name)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek || !stream.CanRead)
        {
            throw new ArgumentException("A mod package is read from a stream that can seek", nameof(stream));
        }

        ZipArchive zip;
        try
        {
            zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
        }
        catch (InvalidDataException exception)
        {
            throw new ModPackageException(name, [$"It isn't a zip TT Lab reads: {exception.Message}"]);
        }

        try
        {
            if (zip.Entries.Count > Limits.MaxEntries)
            {
                throw new ModPackageException(name, [$"It has {zip.Entries.Count} entries, a mod has at most {Limits.MaxEntries}"]);
            }

            var manifest = ReadManifest(zip, name);
            var entries = zip.Entries.Select(entry => entry.FullName).ToList();
            var problems = manifest.Validate().Concat(ModPackageLayout.Check(manifest, entries)).ToList();
            if (problems.Count > 0)
            {
                throw new ModPackageException(name, problems);
            }

            return new ModPackage(stream, zip, leaveOpen, manifest, entries);
        }
        catch (InvalidDataException exception)
        {
            zip.Dispose();
            throw new ModPackageException(name, [$"It isn't a zip TT Lab reads: {exception.Message}"]);
        }
        catch
        {
            zip.Dispose();
            throw;
        }
    }

    private static ModManifest ReadManifest(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(ModPackageLayout.ManifestEntry) ?? throw new ModPackageException(name, [$"It has no {ModPackageLayout.ManifestEntry}"]);
        if (entry.Length > MostManifestBytes)
        {
            throw new ModPackageException(name, [$"Its {ModPackageLayout.ManifestEntry} is longer than {MostManifestBytes} bytes"]);
        }

        try
        {
            using var content = entry.Open();
            return ModManifest.Read(content);
        }
        catch (InvalidDataException exception)
        {
            throw new ModPackageException(name, [exception.Message]);
        }
    }

    // An entry's bytes (the preview's) without extracting the package, at most mostBytes of them
    public byte[] ReadEntry(string entryName, long mostBytes)
    {
        var entry = _zip.Entries.FirstOrDefault(entry => entry.FullName == entryName) ?? throw new FileNotFoundException($"The mod has no {entryName}");
        if (entry.Length > mostBytes)
        {
            throw new InvalidDataException($"The mod's {entryName} is longer than {mostBytes} bytes");
        }

        using var content = entry.Open();
        using var bytes = new MemoryStream();
        var buffer = new byte[1 << 14];
        int read;
        while ((read = content.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (bytes.Length + read > mostBytes)
            {
                throw new InvalidDataException($"The mod's {entryName} is longer than {mostBytes} bytes");
            }

            bytes.Write(buffer, 0, read);
        }

        return bytes.ToArray();
    }

    // Into a folder that isn't there yet, made once everything is in it (SafeExtraction): nothing is left of a refused, failed or cancelled one
    public void ExtractTo(string destination, CancellationToken cancellationToken = default) => ExtractTo(destination, Limits, cancellationToken);

    internal void ExtractTo(string destination, ExtractionLimits limits, CancellationToken cancellationToken)
    {
        _stream.Position = 0;
        SafeExtraction.ExtractZip(_stream, destination, limits, LinkPolicy.Refuse, false, cancellationToken);
    }

    public void Dispose()
    {
        _zip.Dispose();
        if (!_leaveOpen)
        {
            _stream.Dispose();
        }
    }
}

// A file that isn't a mod package TT Lab reads, with everything wrong with it: an IOException like SafeExtraction's refusals
internal sealed class ModPackageException : IOException
{
    public ModPackageException(string package, IReadOnlyList<string> problems)
        : base($"{package} isn't a mod package TT Lab reads: {string.Join("; ", problems)}")
    {
        Problems = problems;
    }

    public IReadOnlyList<string> Problems { get; }
}
