using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TT_Lab.Mods.Install;

// A mod file of a library: its manifest when it's a mod package TT Lab reads (ModPackage), else why it isn't one. Length and write time tell
// whether the file changed since it was read
internal sealed record LibraryMod(string Path, ModManifest? Manifest, string? Problem, long Length, DateTime LastWriteTimeUtc)
{
    public bool IsValid => Manifest != null && Problem == null;

    public string FileName => System.IO.Path.GetFileName(Path);

    // Only of a valid one
    public string Id => Manifest!.Id;

    public SemVer Version => Manifest!.SemanticVersion;

    public override string ToString() => IsValid ? $"{Manifest!.Name} {Manifest.Version}" : FileName;
}

// The mods of a library folder (the ModManager's): every .ttmod directly in it, read once and again when its file changes (its length or
// write time), a file that isn't a mod package kept with why. A mod can be there in several versions; a second file of a mod's version is
// refused as a copy of the first by name, which is the one used
internal sealed class ModLibrary
{
    // The files as read, before copies were refused: what reading the folder again reuses of a file that didn't change. Reused as refused,
    // a version's other file stayed a copy once the file it copied was gone, and the mod had no version left
    private readonly IReadOnlyList<LibraryMod> _read;
    private readonly Dictionary<string, List<LibraryMod>> _versions;

    private ModLibrary(string folder, IReadOnlyList<LibraryMod> read, IReadOnlyList<LibraryMod> mods)
    {
        Folder = folder;
        _read = read;
        Mods = mods;
        _versions = mods.Where(mod => mod.IsValid).GroupBy(mod => mod.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(mod => mod.Version).ToList(), StringComparer.Ordinal);
    }

    public static ModLibrary Empty { get; } = new(string.Empty, [], []);

    public string Folder { get; }

    // Every file by its name, the ones that aren't mods included
    public IReadOnlyList<LibraryMod> Mods { get; }

    // The IDs of the mods it has, in order
    public IReadOnlyList<string> Ids => _versions.Keys.Order(StringComparer.Ordinal).ToList();

    // The mods of the folder, a file the previous reading of it read unchanged taken from it. A folder that isn't there has none
    public static ModLibrary Read(string folder, ModLibrary? previous = null)
    {
        var known = previous?.Folder == folder ? previous._read.ToDictionary(mod => mod.Path, StringComparer.Ordinal) : new Dictionary<string, LibraryMod>();
        var mods = new List<LibraryMod>();
        if (Directory.Exists(folder))
        {
            // Linux matches a pattern's case, and Windows' short names match *.ttmod to more than .ttmod
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles().Where(file => file.Extension.Equals(ModPackage.Extension, StringComparison.OrdinalIgnoreCase)))
            {
                mods.Add(known.TryGetValue(file.FullName, out var read) && read.Length == file.Length && read.LastWriteTimeUtc == file.LastWriteTimeUtc
                    ? read
                    : ReadFile(file));
            }
        }

        return Of(mods, folder);
    }

    // A library of the mods as they are (what reading gives, or made-up ones): sorted by file name, copies of a mod's version refused
    public static ModLibrary Of(IEnumerable<LibraryMod> mods, string folder = "")
    {
        var read = mods.OrderBy(mod => mod.FileName, StringComparer.OrdinalIgnoreCase).ThenBy(mod => mod.Path, StringComparer.Ordinal).ToList();
        var sorted = new List<LibraryMod>(read.Count);
        var seen = new Dictionary<(string, SemVer), LibraryMod>();
        foreach (var mod in read)
        {
            if (mod.IsValid && !seen.TryAdd((mod.Id, mod.Version), mod))
            {
                sorted.Add(mod with { Problem = $"{mod.FileName} is {mod.Manifest!.Name} {mod.Version} like {seen[(mod.Id, mod.Version)].FileName}, which is the one used" });
            }
            else
            {
                sorted.Add(mod);
            }
        }

        return new ModLibrary(folder, read, sorted);
    }

    // The valid versions of the mod, the newest first
    public IReadOnlyList<LibraryMod> VersionsOf(string id) => _versions.TryGetValue(id, out var versions) ? versions : [];

    public LibraryMod? Find(string id, SemVer version) => VersionsOf(id).FirstOrDefault(mod => mod.Version == version);

    public LibraryMod? Newest(string id) => VersionsOf(id).FirstOrDefault();

    private static LibraryMod ReadFile(FileInfo file)
    {
        try
        {
            return new LibraryMod(file.FullName, ModPackage.ReadManifest(file.FullName), null, file.Length, file.LastWriteTimeUtc);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A ModPackageException says everything wrong with the file
            return new LibraryMod(file.FullName, null, exception.Message, file.Length, file.LastWriteTimeUtc);
        }
    }
}
