# TT Lab plugins

A plugin adds to TT Lab what TT Lab's own code adds: asset types with their data, editors, commands and menus, panels, what a chunk's
scene shows, build steps, importers and exporters, formats of the game's items TwinTech doesn't read, and readers of the links in files of
a format of its own. It goes through the same registries TT Lab's own entries go through.

- [API.md](API.md) lists every public type and member of the plugin API with its summary. The SDK's packages carry the whole
  documentation, which IDEs show.
- [Sample/](Sample) is the sample plugin, `smartkin.notes`: notes placed in chunks, with a part of every extension point. The examples
  below are taken from it and from the test plugins in [Tests/](Tests).
- `dotnet new ttlab-plugin` makes a plugin to start from (see [The SDK and the template](#the-sdk-and-the-template)).

## Contents

- [Concepts](#concepts)
- [A plugin's folder](#a-plugins-folder)
- [Lifecycle](#lifecycle)
- [Extension points](#extension-points)
- [Projects that need plugins](#projects-that-need-plugins)
- [Versioning](#versioning)
- [Security](#security)
- [Debugging](#debugging)
- [The SDK and the template](#the-sdk-and-the-template)
- [Publishing](#publishing)
- [Mods carrying plugins](#mods-carrying-plugins)
- [Not in 2.0.0](#not-in-200)

## Concepts

**Two parts.** A plugin has a core part, an editor part or both:

- The **core part** is what TT Lab and the ModManager (the players' app that installs mods) both load. It references TT Lab.Core, TwinTech,
  the libraries TT Lab.Core uses (Newtonsoft.Json, GlmSharp, ...) and its own files, never TT Lab's editor or a UI library: TT Lab refuses
  a core part that references TT Lab, Avalonia, ReactiveUI, Caliburn, Splat, Dock, AvaloniaEdit, TextMateSharp, Silk.NET, Veldrid,
  SoundFlow, DiscordRPC, ProDataGrid, Xaml.Behaviors, Classic.Avalonia or Microsoft.Extensions.Hosting before any of its code runs.
  Everything a build needs goes here: asset types and their data, how they're built into the game's files, build steps, importers and
  exporters, raw item formats and link extractors.
- The **editor part** is what TT Lab's editor alone loads. It may use anything TT Lab ships (TT Lab's own assembly, Avalonia, ReactiveUI,
  Dock, Caliburn, Splat, Microsoft.Extensions.DependencyInjection) and its core part: tree rows, icons, creation entries, editors,
  commands, menus, panels and what the scenes show.

**Registries.** A plugin registers what it adds from its parts' entry points, through the public static registries TT Lab's own entries
use (`BuildSteps.Register`, `ShellMenus.Add`, `EditorDescRegistry.RegisterEditor`, ...). What it registers is its own: TT Lab knows the
owner by the plugin whose load context holds the type or function registered. A plugin can't take a key TT Lab or another plugin has
(the registration is refused with a warning naming both; between plugins the first by ID keeps it), its IDs and keys start with its own
ID and a `/` (`smartkin.notes/color`, a warning otherwise), and when its entry point throws, everything it registered is taken back.

**One version, loaded at start-up.** TT Lab loads plugins as it starts, one version of a plugin per process. Installing, updating,
enabling and disabling take effect at the next start. The exception is a core part a mod carries, which loads when a project needing it
opens, once the user allowed it (see [Mods carrying plugins](#mods-carrying-plugins)). Plugins don't depend on each other in 2.0.0.

**The public surface is the API.** Every public type and member of TT Lab.Core and TT Lab is plugin API, documented, and checked against
the last release's so the plugin API's version moves when it changes (see [Versioning](#versioning)). TwinTech, the game's formats, is
public as a whole and counts as TT Lab.Core's.

## A plugin's folder

```
smartkin.notes/
  plugin.json
  icon.png                              optional, shown in the Plugins window
  core/
    TtLab.Samples.Notes.Core.dll        the core part
    TtLab.Samples.Notes.Core.pdb
    ...                                 its own dependencies, runtimes/<rid>/native/ for native ones
  editor/
    TtLab.Samples.Notes.Editor.dll      the editor part
    TtLab.Samples.Notes.Editor.pdb
    ...                                 its own dependencies
```

An installed plugin's folder is named after its ID. A zip of a plugin has the same layout at its root or under one top folder. TT Lab's
own assemblies and the libraries TT Lab has never go into a plugin's folders: the plugin runs with TT Lab's (the SDK leaves them out).

### plugin.json

The SDK writes it of the projects' settings, never by hand. The sample's:

```json
{
  "Format": 1,
  "Id": "smartkin.notes",
  "Name": "Notes",
  "Version": "1.0.0",
  "PluginApi": 1,
  "Authors": [
    "Smartkin"
  ],
  "Description": "Notes placed in chunks",
  "Website": null,
  "Core": {
    "Assembly": "core/TtLab.Samples.Notes.Core.dll",
    "Entry": "TtLab.Samples.Notes.NotesCore"
  },
  "Editor": {
    "Assembly": "editor/TtLab.Samples.Notes.Editor.dll",
    "Entry": "TtLab.Samples.Notes.NotesEditor"
  }
}
```

| Field | What it is |
|---|---|
| `Format` | 1, the manifest's format |
| `Id` | The author's name and the plugin's with a dot between them: lowercase ASCII letters, digits, `-` and `_`, 1 to 32 characters a side (Windows' device names, `con`, `nul`, `com1`, ..., refused) |
| `Name` | The name the Plugins window shows |
| `Version` | The plugin's version, semver |
| `PluginApi` | The plugin API it's built against, the SDK's (see [Versioning](#versioning)) |
| `Authors`, `Description`, `Website` | What the Plugins window shows of it, `Website` a URL or null |
| `Core`, `Editor` | Its parts, at least one: `Assembly`, a relative path with `/` inside `core/` or `editor/` ending in `.dll` (no `..` or backslash), and `Entry`, the full name of the part's entry type, a public class with a constructor taking no parameters implementing `ICorePlugin` or `IEditorPlugin` |

It's read strictly: a field TT Lab doesn't know is refused ("made by a newer one?"), and so is a newer `Format`; a problem names its field.

## Lifecycle

### Where TT Lab looks

- **The user's plugins folder:** `%LOCALAPPDATA%\TT Lab\plugins` on Windows, `$XDG_DATA_HOME/tt-lab/plugins` on Linux
  (`~/.local/share/tt-lab/plugins`). `TT_LAB_PLUGINS` names another one. Every TT Lab installed shares it, each loading the plugins of the
  plugin API it takes. In it:
  - `<id>/`, the installed plugins;
  - `.pending/<id>/`, installs and updates waiting for the next start (a loaded plugin's files are locked on Windows);
  - `.carried/<id>/<version>-<hash>/`, the core parts mods carry that the user allowed;
  - `.data/<id>/`, a plugin's settings and data (`CorePluginContext.Settings`, `DataFolder`), kept when it's updated or uninstalled;
  - `plugins.json`, the plugins disabled and the ones to take out at the next start, and `consents.json`, the mods' parts allowed.
- **Development folders:** the folders `TT_LAB_PLUGIN_DEV` names, separated like `PATH` (`;` on Windows, `:` on Linux), each a plugin's
  folder or a folder of plugins, by its full path: a relative one is left out with a warning naming it (TT Lab changes its current folder).
  Their plugins are listed as development ones and win over an installed copy of the same ID (see [Debugging](#debugging)).

TT Lab never loads code from a project's folder or a folder in one (a folder holding a `.tson` or `.xson`, or inside such a folder),
links followed first.

### Checks before any of a plugin's code runs

TT Lab reads every plugin's manifest and its assemblies' metadata without loading them. A plugin that fails a check is skipped with the
reason, which the Plugins window and the log give:

1. it's where plugins load from;
2. its manifest is valid;
3. it isn't disabled or being uninstalled, and no other copy of its ID is loaded (a development copy wins);
4. each part's plugin API is one this TT Lab loads (an editor part out of range leaves its core part loaded);
5. its assemblies target .NET 8 or older;
6. its core part references nothing of TT Lab's editor or a UI library (the list under [Concepts](#concepts));
7. every assembly it references is TT Lab's (TT Lab, TT Lab.Core and TwinTech of TT Lab's major version, other libraries no newer than
   TT Lab's) or in the part's folders, at least of the version referenced (an editor part's own assemblies are looked for in `core/` and
   then `editor/`);
8. none of its types is in the `TT_Lab` or `Twinsanity` namespaces, which keeps TT Lab's names and type keys TT Lab's.

### Loading

Every plugin gets a load context of its own, shared by its two parts and never unloaded. TT Lab's assemblies always come from TT Lab, so a
plugin's types and TT Lab's are the same types; the plugin's own assemblies are found by name in `core/`, then `editor/`, its native
libraries in `<part>/runtimes/<rid>/native/`, then the part's folder. A plugin's `Assembly.Location` is its file; TT Lab's assemblies
have none (TT Lab is published as one file), so read TT Lab's embedded files through `EmbeddedFiles` and your own from your assembly or
your plugin's folder (`PluginInfo.Folder`).

As TT Lab starts, before its window shows, on the UI thread:

1. every plugin is found and checked;
2. the core parts, in the order of their IDs: the assembly loaded, its types registered (`TypeKeys`: an asset file names its type by its
   full name), then `ICorePlugin.Register(CorePluginContext)`;
3. the editor parts, in the order of their IDs: the assembly loaded, `IEditorPlugin.Register(EditorPluginContext)`, then what TT Lab finds
   in the editor assembly itself is registered: its viewport object providers (`ViewportObjectProvider<T>`), its linked field sets
   (`LinkedFieldSet<T>`), its view models (the classes whose names end in `ViewModel`, made by TT Lab's container) and its views (ReactiveUI's
   `IViewFor<TViewModel>`), and the services the context collected join TT Lab's container.

A core part's code doesn't count on the UI thread: a part a mod carries registers while a project opens, on the thread opening it, and the
ModManager loads the parts its mods carry on a thread of its own as it installs them.

### Failures

- An exception while a plugin loads or in an entry point marks the plugin failed with the message, and everything both its parts
  registered is taken back.
- What a plugin's functions throw later (icons, rows, viewport objects, commands, read rules, linked fields, formats, extractors) is logged
  once as `<plugin>: <extension> failed: <message>` and that one result is skipped: the icon falls back to TT Lab's, the row is the plain
  one, the scene shows nothing of the model, a holder an extractor fails on keeps only the links of the extractor's kind it gave before it threw
  until it's read again (at the next opening or once its files change), and Find usages without the places a failed `Locate` would have given. A build
  step's hook that throws fails the build, naming the step, its plugin and the chunk.
- Every plugin's line goes into the log as TT Lab starts, its load time into the session's log file.

### The Plugins window

Tools > Plugins... lists every plugin: its name, ID, version, plugin API, where it's loaded from, its parts, its state (loaded, loaded but
for its editor part, disabled, not loaded, failed, waiting for a restart, uninstalled at the next start) with the reason, and what it adds
(its asset types and its registrations by registry). It installs a zip or a folder after showing its ID, version, plugin API and the core
part's SHA-256, enables, disables and uninstalls plugins, opens the plugins folder, marks a plugin as needed by the open project, and
forgets the consents given to mods' parts.

## Extension points

| What | Part | How | Example |
|---|---|---|---|
| [Asset types and their data](#asset-types-end-to-end) | core | Classes deriving `SerializableAsset` and `AbstractAssetData` | The sample's `Note`, `NoteData` |
| [Editors](#editors) | editor | `EditorDescRegistry`, `EditorDesc`, `DocumentDataViewModel<T>`, `DocumentBaseView<T>` | The sample's color editor |
| [Editor attributes](#editor-attributes-read-rules-and-linked-fields) | both | `EditorParamWrapperBaseAttribute`, `EditorAttributeAppliers` | The test plugin's `NoteRemark` |
| [Read rules, linked fields](#editor-attributes-read-rules-and-linked-fields) | both | `ReadRule<T>` with `[ReadWhen]`, `LinkedFieldSet<T>`, `ForeignPropertyAttributes` | The test plugin's `ShadeRead`, `TestNoteFields`, `StampChange` |
| [Tree rows, icons, creation entries](#tree-rows-icons-and-creation-entries) | editor | `ResourceTreeRows`, `AssetIcons`, `AssetCreationEntries` | Notes in folders and in scenes |
| [Commands and menus](#commands-and-menus) | editor | `ShellMenus`, `AssetCommands`, `PropertyCommands`, `ViewportCommands` | Tools > Notes, Copy note text |
| [Panels](#panels) | editor | `DockPanels` | The Notes panel |
| [Viewport objects](#viewport-objects) | editor | `ViewportObjectProvider<T>`, `ViewportVisuals` | A note's marker |
| [Build steps, chunk slots](#build-steps-and-chunk-slots) | core | `BuildSteps`, `ChunkSlots` | `build/notes.txt`, notes in a scenery's unused item |
| [Raw items](#raw-items) | core | `RawItemFormats` | The notes' slot read as text |
| [Importers and exporters](#importers-and-exporters) | core | `AssetImporters`, `AssetExporters` | Notes of `.txt` files |
| [Links and rewriters](#links-and-rewriters) | core | `LinkExtractors`, `ILinkRewriter` | The test plugin's link lists |
| [Settings, data, project events](#settings-data-and-project-events) | both | `CorePluginContext`, `EditorPluginContext` | Notes logged as a project opens |

### Asset types end to end

An asset is its metadata (`SerializableAsset`, its `<Name>.json`) and its data (`AbstractAssetData`, its data file), loaded when
something asks for it and let go of again. The core part's types are registered as TT Lab loads it.

```csharp
public sealed class Note : SerializableAsset
{
    // No file of the game: in a global package's Startup, Extras or Language folder, whose assets are written as the game's files, the build
    // writes none of it
    public Note()
    {
        SkipExport = true;
    }

    // No item of TT Lab's sections: it puts what it has into a chunk through ChunkSlots
    public override UInt32 Section => 0;

    public override AbstractAssetData GetData()
    {
        if (!IsLoaded || AssetData!.Disposed)
        {
            AssetData = new NoteData(this);
            AssetData.Load(DataLoadPath);
        }

        return AssetData;
    }
}

[ReferencesAssets]
public sealed class NoteData : AbstractAssetData
{
    public const string ColorEditor = NotesCore.PluginId + "/color";

    [JsonConstructor]
    public NoteData() : base(null!)
    {
    }

    public NoteData(IAsset owner) : base(owner)
    {
    }

    [JsonProperty]
    [Editable]
    public string Text { get; set; } = string.Empty;

    [JsonProperty]
    [Editable(Editor = ColorEditor)]
    public UInt32 Color { get; set; } = 0xF7D354;

    [JsonProperty]
    [Editable]
    public Vector3 Position { get; set; } = new();

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    [Editable]
    [OnReferenceDeleted(DeletedReferenceAction.Remove)]
    public List<LabURI> Links { get; set; } = [];

    protected override void Dispose(bool disposing)
    {
    }

    // Nothing unpacks a note from the game's files
    public override void Import(LabURI package, string? variant, Int32? layoutId)
    {
    }

    public override ITwinItem Export(ITwinItemFactory factory) => new BaseTwinItem(Encoding.UTF8.GetBytes(NotesText.Block(GetOwner().Alias, Text)));
}
```

- **Type keys.** An asset's file names its type by its full name. A type renamed or moved to another namespace keeps the old name with
  `[TypeKeyAlias("Old.Namespace.Old.Name")]`, or projects with its assets don't open. Don't give an asset type the name of one of TT Lab's
  (they'd share a folder, TT Lab warns).
- **Data kept as JSON** (`[JsonProperty]` members, the default `LoadInternal` and `SaveInternal`) is all TT Lab needs: it saves it, keeps the
  project's changes of a game's or mod's asset as overrides of single values, finds its links (`LabURI` members of a `[ReferencesAssets]`
  class: Find usages, Replace everywhere, moving and deleting what they link to, `[OnReferenceDeleted]`) and carries it in mods with its
  links renamed. `OnRead` brings data of an older version of the plugin up to date.
- **Data of a format of your own:** override `DataExt`, `LoadInternal` and `SaveInternal`. Overrides then replace the whole file, and the
  links in it need a [link extractor](#links-and-rewriters) of your own. TT Lab hot-reloads, indexes and carries the data files of every
  registered type's extension.
- **Building.** A chunk's resources are put into the chunk's files by `ResolveChunkResources(factory, section)`: a plugin's type overrides
  it and puts its items through [`ChunkSlots`](#build-steps-and-chunk-slots). An asset in a global package's Startup, Extras or Language
  folder is written as a file of the game (`ExportToFile`, `ExportFileName`) unless it's `SkipExport`.
- **Being made:** a creation entry or an importer makes assets of the type (see below); a new asset gets the lowest ID free among the
  assets of its type.
- **Shown:** a row, an icon, editors and viewport objects of the editor part. `[SupportsViewport]` on the asset type gives its own tab a
  viewport.
- A project with assets of a plugin's types needs the plugin (see [Projects that need plugins](#projects-that-need-plugins)).

### Editors

`[Editable]` shows a property in the inspector with its type's editor, or the editor its `Editor` key names: one of TT Lab's
(`EditorKeys`) or a plugin's own, which its editor part registers. A core part names its editors by key because it can't reference TT
Lab's editor.

```csharp
EditorDescRegistry.RegisterEditor(NoteData.ColorEditor, typeof(NoteColorEditorDesc));

// The desc makes the editor's view model
public sealed record NoteColorEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new NoteColorFieldViewModel(Document, Node);
}

// The note's 0xRRGGBB picked with a color picker, each color picked one step of the document's history
public sealed class NoteColorFieldViewModel : DocumentDataViewModel<UInt32>
{
    private Color _shownColor;

    public NoteColorFieldViewModel(DocumentViewModel document, PropertyNode node) : base(document, node)
    {
        _shownColor = ToShown(CurrentValue);
    }

    public Color ShownColor
    {
        get => _shownColor;
        set => this.RaiseAndSetIfChanged(ref _shownColor, value);
    }

    public static Color ToShown(UInt32 rgb) => Color.FromUInt32(0xFF000000 | rgb);

    protected override void OnActivated(CompositeDisposable disposables)
    {
        base.OnActivated(disposables);
        this.WhenAnyValue(x => x.ShownColor).Skip(1)
            .Where(color => color != ToShown(CurrentValue))
            .Subscribe(color => SetCurrentValue(color.ToUInt32() & 0xFFFFFF))
            .DisposeWith(disposables);
    }

    protected override void OnCurrentValueChanged() => ShownColor = ToShown(CurrentValue);
}

// Its view, with its XAML of a ColorPicker named Picker
public partial class NoteColorFieldView : DocumentBaseView<NoteColorFieldViewModel>
{
    public NoteColorFieldView()
    {
        InitializeComponent();
    }

    // The picker would hand the color it showed to the next note's view model
    protected override bool RebindsOnRecycle => true;

    protected override void HandleActivation(CompositeDisposable disposables)
    {
        this.Bind(ViewModel, viewModel => viewModel.ShownColor, view => view.Picker.Color).DisposeWith(disposables);
    }
}
```

- `EditorDescRegistry.Register<T>(factory)` gives every value of a type of your own an editor, without a key.
- An editor's view model shows `CurrentValue` (followed as the value changes, by undo and other editors too) and sets it with
  `SetCurrentValue`, a step of the document's history. Everything of it runs on the UI thread. Its class's name ends in `ViewModel`, which
  TT Lab's view locator shows with its view.
- A long list's rows reuse their views: `RebindsOnRecycle` makes a view's bindings again for the next view model, `CanBeRecycled` false keeps
  a view to its own.
- Data gives editors parameters with `[EditorParam(EditorParams.MaxCount, 4)]` (`EditorParams` lists TT Lab's), which an editor reads with
  `GetEditorParameter<T>(name)`. A plugin editor's own parameters start with the plugin's ID.
- An editor key whose editor part isn't loaded (a core part a mod carries) falls back to the generic editor.

### Editor attributes, read rules and linked fields

**An attribute of your own.** The core part declares it (its data alone), the editor part registers what it does to the editors of the
properties it's on, the way TT Lab's `EditorHidden`, `EditorReadOnly`, `EditorHiddenIn`, `EditorCaptionIn` and `EditorHiddenWhen` work:

```csharp
// The core part
public sealed class NoteRemarkAttribute : EditorParamWrapperBaseAttribute
{
    public NoteRemarkAttribute(string caption)
    {
        Caption = caption;
    }

    public string Caption { get; }

    public string? Hint { get; init; }
}

// The editor part's entry point
EditorAttributeAppliers.Register<NoteRemarkAttribute>((remark, editor) =>
{
    editor.Caption = remark.Caption;
    if (remark.Hint != null)
    {
        editor.Hint = remark.Hint;
    }
});
```

An attribute that gives its editors a parameter is registered with `RegisterParameter`, never by writing into an editor's parameters
(every editor of the property shares them):

```csharp
EditorAttributeAppliers.RegisterParameter<EditorCollectionItemPrefixAttribute>(EditorParams.ItemCaptionPrefix, attribute => attribute.Caption);
```

**Read rules.** A property the game only reads with some setting is grayed out while it doesn't: `[ReadWhen]` names the rule and the
field it goes by (an attribute per field), asked again when that field changes.

```csharp
[JsonProperty]
[Editable]
[ReadWhen(typeof(ShadeRead), nameof(Text))]
public Int32 Shade { get; set; }

public sealed class ShadeRead : ReadRule<TestNoteData>
{
    protected override Boolean IsRead(TestNoteData owner) => owner.Text.Length > 0;
}
```

**Linked fields.** A property that follows another field (a value worked out of it) is linked by the editor part, since the core part
can't name TT Lab's `IFieldChange`. TT Lab finds the `LinkedFieldSet<T>`s of the editor assembly itself:

```csharp
public sealed class TestNoteFields : LinkedFieldSet<TestNoteData>
{
    public TestNoteFields()
    {
        Link(nameof(TestNoteData.Color), nameof(TestNoteData.Text), new TextLength());
    }
}

// A change is one instance every document shares: it keeps no node's state. The test plugin's StampChange does the same for its NoteMark
public sealed class TextLength : IFieldChange
{
    public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
    {
        listeningNode.SetValue(((string?)changedNode.GetValue())?.Length ?? 0);
    }
}
```

What `DataChanged` sets is part of the edit's step, and undo puts both back; `Linked` (optional) sets up what the editors show as the
fields get linked, and changes no value.

**Types that can't carry the attributes** (TwinTech's, a library's, or a core part's type an editor part attribute is about):
`DocumentMetadataCache.Register(type, true)` shows every public property of the type, `ForeignPropertyAttributes.Register` gives one of
its properties attributes, and `EnumMembers.Register` gives an enum's member a hint or marks it never read:

```csharp
DocumentMetadataCache.Register(typeof(NoteMark), true);
ForeignPropertyAttributes.Register(typeof(NoteMark), nameof(NoteMark.Stamp), new EditorLinkedFieldAttribute(typeof(StampChange), nameof(NoteMark.Label)));
```

TT Lab's other data attributes work for plugins' data as well: `[ReferencesAssets]`, `[OnReferenceDeleted]`, `[OverrideList]` (lists
whose overrides keep what was added and taken out), `[NoChunkOverrides]` and `[EditorCollectionItemPrefix]`.

### Tree rows, icons and creation entries

```csharp
// A note's row in the project tree and Chunk Resources, with its icon
ResourceTreeRows.Register<Note>((note, parent) => new ResourceTreeElementViewModel(note.URI, parent));
AssetIcons.Register<Note>(_ => Icon.Value);
// Made by Create Asset in a package's folders, and by a chunk's scene at the cursor
AssetCreationEntries.Register(AssetCreationPlace.Normal, "Note", typeof(Note), MakeNote);
AssetCreationEntries.Register(AssetCreationPlace.Chunk, "Note", typeof(Note), MakeNote, viewportOrder: 100);

private static AssetCreationStatus MakeNote(AssetCreationContext creation)
{
    if (creation.Chunk is { IsGlobalDefaultChunk: true })
    {
        Log.WriteLine("Notes go into a chunk's scenery file, which the default chunk hasn't", Log.LogType.Warning);
        return AssetCreationStatus.Failed;
    }

    var at = creation.At ?? vec3.Zero;
    creation.Asset.SetData(new NoteData(creation.Asset) { Text = "A new note", Position = new Vector3(at.x, at.y, at.z) });
    return AssetCreationStatus.Success;
}
```

- An icon is asked for whenever an asset is shown: keep the bitmaps it gives.
- `AssetCreationPlace` says where an entry is offered: `Normal` (a package's folders), `Levels` (levels folders, chunks), `AnyFolder`,
  `ProjectAssets` (packages), `ChunkInstances` and `DefaultOnly` (TT Lab's own kinds), and `Chunk`, a chunk's own resource that only its
  scene makes (its menu and its kind's folder in Chunk Resources, at the cursor). A `Chunk` entry needs a `viewportOrder`, its place among
  what the scene makes, lower first (TT Lab's are 10 to 90); other places take none but TT Lab's own `ChunkInstances` and `DefaultOnly`
  entries of a layout's instances, and registering one with any other throws.
- The creator gets the new asset, named, numbered and in its package, and gives it its data. `Failed` makes nothing (and a scene's history
  gets no step). An overload takes an asynchronous creator, which asks for something first (a file): only Create Asset offers those.

### Commands and menus

The shell's menus, the project tree's and Chunk Resources' rows, an asset header's More menu, the inspector's property menu and a scene's
right click menu are all registrations:

```csharp
ShellMenus.Add(new MenuCommand($"{NotesCore.PluginId}/show", ShellMenus.Tools, "Notes")
{
    Gesture = new KeyGesture(Key.N, KeyModifiers.Control | KeyModifiers.Alt),
    ToolTip = "The open project's notes, in the Notes panel",
    Run = command =>
    {
        command.ShowPanel(NotesEditor.PanelId);
        return Task.CompletedTask;
    },
});
AssetCommands.Add(new AssetCommand($"{NotesCore.PluginId}/copy-text", "Copy note text")
{
    AppliesTo = command => command.Asset is Note,
    Run = async command =>
    {
        if (command.MainWindow?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(command.Asset.GetData<NoteData>().Text);
        }
    },
});
PropertyCommands.Add(new PropertyCommand("tests.core/shout", "Shout")
{
    AppliesTo = command => command.Property.GetValue() is string,
    Run = command =>
    {
        command.Property.SetValue(((string)command.Property.GetValue()!).ToUpperInvariant());
        return Task.CompletedTask;
    },
});
ViewportCommands.Add(new ViewportCommand("tests.core/mark", "Mark the cursor")
{
    Run = command =>
    {
        Marked.Add(command.Cursor);
        return Task.CompletedTask;
    },
});
```

- `ShellMenus.Project`, `Edit`, `Build`, `Tools` and `Window` are the shell's submenus; another key makes a menu of its own before
  Preferences.
- Every command has a `Group` (separators between groups) and an `Order`, a `ToolTip`, `WhyDisabled` (a reason grays it out and says why),
  `HeaderOf` and `IsChecked` worked out as the menu opens, and `Run`. They're asked on the UI thread, and `WhyDisabled` again right before
  `Run`, since what it goes by may have changed while the menu was open.
- `AssetCommand.Places` picks where an asset command shows, `ViewportCommand.Modes` which of a scene's menus (instances, scenery meshes,
  collision triangles).
- The context (`CommandContext`) has the open `Project`, the `ActiveAsset`, the `MainWindow`, TT Lab's `Services`, `OpenEditor(asset)` and
  `ShowPanel(id)`; an asset command's adds the `Asset`, a property command's the `Property` (setting it through the node is a step of the
  document's history), a viewport command's the `Chunk`, `Cursor`, `Selection`, `Place` and `AddElement` (each one step to undo) and
  `BeginStep`.

### Panels

A panel is a Dock document of the editor part with its view, a singleton of TT Lab's container, an entry of the Window menu and a dock it
opens in the first time:

```csharp
// The panel made with the plugin's context, which it follows the projects with
context.Services.AddSingleton(_ => new NotesPanelViewModel(context));
DockPanels.Register<NotesPanelViewModel>(new DockPanelInfo(NotesEditor.PanelId, "Notes", DockArea.Side));

public sealed class NotesPanelViewModel : Document
{
    public NotesPanelViewModel(EditorPluginContext context)
    {
        Id = NotesEditor.PanelId;
        Title = "Notes";
        // A project opens on a thread of its own
        context.ProjectOpened += _ => Dispatcher.UIThread.Post(Refresh);
        context.ProjectClosing += _ => Dispatcher.UIThread.Post(Clear);
    }

    // Refresh, Clear and what the view binds to
}

// Its view, with its XAML
public partial class NotesPanelView : ReactiveUserControl<NotesPanelViewModel>
{
    public NotesPanelView()
    {
        InitializeComponent();
    }
}
```

- The panel's `Id` is its `DockPanelInfo`'s. `DockArea` is `Documents`, `Bottom` (with the Log) or `Side` (with the Project Tree).
- Without a factory in `context.Services` TT Lab makes the panel itself, its constructor's parameters its services.
- Saved layouts keep the panel; a layout naming a panel no plugin registers any more opens without it.

### Viewport objects

What a chunk's scene shows of a model of a plugin's type is what its provider makes, found by TT Lab in the editor assembly:

```csharp
public sealed class NoteObjects : ViewportObjectProvider<NoteData>
{
    public override List<ViewportObject> GetViewportObjects(NoteData note, ViewportContext viewportContext, PropertyNode property)
    {
        var marker = ViewportVisuals.Marker(viewportContext, note.GetOwner().FullDataPath, System.Drawing.Color.FromArgb(unchecked((int)(0xFF000000 | note.Color))));
        marker.SetPosition(new vec3(note.Position.X, note.Position.Y, note.Position.Z));
        var color = property.Find($"[data].AssetData.{nameof(NoteData.Color)}");
        return
        [
            new ViewportObject(marker, property.Path, property)
            {
                // The gizmo moves the note
                Position = property.Find($"[data].AssetData.{nameof(NoteData.Position)}"),
                Category = ViewportObjectCategory.Other,
                // Its color changing makes its objects again
                RenderDependencies = color != null ? [color] : [],
                Refresh = () => false,
            },
        ];
    }
}
```

- It's called on the viewport's render thread as the scene is built and whenever the model's objects are made again: read the model,
  change nothing of the document.
- `ViewportVisuals` draws the way TT Lab draws its own: a `Marker` (a position's icon), a see-through `Box` (a trigger's), `Lines` through
  points (a path's, changed with `SetLines`) and a game `Model`. Each is at the origin for the provider to place.
- A `ViewportObject` has the document's nodes the gizmo edits (`Position`, `Rotation`, `Scale` or `Transform`), its layer (`Category`), what
  else it's drawn of (`RenderDependencies` and `Refresh`, false to be made again), and the element of a list it stands for
  (`DuplicatedElement`, what Ctrl+D copies).

### Build steps and chunk slots

A chunk's resource puts items into the chunk's files through `ChunkSlots`, and a build step adds to the builds of the projects needing the
plugin:

```csharp
// Note: a chunk's notes go into its scenery's unused item 3, which the game never reads. A slot has one writer: the chunk's first note
// writes them all, and the default chunk has no scenery file
public override void ResolveChunkResources(ITwinItemFactory factory, ITwinSection section)
{
    if (factory.Chunk is not { Scenery: not null } chunk)
    {
        return;
    }

    var notes = NotesText.NotesOf(chunk.Chunk);
    if (notes.Count == 0 || notes[0] != this)
    {
        return;
    }

    ChunkSlots.Put(chunk, this, ChunkSlot.SceneryUnused(Constants.SCENERY_UNUSED_3_ITEM), new BaseTwinItem(NotesText.Encode(notes)));
}

// build/notes.txt lists the notes once a build has written the game's files
public sealed class NotesBuildStep : BuildStep
{
    public override string Id => $"{NotesCore.PluginId}/list";

    public override string Name => "Notes list";

    public override void FilesWritten(BuildRun run)
    {
        // run.Project, run.Platform, run.FilesFolder
    }
}

BuildSteps.Register(new NotesBuildStep());
```

- A step's hooks come in a build's order: `Starting` (throwing stops the build before it writes anything), `ChunkResolved` for every chunk
  once its resources are in and before its files are written (in parallel, put items with `ChunkSlots.Put`), `FilesWritten`,
  `ImageStaging` right before a disc image is made, and `Finished`. Play builds its chunks in runs of their own (`BuildRun.Chunk`). Steps
  run by `Order`, then their plugin's ID (TT Lab's first), then their own ID, and only in the builds of projects that need the plugin.
- `ImageStaging`'s folder is the disc's tree of hard links to the disc's files: put files there with `ImageRun.ReplaceFile` and
  `WriteFile`, never write into its files.
- The build cache rebuilds a chunk when an asset it read through `AssetManager` changed. What else a chunk's files depend on (a plugin's
  setting) is its `ChunkFingerprint`, else builds go stale.
- A `ChunkSlot` is a file (`Resources`, `Scenery`), the IDs of the sections down to the item's and the item's ID. A slot takes the place
  of the factory's placeholder there (the scenery's items 1 to 3, `ChunkSlot.SceneryUnused`) or is added to its section. It has one writer
  and never takes one of TT Lab's own items: either is refused, failing the build, naming both.

### Raw items

Unpacking keeps every item of a chunk's files TwinTech doesn't read as a raw item asset of its slot (its bytes in a `.bin` file), which
the build writes back only once it's edited. A format of a plugin's shows such an item as a model in the inspector:

```csharp
public sealed class NotesTextFormat : RawItemFormat
{
    public override string Id => $"{NotesCore.PluginId}/notes-text";

    public override string Name => "Notes";

    public override bool Reads(ChunkSlot slot, GamePlatform platform) => slot == NotesText.Slot;

    public override object Decode(ReadOnlySpan<Byte> bytes, GamePlatform platform) => new SlotNotes { Text = Encoding.UTF8.GetString(bytes) };

    public override Byte[] Encode(object model, GamePlatform platform) => Encoding.UTF8.GetBytes(((SlotNotes)model).Text);
}

public sealed class SlotNotes
{
    [Editable(Caption = "Notes")]
    public string Text { get; set; } = string.Empty;
}

RawItemFormats.Register(new NotesTextFormat());
```

A slot's format is the first one registered that `Reads` it. Saving the model encodes it into the item's bytes.

### Importers and exporters

A folder's Import... makes assets of files, Replace from file... replaces an asset's data with a file's, Export as... writes one out:

```csharp
public sealed class NoteTextImporter : AssetImporter
{
    public override string Id => $"{NotesCore.PluginId}/text";

    public override string Name => "Note text";

    public override IReadOnlyList<string> Extensions { get; } = [".txt"];

    public override Type AssetType => typeof(Note);

    public override bool CanCreate => true;

    public override bool CanReplace => true;

    public override async Task CreateAsync(ImportCreation creation, CancellationToken cancellationToken)
    {
        creation.Asset.SetData(new NoteData(creation.Asset) { Text = await File.ReadAllTextAsync(creation.File, cancellationToken) });
    }

    public override async Task ReplaceAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        asset.GetData<NoteData>().Text = await File.ReadAllTextAsync(file, cancellationToken);
        asset.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
    }
}

AssetImporters.Register(new NoteTextImporter());
AssetExporters.Register(new NoteTextExporter());
```

- An importer is offered where a creation entry makes its `AssetType` (or a type deriving from it).
- A replace saves the asset: nothing undoes it. What an importer throws is logged with its message, naming the plugin, and nothing is made
  or replaced: say what's wrong with the file in the message.
- An exporter's `AppliesTo` is asked as a menu opens: keep it quick.

### Links and rewriters

Data kept as JSON needs nothing: TT Lab finds every `res://` link in a `.data` file. Data of a format of its own has its links read by an
extractor of its plugin, which Find usages, Replace everywhere, moving, duplicating, deleting and the mods' export go by:

```csharp
public sealed class LinkListExtractor(string kind) : ILinkExtractor, ILinkRewriter
{
    public bool Reads(LinkHolder holder) => holder.Asset is TestLinkList;

    public void Extract(LinkHolder holder, LinkSink sink)
    {
        var path = holder.DataFile!;
        // Told before it's read: when the file changes, or comes, the holder is read again
        sink.File(path);
        if (File.Exists(path))
        {
            foreach (var link in LinkListFormat.Links(File.ReadAllText(path)))
            {
                sink.Link(link.Uri);
            }
        }
    }

    // Where each link is, for Find usages and Replace everywhere
    public IEnumerable<LinkLocation> Locate(LinkHolder holder) => LinkListFormat.Links(File.ReadAllText(holder.DataFile!))
        .Select(link => new LinkLocation(kind, holder.RelativePathOf(holder.DataFile!), null, TextSpan.FromBounds(link.Start, link.End), link.Uri));

    // Replace everywhere: the links at the locations Locate gave written over
    public byte[] Rewrite(LinkHolder holder, string file, byte[] content, IReadOnlyList<LinkRewrite> links)
    {
        var text = Encoding.UTF8.GetString(content);
        return Encoding.UTF8.GetBytes(LinkListFormat.Replace(text, links.Select(link => (link.Location.Span!.Value.Start, link.Location.Span.Value.End, link.Written))));
    }

    // Moves, duplicates and a mod's export: every link the map renames, null when it renames none
    public byte[]? Remap(LinkHolder holder, string file, byte[] content, Func<string, string?> map)
    {
        var text = Encoding.UTF8.GetString(content);
        var renamed = LinkListFormat.Links(text).Select(link => (link.Start, link.End, Uri: map(link.Uri))).Where(link => link.Uri != null).ToList();
        return renamed.Count == 0 ? null : Encoding.UTF8.GetBytes(LinkListFormat.Replace(text, renamed.Select(link => (link.Start, link.End, link.Uri!))));
    }
}

LinkExtractors.Register($"{context.Plugin.Id}/links", new LinkListExtractor($"{context.Plugin.Id}/links"));
```

Without `ILinkRewriter` the links stay as they are: Replace everywhere skips them and says "<plugin> can't rewrite its files", moves warn,
and the mods' export refuses them. The link index is made again whole when a plugin with an extractor changes (its version or build).

### Settings, data and project events

```csharp
public void Register(CorePluginContext context)
{
    context.Settings.Set("loads", context.Settings.Get<int>("loads") + 1);     // saved on change, from any thread
    Directory.CreateDirectory(Path.Combine(context.DataFolder, "cache"));        // .data/<id>/ of the plugins folder
    context.ProjectOpened += project =>                                          // on the thread opening it, not the UI thread
    {
        var notes = project.AssetManager.GetAllAssetsOf<Note>().Count;
        context.Log($"{project.Name} has {notes} notes");                       // "[Notes] ..." in TT Lab's log
    };
}
```

The editor part's context has the same settings and project events (raised after the core part's), the `Services` it adds to TT Lab's
container and `OpenEditor(asset)`, which opens an asset where TT Lab edits it (a chunk's resource in its chunk's scene) on the UI thread.
`ProjectContext.Current` is the open project, `AssetManager.Get()` its assets.

## Projects that need plugins

- A project needs the plugins of its assets' types and the ones marked in Tools > Plugins... (Needed by this project, core parts only),
  which its `.tson` records (a plugin's the first time an asset of its type is saved; a recorded version never goes down), and the
  plugins its mods carry. A plugin without asset types (a build step alone) is needed once it's marked.
- Opening a project checks them before anything of it is read: each is met by a loaded plugin of the same major version that isn't older
  (npm's caret: for a 0.x version the minor counts as the major), else by the core part a mod of the project carries, once the user
  allows it. Otherwise the project doesn't open, and the message names every plugin missing and why (not installed, disabled, older,
  failed, built for another plugin API). An asset file of a type nothing registered names the plugin that has it, when one does.
- One version of a plugin runs at a time: a project needing a newer version than the one loaded asks to update and restart.
- Keeping a project's data readable is the plugin's job: `[TypeKeyAlias]` for renamed types, defaults and `OnRead` for data of an older
  version. A new major version is for data the old one can't read.
- Only the builds of projects needing a plugin run its build steps, and the build cache starts over when a needed plugin's version or
  build changes.

## Versioning

TT Lab has a plugin API version and the oldest plugin API whose core parts and editor parts it loads (`PluginApi.Version`, `OldestCore`,
`OldestEditor`). A plugin is built for the plugin API of the SDK it's built against (`TtLabPluginApi`, written into its `plugin.json`):

- its core part loads while `OldestCore ≤ PluginApi ≤ Version`, its editor part while `OldestEditor ≤ PluginApi ≤ Version` (an editor part
  out of range leaves its core part loaded); the ModManager only looks at the core part's range;
- a plugin built for a newer plugin API than TT Lab has asks to update TT Lab, one older than it loads asks to update the plugin.

**Bump rules**, checked by TT Lab's tests against the last release's public surface:

- every release that changes the public surface moves `Version` up by one;
- what breaks plugins built before (a public member removed or changed, an abstract member added to a type plugins derive from or to one
  it inherits from, one only TT Lab sees too, a member without a body added to an interface) moves `OldestCore` and `OldestEditor` to the
  new version when it's TT Lab.Core's or TwinTech's, `OldestEditor` alone when it's TT Lab's;
- an update of Avalonia, Dock, ReactiveUI or Caliburn that isn't binary compatible moves `Version` and `OldestEditor`, though no line of the
  surface changes.

Additions alone keep plugins built before loading. The assemblies' versions stay 2.0.0.0 in every 2.x release: the plugin API decides
what loads, never an assembly binding. Building against the SDK of the oldest TT Lab whose API you need makes the plugin load in the most
TT Labs.

| TT Lab | Plugin API | Oldest core part | Oldest editor part |
|---|---|---|---|
| 2.0.0 | 1 | 1 | 1 |

A row is added for every release.

## Security

- **Plugins are code with TT Lab's rights.** A plugin can do whatever TT Lab can: read and write files, use the network, start programs.
  Its load context is no sandbox. Install only plugins you trust; the Plugins window says so and shows the core part's SHA-256 before
  installing.
- **Where code comes from.** Only the user's plugins folder and the development folders `TT_LAB_PLUGIN_DEV` names, never a project's
  folder or one inside it. Projects name plugins by ID and version, never by path, and nothing in a project or a mod downloads,
  installs or enables a plugin.
- **Mods' parts run only once allowed.** A mod carries the core parts its plugins need, never an editor part. TT Lab (when a project
  depending on the mod opens) and the ModManager (when it builds an image) ask before running one, showing the plugin, the mods carrying
  it and its core part's SHA-256. The answer is kept for that ID, version and SHA-256: a changed part asks again. Allowed parts run from a
  checked copy (TT Lab's in the plugins folder's `.carried`), not from the mod. TT Lab's and the ModManager's consents are kept apart:
  Tools > Plugins... > Forget... forgets TT Lab's, the ModManager's Settings window its own.
- **Inputs.** Zips are extracted safely (no links, no paths outside the folder, size limits), manifests read strictly.
- **Names.** Plugins can't use TT Lab's namespaces, nor take TT Lab's type keys or keys of its registries.

## Debugging

- **Run your build:** point `TT_LAB_PLUGIN_DEV` at the full path of the `plugin/` folder your build lays out (`bin/Debug/net8.0/plugin/`
  of the project whose layout is the whole plugin) and start TT Lab. The development copy wins over an installed one. Build again and
  restart TT Lab to try a change.
- **Debug it:** the template's launch profile `TT Lab` starts the TT Lab that `TT_LAB_EXECUTABLE` names with `TT_LAB_PLUGIN_DEV` set, which
  IDEs reading `launchSettings.json` run under their debugger. Elsewhere, set the variable yourself and attach to TT Lab's process. The
  parts' symbols are laid out next to their assemblies.
- **Why it isn't loaded:** Tools > Plugins... gives every plugin's state and reason, and TT Lab logs a line per plugin as it starts.
- **The log:** the Log panel, and the session's log file (`%LOCALAPPDATA%\TT Lab\Logs` on Windows, `$XDG_STATE_HOME/tt-lab/logs` on Linux,
  `~/.local/state/tt-lab/logs`), which has the Debug lines too, the plugins' load times among them. `CorePluginContext.Log` writes your
  plugin's name in front of the line. What your functions throw is logged once, naming your plugin.
- **Without the UI:** `TT Lab --self-test-plugins <folder>` checks and loads the plugins of the folder (a plugin's or a folder of them) the
  way TT Lab does: core entry points run, editor parts' assemblies load and their entry types are resolved. It writes a line per plugin
  and exits with 0 only when every one loaded (1 otherwise, 2 for a folder that isn't there), which CI can run.

## The SDK and the template

The plugin SDK is two NuGet packages of TT Lab's version, TT Lab's build artifact `TT-Lab-PluginSdk` (nothing is published to nuget.org):

- `TTLab.PluginSdk.Core`: the reference assemblies of TT Lab.Core and TwinTech with their XML documentation, TT Lab.Core's libraries at TT
  Lab's versions, and the build files that make a project a plugin's part;
- `TTLab.PluginSdk.Editor`: TT Lab's reference assembly with its documentation, `TTLab.PluginSdk.Core`, and TT Lab's Avalonia, ReactiveUI,
  Splat, Caliburn, Dock and Microsoft.Extensions.DependencyInjection. A project referencing it is an editor part.

The template is the package `TTLab.Templates` (the artifact `TT-Lab-Templates`):

```
dotnet new install ./TTLab.Templates.2.0.0.nupkg
dotnet new ttlab-plugin -n "My Notes" --id me.my-notes --parts both
```

`--parts` is `both` (the default), `core` or `editor`. It makes the parts' projects (`My Notes.Core`, `My Notes.Editor`, namespace
`My_Notes`), a `Directory.Build.props` of the plugin's settings, a `nuget.config` whose `sdk/` folder is a package source (put the SDK's
two `.nupkg` files there), the launch profile, a minimal asset type of JSON data with its creation entry and row, a Tools command, a
README and a solution.

What a plugin's projects set, both parts in `Directory.Build.props` but the entry:

| Property | What it is |
|---|---|
| `TtLabPluginId` | The plugin's ID (`smartkin.notes`) |
| `TtLabPluginName` | Its name in the Plugins window, its ID without one |
| `Version` | Its version, semver |
| `TtLabPluginEntry` | The full name of the part's entry type |
| `TtLabPluginPart` | `Core` or `Editor`: projects referencing `TTLab.PluginSdk.Editor` are editor parts, the others core parts |
| `TtLabPluginApi` | The plugin API it's built for, the SDK's |
| `TtLabPluginAuthors` | Who made it, `;` between them |
| `TtLabPluginDescription`, `TtLabPluginWebsite` | What the Plugins window shows |
| `TtLabPluginIcon` | A PNG put next to `plugin.json` as `icon.png` |

The SDK checks the ID, version, part, entry and plugin API before compiling. A build lays the plugin out in `plugin/` of its project's
output: `plugin.json`, the part's assembly, symbols and own dependencies in `core/` or `editor/` (native ones in `runtimes/<rid>/native/`),
never TT Lab's assemblies or the libraries TT Lab has. An editor part's project references its core part's project: its `plugin/` is
the whole plugin, both parts. The sample builds against TT Lab's own projects with the SDK's build files instead of the packages
(`Sdk/InRepo.props`).

## Publishing

```
dotnet build -c Release -t:PackTtLabPlugin
```

of the project whose `plugin/` is the whole plugin (the editor part's, or the core part's for a plugin without one) zips that folder into
`<id>-<version>.zip` next to it (`TtLabPluginPackage` names another path). Users install it with Tools > Plugins... > Install from file,
which takes effect at the next start; a newer version of the same ID installed later updates it. Move `Version` on for every release you
give out, its major for data the old version can't read (see [Projects that need plugins](#projects-that-need-plugins)).

## Mods carrying plugins

- **Exporting.** Build > Export Mod... of a project that needs plugins with core parts carries each core part in the mod
  (`plugins/<id>/`: its `plugin.json` without the editor part and its `core/` folder), named in the mod's manifest by its ID, version,
  plugin API and SHA-256. A plugin the project needs that isn't loaded, and links in a plugin's format its plugin can't rewrite into the
  mod's names, stop the export.
- **Installing.** The ModManager runs only core parts, the ones its mods carry: everything a build needs of a plugin has to be in its core
  part (asset types and their data, their export, build steps). Building an image asks the player to allow each part first; declined,
  the mods carrying it are turned off with the mods depending on them.
- **In a project.** A project depending on a mod that carries a plugin needs the plugin; TT Lab loads the newest carried version that meets
  the need once the user allows it, unless a loaded plugin meets it already.
- **Editing.** The editor part isn't carried: modders who edit a plugin's assets install the plugin. Without its editor part TT Lab shows
  its data with the generic editors.

## Not in 2.0.0

- Dependencies between plugins.
- Unloading plugins, or loading and updating them without a restart (but for the core parts mods carry).
- A sandbox.
- A plugin repository or updates of its own.
- AgentLab commands of a plugin's (engine changes add commands).
- Preferences pages of plugins.
- Sidecars, layout instance kinds and Blender editing for plugins' types.
- Viewport shaders of a plugin's.
