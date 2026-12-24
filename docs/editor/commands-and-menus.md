# Commands and menus

Every menu and context menu in TT Lab is filled from a **command registry**: the shell's menu bar, the project tree's rows, the Chunk
Resources panel's rows, the More menu of an asset's header, the property menu (right click on a property's name) and a scene's right
click menu. A feature adds its entries by registering them, in a command set of its own; nothing edits the shell's XAML or a row's
context menu to add an entry. This page explains the registries, how entries are worked out and run, and how to add a command or a
panel. Plugins use the same registries ([Plugins/README.md](../../Plugins/README.md)).

## Where in the code

All in [`TT Lab/Commands/`](../../TT%20Lab/Commands/), namespace `TT_Lab.Commands`:

| File | What it does |
|---|---|
| [`ShellMenus.cs`](../../TT%20Lab/Commands/ShellMenus.cs) | `ShellMenus.Add(MenuCommand)`, the submenu keys, `ShellMenuPlacement` for the XAML |
| [`AssetCommands.cs`](../../TT%20Lab/Commands/AssetCommands.cs) | `AssetCommands.Add(AssetCommand)`: an asset's commands in the tree, Chunk Resources and the asset header |
| [`PropertyCommands.cs`](../../TT%20Lab/Commands/PropertyCommands.cs) | `PropertyCommands.Add(PropertyCommand)`: the property menu, and TT Lab's own items of it (`PropertyMenuCommands`) |
| [`ViewportCommands.cs`](../../TT%20Lab/Commands/ViewportCommands.cs) | `ViewportCommands.Add(ViewportCommand)`: a chunk scene's right click menu, by mode |
| [`CommandContext.cs`](../../TT%20Lab/Commands/CommandContext.cs) | The contexts the entries' functions get, `AssetCommandPlaces`, `ViewportMenuModes` |
| [`CommandMenus.cs`](../../TT%20Lab/Commands/CommandMenus.cs) | `CommandList<T>` (a registry's entries), `ICommandEntry`, and `CommandMenus`: order, groups, menu items, `RunIfAble` |
| [`ICommandSet.cs`](../../TT%20Lab/Commands/ICommandSet.cs) | `ICommandSet` and `CommandSets.Ensure`, which finds and registers TT Lab's sets once |
| [`ShellMenuRenderer.cs`](../../TT%20Lab/Commands/ShellMenuRenderer.cs) | Puts the shell's commands into the window's menu and keeps it up to date |
| [`ShellCommands.cs`](../../TT%20Lab/Commands/ShellCommands.cs), [`PanelCommands.cs`](../../TT%20Lab/Commands/PanelCommands.cs), [`ProjectTreeCommands.cs`](../../TT%20Lab/Commands/ProjectTreeCommands.cs) | TT Lab's own items of the menus, panels and tree rows |
| Feature sets | `ImportExportCommands`, `InstallToolsCommands`, `LayerCommands`, `OverrideCommands`, `LegacyCommands`, `ModCommands`, `ExportModCommands`, `ReplaceEverywhereCommands` (all here), `UsagesCommands` ([`ViewModels/Usages`](../../TT%20Lab/ViewModels/Usages/)), `EngineCommands` ([`Tools/Engine`](../../TT%20Lab/Tools/Engine/)), `PluginCommands` ([`Plugins/`](../../TT%20Lab/Plugins/)), and the viewport's nested `MenuCommands` ([`ViewModels/ViewportViewModel.Commands.cs`](../../TT%20Lab/ViewModels/ViewportViewModel.Commands.cs)) |
| [`ViewModels/Panels/DockPanels.cs`](../../TT%20Lab/ViewModels/Panels/DockPanels.cs) | The dock panels' registry, which adds each panel's Window menu entry |

## The four registries

| Registry | Entry | Where it shows | Its context | Extra settings |
|---|---|---|---|---|
| `ShellMenus` | `MenuCommand(Id, Menu, Header)` | The window's menu bar | `CommandContext`: `Project`, `ActiveAsset`, `MainWindow`, `Services`, `OpenEditor`, `ShowPanel` | `Menu`: a submenu key, `Gesture`: a hot key, `Name`: the item's name |
| `AssetCommands` | `AssetCommand(Id, Header)` | Project tree rows, Chunk Resources rows, the asset header's More menu | `AssetCommandContext`: `Asset`, `Place`, `Document` (plus the base) | `Places` (`AssetCommandPlaces` flags, all by default), `AppliesTo` |
| `PropertyCommands` | `PropertyCommand(Id, Header)` | The property menu, before a chunk view's override items | `PropertyCommandContext`: `Node`, `Document`, `Property`, `WhyValuesCantBePasted` | `AppliesTo` |
| `ViewportCommands` | `ViewportCommand(Id, Header)` | A chunk scene's right click menu, after the creation entries | `ViewportMenuContext`: `Chunk`, `Document`, `Mode`, `IsCursorPlaced`, `Cursor`, `Selection`, `Place`, `AddElement`, `BeginStep` | `Modes` (`ViewportMenuModes`: `Instances`, `SceneryMeshes`, `SceneryCollision`; `Instances` by default), `AppliesTo` |

The shell's submenu keys are constants of `ShellMenus`: `Project`, `Edit` (hidden while empty), `Build`, `Tools`, `Window`. Any other key
makes a menu of its own before Preferences.

Every entry has the same parts:

| Member | What it is |
|---|---|
| `Id` | Unique in its registry. TT Lab's are `tt-lab.<area>.<name>` (a panel's Window entry `window.panels.<panel ID>`); a plugin's start with the plugin's ID and a `/`. Registering an ID again replaces the entry in place. |
| `Header` | What the item says. `HeaderOf(context)` works out another header as the menu opens. |
| `Group`, `Order` | Entries are shown in groups with separators between them. Groups go by the lowest `Order` of their entries, entries without a group last; within a group by `Order`, then by registration. |
| `ToolTip` | The item's tooltip. |
| `AppliesTo(context)` | Whether it's offered at all (not for shell commands). |
| `WhyDisabled(context)` | `null`: enabled. A reason: grayed out with it (the shell's as the tooltip, a context menu's under the header). An empty string: grayed out with nothing more to say, where the menu says why already. |
| `IsChecked(context)` | A check mark, none when null. |
| `Run(context)` | What it does, on the UI thread; return a `Task` and await what takes long. |

## How entries are shown and run

[`CommandMenus`](../../TT%20Lab/Commands/CommandMenus.cs) works every entry out the same way wherever it shows:

- `Grouped` arranges the offered entries and inserts the separators; `ItemOf` makes a `MenuItem` (grayed out with its reason under the
  header via `Unavailable`), `EntryOf` a `ViewportMenuEntry` for the scene's and Chunk Resources' menus.
- The functions are called as the menu opens (keep them quick). A function that throws costs its entry, with a warning. A plugin's
  function failing is logged once naming the plugin and the function (`PluginCallbacks`), and its work failing names the plugin.
- **Picking an entry, or pressing its hot key, asks `WhyDisabled` again** and doesn't run the entry while it can't
  (`CommandMenus.RunIfAble`): what it depends on may have changed while the menu was open, and a hot key goes by no menu at all.

### The shell's menu

[`ShellMenuRenderer`](../../TT%20Lab/Commands/ShellMenuRenderer.cs) fills the window's menu:

- `ShellView.axaml` keys its submenus with the attached property `ShellMenuPlacement.Menu`; items the XAML places among the commands
  (Open Recent, Recently Closed Editors) carry `ShellMenuPlacement.Group` and `Order`. Edit, Tools and Window have no `x:Name`.
- Gestures go through Avalonia's `HotKeyManager`. Headers, enabled states and check marks are worked out as a submenu opens and the
  items are enabled again once it closes, and their commands are always executable. This is deliberate: Avalonia runs a hot key only for
  an enabled item and only asks a command whether it can run while its menu is open, so a hot key grayed out when the menu was last
  opened would stay off. `RunIfAble` does the checking instead.
- A command's `Name` is its item's name, which `FindControl` finds. The window gets a name scope of its XAML's names and the items'
  (`MenuNames`), since `INameScope` can't be implemented outside Avalonia.
- A shown shell (from `Opened` to `Closed`) follows what's registered and taken out (`ShellMenus.Changed`). Only then: the registries
  are static, and a shell they kept a handler of would live as long as the process.

### Context menus

- **Project tree rows**: a row kind's own items stay in its `CreateContextMenu`, before the asset commands
  (`AssetCommands.MenuItemsFor`, items whose header is `"-"` being separators). TT Lab's items common to every row are
  `ProjectTreeCommands`. The rows of a chunk's own resources have none: they're edited in the chunk's scene.
- **Chunk Resources rows**: the panel's own entries stay `ChunkResourcesTreeViewModel.GetMenu`'s, the asset commands follow.
- **The asset header's More button** (`DocumentModelView`, in an asset's tab and at the top of the Inspector) is a flyout filled as it
  opens (`FillMore`), shown while any command applies to the asset.
- **The property menu** ([`Views/Editors/PropertyMenu`](../../TT%20Lab/Views/Editors/PropertyMenu.cs)) opens on a right click on a
  property's name, a composite's header or the side pane's titles. TT Lab's own items are Copy values, Paste values
  ([undo-copy-and-paste.md](undo-copy-and-paste.md#copying-and-pasting-values)), the chunk view's Put back the shared value and Make this
  the shared value for every chunk, and the layers' Revert to retail ([../core/overrides-and-mod-layers.md](../core/overrides-and-mod-layers.md)).
- **A scene's right click menu** (`ViewportViewModel.CreateMenu.cs`): the creation entries of the mode first (instances to make at the
  cursor), then the viewport commands of the mode. See [../rendering/viewport-editing.md](../rendering/viewport-editing.md).

### Registering once

A feature's entries are an `ICommandSet` (a class with a constructor without parameters, public or not) in its own `*Commands.cs`.
`CommandSets.Ensure` finds TT Lab's sets in its assembly with one scan (`Util/RegistryEntries`) and registers them, with TT Lab as their
owner in the extension ledger. **Every registry member calls `Ensure` first**, not the registries' static constructors: a set adds to
several registries, and two threads first using two of them would each wait for the other's type to initialize while one held the scan.
A set that throws is logged and the rest are registered.

The extension ledger (`ExtensionLedger`, in the core's `Plugins/`) records who owns each ID: a plugin can't take an ID TT Lab or another
plugin has (it's refused with a warning naming both), and everything a plugin registered is taken back with it. See
[../core/plugins.md](../core/plugins.md).

## Adding a command

1. Make a command set for your feature, or add to an existing one when it belongs there:

   ```csharp
   using System.Threading.Tasks;

   namespace TT_Lab.Commands;

   // Tools > Count assets: how many assets the open project has
   internal sealed class CountAssetsCommands : ICommandSet
   {
       public void Register()
       {
           ShellMenus.Add(new MenuCommand("tt-lab.tools.count-assets", ShellMenus.Tools, "Count assets")
           {
               Group = "Project",
               Order = 400,
               ToolTip = "Logs how many assets the open project has",
               WhyDisabled = context => context.Project == null ? "No project is open" : null,
               Run = context =>
               {
                   Log.WriteLine($"{context.Project!.AssetManager.GetAssets().Count} assets");
                   return Task.CompletedTask;
               },
           });
       }
   }
   ```

   Nothing else needs registering: the scan finds the class.
2. For an asset's command use `AssetCommands.Add` with `AppliesTo` (`context => context.Asset is Texture`) and, if it shouldn't show
   everywhere, `Places`. For a property's, `PropertyCommands.Add` with `AppliesTo` on `context.Node`. For the scene's menu,
   `ViewportCommands.Add` with `Modes`; make what it places through `context.Place`/`context.AddElement`, or wrap several changes in
   `context.BeginStep(description)`, so it's one undo step.
3. Put the command's logic where it belongs (a view model, the core), and keep the set's lambdas thin.
4. Return a reason from `WhyDisabled` rather than hiding the entry, unless the entry makes no sense there (`AppliesTo`).
5. Update the menu snapshots: `MenuSnapshotTests` keeps what every menu offers in
   [`TT Lab.Tests/Commands/Snapshots`](../../TT%20Lab.Tests/Commands/Snapshots/); run it with `UPDATE_SNAPSHOTS=1` and review the diff.

Don't edit `ShellView.axaml(.cs)`, a row's `CreateContextMenu`, `PropertyMenu`, `ViewportViewModel.CreateMenu.cs`, `DocumentModelView`
or `DockFactory` to add an entry.

## Adding a panel

1. Make the panel's view model, a Dock `Document` (`Dock.Model.ReactiveUI.Controls.Document`) whose name ends in `ViewModel`, and set
   its `Id` and `Title` in its constructor. Its view is a `ReactiveUserControl<TPanel>` with `x:DataType`, which the view locator finds.
2. Register it in [`PanelCommands`](../../TT%20Lab/Commands/PanelCommands.cs) (or your feature's set):

   ```csharp
   DockPanels.Register<MyPanelViewModel>(new DockPanelInfo("MyPanel", "My Panel", DockArea.Bottom) { Order = 200 });
   ```

   The panel becomes a DI singleton, gets a Window menu entry and docks in its default area when first shown. It isn't in the default
   layout; show it with `DockFactory.ShowPanel(id)` or `CommandContext.ShowPanel(id)`.
3. Keep its state out of layout files (no `[DataMember]` on view model state) and keep it cheap while hidden: Dock keeps hidden panels'
   content alive.
4. If it follows the editor in use, follow it the way the existing panels do
   ([shell-and-docking.md](shell-and-docking.md#panels-that-follow-the-editor-in-use)).

## Older commands

[`TT Lab/Command/`](../../TT%20Lab/Command/) (singular) holds the older command objects some Caliburn-era editors still use:
`ICommand` with `Execute`/`Unexecute`, `OpenDialogueCommand`, `AddItemToListCommand`, `DeleteItemFromListCommand`, `CloneItemCommand`,
`GenerateCommand`, `SelectFolderCommand`. New code uses `ReactiveCommand` in view models and the registries above for menus.

## Rules and pitfalls

- **Register, don't edit menus**; the menu snapshots catch unintended changes.
- **Keep `HeaderOf`, `WhyDisabled`, `IsChecked` and `AppliesTo` quick**: they run every time a menu opens.
- **Don't rely on the menu's last state for hot keys**; `RunIfAble` checks again, which is why `WhyDisabled` has to be correct on its
  own.
- **IDs are API** for plugins (the ledger knows entries by them); don't rename TT Lab's lightly.

## Tests

- `MenuSnapshotTests` (TT Lab.Tests/Commands): every menu's entries, kept in `Snapshots/` (`UPDATE_SNAPSHOTS=1`).
- `CommandRegistryTests`: what a registration shows and where.
- `PluginCommandsTests` (TT Lab.Tests/Plugins): the test plugin's shell, asset, viewport and property commands, its creation entry and
  panel show where TT Lab's do.
- `LegacyModeCommandTests`: the legacy mode's commands.
- `Support/TestShell`: the shell with TT Lab's panels as the app has them, used by these tests, `ProjectTreeLocateTests` and
  others.

## See also

- [shell-and-docking.md](shell-and-docking.md): panels and the layout.
- [project-tree.md](project-tree.md): the tree's rows, creation entries and import/export commands.
- [../core/plugins.md](../core/plugins.md) and [Plugins/API.md](../../Plugins/API.md): the registries as plugin API.
