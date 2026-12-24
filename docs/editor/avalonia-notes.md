# Avalonia, ReactiveUI and Dock notes

TT Lab's UI is Avalonia 11 with ReactiveUI, Dock for the layout, AvaloniaEdit for code and Nodify for blueprints. Several of their
behaviours are surprising, and the code works around them in specific places. This page collects those pitfalls, what they caused,
and where the workaround is, plus the shared look and the legacy view models. Read it before you change bindings, tooltips, popups,
focus, drag and drop or anything that draws a lot, and after updating any of these libraries.

## Where in the code

| File | What it works around |
|---|---|
| [`Program.cs`](../../TT%20Lab/Program.cs) | Popups drawn in the window, rendering off the UI thread, Avalonia's log level, the D-Bus connection on exit |
| [`Shared/Look/`](../../Shared/Look/) | The shared look; tooltips fitting their windows (`ToolTips`); combo box dropdowns' scroll requests (`ComboBoxDropDowns`) |
| [`Shared/DBusShutdown.cs`](../../Shared/DBusShutdown.cs) | Disposing Avalonia's D-Bus connection at the right time |
| [`Controls/FocusKeeper.cs`](../../TT%20Lab/Controls/FocusKeeper.cs) | The focus lost when the focused control leaves the tree |
| [`Util/ViewLocator.cs`](../../TT%20Lab/Util/ViewLocator.cs) | Views of base classes, recycled views |
| [`ViewModels/DockFactoryBase.cs`](../../TT%20Lab/ViewModels/DockFactoryBase.cs), [`EditorTabsFactory.cs`](../../TT%20Lab/ViewModels/EditorTabsFactory.cs) | Dock's binding errors and leaked closed editors |
| [`Views/PrefabDropTargets.cs`](../../TT%20Lab/Views/PrefabDropTargets.cs) | Drag and drop across windows on Linux, the drag cursor |
| [`Views/Editors/Behaviour/Blueprint/`](../../TT%20Lab/Views/Editors/Behaviour/Blueprint/) | The compositor's frames, hit testing and Nodify (see [blueprints.md](blueprints.md#nodify-pitfalls)) |

## Schedulers and threads

- **`AvaloniaScheduler` runs work right away when it's already on the UI thread**, so `ObserveOn(RxSchedulers.MainThreadScheduler)`
  doesn't keep the order of changes raised on several threads. Look at the current state again after `ObserveOn` instead of passing the
  changed values on. See [../architecture/threading.md](../architecture/threading.md#observeon-does-not-keep-the-order-of-changes-from-several-threads).
- **Tests use their own main thread scheduler** (`Support/TestMainThreadScheduler`), because the headless session resets
  `Dispatcher.UIThread` between tests; tests creating ReactiveUI objects are `[AvaloniaFact]` so they run after the scheduler is set.
- **`DispatcherTimer`'s constructor taking a handler starts the timer.** Make timers stopped
  (`new DispatcherTimer(priority) { Interval = ... }`, then `Tick +=`) when they shouldn't run yet: the cutscene editor played as soon as
  it opened.
- **`TopLevel.RequestAnimationFrame` posts a render at once**, and its callbacks run before the frame's layout, held back while the
  compositor hasn't taken the last frame (the tests' compositor takes every frame at once). The blueprint canvas pans once a frame
  through it.

## Bindings and XAML

- **Compiled bindings are on by default** (`AvaloniaUseCompiledBindingsByDefault`), so every `.axaml` needs an `x:DataType`.
- **Views of internal classes need `x:ClassModifier="internal"`**: Avalonia generates their partial class with it. Compiled bindings
  take internal members and types (the core's too, through its `InternalsVisibleTo`), but **`x:Static` only finds public members**
  (of a type of any access): `EnumMembers`' hint converter is reached through the internal `EnumMemberHints` class's public property.
- **A binding path through a value that can be null uses `?.`** (`Document?.InspectorCrumbs`): Avalonia logs a null in the middle of a
  path whatever its `FallbackValue`. `DockLayoutTests` fails on any binding warning (`Support/BindingErrors`).
- **ReactiveUI's view locator only looks at a view model's own class** and warned "Failed to resolve view for view model type
  'System.Object'" for every view model shown through a base class's view. TT Lab's `ViewLocator` walks the base classes itself
  (`ViewLocatorTests`).
- **`[Reactive]` and `[ReactiveCommand]` in a public type make public members** (plugin API). Public view models write internal ones by
  hand (`RaiseAndSetIfChanged`, a `ReactiveCommand` made when first bound).
- **`AvaloniaXamlLoader.Load(obj)` only works where the XAML compiler rewrote the call**: tests load the app's XAML through
  `App.Initialize` (`LookTests`).

## The compositor's frames

Measured in Avalonia 11.3.12:

- **Every frame the render thread draws goes over every composition visual of the window, hidden ones included.** `IsVisible = false`
  only sets a visual's `Visible`; it stays in the composition tree, and `ServerCompositionContainerVisual.Update` updates every child.
  So **take a big tree out of the visual tree instead of hiding it** (the blueprint canvas's far node views,
  [blueprints.md](blueprints.md#large-graphs)).
- **Nothing may ask for frames while nothing changes.** The Log panel's easter egg, an `Avalonia.Labs.Gif` `GifImage`, asks for the next
  frame for as long as it's in the visual tree, hidden or not: kept in the panel all along it made TT Lab draw 60 frames a second
  whatever it showed. It's only made while it shows (`LogViewModel.SadEasterEgg`, `LogPanelTests.TheEasterEggIsOnlyMadeWhileItShows`).
- **Diagnosing**: what keeps the render thread busy shows in a thread-time trace (`dotnet-trace collect --profile
  dotnet-sampled-thread-time`; its stacks are cut at 100 frames), a thread's CPU at idle in `/proc/<pid>/task/<tid>/stat`, and the
  visuals' count in a `dotnet-gcdump` (`ServerCompositionDrawListVisual`).

### Hit testing

**Avalonia hit-tests every pointer event** (`TopLevel.HandleInput`), whether the pointer is captured or not, going over every visible,
hit-testable visual of the window: `CompositionTarget.HitTestCore` skips no subtree by its bounds, only by a clip or `IsHitTestVisible`
false. A mouse can report 1000 moves a second, so a big canvas sets its hosts' `IsHitTestVisible` false while it pans (the blueprint's
`HoldHitTests`).

### Garbage collection

Stops that look like the input's are often collections. TT Lab runs the Server GC with dynamic adaptation (for project creation and
builds), which works with a heap or two while little happens and pauses every thread for as long as the young generations' survivors take
to copy. `GC.GetTotalPauseDuration` and `GC.GetGCMemoryInfo` tell them apart. See
[../architecture/threading.md](../architecture/threading.md#garbage-collection-pauses).

## Tooltips

- **Popups are drawn in the window** (`OverlayPopups = true` in `Program.cs`). As windows of their own, tooltips open and close one
  after another as the pointer crosses the inspector's rows, which stalls the whole UI.
- **The inspector's tooltips sit on the property's name and a composite's header, not on the row** (`DocumentCompositeView`,
  `DocumentModelView`, the `Hint`): a row's tooltip would show while the pointer is anywhere in the rows under it and stay until it
  leaves them all. They show after half a second (`ToolTip.ShowDelay="500"`).
- **Don't set `ToolTip.BetweenShowDelay` to 0**: a tooltip closing and the next opening in the same tick made the next one instant.
- **Tooltips fit their windows** (`ToolTips.FitInWindows`, added by `TtLabLook.Apply` and the tests' `TestApplication`): at most 480
  pixels wide and the window's width less 16 on either side, their text blocks wrapped, the window found up the logical tree. A popup
  drawn in the window is cut off at its edges, and the Simple theme's tooltips neither wrap nor limit their width. `ToolTipTests` give
  their windows the Simple theme, since the tests' own is Fluent, whose tooltips wrap at 320.

## Popups and combo boxes

- **A combo box's dropdown is in the window's visual tree** (popups are drawn in the window). Its items asking to be brought into view
  (the selected one gets the focus as it opens, and the dropdown's scroll viewer passes the request on) bubbled out to every scroll
  viewer around the combo box, which scrolled the inspector up at every click on one. `ComboBoxDropDowns.KeepScrollRequestsInside`
  (registered by `TtLabLook.Apply` and `TestApplication`) handles the requests at their combo box (`ComboBoxDropDownTests`).
- **A combo box whose list changes hands its old pick back.** Editors with combo boxes ignore what the combo box hands back while they
  show a value, and give it a new list only when the choices change ([inspector.md](inspector.md#combo-boxes)). Their views override
  `RebindsOnRecycle`, since a combo box resets when its view model changes.
- **A flyout's popup has no visual parent**, so nothing typed in it reaches the control that opened it (the OGI animation field's search
  flyout handles its keys itself).

## Focus

**Avalonia drops the focus altogether when the focused element leaves the visual tree** (the X of a list's element takes its row away).
Shortcuts bound on an editor then go nowhere until a click inside it. `FocusKeeper.KeepFocusIn(view)` makes a view take the focus back
once a click or key inside it leaves nothing focused; the event's route was made before anything was removed, so it still reaches the
view. Tab views are `Focusable` so a click anywhere in them moves the focus there. See
[shell-and-docking.md](shell-and-docking.md#keyboard-shortcuts-and-focus).

## Drag and drop

**Avalonia's drag and drop on Linux has no X11 drag protocol and only tells the window the drag started in**: the window manager hands
that window every pointer event while the button is down, so a drag from a floating panel never reached a scene. The Prefabs panel's
and the project tree's drags are their own: the source keeps the pointer and finds the target under the screen point in any of TT Lab's
windows (`PrefabDropTargets.Find`).

While a control keeps the pointer, Avalonia only takes the window's cursor from it when the pointer is right over it, so the drag's
cursor is set as the window's override (`TopLevel.SetCursorOverride`, internal, reached by reflection, the way Avalonia's own drag does
it). Headless windows all start at the screen's corner whatever their position, so tests tell them apart by size.

## D-Bus on shutdown

On Linux, `Program.Main` disposes Avalonia's D-Bus connection once the application's lifetime is over
([`DBusShutdown.Disconnect`](../../Shared/DBusShutdown.cs), Avalonia's internal `DBusHelper` reached by reflection). Left to the process's
end, the connection goes down on its own thread, its observers' synchronous `Send` to the stopped dispatcher throws, and every quit logs
a `TaskCanceledException` as a crash. Disposing it emits nothing. Not sooner: the lifetime's `Exit` comes while a window is torn down,
whose D-Bus menu would find it disposed. TT Lab, the ModManager and the converter each compile the file (linked as `Util/DBusShutdown.cs`).

## Dock

- **Never share a factory** between the shell and the editor docks; Dock lets dockables be dragged between every `DockControl` of one
  factory ([shell-and-docking.md](shell-and-docking.md#two-factories-never-shared)).
- **Dock's tab templates bind through every dockable's `DockCapabilityOverrides` and every dock's `DockCapabilityPolicy`** and log
  binding errors while they're null; `DockFactoryBase.InitDockable` gives every dockable and dock empty ones.
- **Dock keeps closed dockables alive** in each `DockControl`'s control recycling cache and its private activation history
  (`_activationOrder`); `EditorTabsFactory.ForgetDockControlReferences` evicts closed editors from both, the history by reflection.
- **The shell window gets its view model before its XAML loads**, because the `DockControl`'s theme binds to its `Layout` as soon as
  it's styled.
- **Only `[DataMember]` properties are serialized** in layouts.
- **Dock keeps hidden tabs' content** (only hiding it), and a control shown again doesn't draw until something invalidates it, which
  viewports account for ([../rendering/README.md](../rendering/README.md)).

## AvaloniaEdit

- **The code editor has no undo of its own** (`UndoStack.SizeLimit = 0`); the document's history undoes typing
  ([undo-copy-and-paste.md](undo-copy-and-paste.md#the-code-editor)).
- **Completion rows make their own controls** (`AgentLabCompletionData.Content`) and the suggestions' data is kept by what they show and
  write (`RowKey`), not by the item: a control kept per suggestion can end up in two rows while typing filters the list, which throws in the
  middle of a layout pass and leaves the list's panel failing every layout pass after it, and the whole UI stops drawing.

## After updating a library

Code reaches into internals in a few places; recheck them after an update:

| Library | Internal | Where |
|---|---|---|
| Avalonia | `Avalonia.FreeDesktop.DBusHelper`'s static `IDisposable` fields (its connections) | `Shared/DBusShutdown.cs` (`ComboBoxDropDownTests` checks it finds some) |
| Avalonia | `TopLevel.SetCursorOverride` | `Views/PrefabDropTargets.cs` |
| Dock | `DockControl._activationOrder` (a `Debug.Assert` fires when it's gone) | `ViewModels/EditorTabsFactory.cs` |
| Nodify | `NodifyEditor.IsMouseCaptureWithin`'s setter | `BlueprintView.ForgetStaleCapture` |
| Nodify | `NodifyEditor._draggingStrategy` and that strategy's `_gridCellSize` | `BlueprintCanvas.SnapTo` |

Also recheck the compositor and hit-testing behaviour above when Avalonia changes major or minor version, and that `DockLayoutTests`
logs no binding warnings.

## The shared look

[`Shared/Look`](../../Shared/Look/) is the look TT Lab, the ModManager and the converter share, compiled into each (their project files
link its `.cs` and `.axaml` files as `Look/`, Avalonia's resource path being the link's):

- [`TtLabLook.axaml`](../../Shared/Look/TtLabLook.axaml): the Fluent theme, then the Simple theme (whose controls win), and classes both
  apps' views can use: `Badge` (the project tree's Read-only badge), `Heading`, `Problem` (TT Lab's error red). Each `App.axaml` includes
  it first as `/Look/TtLabLook.axaml` (the XAML compiler inlines the include: the application's first style is the look's). TT Lab adds
  its own controls' themes after it (Dock's Simple theme, AvaloniaEdit, the color picker) and Nodify's resources.
- `TtLabLook.Apply(application)`, from each `App.Initialize`: the dark theme variant, the tooltips' and dropdowns' fixes above.
- [`MainWindow.axaml`](../../Shared/Look/MainWindow.axaml): the main window's 14 pixel text, included in the styles of the shell's,
  the ModManager's and the converter's main windows (dialogues keep the themes' sizes).

`LookTests` (TT Lab.Tests and TT Lab.ModManager.Tests) check both apps get it.

## Legacy Caliburn.Micro view models

Older editors are still Caliburn.Micro view models (`Screen`, `Conductor<>`, `BindableCollection`, `NotifyOfPropertyChange`,
`[MarkDirty]`, `IEventAggregator`): `ShellViewModel`, `TriggerViewModel`, the project tree's rows, the composites in
[`ViewModels/Composite/`](../../TT%20Lab/ViewModels/Composite/) (`Vector3ViewModel`, `Matrix4ViewModel`, ...), several dialogues. The
panels still hear the project manager through Caliburn's `IEventAggregator` (`ProjectManagerMessage`, published by
`ProjectManagerBridge`). **Keep that style when editing those files, but build nothing new on it**: new editors use the
document/property-graph system with ReactiveUI.

The codebase was ported from WPF. Commented-out `DependencyProperty.Register` blocks (in `Controls/Labeled*.axaml.cs`, for example) are
leftovers of it.

## Tests

- `DockLayoutTests`, `ViewLocatorTests`, `LookTests`, `ToolTipTests`, `ComboBoxDropDownTests`, `LogPanelTests`: the workarounds above.
- `BlueprintPointerTests`, `BlueprintViewTests`: input and rendering cost on the blueprint canvas.
- `PrefabDragAndSearchTests`, `ProjectTreeDragTests`: drags across windows and their cursor.

## See also

- [../architecture/threading.md](../architecture/threading.md): threads and schedulers.
- [shell-and-docking.md](shell-and-docking.md): Dock in TT Lab.
- [blueprints.md](blueprints.md#nodify-pitfalls): Nodify.
- [../getting-started/testing.md](../getting-started/testing.md): the headless test application.
