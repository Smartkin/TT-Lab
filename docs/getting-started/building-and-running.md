# Building and running

This page gets TT Lab's solution building and running on your machine: what to install, how to build and run each
program, the extra tools TT Lab starts, and where the programs keep their files. Read it first. Then read
[testing.md](testing.md) before your first change and [../architecture/overview.md](../architecture/overview.md) for how
the projects fit together.

## What you need

| Requirement | Why |
|---|---|
| [.NET SDK](https://dotnet.microsoft.com/download) 8 or newer | Every project targets `net8.0`. [global.json](../../global.json) asks for 8.0.0 and rolls forward to any newer major version, previews included. |
| Python 3 | The Blender add-on's tests and packaging, [scripts/fetch_tools.py](../../scripts/fetch_tools.py), the AgentLab definitions' generators. |
| A graphics driver with OpenGL 4.6 | TT Lab's viewports. [Program.cs](../../TT%20Lab/Program.cs) asks for it at start-up. |
| Blender 4.5 or newer (optional) | Working on the add-on and running its Blender tests. |
| PCSX2 2.0.0 or newer (optional) | Playing a level from the editor, see [../core/play-in-pcsx2.md](../core/play-in-pcsx2.md). |
| Your own copy of the game (optional) | Creating a project. TT Lab ships no game data, and no test needs any. |

TT Lab runs on Windows and Linux. The code that differs between them is chosen when it is compiled (see
[Platform builds](#platform-builds)), so build TT Lab on the system it's going to run on.

## Building and running

```bash
git clone https://github.com/Smartkin/TT-Lab.git
cd TT-Lab
dotnet build "TT Lab.sln"
```

The solution builds three programs:

```bash
dotnet run --project "TT Lab/TT Lab.csproj"                         # the editor
dotnet run --project "TT Lab.ModManager/TT Lab.ModManager.csproj"   # the players' mod installer
dotnet run --project "TT Lab.Converter/TT Lab.Converter.csproj"     # the PC converter
```

The editor also takes a project folder on its command line, and `--open-file <data file>` opens one asset's editor in
that project. This is how the Blender add-on's Open in TT Lab starts it. The ModManager and the converter have their
own command-line options, see [../apps/README.md](../apps/README.md).

The build has around 3,400 warnings that were there before you started. Only errors, and new warnings in code you
touched, need attention.

### What's in the solution

| Project | What it is |
|---|---|
| [TwinTech/](../../TwinTech/) | Reads and writes the game's binary formats, and compiles and decompiles AgentLab, the behaviour scripting language. C# 11, no nullable annotations. |
| [TT Lab.Core/](../../TT%20Lab.Core/) | Everything of TT Lab without a UI: assets, projects, overrides, building, Play, mods, the engine's tools, the plugin system's core. |
| [TT Lab/](../../TT%20Lab/) | The Avalonia editor. |
| [TT Lab.ModManager/](../../TT%20Lab.ModManager/) | The players' program installing mods into a disc image or the PC port. |
| [TT Lab.Pc/](../../TT%20Lab.Pc/) | Writes the PC port's resource package and level files from a project. |
| [TT Lab.Converter/](../../TT%20Lab.Converter/) | Turns a disc or a project into the PC port's files, with a window or on the command line. |
| [Twinsanity Command Interface/](../../Twinsanity%20Command%20Interface/) | A console scratch harness for TwinTech experiments, not a real CLI. |
| `*.Tests` | xUnit test projects, see [testing.md](testing.md). |
| [TestSupport/](../../TestSupport/) | Test helpers every test project compiles. |
| [Shared/](../../Shared/) | Source files the three Avalonia programs compile in (their shared look, a D-Bus shutdown workaround). Not a project. |
| [Plugins/](../../Plugins/) | The plugin SDK, the `dotnet new` template, the sample plugin and the test plugins. |
| [TT Lab/BlenderTools/](../../TT%20Lab/BlenderTools/) | The Blender add-on, Twin Tech Tools, in Python. |

[../architecture/overview.md](../architecture/overview.md) explains what depends on what and why.

## Platform builds

`TT Lab.csproj` defines `_WINDOWS` or `_LINUX` from the operating system doing the build, and TT Lab's
platform-specific code is gated by them. Only TT Lab has these symbols. The core has none: what it does differently on
each system it decides at run time. A Windows build made on Linux would have Linux's code in it.

The native libraries the core uses (`PS2ImageMaker`, which writes PS2 disc images) are in
[TT Lab.Core/Libraries/Native/](../../TT%20Lab.Core/Libraries/Native/) as `Windows/` and `Linux/` builds.
[NativeLibs.targets](../../NativeLibs.targets), which every program on the core imports, copies them:

- `CopyNativeLibs` puts them into `runtimes/<rid>/native/` of the program's output. A library's own copy would only
  reach the library's own `bin`, which is why each program imports the targets itself.
- `PublishNativeLibs` puts them next to the executable when publishing for a runtime.

## The extra tools

TT Lab starts a few programs that live outside the repository:

| Tool | What TT Lab does with it | Where TT Lab looks |
|---|---|---|
| twinmusic, twinpss ([twinstudio](https://github.com/Smartkin/twinstudio/releases)) | Open the disc's MH/MB music archives and PSS videos from the project tree. | `tools/<tool>/` next to the executable. A local `TT Lab/tools/twinmusic` and `twinpss` are copied to the output (git-ignored). |
| The decompilation's tree | Building a project's own engine, see [../core/engine.md](../core/engine.md). | `tools/decomp/<commit>/` next to the executable. |
| The engine's toolchain | The same. | The user's tools folder, see [User folders](#where-the-programs-keep-their-files). |
| PCSX2 | Play. | Found or picked in Preferences, see [../core/play-in-pcsx2.md](../core/play-in-pcsx2.md). |
| Blender | Edit in Blender, the live link. | Found or picked, see [../blender-addon/live-link.md](../blender-addon/live-link.md). |

You can fetch the twinstudio tools and the pinned decompilation before building, so the build copies them next to
TT Lab:

```bash
python scripts/fetch_tools.py --os Linux --out "TT Lab/tools"   # or --os Windows
python scripts/fetch_tools.py --decomp --out "TT Lab/tools"
```

Or install them from inside TT Lab with Tools > Install the tools. That downloads the latest twinstudio release for the
system, checks it against the SHA-256 that GitHub's API gives, and installs the engine's tools too (see
[../core/discs-and-patching.md](../core/discs-and-patching.md) for the installer).

### The Blender add-on

The add-on ships next to TT Lab when it's packaged before building. Packaging writes
`TT Lab/BlenderTools/dist/twin_tech_tools-<version>.zip`, and the build copies it to the output:

```bash
python "TT Lab/BlenderTools/scripts/package_addon.py"
```

When TT Lab starts a Blender that doesn't have it, it offers to install it (`BlenderAddonInstaller`). [TT Lab/BlenderTools/README.md](../../TT%20Lab/BlenderTools/README.md)
explains how to work on the add-on, and [../blender-addon/README.md](../blender-addon/README.md) how it's built.

## Embedded resources

Published for a runtime, TT Lab is a single file. So nothing is read from the files next to it except `settings.json`,
`layout.json`, `tools/` and the add-on's zip:

- TT Lab's `Media` folder (shaders, icons, pictures) and `Images/SadTransparent.gif` are embedded, and code reads them by
  their paths through `Util/LabResources`, which also resolves shaders' relative `#include`s.
- The core embeds what it needs the same way: the placeholder picture, the level select's PCSX2 patch, the recorded
  cutscenes' executable fixes, the engine's pins and the decompilation's requirements lock. Some are read by their
  logical resource name rather than their path in the project.
- TwinTech embeds its AgentLab definitions (`.lab`) and three JSON files (`Libraries/EmbeddedFiles`, by file name).

In a single-file publish an assembly has no `Location`, and `EnableSingleFileAnalyzer` warns when code asks for it.
Use `AppContext.BaseDirectory` for the executable's folder.

## Where the programs keep their files

| File or folder | Where |
|---|---|
| The editor's settings (`settings.json`) and dock layout (`layout.json`) | Next to the executable. |
| Logs, one file per session, each program's last 5 kept | `%LOCALAPPDATA%\TT Lab\Logs` on Windows, `$XDG_STATE_HOME/tt-lab/logs` (default `~/.local/state/tt-lab/logs`) on Linux. |
| The user's data: installed tools, plugins, the ModManager's unpacked discs | `%LOCALAPPDATA%\TT Lab` on Windows, `$XDG_DATA_HOME/tt-lab` (default `~/.local/share/tt-lab`) on Linux. `TT_LAB_TOOLS` and `TT_LAB_PLUGINS` move the tools and the plugins elsewhere. |
| The ModManager's and the converter's settings | Under the data folder on Windows, `$XDG_CONFIG_HOME/tt-lab/` on Linux. |

[`UserFolders`](../../TT%20Lab.Core/Util/UserFolders.cs) works these out, reading the environment on every access so
tests can move them. [../core/user-folders.md](../core/user-folders.md) and
[../core/preferences-and-logging.md](../core/preferences-and-logging.md) have the details.

## Your first project

Creating a project needs the game's files: the PS2 version's disc contents (PAL 1.01, NTSC 1.00 or NTSC 2.00) and/or the
Xbox version's. TT Lab copies them into the project, unpacks every chunk into assets and writes them, which takes a
while and a lot of disk space. [../core/projects.md](../core/projects.md) describes what happens.

You don't need a project to work on most of the code. The tests build every piece of game data they use themselves,
see [testing.md](testing.md).

## See also

- [testing.md](testing.md): the test projects and how to write tests.
- [ci-and-publishing.md](ci-and-publishing.md): the CI workflow and publishing the programs.
- [code-style.md](code-style.md): the code style.
- [../README.md](../README.md): the documentation's index.
