# The ModManager

The ModManager is the players' program. They put `.ttmod` files in a library folder, choose which mods to enable and in
which order, point it at their own copy of the game, and it builds a new disc image with the mods in (or writes a
`Mods.zip` for the PC port). It runs on TT Lab.Core and TT Lab.Pc without TT Lab's editor; all the real work is the
core's install plan and installer, described in [core/mods.md](../core/mods.md). This page covers the app around them.

## Where in the code

| File / type | What it does |
|---|---|
| [`Program.cs`](../../TT%20Lab.ModManager/Program.cs) | `--self-test`, else the log session, the settings and the app |
| [`SelfTest.cs`](../../TT%20Lab.ModManager/SelfTest.cs) | What CI runs on the published executable |
| [`ModManagerSettings.cs`](../../TT%20Lab.ModManager/ModManagerSettings.cs) | Its keys in the core's `Preferences`, in its own file |
| [`ModManagerModel.cs`](../../TT%20Lab.ModManager/ModManagerModel.cs) | The library, enabled mods, order, pins, disc and the plan, worked out again on every change |
| [`App.axaml.cs`](../../TT%20Lab.ModManager/App.axaml.cs) | Fluent and TT Lab's look, the main thread, unexpected exceptions, saving settings on close |
| [`ViewModels/`](../../TT%20Lab.ModManager/ViewModels/) | `MainViewModel`, `DiscViewModel`, `TargetOption`, `InstallViewModel`, `LibraryViewModel`, `ModEntryViewModel`, `LoadOrderViewModel`, `DetailsViewModel`, `ConflictsViewModel`, `LogViewModel`, `SettingsViewModel`, `Command`, `ViewModelBase` |
| [`Views/`](../../TT%20Lab.ModManager/Views/) | `MainWindow`, `SettingsWindow`, `MessageWindow`, `PluginConsentWindow` |
| [`Services/`](../../TT%20Lab.ModManager/Services/) | `IDialogs`/`AvaloniaDialogs`, `IInstaller`/`CoreInstaller`, `IGameLauncher`/`Pcsx2Launcher`, `ModManagerMainThread` |
| [`TT Lab.ModManager.csproj`](../../TT%20Lab.ModManager/TT%20Lab.ModManager.csproj) | Version 2.0.0, assembly `TT Lab ModManager`, self-contained single file when published |

## Starting up

`Program.Main`:

1. With `--self-test`, runs `SelfTest` and exits.
2. Otherwise starts the log session (`LogPrefix` "modmanager": `modmanager_*.log` in `UserFolders.Logs`, next to TT
   Lab's `session_*.log`), loads `ModManagerSettings` and starts the Avalonia app.
3. Once the windows are gone, disconnects Avalonia's D-Bus connection (`Util/DBusShutdown`, from `Shared/`).

`App` sets Fluent and its styles with TT Lab's look over them, sets `MainThread.Current = ModManagerMainThread`, logs
exceptions that escape the UI thread or ReactiveUI (like TT Lab's `App.LogUnexpected`) and saves the settings when the
window closes.

### The self-test

`--self-test` (anywhere among the arguments) checks, one line per check, exit 0 when every check passes and 1 otherwise,
that on this machine:

- every assembly TT Lab.Core and TwinTech reference loads (a publish can lack the core's packages, see
  `Publish.targets` in [README.md](README.md#how-theyre-built));
- SkiaSharp encodes a PNG and HarfBuzzSharp shapes text (the native libraries Avalonia draws with);
- PS2ImageMaker writes a tiny PS2 ISO and `XboxImageMaker` an XDVDFS image, both read back through `DiscSource`;
- with `--plugins <folder>` (a plugin's folder or a folder of them), each plugin's core part is put into a made-up mod's
  folder the way an export writes it and loaded the way an install does (`CarriedParts`), named by its ID.

CI runs it piped (the Windows executable is a GUI one, its output only reaches a pipe) with `--plugins` pointing at the
test step's Release layouts of `TestPlugin.Core` and the sample.

## Settings

`ModManagerSettings` keeps its keys in the core's store, in its own file: `Preferences.FilePath` is set to
`UserFolders.ModManagerSettingsFile` before `Load`, never the `settings.json` next to an executable.

| Key | Meaning |
|---|---|
| `LibraryFolder` | Where the `.ttmod` files are; Documents/TT Lab Mods by default |
| `DataFolder` | The release caches and extracted mods; `UserFolders.ModManagerData` when empty (`DataFolderPath`) |
| `EnabledMods`, `ModOrder`, `PinnedVersions` | The player's choices |
| `DiscInputs`, `OutputImages` | Per version of the game: the disc used and the image written |
| `DiscPlatform` | The version shown last |
| `InstallTarget`, `PcFolder` | `Image` or `PcPort`, and the converted game's folder |
| `Fingerprints` | Disc fingerprints by an image's path, length and write time (or a folder's files'), the last 16 |

It also reads the core's `BuildMemoryBudget`, `Pcsx2Path` and `Pcsx2Arguments`. `List(key)` and `Map(key)` read a value
of another shape as empty. Consents to run carried plugins are the ModManager's own
(`ModManagerSettings.Consents`, `<UserFolders.ModManagerData>/consents.json`, whatever the data folder): TT Lab's
consents are a modder's, not a player's.

## The model

`ModManagerModel` is the single state the view models share:

- the library (`ModLibrary`, read again keeping unchanged files' manifests), the enabled mods (enabling adds what the plan
  pulls in, `Enable` returns them), the player's order (`Move`, through `LoadOrder.Move` with its reasons), the pins and
  the disc (`SetDisc(DiscIdentity)`);
- `InstallPlan.Resolve` run again on every change, raising `Changed`;
- every change kept in the settings as it's made;
- a mod whose file left the library is turned off (its row goes with it), but not while the folder itself is missing.

## The window

`MainViewModel` holds the plan's status and messages, watches the library folder (read again half a second after the
writes stop), and opens Settings. Its parts:

| Part | View model | Does |
|---|---|---|
| Disc bar | `DiscViewModel` | Image... and Folder... pick the disc; the release is read in the background, the fingerprint worked out with progress or taken from `Fingerprints`; per version its remembered disc and image; switches to the version of a disc given; "PS2 PAL 1.01 (SLES_525.68), checked" or why not |
| Install into | `TargetOption` | Disc image or PC port (the converted game's folder, read in the background when it or the disc changes, after an install and when the window is activated; the reason it can't take mods shown under it) |
| Build image / Write Mods.zip, Cancel, Play | `InstallViewModel` | See [Installing](#installing) |
| Library | `LibraryViewModel`, `ModEntryViewModel` | A row per mod ID (the version the plan takes, versions to pin) and per file that isn't a mod (keyed by path); badges Invalid, Another release, Other files, Engine, Plugins, Needed; the plan's problems and warnings as the hint; enabling pulls in dependencies and says so, disabling asks before disabling the mods that depend on it; Add mods... copies into the library (a file there of the same bytes skipped, others numbered) |
| Load order | `LoadOrderViewModel` | The plan's order; dragging (Avalonia 11.3's `DataTransfer`) or Up/Down calls `LoadOrder.Move`; a mod dropped above its dependency snaps below it and the reason is told |
| Details tab | `DetailsViewModel` | The manifest, dependencies and their state, releases, plugins, engine, contents, problems; the preview read once |
| Conflicts tab | `ConflictsViewModel` | Until an install has put the mods together: the assets two mods override, from their packages' entries; afterwards its `ModConflictReport`, blocking collisions (chunks at one path) first |
| Log tab | `LogViewModel` | `Log.LineWritten` but Debug and Trace, batched every 100 ms, the last 2000 lines |
| Settings | `SettingsViewModel`, `SettingsWindow` | Folders, each release's cache with its size and Clear, the plugins allowed (each forgotten at once, every version of it) |

Dialogues go through `IDialogs` (`AvaloniaDialogs` in the app: the window's storage provider's pickers and the
ModManager's own windows; tests answer them themselves).

## Installing

`InstallViewModel` runs installs through `IInstaller` (`CoreInstaller`: the core's `ModInstaller` with a
`ProjectManager` of its own):

1. **Consent first.** Before anything runs it asks about every plugin of the plan not allowed yet
   (`IDialogs.AskPluginConsentAsync`, `Views/PluginConsentWindow`: the plugin, the mods carrying it and its core part's
   SHA-256; Don't Allow is the default and the way out). An allowed plugin is remembered in the ModManager's consents. A
   declined one turns off the mods carrying it and the enabled mods depending on them, says so, and installs nothing
   (pressing Build image again makes the image without them).
2. It installs the plan on the disc into the image the disc bar names (or `Mods.zip` into the PC port's folder), showing
   the phase, step and progress. Cancel leaves the last image as it was. The result, or why not, follows; what a target
   left out of the mods is listed.
3. An image over the disc it's made of, or into the disc's folder, is refused (`ModInstallRequest.WhyNotOutput`).
4. The PC port's folder is looked at off the UI thread; the button works meanwhile and the install waits for the look.

**Closing the window during an install** stops the install first (`MainWindow.Attach`: `Closing` is cancelled while
`InstallViewModel.StopToClose()` says so, and the window closes on `Stopped`), so the cache's lock and the stage are
cleaned up.

**Play** (`IGameLauncher`, `Pcsx2Launcher`) boots a PS2 image in PCSX2 once one is there: `Pcsx2Install.Find` with the
settings' path and arguments, then `StartInfo(null, image, arguments)`, which boots the image's own executable (no
patched executable, host file system or PINE, unlike TT Lab's Play). When PCSX2 isn't found it asks for its executable
(`IDialogs.PickPcsx2Async`) and keeps it in the settings.

## Rules and pitfalls

- **Never reference TT Lab** from the ModManager; only TT Lab.Core and TT Lab.Pc. `BoundaryTests` will fail.
- **Never write what an install reads**: the player's disc and library are only read.
- **Consents are per program**: the ModManager never reads TT Lab's consents.
- The view models' `Command` runs without ReactiveUI's schedulers on purpose; don't swap in `ReactiveCommand`, or the
  tests' commands run on another thread.

## Tests

`TT Lab.ModManager.Tests` (xUnit, Avalonia.Headless.XUnit over the app's own `App`, `TestSupport` compiled in,
`ModManagerCollection` one at a time with `TestEnvironment`'s folders and settings):

- `SettingsAndLogTests`: settings file and keys, log session;
- `BoundaryTests`: the references and the `deps.json` (the core, nothing of TT Lab's editor);
- `LibraryTests`, `DiscAndWindowTests`, `LookTests`;
- `InstallTests`: Build image's phases, failures and cancel, Play, the Conflicts tab, the release caches;
- `PcPortTests`: the PC port target;
- `PluginTests`: consents, mods turned off, the self-test's plugins.

They run in the solution's test step.

## See also

- [core/mods.md](../core/mods.md): the plan and the installer
- [core/pc-package.md](../core/pc-package.md#mods-for-the-pc-port): `Mods.zip`
- [core/plugins.md](../core/plugins.md#plugins-that-mods-carry): carried plugins
- [converter.md](converter.md): making the folder the PC port target writes into
- [README.md](README.md): how the apps are built and published
