# Undo, copy and paste

Every document keeps an undo **tree** of the changes made through its property graph. This page explains how changes become steps,
groups, branches and data steps, how the History panel and the code editor work with it, and the two features built on the same
machinery: copying and pasting values between properties and documents, and replacing an asset's links. Read it when you make a
change that should be one step, add an editor that changes several values, or touch the clipboard.

## Where in the code

| File | What it does |
|---|---|
| [`ViewModels/Editors/UndoHistory.cs`](../../TT%20Lab/ViewModels/Editors/UndoHistory.cs) | The tree: entries, steps, groups, merging, undo, redo, `GoTo`, trimming, data steps |
| [`ViewModels/Editors/DocumentViewModel.cs`](../../TT%20Lab/ViewModels/Editors/DocumentViewModel.cs) | Feeds the graph's changes to the history, `IsDirty`, `ReplaceData` |
| [`ViewModels/HistoryViewModel.cs`](../../TT%20Lab/ViewModels/HistoryViewModel.cs), [`Views/HistoryView.axaml`](../../TT%20Lab/Views/HistoryView.axaml) | The History panel |
| [`ViewModels/Editors/PropertyGraph/CopiedValues.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/CopiedValues.cs) | Values as the clipboard's JSON, and read back |
| [`ValuesPaste.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/ValuesPaste.cs), [`ValuesClipboard.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/ValuesClipboard.cs) | Pasting: planning, asking, applying as one step |
| [`LinkReplacement.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/LinkReplacement.cs), [`Controls/ReplaceLinksDialogue.axaml`](../../TT%20Lab/Controls/ReplaceLinksDialogue.axaml), [`Controls/LinkChoice.cs`](../../TT%20Lab/Controls/LinkChoice.cs) | Replacing an asset's links |

## The undo tree

```mermaid
graph TD
    R["Opened (root)"] --> A["1: Position = (1, 0, 0)"]
    A --> B["2: Added Positions [3]"]
    B --> C["3: Pasted values into 'Crate'"]
    A --> D["4: Name = Box (branch 1)"]
    D --> E["5: Moved 3 instances (current)"]
```

[`UndoHistory`](../../TT%20Lab/ViewModels/Editors/UndoHistory.cs) is a tree of `Entry`s: the root (`"Opened"`) is the document as it
was opened, every other entry is a state reached by its `Step` from its parent's. `Current` is where the document is, `Saved` the entry
it was saved at (`IsAtSavePoint`).

- **Undo** applies the current entry's step backwards and moves to its parent; **redo** moves to the child last undone from
  (`RedoChild`), else the newest. **Changing something after undoing starts a branch** next to the undone entries, and they stay
  reachable. `GoTo(entry)` undoes back to where the entry's branch leaves the current one and redoes along it: the History panel goes
  to any entry this way.
- **`IsDirty` is off again at the saved entry**, wherever undo and redo go.
- **Steps keep paths**, not nodes: `ValueStep`, `InsertStep`, `RemoveStep` find their node with `PropertyGraph.Find` when they apply,
  because nodes are made again as the graph's structure changes ([documents-and-property-graph.md](documents-and-property-graph.md#paths)).
  Undoing a removal puts the element back at its index.
- While a step applies, the history is `IsApplying` and the graph `IsReplaying`: linked fields only set up what editors show, the
  values come back exactly as they were, and the viewport follows instances taken away or put back.
- The tree keeps at most 2000 entries (`MaxEntries`). The oldest branches away from the current entry go first, then the oldest steps.

### How changes become steps

The document records every change the graph raises (`History.Record(change)`):

- **Changes of one value in a row are one step**: typing or dragging keeps changing the last step while it's open, the change is to the
  same path, it comes within a second of the last (`MergeTime`), and the step wasn't saved at or undone to. A change after a redo is a
  step of its own.
- **`UndoHistory.CloseStep()` ends the step being typed into**, so the next change starts a new one. The code editor closes it when the
  caret moves elsewhere; the behaviour editor before every blueprint edit.
- **`BeginGroup(description)` makes one step of everything changed until it's disposed**: a gizmo drag, placing an instance and moving
  it to the cursor, a paste. Groups nest and the outermost makes the step, named after its description ("Changes" without one). Values
  that ended where they started are dropped (a drag given up on makes no step). Dispose it on the UI thread.

  ```csharp
  using (document.History.BeginGroup("Spread the notes"))
  {
      foreach (var node in positions)
      {
          node.SetValue(Spread(node));
      }
  }
  ```

- **What linked fields write following a change is part of its step** (`PropertyChange.IsConsequence`, `AddConsequence`): one edit of a
  trigger's header changing its kind and bits is one step.
- **A value of another type** (a camera's subtype picked or taken away) is a step like any other.
- **Replacing a whole asset's data** (a texture's or sound's Replace) can't be undone and starts the history over
  (`Clear`, "Couldn't be undone past here"), unless it was announced as a data step.

Entries are described for the History panel by `UndoHistory.NameOf(node)` (the asset's alias and the way to the value, `Crate › Position`)
and the new value, shortened (vectors as `(x, y, z)`).

### Data steps

Data replaced whole that **can** be undone (a model or picture the Blender link wrote) is a `DataStep` keeping the data's file before
and after. `DocumentViewModel.ReplaceData(node, data, description)` makes the bytes of both (`AssetDataBytes`), returns false when
they're the same, else announces the step (`History.ExpectData`) and replaces the node's value; the history takes the change of that
node as the announced step.

A data step shares its bytes with the data steps next to it that have the same file (`DataNextTo`, `DataStep.Share`): the last data
step at its path and the ones undone from where the document is. Otherwise a model written again and again kept two copies of its file
per step. The history keeps 20 data steps at most (`MostDataSteps`, fewer in a document the Blender link edits without a tab).

### Other operations

- `Adopt(other)`: a document made again over the same data (hot reload) takes the old history ([hot-reload.md](hot-reload.md)).
- `Touches(path => ...)`: whether a step changes something under some paths.
- `LinksKept(links)` (static, over every open history): which links a step keeps, so the Blender link doesn't delete a material an undo
  would bring back.
- `KeepsTooFewToUndo`: whether undoing everything still can't get back to what was saved.

### The History panel

[`HistoryViewModel`](../../TT%20Lab/ViewModels/HistoryViewModel.cs) shows the tree of the editor last used (the active tab of the
viewer used last, [shell-and-docking.md](shell-and-docking.md#panels-that-follow-the-editor-in-use)), the current entry marked `●` and
the saved one in its tooltip. Picking an entry calls `GoTo`. It hears every change, typing included, so it swaps only the rows that
differ while the tree stays the same.

### The code editor

The code and text editors (AvaloniaEdit) have **no undo of their own**: their `UndoStack.SizeLimit` is 0, because AvaloniaEdit's would
undo the same typing again, or the loading of the text. The tab's Ctrl+Z bindings fire before AvaloniaEdit sees the key, the document's
history sets the script back, `CodeEditorViewModel.OnCurrentValueChanged` hands the text to the view, and `CodeEditorView.ApplyCode`
replaces only what differs, with the caret at the change. Moving the caret elsewhere ends the step typing keeps changing, so typing at
one place is one step.

## Copying and pasting values

Right clicking a property's name (a row, a composite's header, a side pane's title) offers **Copy values** and **Paste values**, the
latter grayed out with the reason when it can't paste. The asset header's Copy and Paste icons do the same for the whole asset (its
values but its alias, its layout included).

### What's copied

[`CopiedValues`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/CopiedValues.cs) writes the values as JSON onto the **system
clipboard** (so copying any other text forgets them, and another TT Lab window can paste them):

- every value the graph has under the node, hidden, read-only and worked out ones too;
- links as URIs, not their asset's values;
- floats exactly, the non-finite ones as `bits:0x...`;
- `$type` where a value isn't of its property's declared type;
- values marked `[Editable(IsCopiedWhole = true)]` (a shader's animation, whose editor replaces it whole without nodes of its parts) as
  the JSON their asset keeps them as.

Values the graph has no nodes of (pictures, sounds, collision geometry) aren't copied.

### Pasting

`ValuesPaste.WhyNot` says why a paste can't go (nothing copied; another type: numbers only of the exact same type, links only to the
field's kind of asset; the target grayed out by a read rule or `[EditorReadOnly]`). `ValuesPaste.PasteAsync` **works the whole paste
out before changing anything**, then asks (`ValuesPaste.Ask`, a hook tests replace):

- **Onto a list or one of its elements**: Append (after the last item) or Replace (over the items from the element right clicked, a list
  from its first; the ones left over are added after its last). Nothing is taken out: **a paste never shortens a list** (so no path goes
  under its 4 points). Lists inside pasted values are replaced from their start the same way.
- **Values of another kind** (a camera subtype, an empty slot) ask to be overwritten.
- **What the target's rules limit** is listed with a choice to go on: list maximums and fixed arrays, number ranges and lengths of text
  fields, link fields' exclusions and missing assets, a sub type the object's type doesn't have, particle system names (kept unless
  another system of the chunk has the name, else a free one). A rule is dropped when the paste changes what it goes by (a whole object
  of another type brings its type's sub types).

The paste is **one undo step**, "Pasted values into '<what>'". It's applied with `PropertyGraph.PasteRoot` set: linked fields under the
pasted root only run `Linked` and keep the values as copied (a whole object's lists aren't fitted to its pasted type), while the root
itself and fields outside it work theirs out like an edit (a type pasted on its own fits its object). Values worked out of others, with
no setter (what a placed mesh places, the parts a material slot draws), aren't set (`ValuesPaste.CanSet`): they follow. In a chunk's
view of a shared asset the pasted values become the chunk's own.

Every value has one node, which the paste relies on: `CopyPasteValuesTests.SettingANodeChangesNoOtherNodeOfItsObject` checks it over
every type the inspector shows.

## Replacing links

The asset header's chain button (an asset's tab and the Inspector's top) opens the **Replace links** dialogue
([`ReplaceLinksDialogue`](../../TT%20Lab/Controls/ReplaceLinksDialogue.axaml)):

- `LinkReplacement.Find` lists, as a tree, every link editor (`UriLinkViewModel`) the inspector shows of the asset that is visible and
  not read only, under the model and list editors the inspector shows them in, list elements captioned like their list does
  (`DocumentCollectionViewModel.CaptionOf`). It never goes into the assets the links link to.
- Ticking a part ticks every link under it (a part partly ticked shows so). Shift+click on a link ticks it and every link of the tree to
  the same asset, or unticks them all (`LinkChoice.TickEveryLinkToTheSame`; the tree's pointer press is caught tunnelling, before the
  check box and the tree's selection take it).
- Every kind of asset the ticked links take (`UriLinkViewModel.ReadReplacementKind`: its browse type, or its value's type for a link of
  no type) gets a picker offering what every ticked link of the kind takes (`LinkReplacement.CandidatesFor`: their rules' candidates
  together, scope, exclusions and versions included). So one asset never goes into links of two kinds, and a pick the ticked links no
  longer all take is dropped.
- Replacing is **one undo step**, "Replaced links in '<asset>'" (`LinkReplacement.Apply`). A link only gets its own kind's replacement
  when its rule takes it, and is left alone when a replacement before it changed or took it out (an instance fitted to another
  object). Kinds without a pick keep their links.

`LinkReplacement.Ask` is the hook tests answer. Replacing an asset everywhere in the project is a different, core feature (Replace
everywhere): see [../core/links-and-references.md](../core/links-and-references.md).

## Rules and pitfalls

- **Group multi-value edits** with `BeginGroup`, or the user has to undo each value separately.
- **Close the open step** (`CloseStep`) before an edit that must not merge into the typing before it.
- **Don't keep `PropertyNode`s in steps**; keep paths.
- **Announce undoable data replacements** with `DocumentViewModel.ReplaceData`; any other replacement of an asset's data starts the
  history over.
- **Pasting must not throw partway**: plan first, then apply; skip values that can't be set.

## Tests

- `UndoHistoryTests`: steps, merging, groups, branches, data steps, trimming.
- `UndoCoverageTests`: undo and redo of every kind of edit.
- `CopyPasteValuesTests`: copying and pasting every type the inspector shows.
- `LinkReplacementTests`: the Replace links dialogue's tree, ticking and applying.
- `EditorSavingTests`: the save point.

## See also

- [documents-and-property-graph.md](documents-and-property-graph.md): where changes come from.
- [inspector.md](inspector.md): the property menu and asset header.
- [blueprints.md](blueprints.md): blueprint edits as single steps.
- [../blender-addon/live-link.md](../blender-addon/live-link.md): data steps the Blender link makes.
