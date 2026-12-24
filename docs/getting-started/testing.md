# Testing

TT Lab has five xUnit test projects and two Python suites. None of them uses game data: every test builds the data it
needs. This page explains which project a test belongs in, the helpers that build projects, discs and models for
tests, how UI tests drive real editors headless, and the pitfalls that make tests pass locally and fail on CI.

## Running the tests

```bash
dotnet test "TT Lab.sln"                       # every C# test project
dotnet test "TT Lab.Core.Tests/TT Lab.Core.Tests.csproj" --filter "FullyQualifiedName~Overrides"
dotnet test "TT Lab.sln" -c Release            # what CI runs (see below)
taskset -c 0 dotnet test "TT Lab.Tests/TT Lab.Tests.csproj" -c Release --filter "FullyQualifiedName~Editor"   # races, see below

cd "TT Lab/BlenderTools" && python -m unittest discover -s tests    # the add-on, without Blender
python -m unittest discover -s scripts/tests                         # scripts/, from the repository root
```

`TT Lab.Core.Tests` runs in seconds. The UI tests in `TT Lab.Tests` take minutes.

## Which project a test goes into

| Project | What it tests | References |
|---|---|---|
| [TT Lab.Core.Tests](../../TT%20Lab.Core.Tests/) | TwinTech's formats and AgentLab, assets and their data, model files, building, overrides, mods, the project manager opening projects headless, discs, patching, PCSX2's tools, the plugin system's core, `Log`, `Preferences`. | TT Lab.Core and TwinTech only, no Avalonia. |
| [TT Lab.Tests](../../TT%20Lab.Tests/) | The editor: view models, editors, panels, commands, the viewport's math, the Blender link, anything needing TT Lab's types, Splat, a ReactiveUI scheduler or an Avalonia application. | TT Lab. |
| [TT Lab.ModManager.Tests](../../TT%20Lab.ModManager.Tests/) | The ModManager, headless over its own `App`. | The ModManager. |
| [TT Lab.Pc.Tests](../../TT%20Lab.Pc.Tests/) | The PC package's writers. | TT Lab.Pc. |
| [TT Lab.Converter.Tests](../../TT%20Lab.Converter.Tests/) | The converter, headless over its own `App`. | The converter. |

Put a test in `TT Lab.Core.Tests` whenever it can go there. A test that needs anything of TT Lab goes into
`TT Lab.Tests`, and so does a file mixing both (TT Lab's part of the preferences has its own `UiPreferencesTests`).
[`CoreBoundaryTests`](../../TT%20Lab.Core.Tests/Architecture/CoreBoundaryTests.cs) fails when the core, or anything it
references, brings in a UI framework, see [../architecture/overview.md](../architecture/overview.md).

TT Lab.Core makes its internals visible to every test project (and to the programs on it). TT Lab makes its internals
visible to `TT Lab.Tests`, and the ModManager to its tests. A test helper that exposes an internal type is internal
itself. xUnit needs a test method and its data to be public, so a theory over an internal type takes a public stand-in
(a name, or `object`) and converts it inside the test.

## Made-up data: the shared helpers

Every test project compiles [TestSupport/](../../TestSupport/) (`<Compile Include="..\TestSupport\**\*.cs" LinkBase="TestSupport" />`).
Its helpers use TT Lab.Core and TwinTech alone, in the namespace `TT_Lab.Tests.Support`:

| Helper | What it makes |
|---|---|
| [`TestProject`](../../TestSupport/TestProject.cs), `ProjectCollection` | An empty project with the base packages in a temporary folder, opened for as long as it lives. |
| `TestAssets`, `TestAnimations`, `TestGeometry` | Assets, OGIs with skeletons and animations, meshes and collision. |
| `TestChunks` | A version's default chunk and level chunks (a scenery of one collision triangle) that build and unpack. |
| `FakeDisc`, `FakeRelease`, `TinyIso`, `TestXbe`, `TestElf` | A release's disc of made-up game files (SYSTEM.CNF, an executable balanced to the release's CRC, a Crash6 archive or the Xbox's loose files and certificate), disc images, ELF files. |
| `TestArchives`, `TestMusicBanks` | The game's archives and music banks. |
| `TestMod`, `CarriedPlugins`, `TestPlugins` (+ `TestPlugins.targets`) | Mods packed for a test project, the test plugins staged for the tests. |
| `FakeHttp`, `FakeEngine`, `TestDotnet` | Downloads, the engine's build tools, the dotnet host for tests that start .NET processes. |
| `BuiltChunks`, `TestFolders` | What a build built, a folder's files and their hashes (to show a step wrote nothing). |
| `AddOnSchema` | The Blender add-on's `schema.json`, for the tests checking TT Lab's model files against it. |
| `TestConvertedGame` | The PC converter's output for its tests. |

`TT Lab.Tests` adds its own in [TT Lab.Tests/Support/](../../TT%20Lab.Tests/Support/): `TestApplication`,
`TestMainThreadScheduler`, `TestEditors`, `TestShell`, `TestBlender`, `FakePresenceClient`, `BlueprintEditors`,
`BindingErrors` and `TestProject.Ui`.

### Tests with a project

```csharp
[Collection(ProjectCollection.Name)]
public sealed class MyTests
{
    [Fact]
    public void SomethingAboutAnAsset()
    {
        using var project = new TestProject(legacy: false);
        var texture = project.Add(new Texture(), "Picture", id: 0x10);
        // ... act on it, project.Reopen() to read it back from the files ...
    }
}
```

The opened project is global: the core reaches it through `ProjectContext` and still works relative to the current
directory (see [../architecture/threading.md](../architecture/threading.md)). So every test with a project has to be in
`[Collection(ProjectCollection.Name)]`, which turns off parallel runs. Each test assembly has its own collection, and
the assemblies run in separate processes.

What `TestProject` gives you:

- `legacy` is `true` by default: the game's packages are written in place (legacy mode), which is what tests written
  before they were read-only expect. Pass `legacy: false` to test overrides, see
  [../core/overrides-and-mod-layers.md](../core/overrides-and-mod-layers.md).
- `Add<T>` registers an asset in the Global PS2 package (or the package given).
- `WriteRetail()` writes the project the way unpacking does, and `Reopen()` writes the project file and reads the
  project back (`ReopenAsync` from the UI thread).
- `BuildProjectTree` makes the package folders the way opening a project does. The tree and the editors only follow the
  file system with `FollowsFiles = true`, for tests of what other programs write: the watcher looks at the files half a
  second after they changed, in the middle of a test on a busy machine, and takes what the test made and hasn't saved
  for deleted. A test building the tree through the manager passes `follows: false`.
- `Dispose` first waits for what a save goes on doing in the background (renamed default particle systems followed in the
  other chunks and scripts). It runs in its test's dispatcher: left half done it never ends, and the next test closing
  every editor waits for it for good. Work a test starts and TT Lab waits for elsewhere has to end with its test.
- `Manager` is the `ProjectManager` it's opened with. That manager has none of TT Lab's dialogues (the core's
  `HeadlessProjectHost` asks nobody), so tests answer its questions through its seams: `AskToMigrate`,
  `AskForRetailDiscs`, `TellMigrated`, `PreferredDiscFolder`.

In `TT Lab.Tests`, `TestProject.Ui.cs` hooks the partial methods `Connecting`, `Opening` and `Closing`: the core is
connected to TT Lab first (`CoreWiring.Connect`, like the app does), the manager goes into the service locator, and
`Tree` holds the project tree's rows. The core finds open editors through the service locator, so a test has none open
unless it registers some: [`TestEditors`](../../TT%20Lab.Tests/Support/TestEditors.cs) registers TT Lab's editors the way
the app has them. Editors with a viewport can't be shown, because the tests have no GL.

## UI tests

UI tests use `[AvaloniaFact]` and run in the headless [`TestApplication`](../../TT%20Lab.Tests/Support/TestApplication.cs).
It renders with Skia, so bitmaps encode, and it has the app's `ViewLocator`, Dock theme and view registrations. Real
editor panels and tabs can be shown and driven with key and mouse input.

Rules that keep them reliable:

- **Any test creating ReactiveUI objects is an `[AvaloniaFact]`**, so it runs after the application has set
  ReactiveUI's schedulers.
- **The main thread scheduler is `TestMainThreadScheduler`, not `AvaloniaScheduler`.** The headless session resets
  `Dispatcher.UIThread` between tests. A thread pool thread asking for the dispatcher afterwards (a code editor's live
  check finishing after its test) got one claiming every thread. That created Avalonia's `MediaContext` on the wrong
  dispatcher, and no later test's window was laid out after `Show()`.
- **What an editor does in the background stops with it.** The headless session ends a test by running the jobs still
  queued, after the test's result is set. One that throws (it looks for the closed project's assets) would leave the
  ended test's dispatcher to every later test. `TestApplication` keeps the exception instead, and the next test with a
  `TestProject` fails with "Not this test: one before it left a job that threw once it was over" and its stack trace.
  A layout pass left over is let be (`EndedTests`, all three test applications): the session disposes its fonts before it
  runs what's queued, so measuring text throws there whatever the test did.
- **Text compared with what's always written with LF line ends gets `.ReplaceLineEndings("\n")`.** A raw string has the line
  ends of its source file, CRLF in a checkout on Windows.
- **A file something may still be writing is read with `TestFiles.ReadShared`.** On Windows `File.ReadAllText` throws while
  the file is being written, and what writes it throws while a polling test reads it.
- **Every test application registers Inter (`WithInterFont`), the font the apps bring.** Without it text is as wide as the
  system's own font, which differs between computers and CI's runners.
- **Wait by polling, never with fixed delays.** Views appear and tabs close asynchronously.
- **Render before clicking.** Clicks, `InputHitTest` and `CaptureRenderedFrame` go by what the compositor got last, and
  a commit waits until the render timer has taken the one before it. A test showing a window right after another test
  can click into nothing. Tests that click run `Dispatcher.UIThread.RunJobs()`,
  `AvaloniaHeadlessPlatform.ForceRenderTimerTick()` and `RunJobs()` again first (see `Render()` in
  [`PrefabDragAndSearchTests`](../../TT%20Lab.Tests/Editor/PrefabDragAndSearchTests.cs)).
- **Poll a few render ticks for a captured frame's pixels** (`FontEditorTests.PagesAreShownTheRightWayUp`).
- **Binding errors fail tests where they're checked**: [`DockLayoutTests`](../../TT%20Lab.Tests/Editor/DockLayoutTests.cs)
  shows every panel and fails on any binding warning, through `BindingErrors`.

Code that needs a GL context isn't tested, but the rendering math is: camera projection, gizmo picking and dragging,
splines, environment mapping, draw order (`TT Lab.Tests/Rendering/`).

## Snapshots, fixtures and optional tests

Some tests compare against files kept in the repository, and write them again when an environment variable says so.
Review the diff of what they write before committing it.

| Variable | What it does |
|---|---|
| `UPDATE_SNAPSHOTS=1` | Writes the snapshots again: the public surface (the plugin API, `PublicSurfaceTests`) and the plugin API's reference made of it, `Plugins/API.md`, the menus (`MenuSnapshotTests`), the editors' metadata (`EditorMetadataSnapshotTests`). |
| `TTL_UPDATE_FIXTURES=1` | Writes the Blender add-on's model fixtures (`TlmFixtureTests`) after a model format change. |
| `TTL_BLENDER=<blender executable>` | Runs the end-to-end tests with a real Blender (`BlenderLinkEndToEndTests`). Without it they do nothing. |
| `TT_LAB_ONLINE_TESTS=1` | Runs the tests that download things (`EngineToolsOnlineTests`). CI's `online-tests` input sets it. |

The add-on's tests import its modules without Blender through the fakes in `TT Lab/BlenderTools/tests/fakes.py`. The
scripts that need a real Blender (`blender_*.py` in the same folder) are run inside Blender, see
[../blender-addon/README.md](../blender-addon/README.md).

## Tests that fail only on CI

CI builds and runs the tests in **Release**. Debug builds pass things to the tests that Release builds don't: a theme
that only came with `Avalonia.Diagnostics`, which Release builds keep to TT Lab itself, is the usual one. After using
another package's types in a test, build the tests with `-c Release` too.

The Windows runner is slower and has coarser file times than a typical Linux machine:

- **Timing**: run the suite on one CPU core to reproduce its races, `taskset -c 0 dotnet test ...`.
- **Stalls**: the runner's disk now and then holds a test up for half a second or more, and what TT Lab does in the
  background once things are quiet (legacy mode's record after 500 ms, the link index after 300 ms) runs in the middle of
  it. [scripts/stalling_files.c](../../scripts/stalling_files.c) preloaded does that to a test's files on Linux.
- **File times**: Windows file systems keep write times to their clock's tick (about 16 ms), so code that tells files
  apart by length and write time misses a file written twice in one tick, which a test does now and then. What keeps
  anything read of a file goes by `AssetFileStamps.KeyOf`, or doesn't keep it while the file is recent
  (`AssetFileStamps.IsRecent`). Tests give both writes the same time with `TestFiles.PutInOneTick`. To find such code on
  Linux, run the tests with [scripts/coarse_file_times.c](../../scripts/coarse_file_times.c) preloaded: every file's
  write time is rounded down to a second, so what fails now and then on Windows fails every time.
- A test running 20 minutes is taken for a hang (`--blame-hang-timeout 20m`) and dumped. The slowest tests take about
  one.

[ci-and-publishing.md](ci-and-publishing.md) describes the workflow.

## See also

- [building-and-running.md](building-and-running.md)
- [../architecture/overview.md](../architecture/overview.md): the core/UI boundary the test projects follow.
- [../editor/avalonia-notes.md](../editor/avalonia-notes.md): the Avalonia behaviour behind several of these rules.
