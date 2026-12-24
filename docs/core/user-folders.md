# User folders, archives, listings, locks and disc staging

TT Lab, the ModManager, the PC converter and plugins share a few low-level file utilities in the core: where the user's data lives, how
archives nobody can vouch for are extracted, how a set of files is fingerprinted, how processes lock a shared file, and how disc images
are made from a staging folder of hard links without ever writing into the player's game files. Read this page before you add something
that downloads, extracts, caches or stages files.

## Where in the code

| File | What it does |
|---|---|
| [`Util/UserFolders.cs`](../../TT%20Lab.Core/Util/UserFolders.cs) | The user's data, logs, tools, plugins and settings folders on each system |
| [`Util/SafeExtraction.cs`](../../TT%20Lab.Core/Util/SafeExtraction.cs) | Extracting untrusted zip and tar.gz archives |
| [`Util/FileListing.cs`](../../TT%20Lab.Core/Util/FileListing.cs) | One SHA-256 of a set of files |
| [`Util/FileLock.cs`](../../TT%20Lab.Core/Util/FileLock.cs) | A lock on a file that holds between processes |
| [`Libraries/HardLinks.cs`](../../TT%20Lab.Core/Libraries/HardLinks.cs) | Making and removing hard links, copying where the file system can't |
| [`Discs/DiscStaging.cs`](../../TT%20Lab.Core/Discs/DiscStaging.cs) | The folder a disc image is made of |
| [`Util/AtomicFile.cs`](../../TT%20Lab.Core/Util/AtomicFile.cs) | Files written whole or not at all (see [assets](assets.md#writing-files)) |

## User folders

[`UserFolders`](../../TT%20Lab.Core/Util/UserFolders.cs) reads the environment on every access, so tests (and a user setting a variable)
can move them:

| Member | Windows | Linux |
|---|---|---|
| `Data` | `%LOCALAPPDATA%\TT Lab` | `$XDG_DATA_HOME/tt-lab` (default `~/.local/share/tt-lab`) |
| `Logs` | `<Data>\Logs` | `$XDG_STATE_HOME/tt-lab/logs` (default `~/.local/state/tt-lab/logs`) |
| `Tools` | `TT_LAB_TOOLS`, else `<Data>\tools` | `TT_LAB_TOOLS`, else `<Data>/tools` |
| `Plugins` | `TT_LAB_PLUGINS`, else `<Data>\plugins` | `TT_LAB_PLUGINS`, else `<Data>/plugins` |
| `ModManagerData` | `<Data>\ModManager` | `<Data>/modmanager` |
| `ModManagerSettingsFile` | `<Data>\ModManager\settings.json` | `$XDG_CONFIG_HOME/tt-lab/modmanager.json` |
| `ConverterSettingsFile` | `<Data>\Converter\settings.json` | `$XDG_CONFIG_HOME/tt-lab/converter.json` |

An empty or relative variable is ignored, like the XDG specification says: TT Lab changes its current directory, so a relative folder
would move with it. `UserFolders.For(variable, windows, home, localAppData)` gives either system's folders for any environment, which is
what `UserFoldersTests` checks. TT Lab's own `settings.json` and `layout.json` are next to its executable, not here
([preferences and logging](preferences-and-logging.md)).

## Extracting untrusted archives

Mods, plugins and downloaded tools are archives TT Lab can't trust. [`SafeExtraction`](../../TT%20Lab.Core/Util/SafeExtraction.cs) is
the only way they're extracted:

```csharp
SafeExtraction.ExtractZip(stream, destination, limits, LinkPolicy.Refuse, stripSingleTopFolder: false, cancellationToken);
SafeExtraction.ExtractTarGz(stream, destination, limits, links, stripSingleTopFolder, cancellationToken);
```

- **All or nothing.** Everything goes into `<destination>.partial`, moved into place once it's all there. A refused, failed or cancelled
  extraction leaves neither folder. A destination that's already there is refused; the caller decides whether to delete it first.
- **Refusals** are an `ExtractionRefusedException` (an `IOException`, like the disk's failures) with its `Reason` (`ExtractionRefusal`) and
  the `Entry` as the archive names it: absolute names and `..` (both separators on every system), names Windows refuses, links leading
  out of the folder (followed through the archive's own links before any is made), link loops, entries written through links, devices,
  the same path twice, no single top folder when one is asked for, and the limits.
- **Limits** (`ExtractionLimits(MaxEntries, MaxTotalBytes, MaxRatio)`): entries and bytes (a zip's from its central directory first and
  counted again as written, a tar.gz's as read), and the ratio of everything written, copies included, to the archive's size and of each
  zip entry. Nothing is held to the ratio up to `RatioFloorBytes` (1 MiB): a small file of one byte repeated compresses past any ratio,
  many of them are held to the archive's.
- **Links** (`LinkPolicy`): `Refuse`, or `Keep`, which makes symbolic links on Linux (their targets in the system's separators, a backslash
  separating folders like in a name) and copies on Windows (making a link needs a privilege there), and makes a tar's hard links copies
  everywhere; every copy counts as an entry and its bytes, more than 40 links deep is refused.
- Unix modes are kept as far as the umask lets them (folders' at the end), write times kept, GitHub's `pax_global_header` skipped.

Users: mod packages (`Mods/ModPackage`), plugin packages (`Plugins/PluginPackage`), the tools' installer
(`Tools/Install/PinnedArchiveComponent`, `TwinstudioComponent`) and the engine's sources (`Tools/Engine/EngineTools`).

> **Rule:** never extract an archive from outside TT Lab with `ZipFile.ExtractToDirectory` or a tar reader directly. Use
> `SafeExtraction` with limits suited to what the archive should hold.

## File listings

[`FileListing`](../../TT%20Lab.Core/Util/FileListing.cs) gives one hash of a set of files: the lines `path\tlength\tsha256\n` (lowercase
hex) in the ordinal order of the paths, and the SHA-256 of that UTF-8 text (`Sha256`, `Text`). `OfFolder(folder)` lists a folder's files by
their paths from it with `/`; a link to a file is listed as the file it leads to, a link to a folder isn't followed, a link leading nowhere
isn't a file. `Sha256Of(stream)` and `Sha256OfFile(path)` hash one file. Whoever lists files decides their paths (a disc's in upper case,
for instance); the listing only refuses what would make two listings read alike.

## File locks

[`FileLock`](../../TT%20Lab.Core/Util/FileLock.cs) is a lock that holds between processes (several TT Labs and ModManagers sharing the
user's folders) and within one: the file is opened with `FileShare.None`, which Windows refuses every other open of and .NET on Linux takes
as an exclusive `flock`.

- `TryAcquire(lockFile)` gives null while another holder has it; `Acquire`/`AcquireAsync(lockFile, timeout, ct)` wait. Dispose to let go.
- The lock file's folder is made when it isn't there.
- The file stays after it's let go of: deleting it would let a process still waiting on the old file and another making a new one both
  hold the lock.

Users: the ModManager's mod store and its cache of releases (`Mods/Install/ModStore`, `RetailCache`), the plugins' files and consents
(`Plugins/PluginsFile`, `CarriedParts`, `PluginConsentStore`), the tools' installer (`Tools/Install/ToolsInstaller`) and the engine tools
(`Tools/Engine`).

## Hard links and disc staging

A disc image is several gigabytes, and builds make one often. So the folder an image is made of (a *staging folder*: `build/ps2/disc` for
the PS2 image) has the disc's files as hard links of the project's copy of the disc instead of copies.

[`HardLinks`](../../TT%20Lab.Core/Libraries/HardLinks.cs):

- `TryLink(existing, link)` makes `link` another name of `existing` (a symbolic link's final target): `link(2)` on Linux,
  `CreateHardLinkW` on Windows. False where the file system can't (another volume, FAT, no permission) or the name is there already.
- `LinkOrCopy(source, destination)` copies, keeping the source's write time, where linking fails.
- `Unlink(path)` takes a name away. On Windows a read-only file's name is removed through a handle that leaves the attribute: the
  attribute belongs to the file, so clearing it on a staged name would clear it on the disc's file too.

[`DiscStaging`](../../TT%20Lab.Core/Discs/DiscStaging.cs):

- `Sync(source, staging, replaced, ct)` makes the staging folder the source's: every file linked (copied where linking fails and the size
  or write time differ), what the source no longer has removed, the paths about to be replaced left alone. It refuses a staging folder
  around or inside the source. Names are matched without case (`PathFor`): the consoles' file systems don't tell names apart.
- `Replace(staging, relativePath, sourceFile)` and `Write(staging, relativePath, write)` put a file in place of a staged one by making a
  file next to it and moving it over the name.

> **Rule:** nothing may write into a staged file: it's the disc's file under another name, and the write would change the project's copy
> of the player's disc. Put files in place with `DiscStaging.Replace` or `Write`, or through `ImageRun.ReplaceFile`/`WriteFile` in a build
> step.

`Project.WritePs2Image` and `WriteXboxImage` use it; see [building](building.md) and [discs and patching](discs-and-patching.md).

## Tests

| Test class | Covers |
|---|---|
| `TT Lab.Core.Tests/Util/UserFoldersTests` | Both systems' folders, ignored variables |
| `TT Lab.Core.Tests/Util/SafeExtractionTests` | Every refusal and limit, links, modes |
| `TT Lab.Core.Tests/Util/FileListingTests` | Listings and their hashes |
| `TT Lab.Core.Tests/Util/FileLockTests` | Locks within a process and across processes |
| `TT Lab.Core.Tests/Build/HardLinksTests` | Linking, copying where links can't be made, unlinking read-only files |
| `TT Lab.Core.Tests/Build/DiscStagingTests` | Syncing, replacing and writing staged files |
| `TT Lab.Core.Tests/Build/DiscImageTests`, `DiscArchiveTests`, `BuildFilesTests` | Images made of staging folders |

The cross-process lock tests run the test assembly again with `dotnet exec`: its module initializer (`FileLockChild`) takes the lock while
`TTL_FILE_LOCK_CHILD` names the file. [`TestSupport/TestArchives`](../../TestSupport/TestArchives.cs) makes zips and tar.gz files entry by
entry (PAX, GNU and GitHub's), with links, modes and the refused tricks.

## See also

- [Mods](mods.md), [plugins](plugins.md), [discs and patching](discs-and-patching.md) (the tools' installer)
- [Building](building.md) (images), [preferences and logging](preferences-and-logging.md) (log files)
- [Assets: writing files](assets.md#writing-files) (`AtomicFile`)
