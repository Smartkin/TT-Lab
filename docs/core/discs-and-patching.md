# Discs, binary patches and installing the tools

Three pieces of TT Lab.Core that the ModManager, the converter, the engine and mods build on:

- **Discs** (`Discs/`): reading a player's disc image or folder, telling which release of the game it is, and
  fingerprinting its game files.
- **Patching** (`Patching/`): TT Lab's binary patch format, which is how an engine mod carries its executable.
- **Installing the tools** (`Tools/Install`): downloading and installing external tools (twinstudio's twinmusic and
  twinpss, and the engine's toolchain) safely and reproducibly.

Read this when you touch disc reading, release detection, `.ttpatch` files, or anything Tools > Install the tools
offers.

## Where in the code

| File / type | What it does |
|---|---|
| [`Discs/IDiscSource.cs`](../../TT%20Lab.Core/Discs/IDiscSource.cs) | `IDiscSource` and `DiscEntry`: a disc's files, found whatever their case |
| [`Discs/DiscSource.cs`](../../TT%20Lab.Core/Discs/DiscSource.cs) | `DiscSource.Open`: a folder or an image; the limits; refusing image kinds TT Lab doesn't read; `ExtractTo`; `ImageSegment` |
| [`Discs/FolderDisc.cs`](../../TT%20Lab.Core/Discs/FolderDisc.cs) | A disc copied into a folder |
| [`Discs/Iso9660Image.cs`](../../TT%20Lab.Core/Discs/Iso9660Image.cs) | The PS2 disc's ISO 9660 file system |
| [`Discs/XdvdfsImage.cs`](../../TT%20Lab.Core/Discs/XdvdfsImage.cs) | The Xbox disc's XDVDFS file system |
| [`Discs/XbeCertificate.cs`](../../TT%20Lab.Core/Discs/XbeCertificate.cs) | `default.xbe`'s certificate: title ID, name, regions, disc number, version |
| [`Discs/DiscRelease.cs`](../../TT%20Lab.Core/Discs/DiscRelease.cs) | Which release a disc is (`Detect`, `Record`) |
| [`Discs/DiscFingerprint.cs`](../../TT%20Lab.Core/Discs/DiscFingerprint.cs) | One hash of the files unpacking reads |
| [`Discs/DiscStaging.cs`](../../TT%20Lab.Core/Discs/DiscStaging.cs) | Staging folders for images (see [building.md](building.md#making-the-images)) |
| [`Mods/ReleaseRecord.cs`](../../TT%20Lab.Core/Mods/ReleaseRecord.cs) | What projects and mods record of a release |
| [`Patching/BinaryPatch.cs`](../../TT%20Lab.Core/Patching/BinaryPatch.cs), [`SuffixSort.cs`](../../TT%20Lab.Core/Patching/SuffixSort.cs) | The TTLXPAT1 binary patch |
| [`Tools/Install/`](../../TT%20Lab.Core/Tools/Install/) | `ToolComponent`, `ToolComponents`, `ToolsInstaller`, `ToolDownloads`, `ToolFolders`, `PinnedArchiveComponent`, `TwinstudioComponent`, `ToolInstallContext` |
| [`Tools/ExternalTools.cs`](../../TT%20Lab.Core/Tools/ExternalTools.cs) | Finding and launching twinmusic and twinpss |
| [`TestSupport/TinyIso.cs`](../../TestSupport/TinyIso.cs), [`TestSupport/FakeHttp.cs`](../../TestSupport/FakeHttp.cs) | Made-up discs and a fake HTTP server for tests |
| Editor: [`InstallToolsCommands.cs`](../../TT%20Lab/Commands/InstallToolsCommands.cs), [`InstallToolsDialogue`](../../TT%20Lab/Controls/InstallToolsDialogue.axaml.cs), [`InstallToolsViewModel.cs`](../../TT%20Lab/ViewModels/InstallToolsViewModel.cs) | Tools > Install the tools... |

## Reading discs

`DiscSource.Open(path)` returns an `IDiscSource`:

- a **folder** (`FolderDisc`): every file under it; a link to a file reads as the file it leads to, links to folders
  aren't followed (they can lead back up);
- an **XDVDFS image**, tried first at the partition offsets 0, 0x18300000, 0x0FD90000 and 0x02080000
  (`XdvdfsImage.PartitionOffsets`): an Xbox redump puts a small ISO 9660 video partition in front of the game's, so
  trying ISO 9660 first would find the wrong file system;
- an **ISO 9660 image** (`Iso9660Image`), the PS2 disc.

Images TT Lab can't read are refused by name, with what to do: CHD ("convert it with `chdman extractdvd`"), CSO/ZSO,
gzip, zip/7z/rar archives, and raw 2352-byte sectors (a BIN of a BIN/CUE).

An `IDiscSource` has:

| Member | Meaning |
|---|---|
| `Location`, `Kind` | The path and what it is |
| `Files` | Every `DiscEntry(Path, Length)`, `/` between folders, in the disc's case, in ordinal order |
| `Find(path)` | Either separator; the exact case first, else ignoring case |
| `Open(entry)` | A stream of the file |
| `ExtractTo(destination, progress, ct)` | Copies everything into `<destination>.partial`, moved into place at the end; nothing is left of a failed or cancelled extract; progress by bytes |

### Treating images as untrusted

Disc images are anyone's files, so both readers check everything before reading it:

- **Limits** (`DiscSource`): at most 200,000 files and folders (`MostFiles`), 32 levels deep (`MostDepth`), 16 MB per
  directory (`MostDirectoryBytes`) and 64 MB for all directories together (`MostAllDirectoryBytes`: overlapping
  directories would otherwise read the same bytes again and again). A broken image is refused when it's opened,
  without allocating what it claims.
- **ISO 9660**: the primary descriptor from sector 16 up to the terminator (a UDF bridge's `BEA01`/`NSR02`/`TEA01`
  passed over), 2048-byte blocks, the extended attribute record skipped, `;n` versions and a lone trailing dot dropped,
  records never crossing a sector. Refused: several extents (files over 4 GB), interleaved files, records too short or
  whose name doesn't fit, names a file can't have on every system (`WhyNotName`: a disc's file is extracted on Windows
  too), two entries of one name, and loops (a directory reachable under two names).
- **XDVDFS**: the volume descriptor's magic `MICROSOFT*XBOX*MEDIA` at 0 and 0x7EC, every directory table walked as its
  binary tree (0 and 0xFFFF are none), ASCII names. Refused: entries looping or past their table, names that don't fit,
  loops between directories.
- Reads go through `ImageSegment`, a stream of one file's range taken under the image's lock.

`XbeCertificate` reads `default.xbe`'s certificate (title ID 0x56550036 for Twinsanity), refusing a bad XBE header or a
certificate outside the headers.

### Which release a disc is

`DiscRelease.Detect(disc)` returns a `DetectedRelease(Platform, Id, Name, Executable, ExecutableSha256)`:

| ID | Name | Told by |
|---|---|---|
| `ps2-pal-1.01` | PS2 PAL 1.01 | `SYSTEM.CNF`'s boot file and version, then the executable's CRC (`GameRelease`) |
| `ps2-ntsc-1.00` | PS2 NTSC 1.00 | the same |
| `ps2-ntsc-2.00` | PS2 NTSC 2.00 | the same |
| `xbox-pal` | Xbox PAL | `default.xbe`'s certificate: regions 4, version 0x13080402 |
| `xbox-ntsc` | Xbox NTSC | regions 7, version 1 |

A modified PS2 executable is no release (its CRC doesn't match). `GameRelease` stays the PS2 table that Play uses
([play-in-pcsx2.md](play-in-pcsx2.md#releases-and-pcsx2-versions)); `DiscRelease` adds the IDs and the Xbox releases.
`Known`, `NameOf(id)` and `Ps2ReleaseOf(id)` look IDs up.

`DiscFingerprint.Compute(disc, platform, progress, ct)` is one SHA-256 of the files unpacking reads:
`FileListing.Sha256` over `Crash6/Crash.BH` and `Crash6/Crash.BD` for the PS2 version, or every file under `Startup`,
`Levels`, `Extras` and `Language` for the Xbox's, with paths in upper case and `/`. The same files give the same hash
whatever they're read from.

`DiscRelease.Record(disc)` returns a `ReleaseRecord(Platform, Id, Name, Executable, ExecutableSha256, DiscSha256)`,
which projects and mods record. `ReleaseRecord.Matches` compares release and files (hashes ignoring case),
`IsSameRelease` the release alone.

## Binary patches (TTLXPAT1)

`BinaryPatch` is the one binary patch format of TT Lab 2.0.0. An engine mod carries its executable as a patch against
the retail one, and the ModManager and Build ISO apply it ([engine.md](engine.md#engine-mods)).

### API

| Member | Does |
|---|---|
| `Create(source, target)` → `byte[]`, or into a `Stream` | Makes the patch |
| `Apply(source, patch)` → `byte[]` | The target, or an `InvalidDataException` naming the cause |
| `Apply(source, Stream patch, Stream output)` | Writes the target as it's made; on refusal the caller drops what was written |
| `Info(patch)`, `Info(Stream)` → `BinaryPatchInfo(SourceSha256, SourceLength, TargetSha256, TargetLength)` | The header alone |
| `FormatName` `TTLXPAT1`, `Extension` `.ttpatch`, `Format` 1, `MostFileBytes` 64 MB | Constants that `EngineManifest` refers to |

### Format

A 116-byte little-endian header (magic, format, source SHA-256 and length, target SHA-256 and length, the three blocks'
lengths), then three Brotli blocks (quality 11, window 24):

1. the **control** block: bsdiff's (add, copy, seek) triples as ZigZag varints;
2. the **diff** block: bytes added to the source's;
3. the **extra** block: bytes copied as they are.

`Create` is bsdiff 4.3's algorithm over a suffix array (`SuffixSort`: Larsson and Sadakane's qsufsort as bsdiff has it,
its recursion turned into an explicit stack in the same order) with Brotli in place of bzip2. A triple with nothing to
add or copy is folded into the seek of the one before it, so only the first triple can be empty; that lets `Apply` bound
the number of triples by the target's length. bsdiff's BSD 2-clause notice is in
[`THIRD-PARTY-NOTICES.md`](../../THIRD-PARTY-NOTICES.md).

### What `Apply` refuses

A patch is a file from the internet, so applying it checks everything and streams (the blocks decompressed as they're
used, the target hashed as it's written):

- a patch made for another source (length and SHA-256), and a target of another SHA-256;
- lengths past 64 MB, negative or impossible block lengths (none past twice the 64 MB limit plus 1 MB),
  a seekable stream whose length isn't the header's (refused before anything is allocated);
- a patch cut short or with bytes after its blocks; blocks that aren't Brotli, or have less or more than the patch uses;
- negative counts, writes past the target, reads and seeks outside the source, more triples than the target's bytes
  plus one, and varints past 64 bits.

A 4 MB executable-like file with thousands of changes patches in about 2 s and applies in about 0.01 s.

## Installing the tools

Tools > Install the tools... installs every `ToolComponent` registered in `ToolComponents`: twinstudio's two tools first,
then the engine's ([engine.md](engine.md#engine-tools)). `ExternalTools.InstallAsync` (twinstudio only) goes through the
same installer.

### Components

A `ToolComponent` has:

| Member | Meaning |
|---|---|
| `Id`, `Name`, `Description` | Shown in the dialogue |
| `Pin` | What exactly it installs: a version, a commit, a tag |
| `DownloadBytes`, `DiskBytes` | Sizes for the dialogue |
| `DependsOn` | Component IDs installed first |
| `Root` | `ToolRoot.User` (`UserFolders.Tools`, shared by every TT Lab of the user, a folder per pin) or `ToolRoot.Executable` (the `tools` folder next to TT Lab) |
| `Status(context)` | A `ToolStatus`: `ToolState` `Installed`, `Missing`, `Overridden` (the user's own in the preferences) or `Outdated` (another pin), a detail, a `Label` replacing the state word ("Not needed"), and `AskFirst` (offered unticked because installing writes into something of the user's) |
| `InstallAsync(context, ct)` | Returns a `ToolOutcome`: `Installed`, `UpToDate`, `Failed`, `NotRun` (a dependency wasn't installed), `Cancelled` |

Kinds of components:

- **`PinnedArchiveComponent`**: one pinned zip or `.tar.gz` (a `PinnedAsset(Name, Url, Size, Sha256)`) extracted into a
  folder named by its pin (`ps2dev/v2.0.0`), so two TT Labs' pins sit side by side. Extracted only through
  `SafeExtraction` with limits, links kept or refused as the component says, the single top folder stripped when asked,
  then `Check`ed before it's swapped in. Up to date while its marker has its ID, pin and hash. An asset of none means no
  build for this system.
- **`TwinstudioComponent`** (`Music`, `Video`): asks GitHub's API for twinstudio's latest release, takes the asset's
  size and its `sha256:` digest (a release without a digest is refused), records the release's tag as its pin, installs
  into `tools/<tool>` next to the executable where `ExternalTools` looks, and makes the executable runnable (zips made
  on Windows have no file modes). Its status says "twinstudio <tag>", or "Shipped with TT Lab" for what CI put there.

### The installer's guarantees

`ToolsInstaller.InstallAsync(components, context, ct)` → `ToolInstallReport`:

- Installs components after the ones of the list they depend on (a cycle is refused), one at a time.
- Holds the root's lock for each (`<root>/.tt-lab-install.lock` through `FileLock`): two TT Labs installing at once wait
  for each other ("Waiting for another TT Lab installing the tools").
- A failure or cancel stops what depends on it; the others go on. A dependency outside the list has to be installed
  already. Every outcome is logged.

`ToolDownloads.DownloadAsync(asset)`:

- streams into `<root>/downloads/<name>.partial`, hashing as it comes; a `Content-Length` other than the pinned size, or
  more bytes than it, is refused at once (an earlier download that still matches is used as it is); size and SHA-256 are
  compared at the end and only then is the file renamed;
- network failures, 5xx, 408, 429 and `HttpClient` timeouts are tried again (3 tries in all, `RetryDelay` apart);
  client errors and wrong files aren't;
- nothing is left of a cancelled or failed download, and a verified one is deleted once its install is done or failed
  (the delete never hides the install's error).

`ToolFolders.Replace(destination, fill)`:

- fills `<destination>.installing`, then swaps it in, keeping the old folder as `<destination>.old` until the new one is
  in, and putting it back when the new one can't take its place (also when an install stopped between the moves);
- writes the marker `.tt-lab-installed` (component, pin, archive SHA-256) last, so a folder with a marker is a whole
  install;
- `DeleteTree` gets past read-only files and folders without the user's permissions.

`ToolInstallContext` has both roots, an `HttpClient` with User-Agent `TT-Lab` (its handler is the test seam
`ToolInstallContext.HttpHandler`), the progress (`ToolInstallProgress(Component, Step, Fraction)`), `Reinstall` (IDs to
install again even when up to date) and `RetryDelay`. `ToolInstallContext.Default(progress, reinstall)` is the real one.

### The dialogue

`InstallToolsCommands` adds Tools > Install the tools... (group "Tools folder", order 210), which opens
`Controls/InstallToolsDialogue` over `ViewModels/InstallToolsViewModel`:

- a row per component: a check box (missing and outdated ones ticked, but not those marked `AskFirst`; the user's own
  disabled), name, description, detail, the status's label and sizes;
- Install, Cancel while installing, Close otherwise; a progress bar and the current step; a summary of outcomes;
- a ticked installed tool is installed again; what installed or was up to date is unticked after an install, so
  Install again only retries what failed (instead of reinstalling a 270 MB toolchain);
- closing the window cancels.

### twinstudio and the shipped tools

`ExternalTools` finds twinmusic and twinpss in `tools/<tool>/` next to the executable (`AppContext.BaseDirectory`).
CI downloads them there with `scripts/fetch_tools.py`; a local `TT Lab/tools/twinmusic`, `twinpss` and `decomp` are
git-ignored and copied to the output. The tools take no file on their command line, so opening a disc file starts the
tool with the path as an argument anyway and on the clipboard (`ExternalTools.Launch`). See
[getting-started/ci-and-publishing.md](../getting-started/ci-and-publishing.md) for the fetch script.

## Rules and pitfalls

- **Check before you read** in disc readers: never allocate or seek by what an image claims until it's checked against
  the image's length and the limits.
- **A release is the exact executable.** A disc whose PS2 executable has another CRC, or whose Xbox certificate has other
  regions or version, is no release; mods refuse it ("a modified disc or a bad dump").
- **Never trust a download.** Every installed file is pinned by size and SHA-256; twinstudio's "latest" gets its hash
  from GitHub's digest and is refused without one.
- **Installs are all or nothing**: build the new folder beside the old and swap; write the marker last.
- `.ttpatch` files are bounded to 64 MB for both files; raising that changes the format's guarantees.

## Extending it

- **A new release**: add it to `DiscRelease` (and to `GameRelease` for PS2, with its addresses). Mods and the converter
  pick it up through `DiscRelease.Known`.
- **A new tool**: subclass `ToolComponent` (or `PinnedArchiveComponent` for one archive) and `ToolComponents.Register`
  it from a static constructor; `Register` replaces by ID. Put any pins in an embedded file read like `EnginePins`.

## Tests

`TT Lab.Core.Tests`: `Discs/DiscReaderTests`, `Discs/DiscReleaseTests`, `Projects/ReleaseRecordTests`,
`Patching/BinaryPatchTests`, `Tools/ToolInstallTests`, `Util/SafeExtractionTests`, `Util/FileLockTests`,
`Util/FileListingTests`. `TT Lab.Tests`: `Tools/InstallToolsDialogueTests`. `TestSupport/TinyIso` makes ISO 9660 images
of given files (a UDF sequence, versions and record flags on demand), XDVDFS images through `XboxImageMaker`,
`SYSTEM.CNF`, a CRC-balanced executable and an XBE certificate; `TestSupport/FakeHttp` serves bytes by URL, counts
requests, fails on demand and can hold a body partway until cancelled.

## See also

- [engine.md](engine.md): the engine's tool components and pins
- [mods.md](mods.md): release checks of the install plan
- [user-folders.md](user-folders.md): `UserFolders`, `SafeExtraction`, `FileLock`, `FileListing`
- [apps/converter.md](../apps/converter.md) and [apps/modmanager.md](../apps/modmanager.md): what reads players' discs
