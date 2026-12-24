# Mod packages: the format, installing and exporting

A **mod** is a `.ttmod` file: a zip of a manifest, the project's own packages, the plugins it needs and its engine
changes. Modders make one with Build > Export Mod...; players install mods with the ModManager, which puts them together
with the game on their own disc and writes a new image (or a `Mods.zip` for the PC port).

This page covers the format and its strict reading, versions and IDs, the install plan (which versions, which order,
what's refused), the installer, and the export. How mods are used inside a project (mod layers, overrides, the IDs
builds give colliding assets) is in [overrides-and-mod-layers.md](overrides-and-mod-layers.md); the ModManager's UI is
in [apps/modmanager.md](../apps/modmanager.md).

## Where in the code

| File / type | What it does |
|---|---|
| [`Mods/ModManifest.cs`](../../TT%20Lab.Core/Mods/ModManifest.cs) | `manifest.json`: fields, strict reading, `Validate`, `WhyNotCompatible`; `ModDependency`, `ModPlugin`, `ModContents` |
| [`Mods/StrictJson.cs`](../../TT%20Lab.Core/Mods/StrictJson.cs) | Strict JSON reading with located messages, and byte-stable writing |
| [`Mods/ModId.cs`](../../TT%20Lab.Core/Mods/ModId.cs), [`SemVer.cs`](../../TT%20Lab.Core/Mods/SemVer.cs), [`VersionRange.cs`](../../TT%20Lab.Core/Mods/VersionRange.cs) | IDs, versions and ranges |
| [`Mods/ReleaseRecord.cs`](../../TT%20Lab.Core/Mods/ReleaseRecord.cs), [`EngineManifest.cs`](../../TT%20Lab.Core/Mods/EngineManifest.cs), [`PluginConsent.cs`](../../TT%20Lab.Core/Mods/PluginConsent.cs) | Parts of the manifest and of installs |
| [`Mods/ModPackageLayout.cs`](../../TT%20Lab.Core/Mods/ModPackageLayout.cs), [`ModPackage.cs`](../../TT%20Lab.Core/Mods/ModPackage.cs), [`ModPackageWriter.cs`](../../TT%20Lab.Core/Mods/ModPackageWriter.cs) | What a package holds, reading and writing one |
| [`Mods/Install/`](../../TT%20Lab.Core/Mods/Install/) | The plan (`ModLibrary`, `Compatibility`, `LoadOrder`, `EngineChain`, `InstallPlan`) and the installer (`ModInstaller`, `RetailCache`, `ModStore`, `InstallProject`, `InstallTarget`, `ImageTarget`, `InstallProgress`) |
| [`Mods/ModConflicts.cs`](../../TT%20Lab.Core/Mods/ModConflicts.cs), [`ModIds.cs`](../../TT%20Lab.Core/Mods/ModIds.cs) | What mods do to each other; the IDs colliding assets are built with |
| [`Mods/Export/`](../../TT%20Lab.Core/Mods/Export/) | `ModInfo`, `PackageRenamer`, `ModNames`, `ModExporter`, `ExportPlan`, `ExportGate`, `ModProviders`, `IModPluginParts`, `IEngineChanges` |
| [`TT Lab.Pc/Mods/PcTarget.cs`](../../TT%20Lab.Pc/Mods/PcTarget.cs) | The PC port's install target (see [pc-package.md](pc-package.md)) |
| Editor: [`ExportModCommands.cs`](../../TT%20Lab/Commands/ExportModCommands.cs), [`ExportModDialogue`](../../TT%20Lab/Controls/ExportModDialogue.axaml.cs), [`ExportModViewModel.cs`](../../TT%20Lab/ViewModels/Mods/ExportModViewModel.cs) | Build > Export Mod... |

## The manifest

`ModManifest` is a package's `manifest.json`:

| Field | Meaning |
|---|---|
| `Format` | 1 (`CurrentFormat`). A newer format is refused before anything else |
| `Id` | `author.name` (see [IDs](#ids-versions-and-ranges)) |
| `Name`, `Version`, `Authors`, `Description`, `Preview` | What the player sees; `Version` is semver; `Preview` names `preview.png` |
| `TtLab` | The TT Lab version that exported it (the core assembly's) |
| `PluginApi` | The plugin API it was exported with |
| `Exported` | UTC to the second (`2026-10-19T12:00:00Z`) |
| `NewAssetVariation` | The variation the mod's new assets were made with |
| `Packages` | Its packages: `<id>`, then `<id>.<name>` |
| `Releases` | One `ReleaseRecord` per platform it has something of |
| `Dependencies` | `ModDependency(Id, Range)` |
| `Plugins` | `ModPlugin(Id, Version, PluginApi, Folder, Sha256)`: carried plugins' core parts, `Folder` is `plugins/<id>` |
| `Engine` | `EngineManifest`: `Release`, `BinaryPatch` (`engine/<retail executable>.ttpatch`, format TTLXPAT1), optional `AgentLab` and `BasedOn` ([engine.md](engine.md#engine-mods)) |
| `Contents` | Per platform: overrides, new assets and chunks, for the player |

### Strict reading

Mods are anyone's files, and a mod made by a newer TT Lab must never be half-read. So the manifest is read by hand
through Newtonsoft's `JObject` (`StrictJson`), and every message says where the problem is:

- a key this TT Lab doesn't know is refused ("made by a newer one?"), and so are keys given twice, values of another type
  and missing required ones;
- date-like text is kept as text (Newtonsoft would turn it into a date), a byte order mark in front is passed over, and
  the file is at most 4 MB (`ModPackage.MostManifestBytes`);
- it's written indented with LF, UTF-8 without a BOM, nulls written: the same manifest is always the same bytes.

`Validate()` lists every problem: the ID's grammar, packages named `<id>` then `<id>.<name>` with names that are
folders on every system, one release per platform with lowercase hex hashes (the way `FileListing` writes them), the
dependencies, the plugins, the engine section against the releases and dependencies (`BasedOn` must be one of the
dependencies), and the contents.

`WhyNotCompatible(ttLab)` refuses a newer format, a mod exported with another major TT Lab or a newer one, or a carried
plugin of a plugin API this TT Lab doesn't load (`PluginApi.LoadsCore`).

## IDs, versions and ranges

- **`ModId`**: `author.name`: lowercase ASCII letters, digits, `-` and `_`, exactly one dot, 1-32 characters on each
  side. Neither part may be a Windows device name (con, prn, aux, nul, com0-com9, lpt0-lpt9), because Windows opens the
  device for any file or folder of such a name, whatever follows a dot, and the package's folders couldn't be extracted
  there. Plugin IDs follow the same grammar. `Suggest(author, name)` takes accents off, turns the rest into `-` and
  gives a device-named part a fallback (`con-author.nul-mod`), so a suggested ID is always valid.
- **`SemVer`**: semver 2.0 (numbers fit an int; build metadata left out of precedence but not of equality).
- **`VersionRange`**: npm's comparators (exact or `=`, `>=`, `>`, `<=`, `<`, `^`, `~`, ANDed by spaces). A pre-release
  only satisfies a range with a pre-release comparator of its own `MAJOR.MINOR.PATCH`. `^` and `~` work up to the
  largest numbers (`~1.2147483647.0` goes up to `2.0.0`, `^2147483647.0.0` has no upper bound). `TryParse` and `WhyNot`
  never throw.

## The package

`ModPackageLayout` says what a `.ttmod` holds, all of it named by its manifest:

```
manifest.json
preview.png                  when the manifest names a preview
assets/<package>/            one per package, each with <package>.json
plugins/<id>/                one per carried plugin, each with plugin.json and core/
engine/                      the engine changes' files
```

Entries use `/` (a backslash is refused); absolute names, `.` and `..`, characters and trailing dots or spaces Windows
refuses, names past 200 characters (`MostEntryLength`), and two entries differing only in case are all refused, so a
package reads the same on every system. `RequiredEntries(manifest)` and `Check(manifest, entries)` do the work.

- **`ModPackage.Open(path)`** opens a zip that can seek (`manifest.json` needn't be its first entry) and refuses one past
  200,000 entries, one whose central directory doesn't read, one without a valid manifest or laid out otherwise
  (`ModPackageException`, an `IOException` listing every problem). `ReadManifest` reads only the manifest, checked the
  same way. `ReadEntry` is bounded. `ExtractTo` goes through `SafeExtraction` with `Limits` (200,000 entries, 8 GB, a
  compression ratio of 200 at most) and refuses links.
- **`ModPackageWriter`** writes the manifest first, stores PNGs uncompressed, dates every entry at the export (so the same
  mod is the same bytes), only accepts entries the layout has a place for, refuses a second entry whose name differs
  only in case as it's added, and `Finish` checks like `Open` does, by exact names: what the writer finishes is exactly
  what `Open` takes.

## The install plan

The plan works out, from manifests alone, what an install takes. The ModManager runs it again on every change; nothing
in it reads more than manifests (free disk space, plugin consent and installing are the installer's).

```mermaid
flowchart LR
    lib["ModLibrary.Read(folder)"] --> req["InstallRequest<br/>Library, Enabled, Order, Pinned, Disc, TtLab"]
    req --> versions["choose versions<br/>(rounds until settled)"]
    versions --> order["LoadOrder.Arrange"]
    order --> release["Compatibility.CheckRelease<br/>per mod"]
    order --> engine["EngineChain.Choose"]
    order --> plugins["plugins: newest version,<br/>last carrier's part"]
    release --> plan["InstallPlan<br/>Mods, Pulled, Engine, Plugins,<br/>Problems, Warnings"]
    engine --> plan
    plugins --> plan
```

### The library

`ModLibrary.Read(folder, previous)` takes every `.ttmod` directly in the folder (the extension matched in any case, by
hand: Linux's patterns match case, Windows' short names match more). A file's manifest is read again only when its
length or write time changed since `previous`. A `LibraryMod(Path, Manifest, Problem, Length, LastWriteTimeUtc)` of a
file that isn't a mod keeps the reason. A second file of the same mod version is a copy, refused naming the first; once
the first is gone, the copy is used. `ModLibrary.Of(mods)` makes a library in memory; `VersionsOf` (newest first),
`Find`, `Newest` and `Ids` look things up.

### Compatibility and the disc

`Compatibility.WhyNot(manifest, ttLab)` is `WhyNotCompatible`. `CheckRelease(manifest, DiscIdentity)` compares a mod with
the player's disc (`DiscIdentity(DetectedRelease, Fingerprint?)`, the fingerprint null while `DiscFingerprint` is still
working) and returns a `ReleaseMismatch`:

| Kind | Example |
|---|---|
| `OtherVersion` | "has nothing of the PS2 version ... it installs on Xbox PAL" |
| `OtherRelease` | "needs PS2 PAL 1.01, the disc is PS2 NTSC 1.00" |
| `OtherFiles` | the disc's executable, or its fingerprint once known, isn't the release's: "a modified disc or a bad dump" |

Other files are a problem, not a warning: only the exact release installs.

### Load order

`LoadOrder.Arrange(mods, playerOrder, out cycle)` is Kahn's algorithm with the player's order deciding among the mods
whose dependencies are placed: a dependency keeps the player's place, and a mod put above its dependency goes right below
it. Mods the order lacks come after, by ID; a circle comes back in the order it goes. `Move(mods, order, id, index)`
drops a mod at a place and arranges again, returning the reasons for the mods pushed ("c depends on a, it goes below
it"). `DependentsOf(id, mods)` is what disabling a mod asks to disable too.

### The engine chain

Only one engine can be installed. `EngineChain.Choose(enabledInLoadOrder)` returns an `EngineChoice`:

- `None` when no enabled mod has engine changes;
- `Use`: the last engine mod of one `BasedOn` chain, with the `Chain` from its first link up;
- `Refuse` with the reason and the mods: two engine mods neither built on the other, or a link whose mod isn't
  installed, is enabled in another version, has no engine changes, has another source patch than `BasedOn`'s SHA-256,
  or is made on another decomp commit.

### Resolving

`InstallPlan.Resolve(InstallRequest)` gives:

- `Mods` (`PlannedMod(Source, Pulled)`) in load order, and `Pulled`: mods in only because enabled ones depend on them;
- `Engine`, the chain's choice;
- `Plugins` (`PlannedPlugin`): for each plugin the mods carry, the newest version any of them carries, the part of its
  last carrier in the load order, and every mod carrying that version;
- `Problems` (refuse the install) and `Warnings` (don't), each a `PlanProblem(Message, Mods)`;
- `CanInstall` and `WhyNotReady` (a problem, no disc, the disc's files still being checked).

Every mod in play (the enabled ones and what the chosen versions depend on) gets the newest version this TT Lab installs
that every chosen mod depending on it accepts (an engine built on another's engine needs its exact version), or the
pinned one. Choosing a version can change dependencies, so this repeats until the choices settle, and gives up with a
problem naming the mods after 32 rounds.

Problems name: an enabled mod the library lost, a missing dependency ("The library has no z.gone: a.one needs ^1.0.0 of
it"), ranges no version satisfies (with what the library has), a pin that isn't there or isn't accepted, a mod of which
no version installs here, a circle, release mismatches (told once for all mods of a reason), the engine chain's refusal,
an engine of another release or executable, and plugins carried in two majors (an install loads the newest, which
doesn't read what an older major made). Warnings: an Xbox disc (engine changes are left out) and no mods enabled.

## Installing

`ModInstaller.RunAsync(ModInstallRequest, progress, ct)` runs on the task pool (`Task.Run`). A `ModInstallRequest` has the
`Plan`, the `Disc` (an image or a folder), the `Target` (an `ImageTarget` by default), the `Output`, the ModManager's
`DataFolder` and the `Consents` for carried plugins.

```mermaid
flowchart TD
    plan["Plan: WhyNotReady, target.WhyNotOutput,<br/>free space"] --> rel["Release: RetailCache lock + Ensure<br/>(disc copied, game unpacked, once per release)"]
    rel --> mods["Mods: ModStore.Extract each"]
    mods --> plug["Plugins: CarriedParts.Prepare + load<br/>(only those the player allowed)"]
    plug --> check["Mods: ModStore.Check each"]
    check --> compose["Compose: InstallProject.Open"]
    compose --> conflicts["Checks: ModConflicts.Compute<br/>(chunk path collisions block)"]
    conflicts --> target{"Target.Make"}
    target -- ImageTarget --> build["Build: BuildFiles in the install folder"] --> image["Image: engine executable,<br/>stage, write the image"]
    target -- PcTarget --> pc["Package: Mods.zip over<br/>the converted game"]
```

The phases are `InstallPhase` values reported through `InstallProgress`:

1. **Plan**: the plan is checked, and the target's `WhyNotOutput` (an image over the disc it's made of, or into the
   disc's folder, is refused: nothing an install reads is written), and free space (`CheckFreeSpace`: the target's
   room and about twice the disc's for a new cache).
2. **Release**: `RetailCache` keeps one cache per release in the data folder, `releases/<release id>-<fingerprint[..12]>`:
   the disc's files copied read-only (`disc`, never linked to the player's input), the game's packages unpacked of them
   (`retail`), the composed project's folder (`install`, whose build cache is kept between installs) and the image's
   staging tree (`stage`). An install holds the cache's `.lock`. A cache is made again for another unpack format or
   files that aren't the manifests' lengths.
3. **Mods**: each mod is extracted once per version and SHA-256 (`ModStore.Extract`, `mods/<id>/<version>-<sha256[..12]>`).
4. **Plugins**: the plan's plugins are prepared from the extracted mods (`CarriedParts.Prepare` into
   `<DataFolder>/plugins`, copied, checked by SHA-256 and loaded from the copy), each only when the request's consents
   allow it. A part not allowed, or that doesn't load, refuses the install. This happens before the mods' files are
   checked, because those can be of the plugins' asset types. See [plugins.md](plugins.md#plugins-that-mods-carry).
5. **Mods** again: `ModStore.Check` validates each mod's files against the packages of the mods it depends on.
6. **Compose**: `InstallProject.Open` makes a composed project of the cached game packages and the mods (the other
   version's packages empty).
7. **Checks**: `ModConflicts.Compute`. Only chunks at one path block an install; value conflicts and new IDs are listed.
   Colliding IDs are installed with the IDs builds give them (`ModIds`, see [ids.md](ids.md)).
8. The **target**: `InstallTarget.Make(InstallRun)`.
   - `ImageTarget`: **Build** (`BuildFiles` into the install folder's build), then **Image**: an engine mod's
     executable made and checked through `EngineInstall` into the install folder's `build/engine` and put in place of
     the game's, then the image methods ([building.md](building.md#making-the-images)). The engine mod's commands are
     the composed project's (`ProjectAgentLab` takes the chosen engine mod's `engine/agentlab.json`).
   - `PcTarget` (in TT Lab.Pc, PS2 only): **Package**, see [pc-package.md](pc-package.md#mods-for-the-pc-port).

A failure is a `ModInstallException` of its phase (logged like a build failure); a cancel an
`OperationCanceledException`. Either way what the last install made stays as it was: images are written next to their
place and moved over the old one only when whole. Whatever happens, the composed project is closed, the stage emptied,
the lock released and the current directory put back (opening the composed project moves it).

`ModInstallResult` has the output, the release, the conflict report, the time taken and `LeftOut`: what the target took
nothing of (engine changes for the PC port, for example), a line each for the player.

`TestSupport/FakeRelease` is a made-up disc TT Lab unpacks and builds, for installer tests.

## Exporting

Export Mod turns the open project into a `.ttmod`.

### Mod info and package names

`ModInfo` is the project's `mod/mod.json` with `mod/preview.png`: `Id`, `Name`, `Version`, `LastVersion` (none before
the first export; the ID is fixed from then on), `Authors`, `Description`, `Dependencies` (ID to range),
`ExcludedPackages`, `Platforms` and the `Preview` (scaled to fit 1280x720, `PreviewOf`). It's read leniently and written
after every export. `Suggest(project, author)` fills it the first time, `NextVersion` bumps the version,
`DefaultRange(version)` is `^version`.

`PackageRenamer` names the exported packages after the mod: the project's own package becomes `<id>` and each user
package `<id>.<package>`. Only URIs of exactly those packages change; IDs made of URIs are made again; command packs in
JSON data, chunks' metadata and override deltas are renamed like scripts (URIs renamed, names kept). A plugin's own
file format with links is renamed by the plugin's rewriter (`RenamePluginFile`). `PackageRenamer.Of(project, info)` and
`UserPackagesOf(project)` are the export's selection of packages; `ModNames` holds the same for IDs made of data, so
the build cache knows when renaming changes an ID.

### Planning, the gate and writing

1. `ModExporter.PlanAsync(project, info, progress, ct)` lists the project's own and user packages' files and the
   project's overrides into an `ExportPlan`, then runs `ExportGate.CheckAsync`.
2. `ExportGate` returns `ExportProblem`s, errors and warnings, each saying why:
   - **errors**: the game's packages not what unpacking made of them (legacy mode, retail writes, changed files, orphan
     overrides); an invalid ID, name, version or range, or a range that doesn't take the version the project has;
     editors with unsaved changes; a version without a release record, or a dependency of other releases; links of the
     exported files to what the mod won't have; chunks at a path a dependency has; plugins whose core parts can't go
     in; engine changes that can't be exported; entries the package can't have; a package named like the mod's; links
     of a plugin's format the plugin can't rewrite;
   - **warnings**: a version not past the last export, identical data files skipped, packages' own overrides left out,
     packages left out or empty, references naming what the mod won't have, and new assets with an ID one of the
     dependencies has ("the mod keeps its own ID, installs give it another").
   - The link check leaves out what assets keep in their parameters (a Blender material's `BlenderOwner`), and the
     reference warning leaves out the parts a model file is made into (rigid models, skins, meshes, collision, dynamic
     scenery), which only exist while their owner's data is read.
3. `ModExporter.WriteAsync(plan, output, progress, ct)` writes `<output>.part` (by default
   `build/mods/<id>-<version>.ttmod`, `DefaultOutput`) and moves it into place. It adds the plugins the project needs
   that have a core part, as `plugins/<id>/` (`ModProviders.PluginParts.Find`: `plugin.json` without its editor part,
   and `core/`'s files; the manifest names each part by its SHA-256), and the engine's changes
   (`ModProviders.EngineChanges`). Packs are checked for names left of old packages.

`ModProviders` is set in its own static constructor (`EngineExport` and `PluginParts`), so the core has both before
anything reads them; `IModPluginParts` and `IEngineChanges` are the contracts.

### The dialogue

Build > Export Mod... (`ExportModCommands`, group Mods, order 250; disabled in legacy mode and while the project is
busy) opens `Controls/ExportModDialogue` over `ViewModels/Mods/ExportModViewModel`:

- mod.json's fields, or the first export's suggestion (`UiPreferences.ModAuthor` remembers the author);
- the ID read-only once exported (Change ID... asks first); the dependencies' ranges checked as typed; the versions
  with their releases, the user packages, the plugins and the engine (read-only); the output following ID and version;
- the checks run again 400 ms after an edit, reusing the first check of the game's packages (`ExportPlan.Retail`);
  Check again re-runs all of them;
- Export closes the dialogue and `RunAsync` writes the package as a busy operation with the host's progress, then
  writes `mod/mod.json` and offers Show in Folder.

## Rules and pitfalls

- **Strict in, stable out.** Readers of manifests refuse what they don't understand; writers produce the same bytes for
  the same content. Keep both properties when you add a field, and remember that older TT Labs refuse any key they
  don't know: a new key makes mods unreadable to them, which `WhyNotCompatible`'s version rules (same major, not newer)
  have to account for.
- **Never write what an install reads.** The player's disc is only read; the cache only by an unpack.
- **Plugin code runs only with consent**, and only carried core parts, never editor parts.
- **Paths inside packages are portable**: the layout check is what keeps a package readable on Windows and Linux alike.
- **Installs and exports are all or nothing**: `.part` files and moves.

## Tests

`TT Lab.Core.Tests/Mods`: `ModManifestTests`, `VersionTests`, `ModPackageTests`, `InstallPlanTests`, `EngineChainTests`,
`LoadOrderTests`, `ModLibraryTests` (`PlanMods` makes the made-up manifests), `ModInstallerTests`, `InstallTargetTests`,
`ModExportTests`, `ModExportRoundTripTests`, `ModIdsTests`. `TT Lab.Tests/Mods/ExportModDialogueTests`. The ModManager's
own tests are listed in [apps/modmanager.md](../apps/modmanager.md#tests).

## See also

- [overrides-and-mod-layers.md](overrides-and-mod-layers.md): mods in a project, mod layers
- [ids.md](ids.md): ID remapping of colliding assets
- [engine.md](engine.md#engine-mods): engine changes in mods
- [plugins.md](plugins.md#plugins-that-mods-carry): carried plugins and consent
- [discs-and-patching.md](discs-and-patching.md): releases, fingerprints, binary patches
- [apps/modmanager.md](../apps/modmanager.md), [pc-package.md](pc-package.md)
