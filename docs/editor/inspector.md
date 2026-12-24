# The inspector

The inspector is where a document's values are shown and edited: an asset's tab, or the Inspector panel for what a scene or a cutscene
selects. It's the editors of [documents-and-property-graph.md](documents-and-property-graph.md) laid out as rows, lists and composites.
This page covers how it lays them out and keeps big documents fast, how captions, hints and grayed-out values say what the game does,
linked fields, value validation, combo boxes, and link fields with their rules. Read it when you change how a value is shown or edited.

## Where in the code

| File | What it does |
|---|---|
| [`ViewModels/Editors/DocumentCompositeViewModel.cs`](../../TT%20Lab/ViewModels/Editors/DocumentCompositeViewModel.cs), [`Views/Editors/DocumentCompositeView.axaml`](../../TT%20Lab/Views/Editors/DocumentCompositeView.axaml) | Editors of a node's children: building them once per expansion, their order, presentation, scroll requests |
| [`DocumentModelViewModel.cs`](../../TT%20Lab/ViewModels/Editors/DocumentModelViewModel.cs), [`Views/Editors/DocumentModelView.axaml`](../../TT%20Lab/Views/Editors/DocumentModelView.axaml) | A class's properties, the asset header (Copy, Paste, Replace links, More) |
| [`DocumentCollectionViewModel.cs`](../../TT%20Lab/ViewModels/Editors/DocumentCollectionViewModel.cs) | A list: element captions, add and remove, limits |
| [`Controls/DocumentScrollViewer.cs`](../../TT%20Lab/Controls/DocumentScrollViewer.cs) | The document's one scroll viewer |
| [`Controls/DocumentListPanel.cs`](../../TT%20Lab/Controls/DocumentListPanel.cs), [`AnchoringStackPanel.cs`](../../TT%20Lab/Controls/AnchoringStackPanel.cs), [`RecyclingItemsControl.cs`](../../TT%20Lab/Controls/RecyclingItemsControl.cs) | Virtualized lists, scroll anchoring, row recycling |
| [`Util/ViewLocator.cs`](../../TT%20Lab/Util/ViewLocator.cs), [`Util/IRecyclableView.cs`](../../TT%20Lab/Util/IRecyclableView.cs) | Views found and recycled |
| [`ViewModels/Editors/InspectorTrail.cs`](../../TT%20Lab/ViewModels/Editors/InspectorTrail.cs), [`ViewModels/ChunkInspectorViewModel.cs`](../../TT%20Lab/ViewModels/ChunkInspectorViewModel.cs), [`Views/ChunkInspectorView.axaml`](../../TT%20Lab/Views/ChunkInspectorView.axaml) | The Inspector panel and its back and forward trail |
| [`ViewModels/Editors/PropertyGraph/EnumMembers.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/EnumMembers.cs) | What the game does with enum members: hints, never-read bits |
| [`ViewModels/Editors/PropertyGraph/ForeignPropertyAttributes.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/ForeignPropertyAttributes.cs) | Captions, hints, editors, links and read rules for TwinTech's properties |
| [`TT Lab.Core/Attributes/ReadRule.cs`](../../TT%20Lab.Core/Attributes/ReadRule.cs), [`PropertyGraph/ReadRuleChange.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/ReadRuleChange.cs) | Values grayed out while the game doesn't read them |
| [`PropertyGraph/LinkedFields.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/LinkedFields.cs), [`PropertyGraph/Fields/`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/Fields/), [`TT Lab/Attributes/IFieldChange.cs`](../../TT%20Lab/Attributes/IFieldChange.cs) | Fields that follow other fields |
| [`ViewModels/Editors/TextFieldViewModel.cs`](../../TT%20Lab/ViewModels/Editors/TextFieldViewModel.cs), [`Controls/ErrorSign.cs`](../../TT%20Lab/Controls/ErrorSign.cs), [`Util/StringConverters.cs`](../../TT%20Lab/Util/StringConverters.cs) | Text and number fields, their rules and error sign |
| [`ViewModels/Editors/ChoiceFieldViewModel.cs`](../../TT%20Lab/ViewModels/Editors/ChoiceFieldViewModel.cs), [`EnumFieldViewModel.cs`](../../TT%20Lab/ViewModels/Editors/EnumFieldViewModel.cs), [`FlagsFieldViewModel.cs`](../../TT%20Lab/ViewModels/Editors/FlagsFieldViewModel.cs), [`AngleFieldViewModel.cs`](../../TT%20Lab/ViewModels/Editors/AngleFieldViewModel.cs) | Choices, enums, flags and angles |
| [`ViewModels/Editors/UriLinkViewModel.cs`](../../TT%20Lab/ViewModels/Editors/UriLinkViewModel.cs), [`TT Lab.Core/Assets/LinkRules.cs`](../../TT%20Lab.Core/Assets/LinkRules.cs), [`Views/ResourceBrowserView.axaml`](../../TT%20Lab/Views/ResourceBrowserView.axaml) | Link fields, their rules and browser |

## Layout

- **A document has one scroll viewer** (`DocumentScrollViewer`, vertical only, in `DocumentView` and the Inspector panel). Composites
  and models have none of their own; every editor expands downwards. Only custom editors that lay out on their own (font pages,
  animation lists, particle graphs) scroll inside it. `FitToScrollViewport` remains for editors inside a scroll viewer that scrolls
  sideways. Tests hosting `document.Inspector` wrap it in one like the panel does.
- **Rows** go by their explicit order first (`EditorParams.ExplicitOrder`, 0 when not given, so a negative one goes before the rest),
  then in the order their properties are declared, a base class's first (`DocumentMetadata`, `DeclarationOrder`).
- **Captions** are at most 200 pixels wide and wrap; longer ones would squeeze the value next to them to nothing. A caption above its
  editor (`EditorOrientation.Top`: flags, curves, the activated shaders) starts at the row's left.
- **An asset's data has no editor of its own**: its properties are laid out after the asset's (`EditorInline` on `AssetData`), and data
  with nothing to edit shows nothing.
- **The asset header** (an asset tab's header and the Inspector's top, which shows the inspected asset's alias,
  `DocumentNodeViewModel.IsAssetRoot`) has the Copy values, Paste values and Replace links icons and the More menu. The icons are docked
  before the caption, which a long alias trims (the game's long object names pushed them out otherwise).
- **Composites build their children once per expansion and keep them by the editors themselves**, not by their paths: paths move when
  elements go in or out before them, and a list element put back by undo would replace the editor of the one that moved to its path.
- **A node of another type** (a camera's subtype picked) makes its children again (`ChildrenVersion`), and the composites showing it
  build theirs again.

### Lists

- The inspector shows a property as a list only when it can make its elements (`PropertyMetadata.ContainedTypeConstructor`: a public
  constructor without parameters), even a list that can't be changed; otherwise as an object whose elements all get the list's caption.
- Elements are captioned by their index, with their `Name` next to it when they have one (followed as it changes), or with the field
  `EditorParams.ItemCaptionField` names (a link shows its asset's name: an OGI's material slots show their material), after the
  `EditorParams.ItemCaptionPrefix` (`[EditorCollectionItemPrefix]`). `DocumentCollectionViewModel.CaptionOf` is the one place that
  works it out, which the Replace links dialogue uses too.
- `EditorParams.ElementEditor` gives the elements an editor of their own; the list keeps the collection's.
- **List limits**: lists the game keeps in fixed places or counts in small fields have `[EditorParam(EditorParams.MaxCount, n)]`. The
  add button stops there and says why (`CanAddItem`, `AddItemHint`), so do Ctrl+D and placing prefabs (`PropertyNode.IsFull`), and a
  build refuses longer lists (`AbstractAssetData.CheckCount`). Undo and redo still put back what they took out.

## Virtualization and recycling

Documents easily have thousands of editors (Crash's object has 111 behaviour slots, the default chunk 255 particle systems, a path
3000 points), so the inspector only makes what's seen.

- **Every list makes only the rows the scroll viewer shows**, whatever their heights
  ([`DocumentListPanel`](../../TT%20Lab/Controls/DocumentListPanel.cs)). It keeps the height every row was measured at by its item,
  takes the median for rows never made, makes the rows coming into sight right away and the half a screen above and below them a step
  at a time while the UI thread is idle (`DispatcherPriority.Background`). It keeps the rows of expanded structs and the focused row made
  out of sight, since made again they'd lose what their editors kept.
- **Rows are scroll anchors** (`IScrollAnchorProvider`; Avalonia's `ScrollContentPresenter` moves by what an anchor moved in an
  arrange), and a struct's or an asset's own rows are anchors too ([`AnchoringStackPanel`](../../TT%20Lab/Controls/AnchoringStackPanel.cs)).
  So when rows above the view turn out taller or shorter than estimated, what's shown stays where it is. Avalonia's
  `VirtualizingStackPanel` isn't used: it takes unmade rows for the average height and only anchors on its own rows, which makes the
  document jump by hundreds of pixels, and with an expanded struct near the end of a long list its extent flips every layout and the
  UI freezes (`ListVirtualizationTests`).
- **Row views are recycled while scrolling**. [`RecyclingItemsControl`](../../TT%20Lab/Controls/RecyclingItemsControl.cs) keeps a
  recycled row's content (Avalonia's `ItemsControl` clears it, dropping and remaking the row's whole subtree, about 80 controls for a
  point). The [`ViewLocator`](../../TT%20Lab/Util/ViewLocator.cs) is an `IRecyclingDataTemplate`: it hands an existing view of the right
  type its next view model (`IRecyclableView.Recycle`). ReactiveUI's bindings follow the view's `ViewModel` by themselves, so only views
  whose activation decides something from the view model, or whose controls reset when it changes (combo boxes), override
  `RebindsOnRecycle` to get their bindings made again. Custom editors keeping state of their own set `CanBeRecycled` to false
  (`ListRecyclingTests`).
- **The Inspector panel keeps each document's inspector view and scroll position** while its tab is open (`ChunkInspectorView`): a
  collapsed model row costs 3 to 6 ms, mostly the Expander's template, and building them again on every switch would be slow.

### Scrolling to a node

`DocumentViewModel.OpenInspector(node, focus)` expands the inspector down to `focus`, highlights and expands it and scrolls it into view
(without a focus it expands `node`). Each composite hands its view a **one-shot** `NodeScrollRequest`, which the view takes
(`TakeScrollRequest`): views of recycled items are made again, and a lasting request made them scroll back.
`DocumentBaseView.BringNodeIntoView` retries after each layout pass until the scroll viewer shows the target; virtualized lists make
the row on the way.

## The Inspector panel and its trail

The Inspector panel shows the inspector of the scene, or the cutscene, last worked on ([shell-and-docking.md](shell-and-docking.md#panels-that-follow-the-editor-in-use)).

- **Following a link** (the `->` of a link field, `UriLinkViewModel.OpenDocument`) goes to the chunk's view of a shared asset, or to one
  of the chunk's own resources, inspected where the chunk's list has it so the scene and the Chunk Resources panel follow
  (`DocumentViewModel.FindChunkResource`); anything else opens in its own tab. Following is a step along the document's trail
  (`InspectorTrail`, `FollowInInspector`).
- **The panel's header** goes back and forth along it (`InspectBack`/`InspectForward`: Alt+Left/Right, the ◀ ▶ buttons, the mouse's
  side buttons), shows its steps as crumbs (`InspectCrumb`), and opens the shared asset a chunk's view is of in its own tab
  (`OpenSharedAsset`).
- **Picking anything anywhere else** (the scene, the resources panel) starts the trail over (`OpenInspector`). Steps whose nodes left
  the graph are passed over.
- **When the inspected node leaves the graph** (its resource deleted, its placing undone, its link pointed elsewhere), the inspector
  goes to what took its place or closes (`DocumentViewModel.FollowInspected`): editing it would change nothing the document has.

In a chunk's document, values that are the chunk's own (or, for a game's asset, the project's own) have **blue names**
(`DocumentNodeViewModel.IsOverridden`, the `overridden` class), and so do links to a view the chunk has values of its own in. The
property menu puts the shared value back or shares the chunk's ([commands-and-menus.md](commands-and-menus.md#context-menus)).

## Captions and hints: what the game does

The names in TT Lab follow what the decompilation found the game does with a value, so the inspector mostly shows names:

- A property's caption is its name in words unless `[Editable(Caption = ...)]` gives one. A caption names the same value, with units
  or shorter (`Impact sound`), a custom editor's title (`Texture Editor`), what its editor makes of the value (`SoundEffect.Pitch` as a
  `Sample rate`) or what it's for (`ChunkLink.Hulls` as `Loading hulls`). Code and JSON keys go by the names.
- `[EditorCaptionIn(editor, caption, hint)]` captions a property that means something else in another editor (a camera's trigger kind
  is its Priority), matched like `[EditorHiddenIn]`.
- `[Editable(Hint = ...)]` is the tooltip on the property's name.
- **Enum members show their names.** [`EnumMembers`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/EnumMembers.cs) says what the game
  does with them: a member's `[Description]` is its check box's tooltip (`HintOf`) and its dropdown choice's (`HintConverter`). Every bit
  shown of every flags enum has one (`GameMeaningTests.EveryFlagShownSaysWhatItDoes`). `EnumMembers.Register(type, member, hint,
  neverRead)` gives a member of an enum that can't carry attributes (another assembly's) a hint or a never-read mark; the bits TT Lab
  marks never read are claimed as TT Lab's, so a plugin can't change them.
- **Bits the game never reads** (`EnumMembers.IsNeverRead`) get no check box and keep what they have: the camera's bits 1 and 14,
  surfaces' 0 to 3, 12 to 19 and 21 to 31, AI paths' 0 and 1, the contact kinds nothing sends.
- **Flags** (`FlagsFieldViewModel`): the editor shows its property's name like a field (`IsCaptionVisible`) above its bits, each a row
  of its own (`FlagsEditorDesc.Finish`). Toggling a bit sets the whole value as its enum (the bit's node `SetsParent`), so a click is
  one step.

The tooltips themselves sit on the property's name and a composite's header, not on the whole row, and show after half a second; see
[avalonia-notes.md](avalonia-notes.md#tooltips) for why.

## What the game doesn't read

- **Values the game never reads are hidden** (`[EditorHidden]`, or through `ForeignPropertyAttributes` for TwinTech's: shaders'
  leftovers, particle systems' unused floats, sounds' `UnusedParam2` to `4`, camera subtypes' unread offsets, ...).
- **Values it only reads with some setting are grayed out while it doesn't.** A read rule of the core
  ([`ReadRule<TOwner>`](../../TT%20Lab.Core/Attributes/ReadRule.cs)) has `IsRead(owner)` (and `IsRead(owner, container)` for rules that
  look at what the owner is in), and the property names it with `[ReadWhen(typeof(Rule), nameof(LinkedField))]`, once per field the
  setting is made of. The inspector's `ReadRuleChange` follows those fields and sets the node read-only while the rule says no:

  ```csharp
  internal sealed class SplineOffsetRead : ReadRule<CameraSpline>
  {
      protected override Boolean IsRead(CameraSpline owner) => (owner.SplineFlags & ITwinCamera.SplineCameraFlags.TakesOffset) != 0;
  }
  ```

  Examples: the camera's angles, distances and rates without their `Sets`/`BlendsInFrom`/`Gives` flags, particle systems' values by
  their generator and blend mode, shaders' blend values by their type, a sound box's activators (a trigger of kind 0), a chunk link's
  loading without the player without hulls. A plugin's rule that throws is logged once and leaves the field as it was.
- **Values whose meaning depends on another value** get a presentation of their own from a linked field: a shader's integer and floats
  are hidden unless its type reads them, and captioned by what they are (`Fields/LabShaderFields`). The linked field sets the node's
  `PropertyNode.Presentation` (a `NodePresentation`: hidden, or a caption and hint over the editor's own), which the composite applies
  (`PropertyGraph.PresentationChanged`, `DocumentNodeViewModel.ApplyPresentation`) to the editors it adds, has when it's activated and
  builds again. A hidden editor's view may never be made, so it can't be what hears it.

The game facts behind each rule are in [../game-reference/README.md](../game-reference/README.md).

## Linked fields

A linked field is a property that follows another field: when the field changes, an `IFieldChange` works out the property's value or
how it's shown. TT Lab's data is in the core and can't name TT Lab's types, so its links are **linked field sets** in
[`PropertyGraph/Fields/`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/Fields/):

```csharp
// A link's object matrix is its chunk matrix's inverse
internal sealed class ChunkLinkFields : LinkedFieldSet<ChunkLink>
{
    public ChunkLinkFields()
    {
        Link(nameof(ChunkLink.ObjectMatrix), nameof(ChunkLink.ChunkMatrix), new InverseMatrixChange());
    }
}
```

- Sets are found in TT Lab's assembly by a scan (`LinkedFields`, `RegistryEntries`); a plugin registers its own (`Register`,
  `RegisterFrom`), which clears the metadata cache. A property gets the links of the class it's shown for, else of its nearest base
  class with any.
- `IFieldChange.DataChanged(listening, changed)` runs when the followed field changes. What it writes is a **consequence**
  (`PropertyChange.IsConsequence`) recorded in the same undo step as the change it follows.
- `IFieldChange.Linked(listening, changed)` runs when the fields get linked: whenever nodes go into the graph (`PropertyGraph.Index`,
  so placed and relinked resources have them too) and while undo, redo or a paste puts values back (`PropertyGraph.IsReplaying`,
  `IsPastedOver`). **It may only set up what editors show** (read-only, presentation): writing values there changed assets just by
  opening them, and undo would make floats that aren't the ones put back (an inverse matrix is the inverse only up to rounding).
- A set's change is shared by every document, so it keeps no node's state in its own fields.
- A list's elements and a flags value's bits get their property's editor attributes but not its links (`PropertyMetadata.ForParts`).
- TwinTech's properties can also be linked with `[EditorLinkedField(typeof(Change), field)]` in `ForeignPropertyAttributes` (a boss
  camera's `WorldToArena` follows its `ArenaToWorld`, a spot light's cone cosines its angles).
- A plugin's change that throws is logged once and leaves the field as it was (`PluginFieldChange`).

The current sets: `TriggerDataFields` (a trigger's kind, polling and message bits and its header follow each other), `ChunkLinkFields`,
`LabShaderFields`, `GameObjectDataFields`, `ObjectInstanceDataFields`, `ParticleSystemFields`, `ParticleSystemInstanceFields`,
`CutsceneDataFields`.

## Values and validation

- **Text and number fields** ([`TextFieldViewModel`](../../TT%20Lab/ViewModels/Editors/TextFieldViewModel.cs)) commit typed text only
  when every rule takes it: convertible to the type, inside `TextFieldNumberRange`, no longer than `TextFieldStringLength`, ASCII when
  `TextFieldAsciiOnly`, and the subclass's `CanCommit`. Otherwise only the error shows, as a red sign right of the field with the error
  as its tooltip ([`ErrorSign`](../../TT%20Lab/Controls/ErrorSign.cs)). Written over the text box it would hide what was typed.
- **Float fields take no NaN or infinity** (`SingleConverter`, `DoubleConverter`: `1e39` overflows into one), like the angle, curve
  and spline editors. A NaN typed into the scenery's bounds made them NaN for good, and model files can't keep them.
- **Names are plain ASCII** where the game keeps a byte per character (`TextFieldAsciiOnly`, `Util/NameRules`).
- **Angles** the game keeps in 65536ths of a turn are edited in degrees (`AngleEditorDesc`/`AngleFieldViewModel`) and converted back to
  the property's integer type: 32 bit words are the signed number the game reads, 16 bit unsigned ones wrap around the turn, `Int16`
  goes the shorter way.
- **Whole numbers the game gives meanings to** are picked from `NamedChoice`s (`ChoiceFieldViewModel`, any integer type, a value
  without a meaning still listed): a material's render bucket (`RenderBucketEditorDesc`, the game's 28), a particle system's blend mode
  and draw list, a scenery's fog (`FogEditorDesc`). A sound's pitch is picked as a sample rate (`SampleRateEditorDesc`).

### Combo boxes

Combo box editors (enums, sample rates, layouts, render buckets, a slot's animation) **ignore what the combo box hands back while they
show a value** (`_isShowing`), and **give it a new list only when the choices change**. A combo box whose list changed hands its old
pick back, which the editor and the value would pass back and forth until the stack overflows; a list changed in place makes it pick
items it no longer has. Their views override `RebindsOnRecycle`. See also [avalonia-notes.md](avalonia-notes.md#popups-and-combo-boxes).

## Link fields

A `LabURI` property gets a link field ([`UriLinkViewModel`](../../TT%20Lab/ViewModels/Editors/UriLinkViewModel.cs)): the linked asset's
name, a `...` button opening the resource browser ([`ResourceBrowserView`](../../TT%20Lab/Views/ResourceBrowserView.axaml), where a
double click on a row links it like its Link button), and `->` to follow it.

- **What a link takes is the core's link rules** ([`LinkRules.cs`](../../TT%20Lab.Core/Assets/LinkRules.cs)), the one rule set of link
  fields, their browsers, Replace links and pasted values. A field's `FieldRule` comes from its `[EditorParam]`s: its kind
  (`EditorParams.BrowseType`, any asset without one), its scope (`EditorParams.BrowseScope`, a `LinkScope`: `Project`, `Document` (the
  document's assets) or `Chunk` (the chunk the edited asset belongs to: an instance's instances, positions and paths)), exclusions
  (`BrowseExcludeWhen`, `BrowseExcludeOwnerChunk`) and whether empty is offered (`IncludeEmpty`, where the game takes none). The
  browser offers `rule.Candidates(context)` (`GetBrowseCandidates`), the context being where the link is (`UriLinkViewModel.ContextOf`).
  See [../core/links-and-references.md](../core/links-and-references.md).
- **A link to a package the value's package doesn't depend on** (`IsMissingDependency`) gets a yellow tint, a warning sign left of
  the field ("The referenced asset belongs to a package that the current one doesn't depend on!") and an Add dependency button, which
  warns that it can't be undone, adds the dependency and saves the package (`PackageDependencies.Add`, through the package's tab when
  it's open). The value's package is its asset's, or the chunk's for its view of a shared asset.
- **A link to the other version's game object, instance or behaviour** shows the sign with the reason instead, and no Add dependency
  button.

## Rules and pitfalls

- **Keep rows cheap and stateless**: they're made lazily and recycled.
- **Never set values in `IFieldChange.Linked`.**
- **A read rule grays out, it doesn't hide**: values are still copied, pasted and kept. Hide only what the game never reads.
- **Guard combo boxes** with an "is showing" flag and keep their item lists stable.
- **Bind through nullable paths with `?.`** (`Document?.InspectBackCommand`), or Avalonia logs binding errors.

## Tests

- `InspectorTests`, `InspectorNavigationTests`: the inspector over documents, the trail.
- `ListVirtualizationTests`, `ListRecyclingTests`, `ListLimitTests`, `FitToScrollViewportTests`: lists.
- `GameMeaningTests`, `WhatTheGameReadsTests`, `ReadRuleTests`, `LinkedFieldsTests`, `LabShaderFieldsTests`: captions, read rules,
  linked fields.
- `TypedValueRulesTests`, `AngleAndSampleRateEditorTests`, `RenderBucketFieldTests`, `ComboBoxDropDownTests`: value editors.
- `LinkBrowserTests`, `LinkScopeTests`, `LinkRulesTests` (TT Lab.Core.Tests): link fields and rules.

## See also

- [documents-and-property-graph.md](documents-and-property-graph.md): the nodes and descs behind the rows.
- [undo-copy-and-paste.md](undo-copy-and-paste.md): copying, pasting and replacing links from the inspector.
- [avalonia-notes.md](avalonia-notes.md): tooltips, popups and combo boxes.
- [../core/links-and-references.md](../core/links-and-references.md): link rules in the core.
