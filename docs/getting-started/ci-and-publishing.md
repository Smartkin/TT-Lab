# CI and publishing

This page covers the GitHub Actions workflow and how each program is published: what CI checks, what it uploads, and
the MSBuild pieces that make single-file publishing work. Read it before changing a project file, adding a package
reference or embedding a file.

## The workflow

[.github/workflows/build.yml](../../.github/workflows/build.yml) only runs when it's started by hand
(`workflow_dispatch`), because the repository's Actions budget is small. Its `online-tests` input turns on the tests that
download things (`TT_LAB_ONLINE_TESTS`, see [testing.md](testing.md#snapshots-fixtures-and-optional-tests)).

It runs the same steps on `windows-latest` (`win-x64`) and `ubuntu-latest` (`linux-x64`), each on its own system,
because TT Lab's platform code is chosen by the system that compiles it (see
[building-and-running.md](building-and-running.md#platform-builds)):

```mermaid
flowchart TD
    A[Test the Blender add-on<br/>python -m unittest] --> B[Package the add-on<br/>scripts/package_addon.py]
    B --> C[Test scripts/<br/>python -m unittest]
    C --> D[dotnet test, Release<br/>every test project]
    D --> E[Publish TT Lab<br/>framework-dependent]
    E --> F[Fetch twinstudio tools<br/>and the pinned decomp]
    F --> G[TT Lab --self-test-plugins<br/>on the sample plugin]
    G --> H[Publish the ModManager<br/>self-contained] --> I[ModManager --self-test]
    I --> J[Publish the converter<br/>with twinpss] --> K[Converter --self-test]
    K --> L[Pack the plugin SDK,<br/>template and sample]
    L --> M[Template smoke test<br/>dotnet new ttlab-plugin, offline build]
    M --> N[Upload the artifacts]
```

| Step | What it checks |
|---|---|
| `dotnet test "TT Lab.sln" -c Release --blame-hang-timeout 20m --blame-hang-dump-type mini` | Every test project, built in **Release**. A test running 20 minutes is dumped and stopped, its name and the dump go into the uploaded `TestResults`. Each project writes a TRX file of its own (`LogFilePrefix=results`): with one `LogFileName` for all of them, only the last project's results were kept. |
| `--self-test-plugins` | The published TT Lab loads every assembly TT Lab.Core and TwinTech reference (`Util/ReferencedAssemblies`) and fails naming any it can't, then loads the sample plugin. This catches a package that publishing left out. |
| ModManager's and converter's `--self-test` | The same checks for the two self-contained programs (the ModManager also loads the test plugin's and the sample's core parts). On Windows they're GUI programs, so the workflow pipes their output (`\| cat`) to read it. |
| Template smoke test | Installs the `dotnet new` template into a hive of its own, makes a plugin from it, builds it offline against the packed SDK, and runs TT Lab's self-test on it. Offline it only has the package versions the runner restored for TT Lab: to try it on a computer whose NuGet cache has others too, set `NUGET_PACKAGES` to an empty folder for every step. |

The artifacts are `TT-Lab-<rid>`, `TT-Lab-ModManager-<rid>`, `TT-Lab-Converter-<rid>` and `test-results-<rid>` from each
runner. `TT-Lab-PluginSdk`, `TT-Lab-Templates` and `TT-Lab-Sample-Plugin` come from the Linux runner alone (TT Lab's
reference assembly only differs in a GL context type the plugins never see).

## Publishing

| Program | How it's published | What's next to the executable |
|---|---|---|
| TT Lab | `dotnet publish "TT Lab/TT Lab.csproj" -c Release -r <rid> --self-contained false`: a single file, needs the .NET runtime. | The native libraries, `BlenderTools/dist`, `tools/` (twinstudio tools and the decomp). |
| ModManager | `dotnet publish "TT Lab.ModManager/TT Lab.ModManager.csproj" -c Release -r <rid>`: self-contained, compressed single file. Players run it without .NET. | The native libraries (PS2ImageMaker, SkiaSharp, HarfBuzzSharp). |
| Converter | Like the ModManager, then `scripts/fetch_tools.py --tool twinpss --out <publish>/tools`. | The native libraries, `tools/twinpss/`. |
| Plugin SDK, template | `dotnet pack` of `Plugins/Sdk/*` and `Plugins/Template`, see [../core/plugins.md](../core/plugins.md). | |

All three programs embed their symbols in Release builds (`DebugType` `embedded`) and publish no XML documentation files.

### Single-file rules

- **Native libraries stay next to the executable.** A single file extracts bundled native libraries to another folder,
  where Veldrid's SDL loader doesn't look. `NativeLibs.targets`' `PublishNativeLibs` copies the core's next to the
  executable.
- **Nothing else is read from next to the executable** but `settings.json`, `layout.json`, `tools/` and the add-on's zip.
  Everything else is an embedded resource, see
  [building-and-running.md](building-and-running.md#embedded-resources).
- **Assemblies have no `Location`.** `EnableSingleFileAnalyzer` warns about code asking for it.
- **Packages only a project reference brings in must be published again.** As soon as one package reference of a
  program isn't published (`Publish="false"`, like the ILLink tasks `EnableSingleFileAnalyzer` brings in, or
  `Avalonia.Diagnostics` in Release), the SDK leaves out of the publish every package that only reaches the program
  through a project reference. TT Lab then lacked Microsoft.Msagl (the blueprints' layout) and the ModManager
  Newtonsoft.Json. [Publish.targets](../../Publish.targets)' `PublishTheProjectReferencesPackages` publishes the
  packages of TT Lab.Core again. Its `PublishedAssemblies` target lists what a publish has, which the plugin SDK's
  `SharedAssemblies.txt` is made of.

## Python scripts

| Script | What it does |
|---|---|
| [scripts/fetch_tools.py](../../scripts/fetch_tools.py) | `--os Windows\|Linux` downloads the twinstudio tools' latest releases (`<tool>-windows-latest.zip`/`<tool>-ubuntu-latest.zip`, an executable and a `resources/` folder each) into `<out>/<tool>/`. `--tool` picks one. `--decomp` downloads the pinned decompilation commit into `<out>/decomp/<commit>` and checks its tree hash. |
| [scripts/update_pins.py](../../scripts/update_pins.py) | Updates the engine's pins (`TT Lab.Core/Tools/Engine/engine-pins.json`) and the decompilation's requirements lock next to them, see [../core/engine.md](../core/engine.md). |
| [scripts/cutscene_patch/](../../scripts/cutscene_patch/) | Assembles the recorded cutscenes' fixes (`cutscenes.s`, `cutscenes_xbox.s`) into the JSON patches TT Lab applies to the executables. Run by hand after changing the assembly, never on CI: it needs the game's executables. See [../core/cutscenes.md](../core/cutscenes.md). |
| `TT Lab/BlenderTools/scripts/package_addon.py` | Zips the add-on without its uv environment into `TT Lab/BlenderTools/dist/`. |

`scripts/tests/` holds their tests, which CI runs.

## Before you push a change of the build

- Build and test in Release (`dotnet test "TT Lab.sln" -c Release`) when you added a package or used a package's
  types in tests, see [testing.md](testing.md#tests-that-fail-only-on-ci).
- After adding a package reference to TT Lab.Core, publish one program for your runtime and run its `--self-test`: a
  package missing from a single file only shows there.
- After changing the public surface of TT Lab.Core or TT Lab, write the snapshots again (`UPDATE_SNAPSHOTS=1`), which
  also writes the plugin API's reference, `Plugins/API.md`. See [../core/plugins.md](../core/plugins.md).
- Changing `Shared/`, `NativeLibs.targets` or `Publish.targets` affects all three programs.

## See also

- [building-and-running.md](building-and-running.md)
- [testing.md](testing.md)
- [../apps/README.md](../apps/README.md): the ModManager and the converter.
