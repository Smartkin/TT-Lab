# The plugin system (for TT Lab contributors)

TT Lab loads plugins: .NET assemblies that add asset types, editors, commands, panels, viewport objects, build steps,
importers, exporters and more. This page explains how the plugin system itself is built, for people working on TT Lab:
the manifest, discovery and checks, load contexts and the loader, the extension ledger that every registry goes
through, the editor side, what projects and mods record about plugins, the public surface rules, and the SDK, template
and sample in `Plugins/`.

**Writing a plugin?** Read [`Plugins/README.md`](../../Plugins/README.md) (the authors' guide: concepts, every extension
point with examples, versioning, debugging, publishing) and [`Plugins/API.md`](../../Plugins/API.md) (the generated
reference of every public type and member). This page doesn't repeat them.

## Where in the code

| File / type | What it does |
|---|---|
| [`TT Lab.Core/Plugins/`](../../TT%20Lab.Core/Plugins/) | The core of the system (below) |
| [`PluginManifest.cs`](../../TT%20Lab.Core/Plugins/PluginManifest.cs), [`PluginPackage.cs`](../../TT%20Lab.Core/Plugins/PluginPackage.cs) | `plugin.json`; a plugin folder or zip to install |
| [`PluginCatalog.cs`](../../TT%20Lab.Core/Plugins/PluginCatalog.cs), [`PluginsFile.cs`](../../TT%20Lab.Core/Plugins/PluginsFile.cs), [`PluginEntry.cs`](../../TT%20Lab.Core/Plugins/PluginEntry.cs), [`PluginInfo.cs`](../../TT%20Lab.Core/Plugins/PluginInfo.cs) | Discovering, checking, enabling, installing, uninstalling |
| [`PluginLocations.cs`](../../TT%20Lab.Core/Plugins/PluginLocations.cs), [`PluginChecks.cs`](../../TT%20Lab.Core/Plugins/PluginChecks.cs), [`CoreBoundary.cs`](../../TT%20Lab.Core/Plugins/CoreBoundary.cs), [`PluginApi.cs`](../../TT%20Lab.Core/Plugins/PluginApi.cs) | Where code may load from; checks from metadata before any code runs |
| [`PluginLoadContext.cs`](../../TT%20Lab.Core/Plugins/PluginLoadContext.cs), [`PluginLoader.cs`](../../TT%20Lab.Core/Plugins/PluginLoader.cs), [`CorePlugin.cs`](../../TT%20Lab.Core/Plugins/CorePlugin.cs), [`PluginSettings.cs`](../../TT%20Lab.Core/Plugins/PluginSettings.cs) | Loading core parts and running their entries |
| [`ExtensionLedger.cs`](../../TT%20Lab.Core/Plugins/ExtensionLedger.cs), [`PluginCallbacks.cs`](../../TT%20Lab.Core/Plugins/PluginCallbacks.cs) | Who registered what; taking it back; guarding plugin callbacks |
| [`PluginNeeds.cs`](../../TT%20Lab.Core/Plugins/PluginNeeds.cs), [`Project/ProjectPlugins.cs`](../../TT%20Lab.Core/Project/ProjectPlugins.cs), [`PluginFingerprints.cs`](../../TT%20Lab.Core/Plugins/PluginFingerprints.cs) | What a project needs |
| [`CarriedParts.cs`](../../TT%20Lab.Core/Plugins/CarriedParts.cs), [`PluginConsentStore.cs`](../../TT%20Lab.Core/Plugins/PluginConsentStore.cs), [`PluginParts.cs`](../../TT%20Lab.Core/Plugins/PluginParts.cs) | Plugins that mods carry, and consent |
| [`TT Lab/Plugins/`](../../TT%20Lab/Plugins/) | `EditorPlugin.cs` (`IEditorPlugin`, `EditorPluginContext`), `PluginHost.cs`, `PluginSelfTest.cs`, `PluginCommands.cs` |
| [`TT Lab.Core/Assets/TypeKeys.cs`](../../TT%20Lab.Core/Assets/TypeKeys.cs), [`Project/Links/LinkExtractors.cs`](../../TT%20Lab.Core/Project/Links/LinkExtractors.cs) | Core registries that go by the ledger |
| [`Plugins/Sdk/`](../../Plugins/Sdk/), [`Plugins/Template/`](../../Plugins/Template/), [`Plugins/Sample/`](../../Plugins/Sample/), [`Plugins/Tests/`](../../Plugins/Tests/) | The SDK, the `dotnet new` template, the sample plugin, the test plugins |
| [`TestSupport/TestPlugins.cs`](../../TestSupport/TestPlugins.cs), [`TestPlugins.targets`](../../TestSupport/TestPlugins.targets) | Staging and loading test plugins in tests |
| [`TT Lab.Tests/Architecture/`](../../TT%20Lab.Tests/Architecture/) | `PublicSurfaceTests`, the snapshots, the API reference generator |

## The two parts

A plugin is a folder with a `plugin.json` and up to two parts:

- the **core part** in `core/`: uses TT Lab.Core and TwinTech only, never a UI library or TT Lab's editor. Its entry is a
  public `ICorePlugin` class with a parameterless constructor. Both TT Lab and the ModManager load it, so it's what
  mods carry.
- the **editor part** in `editor/`: may use anything TT Lab ships (Avalonia, ReactiveUI, Dock...). Its entry is an
  `IEditorPlugin`. Only TT Lab loads it.

The split mirrors the solution: TT Lab.Core is UI-free (`CoreBoundaryTests` enforces it), so a core part must be too
(`CoreBoundary.ForbiddenAssemblyPrefixes`, which `PluginChecks` and `CoreBoundaryTests` share).

## From a folder to loaded code

```mermaid
flowchart TD
    start["TT Lab starts: App → PluginHost.Start"] --> discover["PluginCatalog.Discover"]
    discover --> pending["apply plugins.json Remove,<br/>move .pending/ID over the plugin folder"]
    pending --> find["find dev folders (TT_LAB_PLUGIN_DEV)<br/>and installed root/ID folders"]
    find --> checks["per plugin: manifest, ID taken, uninstalled,<br/>disabled, location, API, metadata checks"]
    checks --> cores["LoadCores (ID order):<br/>PluginLoader.LoadCore"]
    cores --> editors["PluginHost.LoadEditor (ID order)"]
    editors --> services["services into TT Lab's container,<br/>views and view models registered"]
    services --> current["PluginCatalog.Current set"]
    current --> follow["FollowProjects: ProjectOpened / ProjectClosing"]
    checks -. refused .-> skipped["Skipped (reason)"]
    cores -. throws .-> failed["Failed: ExtensionLedger.Revoke"]
    editors -. throws .-> failed
```

### The manifest and packages

`PluginManifest` reads `plugin.json` strictly, like a mod's manifest (`StrictJson`: an unknown key is "made by a newer
one?", a newer `Format` refused): `Format` 1, `Id` (a mod ID's grammar, `author.name`), `Name`, `Version` (semver),
`PluginApi`, `Authors`, `Description`, `Website`, and `Core`/`Editor` as `PluginPart(Assembly, Entry)`. A part's
`Assembly` is a relative `/` path inside `core/` or `editor/` ending in `.dll`, without `..` or backslashes.
`WhyInvalid` names the field. `ToBytes` writes the same bytes for the same manifest; `CorePartBytes` is the core
part's own `plugin.json` (no `Editor`, keys in ordinal order), which mods carry and the core part's hash covers.

`PluginPackage.Inspect` reads a folder or a zip (`plugin.json` at its root or under one top folder) without copying
anything: the manifest and `CorePartSha256` (a `FileListing` of the core `plugin.json` and `core/`, by path, so not by
the files' order). `InstallInto` extracts through `SafeExtraction` (20,000 entries, 2 GB, ratio 200, links refused, the
top folder stripped) or copies a folder (links refused) into `<root>/<id>`, or `.pending/<id>` while a copy of the ID is
loaded, and calls off a waiting uninstall.

### The catalog

`PluginCatalog(root, developmentFolders, api, checksEditors)`; `ForUser()` is `UserFolders.Plugins` and the folders
`TT_LAB_PLUGIN_DEV` names (full paths only: a relative one is left out with a warning). `PluginCatalog.Current` is the
process's, which the host sets.

- **`Discover`** applies what waits for a start (`plugins.json`'s `Remove` deleted, `.pending/<id>` moved over `<id>`,
  never of a plugin this process loaded), finds the development folders' plugins (a plugin's folder or a folder of them)
  and the installed ones (`<root>/<id>`, the folder named after its ID), and checks each in turn: manifest, ID already
  taken (a development copy wins while it passes), uninstalled, disabled, location, plugin API, metadata.
- Each becomes a `PluginEntry`: `PluginInfo(Id, Name, Version, PluginApi, Folder, Source)` with `Source` `Installed`,
  `Development` or `Mod`; a `State` of `Ready`, `Loaded`, `Disabled`, `Skipped` (refused before code ran) or `Failed`
  (code threw, registrations taken back), with its `Reason`, and `EditorReason` for an editor part refused while its
  core part loads.
- **`LoadCores`** loads core parts in ID order. The order matters: between plugins, the first to register a key keeps it.
- `SetDisabled`, `Uninstall` (at once when not loaded, else through `plugins.json`'s `Remove` at the next start),
  `UninstallFolder(folder)` (for a folder in the plugins folder or its `.pending`: the plugin it's named after, else the
  folder itself, like a copy unzipped by hand or left by a stopped install), `Install(PluginPackage)`, `IsPending`.
  Changes take effect at the next start, because load contexts can't be unloaded.

`PluginsFile` is `plugins.json` (`{Format, Disabled, Remove}`), changed under `plugins.json.lock` through a temporary
file: every TT Lab of the computer shares the folder.

### Locations

`PluginLocations`: code loads only from the plugins folder and the development folders, links followed first, and never
from the open project's folder or a folder whose ancestors hold a `.tson`/`.xson` (checked first, so a link into a
project says so). A project or a mod names plugins; it never brings code that runs on its own.

### Checks before any code runs

`PluginChecks` read the part's assemblies from metadata only (`AssemblyMetadata` over `System.Reflection.Metadata`):

- the part's assembly is there;
- its .NET target is no newer than the core's (8);
- no type in the `TT_Lab` or `Twinsanity` namespaces;
- a core part references nothing `CoreBoundary` forbids;
- every reference is TT Lab's (TT Lab, TT Lab.Core and TwinTech of TT Lab's major only; others no newer than TT Lab's,
  because the default context's binder refuses a higher version) or a file of the part's folders of at least the version
  referenced, checked the same way in turn. An editor part's private assemblies are looked for in `core/` then
  `editor/`, the order its load context uses (`PluginLoadContext.PartFolders`).
- the plugin API: `PluginApi` (`Version`, `OldestCore`, `OldestEditor`, all 1 in 2.0.0; `LoadsCore`, `LoadsEditor`),
  through `PluginApiRange`, which tests can give other values. Refusals are worded for the user ("update TT Lab",
  "update the plugin, its core part is loaded").

### Load contexts and the loader

A `PluginLoadContext` holds both parts of one plugin and is never unloaded. `Load` returns null, so TT Lab's own
assemblies always come from the default context; `Resolving` probes `core/<name>.dll` then `editor/`;
`LoadUnmanagedDll` tries `runtimes/<rid>/native`, `runtimes/<os-arch>/native`, then the part's folder. There's no
`deps.json`: the single-file host keeps its dependency resolution to itself.

`PluginLoader` keeps the process's loaded plugins, one copy per ID (`Claim`, `Find`, `All`, `OwnerOf(type)`, `Forget`).
`LoadCore`:

1. loads the assembly into its context;
2. registers its types (`TypeKeys.Register`);
3. runs its entry with the plugin as the ledger's scope, giving it a `CorePluginContext`: `Plugin`, `Settings`
   (`PluginSettings`, `.data/<id>/settings.json`, saved on change), `DataFolder` (`<root>/.data/<id>/`),
   `ProjectOpened`/`ProjectClosing` (raised by `PluginCatalog.FollowProjects(manager)`, a throwing handler logged once)
   and `Log` ("[<name>] text");
4. logs its load time at Debug.

Any failure makes the entry `Failed` with the reason ("its entry point failed: <type>: <message>") and
`ExtensionLedger.Revoke` takes back everything the plugin registered.

## The extension ledger

Every registry, TT Lab's and the core's, goes through `ExtensionLedger`, which keeps `(registry, key) → owner`:

- **Who owns a registration** (`OwnerOf(types, delegates, objects)`): the plugin whose load context holds the type or
  delegate (a delegate by its method's declaring type, then its target), else the plugin whose entry point is running
  (`EnterScope`, an `AsyncLocal`), else TT Lab. `AsTtLab()` marks a registry's own entries filled while a plugin's entry
  runs, so a static constructor triggered from a plugin doesn't hand TT Lab's entries to it.
- **`Claim`** refuses a plugin a key TT Lab or another plugin has (a warning naming both); TT Lab taking a plugin's key
  back warns; ID-like keys of a plugin that don't start with `<id>/` warn.
- `Release`, `Of(plugin)`, `KeysOf`, `OwnerOfKey`; **`Revoke(plugin)`** calls each registry's remover, registered with
  `AddRegistry(registry, remove)`.
- `TypeKeys` keeps registered assemblies in order and claims each in the ledger (TT Lab.Core and TwinTech as TT Lab's).
  Names in `TT_Lab.`/`Twinsanity.` from other assemblies are left out with a warning (`PluginChecks.IsReserved`), a
  plugin asset type with a TT Lab asset type's name warns (their folders would clash), and `Revoke(assembly)` rebuilds
  the names from the others.
- `LinkExtractors` go by the ledger's owners too.

The registries that claim keys:

| Registry | Key |
|---|---|
| `BuildSteps` (core) | the step's ID |
| `ShellMenus`, `AssetCommands`, `PropertyCommands`, `ViewportCommands` (`CommandList`) | the command's ID; owner the plugin of `Run`, `AppliesTo`, `WhyDisabled`, `HeaderOf` or `IsChecked`, else the running entry |
| `DockPanels` | the panel type's plugin, its Window entry too |
| `AssetCreationEntries` | (place, type) |
| `AssetIcons`, `ResourceTreeRows` | the asset type |
| `ViewportObjectProviders` | the provider's type |
| `EditorDescRegistry` | `EditorKeys` by key (ID-like), `EditorDescs` by property type, `DescFactories` |
| `EditorAttributeAppliers`, `LinkedFields` | the attribute type; the set's type |
| `ForeignPropertyAttributes` | TT Lab's static entries as TT Lab's; a plugin's taken back leave TT Lab's |
| `EnumMembers` | (type, member) |

Each registers its own entries inside `AsTtLab` (in static constructors, or `CommandSets.Ensure`). Plugins' icons, rows
and viewport objects that throw are logged once per plugin and extension ("<plugin>: <extension> failed: <message>",
`PluginCallbacks`) and fall back to the type's icon, the plain row, or nothing.

**When you add a registry**, claim its keys through `ExtensionLedger.Claim` with `OwnerOf` of what's registered, fill
TT Lab's own entries inside `AsTtLab()`, register a remover with `AddRegistry`, and wrap plugin callbacks with
`PluginCallbacks`. `RegistryEntriesTests` and `PluginRuleOwnersTests` check owners.

## The editor side

`PluginHost.Start(services, catalog)` runs from `App` inside the host's `ConfigureServices`, before TT Lab's own
registrations (so a plugin's panels become the container's singletons and its views go into the MS DI resolver like
TT Lab's):

1. `Discover`, `LoadCores`;
2. each editor part in ID order (`LoadEditor`): the assembly into the plugin's context; the entry run with the plugin as
   the ledger's scope, given an `EditorPluginContext` (`Plugin`, `Services`, `Settings`, `ProjectOpened`/
   `ProjectClosing`, `OpenEditor(asset)`); `ViewportObjectProviders` and `LinkedFields` scan the assembly
   (`RegisterFrom`); its view models through `DependencyInjection.AddViewModels`, its views through
   `RegisterViewsForViewModels`, once all of it worked. The services the plugin added go into TT Lab's container only
   once `Register` returned. A failure fails the plugin and revokes what both parts registered.
3. every plugin's line logged (`Describe`); `PluginCatalog.Current` set.

`FollowProjects(manager)` runs once the host is built: the core parts' project events, then the editor parts' of the
plugins still loaded. `AddViewModels` uses `TryAdd`, so a plugin's panel registered first stays one singleton. The tests'
application loads no plugins.

`PluginSelfTest` (`TT Lab --self-test-plugins <folder>`, checked in `Program.Main` before Avalonia starts) is CI's check
of the published single file: it loads every assembly TT Lab.Core and TwinTech reference (`ReferencedAssemblies`), then
checks and loads the folder's plugins as development folders with a temporary data root, runs the core entries, and
loads the editor assemblies and resolves their entry types without running them. One line per plugin; exit 0 only when
everything loaded and there was a plugin, 1 otherwise, 2 for no folder.

### The Plugins window

Tools > Plugins... (`PluginCommands`, group Plugins, order 400) opens `Controls/PluginsDialogue` over
`ViewModels/Plugins/PluginsViewModel`. Its rows are `PluginRow`s, deliberately not named `...ViewModel`: the DI scan
registers every class whose name ends in ViewModel. A row per plugin of this start's catalog and per plugin installed or
pending since, standing for its folder (`PluginRow.Folder`): name, ID, version, API, source, parts, state, reason and
what it registered (asset types and ledger entries by registry). Install from file or folder (after showing ID, version,
API and the core part's SHA-256 with "plugins run code on this computer", `PluginsViewModel.Confirm`), Enable/Disable,
Uninstall, Open plugins folder, and a restart notice while anything waits for one. Carried parts' rows name their mods
and have no Enable/Disable or Uninstall.

## What a project needs

`ProjectPlugins` keeps, in the `.tson`'s `Plugins`, the plugins of the project's asset types and the ones marked as
needed (`ProjectPlugin(Id, Name, Version, Explicit)`, the version never going down). The first save of an asset of a
plugin's type writes the project file (`Note` from `SerializableAsset.Serialize`); writing the project file works them
out again (`Recompute`).

Opening a project (`ProjectManager.CheckPluginsAsync`) checks the needs, together with the plugins its mods carry
(`NeedsOf`), after the missing mods and before anything is unpacked or read:

- every need must be met by a loaded plugin of its major that isn't older, or by a mod carrying a part that meets it
  (`CarriedFor`);
- otherwise the project is refused naming the plugin's ID, version, why it's needed and why it isn't loaded
  (`WhyNotOpenable`, `Problems`); an asset file of an unknown type names the plugin whose metadata defines it;
- then carried parts are asked about (`AskConsentsAsync`, stopping at the first declined) and loaded (`LoadCarried`).

`PluginNeeds.Of(project)` is what builds use: the asset types' owners plus the marked plugins and the mods' (see
[building.md](building.md#build-steps); the cache fingerprint includes them).

## Plugins that mods carry

A mod carries the core parts of the plugins its data needs (never editor parts), and they only run with the user's
consent:

- **`PluginConsentStore(file)`** keeps consents by ID, version and the part's SHA-256 (another part of the same version
  asks again), with the mods carrying it and when (`Allow`, `Forget`, `IsAllowed`, `Allowed`). TT Lab's file is
  `<UserFolders.Plugins>/consents.json`; the ModManager has its own. It's read again on every question, written under a
  lock through a temporary file, and one of a newer format or that doesn't read allows nothing.
- `IProjectHost.AskPluginConsentAsync(PluginConsent)`: the headless host answers false; TT Lab's shows
  `Controls/PluginConsentDialogue` (only Allow allows; Escape, Enter and closing don't).
- **`CarriedParts.Prepare(catalog, modFolder, plugin, carriedBy)`** checks the mod's `plugins/<id>/` against its manifest
  (`WhyNotCarried`: a valid `plugin.json` of the manifest's ID, version and API, a core part, the SHA-256 the manifest
  gives), copies `plugin.json` (without `Editor`) and `core/` into `<root>/.carried/<id>/<version>-<sha12>/` through a
  `.copying` folder checked before it's moved in, then checks it like an installed plugin and loads it with source `Mod`
  (`AddCarried`). Code never loads from a project's folder or the ModManager's extracted mods, only from the checked copy.
- A loaded copy holds its `.loaded` marker open for the process's life (`HeldMarker`), so no program deletes files from
  under another; `DeleteUnloadedCopies(root)` deletes only copies nobody holds.
- **`PluginParts`** (`IModPluginParts`, set in `ModProviders`) is what Export Mod takes: every plugin with a core part
  the project needs, at the version loaded (an install loads the newest version its mods carry, so a mod carries the one
  its data was made with). `Find` gives the loaded plugin's core part by its SHA-256.

## The public surface

TT Lab.Core's public types are the core part's plugin API, TT Lab's the editor part's. A type is public only when it's
an extension point or appears in one's signature, and its members only when plugins use them; everything else is
internal. TwinTech stays as it is. `IProject` is the project's API (its operations are internal); `Project`'s members are
internal (explicit implementation); `SerializableAsset` implements `IAsset`'s infrastructure explicitly (Newtonsoft
still finds the `[JsonProperty]`s through the interface).

`PublicSurfaceTests` (`TT Lab.Tests/Architecture`) enforce this:

- **Snapshots** `PublicSurface/<assembly>.PublicSurface.txt` of TT Lab.Core, TT Lab and TwinTech: a line per type and
  member a plugin can see and bind to (not parameter names or nullable annotations), plus a derivation line after each
  type plugins can derive from or implement. `UPDATE_SNAPSHOTS=1` writes them again.
- **Extension points**: a new public type must be one, or be in one's signature
  (`EveryPublicTypeIsAnExtensionPointOrMetThroughOne`).
- **Bump rules** against `*.PublicSurface.Shipped.txt`, written when a release is cut: a surface other than the shipped
  one needs `PluginApi.Version` one past the shipped one; a removed or changed member of TT Lab.Core or TwinTech moves
  `OldestCore` and `OldestEditor` up to it, one of TT Lab alone `OldestEditor`. An abstract member added to a type whose
  derivation line shipped breaks plugins like a removal. Until a release ships those files the rules pass.
- **The API reference**: `Plugins/API.md` is generated from the surfaces and the XML docs
  (`TheApiReferenceIsTheSurfacesWithTheirSummaries`, `ApiReference`); the test fails when it's stale or a line has no
  summary. That's why TT Lab.Core and TT Lab document every public member.

**When you change the plugin system**, update `Plugins/README.md`; a release adds its row (TT Lab, plugin API, oldest
core part, oldest editor part) to its Versioning table.

## The SDK, template and sample

- **SDK** (`Plugins/Sdk`): `build/TTLab.Plugin.props` and `.targets` are what plugin projects build with. Plugins in this
  repository import them through `InRepo.props`, which reads the repository's plugin API (`TtLab.Versions.props` takes
  TT Lab.Core's `<Version>` and `PluginApi.Version` from the sources). The props set `EnableDynamicLoading`,
  `CopyLocalLockFileAssemblies` and `GenerateDependencyFile=false`. The targets check the ID, version, part, entry and
  API before compiling (patterns written with `[.]`, because MSBuild on Unix turns a backslash after a property into a
  slash), and lay the plugin out in `$(OutDir)plugin/` after every build: `plugin.json` (the bytes
  `PluginManifest.ToBytes` writes), the part's assembly, symbols and its own dependencies in `core/` or `editor/`,
  leaving out TT Lab's shared assemblies (`SharedAssemblies.txt`). `PackTtLabPlugin` zips `plugin/` into
  `<id>-<version>.zip`. The SDK ships as two NuGet packages, `TTLab.PluginSdk.Core` and `TTLab.PluginSdk.Editor`, made
  by `Packing.targets` from a generated nuspec; CI packs them after the tests.
- **Template** (`Plugins/Template`, package `TTLab.Templates`): `dotnet new ttlab-plugin -n <Name> --id <author.name>
  [--parts both|core|editor]` makes the projects, a `Directory.Build.props`, a `nuget.config` of a local `sdk/` feed, a
  launch profile starting `TT_LAB_EXECUTABLE` with `TT_LAB_PLUGIN_DEV` at the built plugin, a minimal asset type, a Tools
  command, and a solution of the parts asked for.
- **Sample** (`Plugins/Sample`, `smartkin.notes`): a Note asset of JSON data written into each chunk's scenery unused
  item 3 through `ChunkSlots`, a text format reading it back, importer and exporter, a build step writing
  `build/notes.txt`, and on the editor side a row, icon, creation entries, a color editor, a command, a Notes panel and a
  viewport marker. It's built against TT Lab's projects with the SDK's MSBuild files, using only the registries plugins
  use, so it doubles as an end-to-end check (`SamplePluginTests`).
- **Test plugins** (`Plugins/Tests`): `TestPlugin.Dependency`, `TestPlugin.Core` (a `TestNote` asset, link list formats,
  several entries: `GoodCore`, `ThrowingCore`, `RegistersTtLabKey`, `TakesTestsCoresKey`, `RegistersSharedKey`,
  `QuietCore`; `NotesStep`, importers, exporters) and `TestPlugin.Editor` (every editor registry, and `ThrowingEditor`
  which registers everywhere and throws). `TestSupport/TestPlugins.targets`' `StageTestPlugins` copies their layouts
  into `$(OutDir)TestPlugins/<project>/`; `TestSupport/TestPlugins` has `Built`, `Stage`, `Catalog`, `Load`, `Unload`,
  `StageMadeUp` and `WriteAssembly` (a metadata-only PE for the checks).

## Rules and pitfalls

- **Plugin tests go in `PluginCollection`** (`DisableParallelization`): loading is global to the process, and load
  contexts can't be unloaded. The collection's fixture (`LoadedTestPlugin`, or `LoadedEditorPlugin` in TT Lab.Tests)
  loads the test plugin once and takes back what every plugin registered when the collection is done.
- **No code runs before the checks**, and nothing loads from a project or a mod folder directly.
- **One copy per ID per process.** A new version of a loaded plugin only loads after a restart.
- **Keep the core part UI-free.** The ModManager must be able to load it.
- **Never make a type public just to use it from TT Lab**: TT Lab sees TT Lab.Core's internals (`InternalsVisibleTo`).
  A public type is plugin API and has to follow the bump rules.

## Tests

`TT Lab.Core.Tests/Plugins`: `PluginManifestTests`, `PluginChecksTests`, `PluginLoadingTests`, `PluginCatalogTests`,
`PluginConsentStoreTests`, `CarriedPluginsTests`, `ProjectPluginsTests`, `PluginLinksTests`, `PluginSdkTests` (runs the
SDK's checks with MSBuild), `RawItemFormatTests`, `BuildStepsTests`; `Architecture/CoreBoundaryTests`.
`TT Lab.Tests/Plugins`: `PluginHostTests`, `PluginsWindowTests`, `CarriedPluginsWindowTests`, `PluginCommandsTests`,
`PluginRuleOwnersTests`, `PluginFunctionGuardsTests`, `PluginUsagesTests`, `ImportExportCommandsTests`,
`RawItemEditingTests`, `SamplePluginTests`; `Architecture/PublicSurfaceTests`; `RegistryEntriesTests`.
The ModManager's `PluginTests` cover consents and its self-test.

## See also

- [`Plugins/README.md`](../../Plugins/README.md), [`Plugins/API.md`](../../Plugins/API.md)
- [building.md](building.md#build-steps): build steps and chunk slots
- [mods.md](mods.md): carried plugins in installs
- [editor/commands-and-menus.md](../editor/commands-and-menus.md): command registries
- [architecture/overview.md](../architecture/overview.md): the core/UI boundary
