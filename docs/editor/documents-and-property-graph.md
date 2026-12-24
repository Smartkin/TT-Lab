# Documents and the property graph

Almost every editor in TT Lab is built on one system: a **document** reflects the asset it edits into a **property graph** of nodes,
and the inspector's editors are view models made from those nodes by **editor descs**. Every change goes through a node, so it's a step
of the document's undo history, every editor showing the value follows it, and saving writes every asset that was touched. This page
explains the document, the graph and its nodes, the attributes data uses to describe its editors, and how to add an editor. It's the
system to use for all new editors.

## Where in the code

| File | What it does |
|---|---|
| [`TT Lab.Core/AssetData/IDocumentModel.cs`](../../TT%20Lab.Core/AssetData/IDocumentModel.cs) | What a document edits: a name, `Save`, `Dispose`. Assets (`SerializableAsset`) implement it. |
| [`TT Lab.Core/Attributes/`](../../TT%20Lab.Core/Attributes/) | The attributes data carries: `[Editable]`, `[EditorParam]`, `EditorKeys`, `EditorParams`, the wrappers, `[ReadWhen]`... |
| [`ViewModels/Editors/DocumentViewModel.cs`](../../TT%20Lab/ViewModels/Editors/DocumentViewModel.cs) | The document: its graph, history, root editor, side pane, inspector, saving |
| [`ViewModels/Editors/PropertyGraph/PropertyGraphBuilder.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/PropertyGraphBuilder.cs) | Reflects a document model into nodes; `PropertyGraphTracker` (links followed, data nodes by asset, the assets read) |
| [`PropertyGraph.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/PropertyGraph.cs) | The graph: its root, `Changed`, `Find`, `StructureVersion`, replay and paste state |
| [`PropertyNode.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/PropertyNode.cs) | A value of the graph: get, set, insert and remove elements, its path |
| [`DocumentMetadata.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/DocumentMetadata.cs), [`DocumentMetadataCache.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/DocumentMetadataCache.cs), [`PropertyMetadata.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/PropertyMetadata.cs) | What reflection found of a type and its properties: attributes, parameters, linked fields, read rules |
| [`ForeignPropertyAttributes.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/ForeignPropertyAttributes.cs) | Attributes for TwinTech's properties, which can't carry TT Lab's attributes |
| [`LinkedFields.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/LinkedFields.cs), [`Fields/`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/Fields/) | Linked field sets: what a change of one field does to another |
| [`ViewModels/Editors/Descs/`](../../TT%20Lab/ViewModels/Editors/Descs/) | `EditorDesc` and every desc; [`EditorDescRegistry`](../../TT%20Lab/ViewModels/Editors/Descs/EditorDescRegistry.cs) |
| [`ViewModels/Editors/EditorAttributeAppliers.cs`](../../TT%20Lab/ViewModels/Editors/EditorAttributeAppliers.cs) | What each wrapper attribute does to an editor |
| [`ViewModels/Editors/Document*ViewModel.cs`, `*FieldViewModel.cs`](../../TT%20Lab/ViewModels/Editors/) | The editors' view models |
| [`Views/Editors/DocumentBaseView.cs`](../../TT%20Lab/Views/Editors/DocumentBaseView.cs) and the `*View.axaml` next to it | The editors' views |

## From a data class to an editor

```mermaid
flowchart LR
    Data["Data class<br/>[Editable], [EditorParam], ..."] --> Meta["DocumentMetadataCache<br/>DocumentMetadata / PropertyMetadata"]
    Meta --> Builder["PropertyGraphBuilder.Build"]
    Builder --> Graph["PropertyGraph<br/>PropertyNode tree"]
    Graph --> Registry["EditorDescRegistry.GetDesc(document, node)"]
    Registry --> Desc["EditorDesc.Construct()"]
    Desc --> VM["Editor view model<br/>DocumentDataViewModel of T, composites"]
    VM --> View["View<br/>DocumentBaseView of T, via ViewLocator"]
    VM -- "SetValue" --> Graph
    Graph -- "Changed" --> Doc["DocumentViewModel<br/>UndoHistory, IsDirty, changed assets"]
```

1. **Metadata.** `DocumentMetadataCache.Get(type)` reflects a type once: its properties marked `[Editable]` (only those are shown) in
   declaration order, a base class's first, with their attributes, editor parameters, wrapper attributes and the fields they follow
   (`FieldReactors`: read rules and linked fields). TwinTech's types are **foreign types** (`DocumentMetadataCache.ForeignTypes`: vectors,
   matrices, hulls, camera subtypes, lights): every property of theirs is shown, and `ForeignPropertyAttributes` gives single properties
   attributes. Registering an editor, a foreign attribute or a linked field set clears the cache, so metadata is made again with them.
2. **The graph.** `PropertyGraphBuilder.Build(model)` makes a `PropertyNode` for the model and, recursively, for each value under it.
3. **Editors.** When a composite (the document's root, an expanded object or list) is shown, it asks `EditorDescRegistry.GetDesc` for
   each child node's desc and `Construct()`s the editor. Editors are made only as they're shown.
4. **Views.** The view locator finds each editor view model's view (`IViewFor<T>`), a `DocumentBaseView<T>`.
5. **Edits** go back through the node, which tells the graph, which tells the document.

## The property graph

### What becomes a node

`PropertyGraphBuilder.BuildNode` decides by the value's type:

| Value | Node and children |
|---|---|
| Primitive, enum, `string`, `decimal` (`IsLeaf`) | A leaf. |
| `[Flags]` enum | A child per bit (`SetsParent`: setting a bit sets the whole value as its enum, so a click is one step). |
| `LabURI` (a link) | A child `[data]` whose target is the linked asset (a chunk's view of it in a chunk's document), with the asset's nodes under it. The asset's data is loaded. Linking stops at an asset already on the way to the link, and at `[Editable(MaxLinkGraphDepth = n)]` links deep. |
| Array or `IList` | A child per element, `[0]`, `[1]`, ... |
| A value of an `[Editable(IsComputed = true)]` property | Children for its parts that read the getter's value and set the whole value (see below). |
| Any other object | Its metadata's properties as children. |

An asset's data is a node too (`AssetData` under the asset). The asset's editor lays the data's properties out after the asset's own
(`DocumentCompositeViewModel.EditorInline`), but the nodes stay under `AssetData`.

### Paths

A node's `Path` is its parent's path plus its own `Segment`: `.Name` for a property, `[3]` for an element, `[data]` for what a link
links to (`Root.ChunkResources[4][data].AssetData.Position`). Paths are worked out when asked and cached until the graph's
`StructureVersion` changes (every insert, removal or attach). `PropertyGraph.Find(path)` walks the tree one segment at a time
(`FindChild`, elements by index).

There is **no path dictionary**: keeping one would mean renaming and indexing everything under a big list on every change, and undoing
fifty deleted instances of a chunk would take seconds (`PropertyGraphListTests`). So:

- **Never keep a node past a structure change**: an element put in or taken out moves every node after it.
- **Code reacting to changes compares nodes and walks parents** (`ViewportViewModel.IsWithin`), rather than comparing paths.
- The undo history keeps paths, and finds the nodes again when it applies a step.

### Reading and writing values

| Member | What it does |
|---|---|
| `GetValue()`, `GetValue<T>()` | The value as the model has it now. |
| `SetValue(value)` | Sets it on the UI thread. Equal values do nothing; floats and doubles are compared **by their bits** (`IsSameValue`), so a NaN of other bits is another value. A link rebuilds its `[data]` node; a value of another type (a camera subtype picked) rebuilds the children (`RebuildChildren`, `ChildrenVersion` goes up); otherwise the children get the new value as their target. Then the graph's `Changed` and the node's `Changed` are raised, and every node under it raises `Changed` too (`RaiseDescendantsChanged`), so editors of its parts show what undo put back. |
| `InsertElement(index, value)`, `AddElement()`, `RemoveElement(node)` | Change a list, raising `Changed` with `PropertyChangeKind.Insert`/`Remove`. `MaxElements` and `IsFull` come from the list's `EditorParams.MaxCount`. |
| `ReplaceValue(value)` | Sets a value of other values than the ones under the node (an asset's whole data read again): the children are made again. An asset's data replaced is let go of without disposing it, because data of the same file shares its internal assets. |
| `FollowValue()` | The value changed outside the document's editors (a chunk's view following its asset): children made again, editors told, nothing the history hears of. |
| `IsReadOnly`, `Presentation` | Set by attributes, read rules and linked fields; the editors follow. |

A `PropertyChange` (`Node`, `OldValue`, `NewValue`, `Kind`, `Index`, `IsConsequence`) is what the graph's `Changed` carries.
`IsConsequence` marks a change a linked field made following another change; the history puts it into that change's step.

### Computed values

A property whose getter makes its value anew from other data, marked `[Editable(IsComputed = true)]` (the scenery's `Bounds`, a
`SceneryBounds` record of the root cell shown as `Center` and `HalfSize`), gets nodes for its parts down to the plain ones that read the
getter's value and set the whole value (`BuildComputedParts`). Set on their own they would change a copy nothing keeps. The whole value
is what changes and what the history keeps, so undo puts it back exactly.

Because such a value never equals the last one (TwinTech's vectors compare by reference), editors **only show a node's value again
when it changes** (`DocumentDataViewModel.PropertyOnChanged`), and never set what they read back.

### One asset under several links

Every link has the linked asset's nodes under its `[data]` node, so one asset can be in the graph many times (an object under each
instance of it). `PropertyGraphTracker` keeps the data nodes by asset. When a value changes under one link, the asset's nodes of that
change under the other links are made again for it (`PropertyGraph.ShowUnderOtherLinks`, before `Changed`), so every instance shows the
object's new model and the lists drop the elements taken out.

### Chunk documents and views

A level chunk's document edits the assets it shares with other chunks through **views** of them (`ChunkOverrideSession`,
`PropertyGraph.Overrides`): copies holding the chunk's own values, which saving turns into the chunk's overrides. Every document also
has a `LayerSession` (`PropertyGraph.Layers`) for what the project's overrides and mods have of the game's assets. Both are explained in
[../core/chunks.md](../core/chunks.md) and [../core/overrides-and-mod-layers.md](../core/overrides-and-mod-layers.md). For the editor
that means: edit the node, never the asset directly, and the right copy gets the value.

## The document

[`DocumentViewModel`](../../TT%20Lab/ViewModels/Editors/DocumentViewModel.cs) is made by a tab on the task pool
([shell-and-docking.md](shell-and-docking.md#editor-viewers-and-tabs)) with the model and, for assets with a viewport, the viewport.
It holds:

| Member | What it is |
|---|---|
| `DocumentModel`, `PropertyGraph`, `Viewport` | What it edits, its graph, its viewport. |
| `History` | Its `UndoHistory` ([undo-copy-and-paste.md](undo-copy-and-paste.md)). |
| `Root` | The root editor (`DocumentRootViewModel`), captioned with the model's name, `IsAssetRoot` for an asset. |
| `SideEditors` | Editors of the document's own asset that need a pane of their own (below). |
| `IsDirty`, `CanUndo`, `CanRedo` | Follow the history (dirty unless at the save point). |
| `Inspector`, `OpenInspector(node, focus)`, `FollowInInspector` | What the inspector shows ([inspector.md](inspector.md#the-inspector-panel-and-its-trail)). |
| `Save()` | Saves the document's model and every other asset its edits touched (linked assets are edited in place), a chunk's views into the chunk's overrides, marks the save point, raises `Saved`. |
| `ReplaceData(node, data, description)` | Replaces an asset's data whole as one undoable step ([undo-copy-and-paste.md](undo-copy-and-paste.md#data-steps)). |
| `Close()` | Stops following other documents and closes the side editors and the history. |

On every change the document finds the asset that owns the node (`GetOwningAsset`: the closest asset up the graph), remembers it to
save it, notes it as edited for the build cache, and tells the other open documents (`TellChanged`): the chunks' views of a shared asset
take what another editor changed wherever the chunk has no value of its own.

Static events let other parts follow every document: `Saved` (Play in PCSX2 reloads the game), `AssetChanged` (the Blender link),
`DataReplaced` (viewports redraw data replaced whole).

### Side pane editors

Editors whose desc returns `ShowsInSidePane` (`CodeEditorDesc`, `TextFileEditorDesc`, `BehaviourEditorDesc`) of the document's **own**
asset (not what it links to: nothing under a `[data]` node) go in the document's side pane (`DocumentViewModel.SideEditors`, the right
column of `DocumentView` with a splitter, each with all its height) and are left out of the composites. Shown in the Inspector panel
(for what a chunk links to) they stay inline with a fixed height.

## Editor descs and the registry

An **editor desc** is a small record deriving from [`EditorDesc`](../../TT%20Lab/ViewModels/Editors/Descs/EditorDesc.cs) whose
`ConstructInternal()` makes the editor's view model. `EditorDescRegistry.GetDesc(document, node)` picks the desc in this order:

1. A list element whose list names an element editor (`EditorParams.ElementEditor`: a key, or a desc's type).
2. The desc of the property's editor key (`[Editable(Editor = EditorKeys.X)]`, resolved by `EditorDescRegistry.TypeOf(key)`). An
   unknown key warns once (a plugin's key, one with a `/`, only at Debug level, since its editor part may not be loaded) and the value
   gets its type's editor.
3. A list (the metadata can make its elements): `CollectionEditorDesc`.
4. A `[Flags]` enum: `FlagsEditorDesc`. Another enum: `EnumEditorDesc`.
5. The desc registered for the property's type (`bool`, the number types and `string` as text fields, `LabURI`, vectors, `Matrix4`,
   `TaggedProperty`, ...).
6. Otherwise `GenericEditorDesc`: the value's properties laid out like a class's.

`EditorDesc.Construct()` then:

- sets the editor's orientation (the caption's side, `EditorOrientation`), its caption (`[Editable(Caption)]`, else the property's name
  in words, `ToSpacedWords`: `ImpactSoundId` → "Impact Sound Id"), hint and read-only state;
- gives it the property's parameters over whatever the desc's own construction gave it (`EditorAttributeAppliers.ParametersOf`, which
  also adds parameters from wrapper attributes registered with `RegisterParameter`);
- applies the wrapper attributes (`EditorAttributeAppliers.Apply`);
- calls the desc's `Finish(editor)` (`FlagsEditorDesc` shows the caption above the bits, for example).

Descs are made on the UI thread whenever an editor is shown. A desc registered by key (or named as an element editor) must have a
public constructor without parameters (`RegisterEditor` refuses one without); a desc registered by type is made by its factory.

### The editors' view models

```mermaid
classDiagram
    DocumentBaseViewModel <|-- DocumentNodeViewModel
    DocumentNodeViewModel <|-- DocumentDataViewModel~T~
    DocumentNodeViewModel <|-- DocumentCompositeViewModel
    DocumentCompositeViewModel <|-- DocumentModelViewModel
    DocumentCompositeViewModel <|-- DocumentCollectionViewModel
    DocumentModelViewModel <|-- DocumentRootViewModel
    DocumentDataViewModel~T~ <|-- TextFieldViewModel
    DocumentDataViewModel~T~ <|-- AngleFieldViewModel
    DocumentDataViewModel~T~ <|-- UriLinkViewModel
```

- [`DocumentBaseViewModel`](../../TT%20Lab/ViewModels/Editors/DocumentBaseViewModel.cs): caption, hint, visibility, read-only,
  depth, the validation context (made on first use).
- [`DocumentNodeViewModel`](../../TT%20Lab/ViewModels/Editors/DocumentNodeViewModel.cs): an editor of a node in a document:
  `Property`, `Document`, editor parameters (`GetEditorParameter<T>`), activation (`OnActivated`/`OnDeactivated`), the override and
  layer commands, copy and paste.
- [`DocumentDataViewModel<T>`](../../TT%20Lab/ViewModels/Editors/DocumentDataViewModel.cs): an editor of one value: `CurrentValue`,
  `SetCurrentValue` (through `SetValueCommand`, a step of the history), `OnCurrentValueChanged` to show what changed.
- `DocumentCompositeViewModel`: editors of a node's children, built once per expansion; `DocumentModelViewModel` lays out a class's
  properties, `DocumentCollectionViewModel` a list's elements with add and remove; `DocumentRootViewModel` is the document's root.

**Editors hear their node only while they're shown** (activated, `DocumentNodeViewModel.OnActivated`). A data editor shown again
shows the node's value when it changed while it was hidden (`DocumentDataViewModel.OnActivated`): a list row scrolled back into view
or a kept inspector switched back to would otherwise show an old value.

**Editor view models must be cheap to create**, because documents easily have thousands: compute derived properties instead of
observing them with `WhenAnyValue(...).ToProperty(...)`, make validation and commands on first use, and make sub-editors (vector
components, matrix columns) when they're shown. See [inspector.md](inspector.md#virtualization-and-recycling) for how lists keep this
cheap.

These view models use ReactiveUI's source generators (`[Reactive] private bool _field;` on `partial` classes), `ReactiveCommand` and
DynamicData. Remember that `[Reactive]` in a public type makes a public member, which is plugin API
([../architecture/overview.md](../architecture/overview.md#the-public-surface-is-the-plugin-api)).

### Views

An editor's view derives from [`DocumentBaseView<T>`](../../TT%20Lab/Views/Editors/DocumentBaseView.cs), a `ReactiveUserControl<T>`.
It binds visibility, enabled state and the depth's background itself, and its own bindings in `HandleActivation(disposables)`, made as
it's shown and disposed as it's hidden. A long list's rows reuse their views: override `CanBeRecycled` (false for a view keeping state
of its own about what it shows) and `RebindsOnRecycle` (true when the bindings must be made again for a new view model, a combo box's
items) as needed ([inspector.md](inspector.md#virtualization-and-recycling)).

## The attributes data uses

All in [`TT Lab.Core/Attributes/`](../../TT%20Lab.Core/Attributes/), so core data can carry them.

| Attribute | What it says |
|---|---|
| `[Editable]` | The property is shown. `Caption`, `Hint`, `Editor` (a key of `EditorKeys` or a plugin's), `Orientation` (where the caption goes), `IsConstructible` (the value can be of derived types, picked in the editor: a camera's subtype), `MaxLinkGraphDepth` (how many links deep the document follows), `IsComputed`, `IsCopiedWhole` (no nodes for its parts; copy and paste it as its JSON: a shader's animation). |
| `[EditorParam(param, value)]` | An editor parameter, keys in `EditorParams`: lists' `MaxCount`, `ElementEditor`, `ItemCaptionField`, `ItemCaptionPrefix`, `IsCollectionEditable`; links' `BrowseType`, `BrowseScope` (a `LinkScope`), `IncludeEmpty`, `BrowseExcludeWhen`, `BrowseExcludeOwnerChunk`, `OpenInInspector`; text fields' `TextFieldNumberRange`, `TextFieldStringLength`, `TextFieldAsciiOnly`, `TextFieldConverter`; `ExplicitOrder`, `Inline`; code editors' `ValidateAgentLabCode`, `AgentLabCommandsOnly`. The view models' constants of the same names are aliases. |
| `[EditorHidden]` | No editor of its own (the game never reads it, or another editor edits it). Still copied, pasted and kept in overrides. |
| `[EditorReadOnly]` | Shown but not editable, pasted into, dragged or set by a linked field. |
| `[EditorHiddenIn(editorName, partial)]` | Hidden under a node whose name contains (or is) the name. |
| `[EditorCaptionIn(editorName, caption, hint)]` | Another caption and hint there (a camera's trigger kind is its Priority). |
| `[EditorHiddenWhen(member)]` | Hidden while the owner's `bool` member is true, as the editor is made. |
| `[EditorCollectionItemPrefix(caption)]` | The text before a list element's index (`Slot 3`). |
| `[ReadWhen(typeof(Rule), linkedField)]` | Grayed out while a `ReadRule<TOwner>` says the game doesn't read the value ([inspector.md](inspector.md#what-the-game-doesnt-read)). |
| `[ReferencesAssets]` (class), `[OnReferenceDeleted]` | The class holds links TT Lab follows; what deleting a linked asset does to them ([../core/links-and-references.md](../core/links-and-references.md)). |
| `[NoChunkOverrides]` | Chunks never get their own value of it. |
| `[OverrideList]` | How overrides tell a list's elements apart ([../core/overrides-and-mod-layers.md](../core/overrides-and-mod-layers.md)). |
| `[SupportsViewport]` (asset class) | Its editor shows a viewport. |

The wrapper attributes (`EditorParamWrapperBaseAttribute` and subclasses) are data only; what they do is registered in TT Lab's
[`EditorAttributeAppliers`](../../TT%20Lab/ViewModels/Editors/EditorAttributeAppliers.cs) (`Register<TAttribute>(applier)`, or
`RegisterParameter<TAttribute>(parameter, value)` for one that gives the editor a parameter). An applier registered with `Register` that
writes into the editor's parameters gets a copy: the metadata's parameters are shared by every editor of the property and kept in the
cache.

`[EditorLinkedField(typeof(Change), field)]` lives in TT Lab (`TT Lab/Attributes`), so core data can't use it: TT Lab gives it only
through `ForeignPropertyAttributes` (a plugin's editor part may put it on its own types). Linked fields of the core's data are linked
field sets
([inspector.md](inspector.md#linked-fields)).

`EditorMetadataSnapshotTests` keeps the metadata the inspector gets of every type of `TT_Lab.Assets*`/`TT_Lab.AssetData*` with editor
attributes and of the foreign types, a line per property, in
[`TT Lab.Tests/Editor/EditorMetadataSnapshot.txt`](../../TT%20Lab.Tests/Editor/EditorMetadataSnapshot.txt) (`UPDATE_SNAPSHOTS=1`
rewrites it). Moving attributes around without changing what the inspector gets keeps it unchanged.

## Adding an editor for a property type

The worked example is the angle editor, which shows a value the game keeps in 65536ths of a turn in degrees
([`AngleEditorDesc`](../../TT%20Lab/ViewModels/Editors/Descs/AngleEditorDesc.cs),
[`AngleFieldViewModel`](../../TT%20Lab/ViewModels/Editors/AngleFieldViewModel.cs),
[`AngleFieldView`](../../TT%20Lab/Views/Editors/AngleFieldView.axaml)).

**1. Decide how values pick it.** If every value of a type should get it, register it by type (step 5b). If only some properties of a
common type should (angles are plain integers), give it a key.

**2. Add the key** to [`EditorKeys`](../../TT%20Lab.Core/Attributes/EditorKeys.cs) in the core, named after the desc without
`EditorDesc`:

```csharp
public const string Angle = nameof(Angle);
```

**3. Write the view model**, deriving from `DocumentDataViewModel<T>`. Show the value in `OnCurrentValueChanged`, set it from what the
user does in `OnActivated`, and guard against what showing a value sets:

```csharp
internal partial class AngleFieldViewModel : DocumentDataViewModel<object>
{
    [Reactive] private string? _degreesText;
    private bool _isShowingValue;

    public AngleFieldViewModel(DocumentViewModel document, PropertyNode node) : base(document, node)
    {
        _degreesText = Format(ToDegrees(CurrentValue));
    }

    protected override void OnActivated(CompositeDisposable disposables)
    {
        base.OnActivated(disposables);
        this.WhenAnyValue(x => x.DegreesText).Skip(1)
            .Where(_ => !_isShowingValue)
            .Subscribe(text =>
            {
                if (TryParse(text, out var degrees) && ToUnits(degrees, Property.PropertyType) is var units && !Equals(units, CurrentValue))
                {
                    SetCurrentValue(units);
                }
            })
            .DisposeWith(disposables);
    }

    protected override void OnCurrentValueChanged()
    {
        _isShowingValue = true;
        try
        {
            DegreesText = Format(ToDegrees(CurrentValue));
        }
        finally
        {
            _isShowingValue = false;
        }
    }
}
```

(The real one also keeps what's being typed while it still means the value, so "9" doesn't turn into "9.01" under the caret.)

**4. Write the desc:**

```csharp
internal record AngleEditorDesc : EditorDesc
{
    protected override DocumentNodeViewModel ConstructInternal() => new AngleFieldViewModel(Document, Node);
}
```

**5a. Register it by key** in `EditorDescRegistry.RegisterDefaultEditors`:

```csharp
AddEditor(EditorKeys.Angle, typeof(AngleEditorDesc));
```

**5b. Or by type** in `RegisterDefaultDescs` (`Register<MyType>((document, node) => new MyEditorDesc { Document = document, Node = node })`).

**6. Write the view**, a `DocumentBaseView<TViewModel>` with `x:DataType` and `x:ClassModifier="internal"` for an internal view model:

```xml
<UserControl xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:viewmodels="clr-namespace:TT_Lab.ViewModels.Editors"
             x:DataType="viewmodels:AngleFieldViewModel"
             x:Class="TT_Lab.Views.Editors.AngleFieldView" x:ClassModifier="internal">
    <DockPanel>
        <TextBlock DockPanel.Dock="Right" Text="°" VerticalAlignment="Center" Margin="4,0,0,0"/>
        <TextBox x:Name="DegreesField"/>
    </DockPanel>
</UserControl>
```

```csharp
internal partial class AngleFieldView : DocumentBaseView<AngleFieldViewModel>
{
    public AngleFieldView()
    {
        InitializeComponent();
    }

    protected override void HandleActivation(CompositeDisposable disposables)
    {
        this.Bind(ViewModel, viewModel => viewModel.DegreesText, view => view.DegreesField.Text).DisposeWith(disposables);
    }
}
```

The view is registered by `RegisterViewsForViewModels` because it implements `IViewFor<AngleFieldViewModel>`; nothing else is needed.
If it holds a combo box or other control that resets when its view model changes, override `RebindsOnRecycle`.

**7. Use it** on the data:

```csharp
[Editable(Editor = EditorKeys.Angle, Hint = "...")]
public UInt32 PitchStart { get; set; }
```

or, for a TwinTech property, in `ForeignPropertyAttributes`
(`new EditableAttribute { Caption = "Cone Angle (degrees)", Editor = EditorKeys.Angle }`).

**8. Test it** in an `[AvaloniaFact]` (`AngleAndSampleRateEditorTests` is the angle editor's), and update the metadata snapshot
(`UPDATE_SNAPSHOTS=1` for `EditorMetadataSnapshotTests`). `EditorKeysTests` checks every key has its desc.

A plugin does the same from its editor part with `EditorDescRegistry.RegisterEditor(key, typeof(Desc))` and its own key
(`smartkin.notes/color`); see [Plugins/README.md](../../Plugins/README.md).

## Rules and pitfalls

- **Change documents only through their nodes.** A value set on the model directly is not undoable, not saved (its asset isn't noted
  as changed) and not shown by the editors.
- **Find nodes again after structure changes**; never cache them across inserts and removals.
- **Never write values while linking.** `IFieldChange.Linked` runs when a document links fields (opening it); it may only set up what
  editors show (a field made read-only). Writing values there changed assets just by opening them.
- **Don't set what you read back in an editor** (`OnCurrentValueChanged` must not call `SetCurrentValue`), or computed values set
  themselves until the stack overflows.
- **Keep editor view models cheap to construct**, and do subscriptions in `OnActivated`, disposed with its disposables.
- **Every value has one node.** Don't add a second, hidden property for the same value (`CopyPasteValuesTests` checks that setting a
  node changes no other node of its object).

## Tests

- `PropertyGraphListTests`: list nodes and paths across inserts and removals, the cost of big lists.
- `EditorMetadataSnapshotTests`, `EditorKeysTests`, `ForeignMetadataRegistrationTests`, `EditorAttributeAppliersTests`: metadata and
  registrations.
- `LinkedFieldsTests`, `ReadRuleTests`, `WhatTheGameReadsTests`: linked fields and read rules.
- `InspectorTests`, `SharedObjectEditsTests`, `UndoCoverageTests`: editors over real documents, one asset under several links, undo of
  every kind of edit.
- `AngleAndSampleRateEditorTests`, `TaggedPropertyEditorTests`, `RenderBucketFieldTests` and the other `*EditorTests`: single editors.

## See also

- [inspector.md](inspector.md): how the editors are laid out and behave.
- [undo-copy-and-paste.md](undo-copy-and-paste.md): the history the graph's changes go into.
- [../core/assets.md](../core/assets.md): assets and their data.
- [../core/chunks.md](../core/chunks.md): chunk documents and their views of shared assets.
