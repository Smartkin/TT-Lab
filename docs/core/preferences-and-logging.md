# Preferences, logging and Discord Rich Presence

Three small cross-cutting services: the **preferences** store every program using TT Lab.Core shares, the **log**
(session files, the Log panel, links to source locations), and TT Lab's optional **Discord Rich Presence**. Read this
when you add a setting, log from new code, or touch how errors reach the user.

## Where in the code

| File / type | What it does |
|---|---|
| [`TT Lab.Core/Preferences.cs`](../../TT%20Lab.Core/Preferences.cs) | The store: keys, defaults, `Load`, `Save`, `GetPreference`, `SetPreference`, `PreferenceChanged` |
| [`TT Lab/UiPreferences.cs`](../../TT%20Lab/UiPreferences.cs) | The editor's own keys, registered in the same store |
| [`TT Lab/ViewModels/PreferencesViewModel.cs`](../../TT%20Lab/ViewModels/PreferencesViewModel.cs), [`Views/PreferencesView.axaml`](../../TT%20Lab/Views/PreferencesView.axaml) | The Preferences window |
| [`TT Lab/ViewModels/RecentProjects.cs`](../../TT%20Lab/ViewModels/RecentProjects.cs) | Project > Open Recent |
| [`TT Lab.Core/Log.cs`](../../TT%20Lab.Core/Log.cs) | The log: session files, `WriteLine`, events |
| [`TT Lab/ViewModels/LogPanel.cs`](../../TT%20Lab/ViewModels/LogPanel.cs), [`LogViewModel.cs`](../../TT%20Lab/ViewModels/LogViewModel.cs), [`Views/LogView.axaml.cs`](../../TT%20Lab/Views/LogView.axaml.cs) | The Log panel: batching, source links |
| [`TT Lab/App.axaml.cs`](../../TT%20Lab/App.axaml.cs), [`Program.cs`](../../TT%20Lab/Program.cs) | Unexpected exceptions, Avalonia's own log |
| [`TT Lab.Core/Util/UserFolders.cs`](../../TT%20Lab.Core/Util/UserFolders.cs) | Where logs and other per-user files go (see [user-folders.md](user-folders.md)) |
| [`TT Lab/Tools/Discord/`](../../TT%20Lab/Tools/Discord/) | `DiscordPresence`, `PresenceTracker`, `PresenceActivity`, `IPresenceClient`, `DiscordRpcPresenceClient` |

## Preferences

`Preferences` is a static store, the core's one for every program using it, kept in one JSON file.

- **The file** is `settings.json` next to the executable by default (`Preferences.FilePath`). Another program sets its
  own path before `Load`: the ModManager uses `UserFolders.ModManagerSettingsFile`, the converter
  `UserFolders.ConverterSettingsFile`.
- **The core's keys** are its constants: `Ps2DiscContentPath`, `XboxDiscContentPath`, `BuildMemoryBudget` (2048 MB),
  `Pcsx2Path`, `Pcsx2DiscImage`, `Pcsx2ReloadOnSave` (on), `Pcsx2Arguments`, `EngineToolchainPath`, `EnginePythonPath`,
  `DecompClonePath`. Their defaults are registered in the static constructor.
- **The editor's keys** are `UiPreferences`' fields, declared as
  `public static readonly string X = Register("X", default)`. Reading any of them runs the type initializer, which
  registers every default first. They keep the names they always had, so old `settings.json` files still load.
- `RegisterDefault` uses `TryAdd`: a value loaded before its default is registered stays. This matters because the
  editor's defaults register whenever and on whatever thread a key is first read, which can be after `Load`.
- Every access takes a lock.

`GetPreference<T>` converts what JSON made of a value (a whole number is a `long`, a list stays a `JToken` until it's
asked for, enums by name or number). `SetPreference` overloads raise `PreferenceChanged` only when the value changes,
and remember the key as changed.

### Saving with other programs

Several TT Labs, the ModManager and the converter can share the file, so `Save` doesn't simply overwrite it:

1. it opens the file kept to itself (`FileShare.None`, retried for about half a second; `Load` keeps writers out while it
   reads);
2. reads what's there now (strings kept as they are, so date-like text isn't rewritten);
3. puts over it only the keys changed here since the last load or save, and adds the keys it lacks;
4. writes it back.

This way, of two programs saving, the last one doesn't write back every other key as it had them: each only writes what
it changed (`PreferencesTests`).

### The editor's preferences

| Key | Use |
|---|---|
| `ProjectsPath`, `RecentProjects` | Where new projects go; the last 10 projects opened |
| `ViewportSnapping`, `ViewportTranslationSnap`, `ViewportRotationSnap`, `ViewportScaleSnap`, `ViewportGridShown`, `ViewportLodCulling`, `OgiViewerSkeleton` | Viewport settings every viewport shares |
| `LastBuildProfile` | The Build... dialogue's last profile |
| `DiscordRichPresence` | Off by default |
| `BlenderPath` | Blender's executable, found on its own when empty |
| `CodeEditor`, `CodeEditorFolderCommand`, `CodeEditorFileCommand` | The code editor engine sources and Log links open in ([engine.md](engine.md#menus-and-the-code-editor)) |
| `BehaviourEditorMode`, `BehaviourEditorSplit`, `BlueprintMinimap`, `BlueprintSnap` | The behaviour editor and blueprints |
| `ModAuthor` | Export Mod's suggested author |
| `CollapsedPreferenceSections` | Which Preferences sections are collapsed, by title |
| `SillinessEnabled` | The Log panel's easter egg picture while a project is being created |

The Preferences window's sections are General, Direct Game Launch, Engine, Blender and Discord Rich Presence
(`PreferencesViewModel`'s `*Section` constants), each an expander. Engine shows the toolchain's, Python's and the decomp
clone's paths with Choose, Forget and what's found, a note when `TT_LAB_DECOMP` names a clone, Install the tools..., and
the code editor's preset and command lines. Blender shows Blender's path and Install the add-on.

`RecentProjects` keeps `UiPreferences.RecentProjects` (`Paths`, `Add`, `Remove`, `Changed`, `WithRecentlyOpened`), saved
as soon as it changes. The shell adds a folder it opens and removes one the project manager turns down, and follows the
list only while its window is shown (`ShellViewModel.OnActivatedAsync` to `OnDeactivateAsync`): a shell subscribed for
good would live as long as the process (`RecentProjectsTests`).

### Adding a preference

- A core setting (read by the build, Play, the engine, or the ModManager): a `public const string` key in `Preferences`
  and a `RegisterDefault` in its static constructor.
- An editor-only setting: a `Register` field in `UiPreferences`.
- Never rename an existing key: users' files have it.

## Logging

```csharp
Log.WriteLine($"Finished writing {chunk.Alias}");
Log.WriteLine($"{asset.Name} has no material", Log.LogType.Warning);
```

`Log.WriteLine(text, type)` is callable from any thread. `LogType` is `Info` (default, for the user), `Warning`, `Error`,
`Debug` and `Trace` (both for the log file only, never the Log panel).

What happens to a line (`Log.Write`):

1. it's formatted (type and time first) and appended to the **session log file**, which is flushed after every line so
   the log survives a crash;
2. `Log.LineWritten` is raised on the writing thread;
3. `Log.EntryWritten` is raised after it for every line, with the line's `SourceLocation` (none for most).

`WriteLine(text, type, SourceLocation(File, Line, Column))` writes a line about a place in a file; the engine build's
diagnostics are such lines. `Log.TextStart(line)` is where a formatted line's text starts after its type and time.
`Log.Clear()` raises `Cleared` and never throws. A plugin's core part logs through its context, which prefixes its name.

### Session files

`Log.StartSession(prefix)` opens `<prefix>_<date>_<time>_<pid>.log` in `UserFolders.Logs`:

- Windows: `%LOCALAPPDATA%\TT Lab\Logs`;
- Linux: `$XDG_STATE_HOME/tt-lab/logs` (default `~/.local/state`, a relative `XDG_STATE_HOME` ignored).

The last 5 sessions of each prefix are kept, so programs sharing the folder keep their own logs: TT Lab's are
`session_*`, the ModManager's `modmanager_*`, the converter's `converter_*`. `StartSession` also hooks unhandled
exceptions and unobserved task exceptions into the file.

### The Log panel

Nothing of the UI is in `Log`. The panel listens through `LogPanel` while one is attached (`LogPanel.Attach`), and never
gets Debug or Trace lines:

- lines are queued and flushed **in batches**, at most every 100 ms at background priority, the last 500 of them as one
  edit (`LogPanel.FlushPendingLines`), because a dispatcher job and an edit per line run ahead of input and rendering:
  2000 lines a second would freeze the UI (`LogPanelTests`);
- a line with a location gets a `SourceLinkSegment` over its text in `LogViewModel.Links` (an AvaloniaEdit
  `TextSegmentCollection`, so links move with the text and go when old lines are trimmed).

#### Source links

`Views/LogView`'s `SourceLinkGenerator` draws located lines as links (underlined, hand cursor, a left click without
Ctrl), which open the file at its line and column through `LogViewModel.OpenLocation` (`CodeEditorLauncher.OpenFile`,
with the engine folder as the folder when the file is in it). `OpenLocation` is a seam tests set (`LogLinkTests`).

### Errors that escape

An exception escaping the UI thread's work (an event handler, an `async void` method) or a ReactiveUI command nothing
observes is logged as an error, with its stack trace in the file, and TT Lab carries on (`App.LogUnexpected` through
`Dispatcher.UIThread.UnhandledException` and `RxApp.DefaultExceptionHandler`). Left alone, such an exception would end TT
Lab and every unsaved edit with it. The tests' application has neither handler. The ModManager and converter do the same in
their own `App`.

Build failures have their own reporting path, see [building.md](building.md#build-failures).

Avalonia's own log goes to the console (`Program.cs`), from its Debug level in Debug builds and from Warning in Release.
Information level is two lines per layout pass, which a Linux desktop puts into the journal.

### Rules for logging

- Use `Info` for what the user should see, `Debug`/`Trace` for detail. Don't log per-item at `Info` in loops over
  thousands of assets.
- Errors that the user must act on are `Error` lines; failures you can work around are `Warning`.
- Don't touch the Log panel from core code: the core has no UI, and the panel batches for a reason.

## Discord Rich Presence

Off by default (Preferences > Discord Rich Presence's Enabled, `UiPreferences.DiscordRichPresence`). `DiscordPresence`
is a singleton `App` starts; it uses Lachee's DiscordRichPresence library through the Discord app's local socket
(`DiscordRpcPresenceClient`, behind `IPresenceClient`).

- It looks at TT Lab every second (a background-priority `DispatcherTimer`). `PresenceTracker.Follow(PresenceInputs,
  now)` turns `PresenceInputs(Phase, ReadyAt, ActiveAsset, GameActive, HasFocus)` into a `PresenceActivity(Details,
  State, Start, SmallImage)`:

| Situation | First line | Second line |
|---|---|---|
| No project | "Deciding on what mod to start creating..." | none |
| Creating or opening one (until its tree is built) | "In the process of making the greatest mod!" | none, no timer |
| A project open | the same | the active editor's line (`PresenceActivity.LineFor`: "Editing chunk...", "Looking at a model...", ...) |
| Play's build until PCSX2 is gone (`Pcsx2Service.IsGameActive`) | the same | "Testing the mod..." |
| No TT Lab window focused (floating panels and dialogues count) for 10 minutes while a project is open and the game isn't running | "On a creative break..." | none, timer hidden, restarted afterwards |

- The active editor is the active tab of the panel last used, else the other panel's, like the History panel follows.
- The big picture is always `tt_lab_logo_512`; the small one is the editor's icon (its `Media/LabIcons` file name in
  lower case, `IconKeyOf`), only while the second line is an editor's.
- The timer counts from when the project's tree was built.
- A change is sent at most every 4 s (Discord accepts 5 updates in 20 s).
- A connection that fails or is lost drops the client (the library retries on its own and says nothing when the socket
  just goes away), and a new one connects 5 minutes later. Turning the preference off drops it. Connecting and losing
  it are Trace lines.
- The Preferences section shows a dot: dark gray off, yellow connecting, green connected, red not connected.

`DiscordPresenceTests` and `PreferencesWindowTests` use `Support/FakePresenceClient` and an injected clock.

## Tests

`TT Lab.Core.Tests`: `PreferencesTests`, `LogTests`, `Util/UserFoldersTests`. `TT Lab.Tests`: `UiPreferencesTests`,
`Projects/RecentProjectsTests`, `Editor/LogPanelTests`, `Editor/LogLinkTests`, `Editor/PreferencesWindowTests`,
`Tools/DiscordPresenceTests`. `TT Lab.ModManager.Tests/SettingsAndLogTests`.

## See also

- [user-folders.md](user-folders.md): the per-user folders
- [building.md](building.md#build-failures): how build failures are logged
- [engine.md](engine.md#diagnostics): located diagnostics
- [editor/avalonia-notes.md](../editor/avalonia-notes.md): dispatcher pitfalls
