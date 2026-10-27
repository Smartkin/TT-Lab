using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.Mods;
using TT_Lab.Util;

namespace TT_Lab.Plugins;

// The core parts of the plugins mods carry (a mod's plugins/<id>/: plugin.json without the editor part and core/), which run once the user
// allowed them (PluginConsentStore, by the plugin's ID, version and the part's SHA-256): Prepare checks the part against the SHA-256 its mod's
// manifest gives, copies it into the plugins folder's .carried/<id>/<version>-<sha12>/ (nothing but the core part's plugin.json and core/),
// checks the copy again and loads it from there like any plugin, its source Mod. Code never loads from a project's folder or the ModManager's
// extracted mods, only from the copy checked. A copy loaded keeps its marker (.loaded) open for the process's life, which keeps every program
// from deleting it: on Linux a loaded copy's files went from under the program that loaded it, whose later loads from core/ failed and whose
// Export Mod carried the part without its files
internal static class CarriedParts
{
    // Two TT Labs (or a TT Lab and the ModManager of one data folder) copying the same part wait for each other
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(30);

    // A copy's marker, which the programs having it loaded hold open
    internal const string HeldMarker = ".loaded";

    // The markers of the copies this process loaded, held open for its life (a plugin isn't unloaded)
    private static readonly ConcurrentDictionary<string, FileStream> Held =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    // Where a mod's part of the plugin is copied to
    public static string FolderOf(string root, ModPlugin plugin) =>
        Path.Combine(root, PluginCatalog.CarriedFolder, plugin.Id, $"{plugin.Version}-{plugin.Sha256[..Math.Min(12, plugin.Sha256.Length)].ToLowerInvariant()}");

    // The consent the part asks for: the plugin's ID, version and the SHA-256 its mod's manifest gives, the mods carrying it by name
    public static PluginConsent ConsentOf(ModPlugin plugin, IReadOnlyList<string> carriedBy) => new(plugin.Id, plugin.Version, plugin.Sha256, carriedBy);

    // Loads the core part the mod's folder carries of the manifest's plugin, copied first, into the catalog's process (the catalog lists it):
    // the plugin's entry, Loaded or Skipped and Failed with the reason, which names the mod's part. A part of the plugin loaded from the same
    // copy already is its entry; another copy of its ID loaded can't be replaced in this process (a restart loads the other one)
    public static PluginEntry Prepare(PluginCatalog catalog, string modFolder, ModPlugin plugin, IReadOnlyList<string> carriedBy)
    {
        var destination = FolderOf(catalog.Root, plugin);
        if (PluginLoader.Find(plugin.Id) is { } loaded)
        {
            if (loaded.Source == PluginSource.Mod && Same(loaded.Folder, destination))
            {
                return loaded;
            }

            return Refused(new PluginEntry(destination, PluginSource.Mod), plugin, carriedBy,
                $"{loaded.Manifest?.Version ?? "another copy"} of it is loaded already, from {loaded.Folder}: a program loads one copy of a plugin, the next start loads this one");
        }

        var source = Path.Combine(modFolder, plugin.Folder.Replace('/', Path.DirectorySeparatorChar));
        if (WhyNotCarried(source, plugin, out var manifest) is { } whyNot)
        {
            return Refused(new PluginEntry(source, PluginSource.Mod), plugin, carriedBy, whyNot);
        }

        try
        {
            // Held until the copy is loaded: deleting the copies (forgetting the consents) leaves the plugin's alone meanwhile
            using var held = FileLock.Acquire(LockOf(catalog.Root, plugin.Id), LockTimeout);
            if (!IsCopyOf(destination, plugin))
            {
                Copy(source, manifest!, destination, plugin);
            }

            return Load(catalog, destination, PluginManifest.Read(destination), plugin, carriedBy);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or TimeoutException)
        {
            return Refused(new PluginEntry(destination, PluginSource.Mod), plugin, carriedBy, $"its copy couldn't be made in {destination}: {exception.Message}");
        }
    }

    // The copy checked like a plugin of the plugins folder (where it is, its plugin API, its part's assemblies) and loaded
    private static PluginEntry Load(PluginCatalog catalog, string destination, PluginManifest copied, ModPlugin plugin, IReadOnlyList<string> carriedBy)
    {
        var entry = new PluginEntry(destination, PluginSource.Mod)
        {
            Manifest = copied, Info = new PluginInfo(copied.Id, copied.Name, copied.Version, copied.PluginApi, destination, PluginSource.Mod), CarriedBy = carriedBy
        };
        var whyNotLoaded = PluginLocations.WhyNot(destination, [Path.Combine(catalog.Root, PluginCatalog.CarriedFolder)]) ?? catalog.Api.WhyNotCore(copied.PluginApi) ??
                           PluginChecks.WhyNotPart(destination, copied.Core!, true);
        if (whyNotLoaded != null)
        {
            return Refused(entry, plugin, carriedBy, whyNotLoaded);
        }

        // Held from before it's claimed, under the plugin's lock: no program deletes it from then on
        bool isNewlyHeld;
        try
        {
            isNewlyHeld = Hold(destination);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Refused(entry, plugin, carriedBy, $"its copy in {destination} couldn't be kept from being deleted while it's loaded: {exception.Message}");
        }

        if (!PluginLoader.Claim(entry, out var other))
        {
            if (isNewlyHeld)
            {
                Release(destination);
            }

            return Refused(entry, plugin, carriedBy, $"another copy of it is loaded, from {other!.Folder}");
        }

        entry.State = PluginState.Ready;
        if (PluginLoader.LoadCore(entry, Path.Combine(catalog.Root, PluginCatalog.DataFolder)))
        {
            catalog.AddCarried(entry);
            Log.WriteLine($"{entry}, carried by {Names(carriedBy)}, is loaded from {destination}");
        }

        return entry;
    }

    // Deletes the copies of mods' parts in the plugins folder no program has loaded (this one, another TT Lab, a ModManager of the folder: their
    // markers held): how many went. One that can't be deleted stays
    public static int DeleteUnloadedCopies(string root)
    {
        var carried = Path.Combine(root, PluginCatalog.CarriedFolder);
        if (!Directory.Exists(carried))
        {
            return 0;
        }

        var deleted = 0;
        foreach (var plugin in Directory.EnumerateDirectories(carried).ToList())
        {
            // Another program copying or checking a part of the plugin meanwhile keeps its copies
            using var held = FileLock.TryAcquire(LockOf(root, Path.GetFileName(plugin)));
            if (held == null)
            {
                continue;
            }

            foreach (var copy in Directory.EnumerateDirectories(plugin).ToList())
            {
                try
                {
                    if (IsHeld(copy))
                    {
                        continue;
                    }

                    PluginPackage.DeleteTree(copy);
                    deleted++;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Log.WriteLine($"{copy} couldn't be deleted: {exception.Message}", Log.LogType.Warning);
                }
            }

            if (!Directory.EnumerateFileSystemEntries(plugin).Any())
            {
                try
                {
                    Directory.Delete(plugin);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Something in it still open: the next time copies are deleted takes it
                }
            }
        }

        return deleted;
    }

    // What's wrong with the part a mod's folder carries of the manifest's plugin, none when it's the part the manifest names (its manifest
    // given then): its plugin.json valid, of the plugin's ID, version and plugin API, with a core part, its SHA-256 the manifest's
    internal static string? WhyNotCarried(string source, ModPlugin plugin, out PluginManifest? manifest)
    {
        manifest = null;
        PluginManifest read;
        try
        {
            read = PluginManifest.Read(source);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return $"its part's {PluginManifest.FileName} doesn't read: {exception.Message}";
        }

        if (read.WhyInvalid() is { } invalid)
        {
            return $"its part's {PluginManifest.FileName} isn't valid: {invalid}";
        }

        if (read.Id != plugin.Id || read.Version != plugin.Version || read.PluginApi != plugin.PluginApi)
        {
            return $"its part is {read.Id} {read.Version} of plugin API {read.PluginApi}, the mod's manifest says {plugin.Id} {plugin.Version} of plugin API {plugin.PluginApi}";
        }

        if (read.Core == null)
        {
            return "its part has no core part";
        }

        string sha256;
        try
        {
            sha256 = PluginPackage.CorePartSha256Of(source, read);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"its part's files don't read: {exception.Message}";
        }

        if (!string.Equals(sha256, plugin.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            return $"its part's files aren't the ones the mod was exported with (their SHA-256 is {sha256[..12]}, the mod's manifest says {plugin.Sha256[..Math.Min(12, plugin.Sha256.Length)]})";
        }

        manifest = read;
        return null;
    }

    // A copy made before, whose files are still the part's
    private static bool IsCopyOf(string destination, ModPlugin plugin)
    {
        return Directory.Exists(destination) && WhyNotCarried(destination, plugin, out _) == null;
    }

    // The core part's plugin.json and core/ into a folder next to the destination, checked, then moved in place of what was there
    private static void Copy(string source, PluginManifest manifest, string destination, ModPlugin plugin)
    {
        var copying = destination + ".copying";
        PluginPackage.DeleteTree(copying);
        Directory.CreateDirectory(copying);
        File.WriteAllBytes(Path.Combine(copying, PluginManifest.FileName), manifest.CorePartBytes());
        var core = Path.Combine(source, PluginManifest.CoreFolder);
        if (Directory.Exists(core))
        {
            // Links refused: a mod's part of links could lead anywhere
            PluginPackage.CopyFolder(core, Path.Combine(copying, PluginManifest.CoreFolder));
        }

        if (WhyNotCarried(copying, plugin, out _) is { } whyNot)
        {
            PluginPackage.DeleteTree(copying);
            throw new InvalidDataException($"the copy isn't the part: {whyNot}");
        }

        // What's there isn't the part, but a program having it loaded keeps it
        if (Directory.Exists(destination) && IsHeld(destination))
        {
            PluginPackage.DeleteTree(copying);
            throw new IOException($"another program has what's in {destination} loaded");
        }

        PluginPackage.DeleteTree(destination);
        Directory.Move(copying, destination);
    }

    // Holds the copy's marker open for reading and shared, which on Linux is a shared lock of the file no program's exclusive one gets past:
    // true when this call took the hold
    private static bool Hold(string copy)
    {
        var folder = Path.GetFullPath(copy);
        if (Held.ContainsKey(folder))
        {
            return false;
        }

        var marker = new FileStream(Path.Combine(folder, HeldMarker), FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite);
        if (Held.TryAdd(folder, marker))
        {
            return true;
        }

        marker.Dispose();
        return false;
    }

    private static void Release(string copy)
    {
        if (Held.TryRemove(Path.GetFullPath(copy), out var marker))
        {
            marker.Dispose();
        }
    }

    // Whether a program has the copy loaded, this one too: its marker held, which an exclusive open doesn't get then
    private static bool IsHeld(string copy)
    {
        using var probe = FileLock.TryAcquire(Path.Combine(copy, HeldMarker));
        return probe == null;
    }

    // What copying or deleting a plugin's copies holds, next to them
    private static string LockOf(string root, string id) => Path.Combine(root, PluginCatalog.CarriedFolder, $"{id}.lock");

    private static PluginEntry Refused(PluginEntry entry, ModPlugin plugin, IReadOnlyList<string> carriedBy, string reason)
    {
        entry.CarriedBy = carriedBy;
        entry.Skip(reason);
        Log.WriteLine($"The plugin {plugin.Id} {plugin.Version} that {Names(carriedBy)} {(carriedBy.Count > 1 ? "carry" : "carries")} isn't loaded: {reason}", Log.LogType.Warning);
        return entry;
    }

    private static string Names(IReadOnlyList<string> mods) => mods.Count == 0 ? "a mod" : string.Join(" and ", mods);

    private static bool Same(string first, string second)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(second)), comparison);
    }
}
