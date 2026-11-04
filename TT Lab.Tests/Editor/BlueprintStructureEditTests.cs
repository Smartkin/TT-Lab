using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Nodify;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Blueprints;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using TT_Lab.Views.Editors.Behaviour;
using TT_Lab.Views.Editors.Behaviour.Blueprint;
using Twinsanity.AgentLab.Syntax;
using static TT_Lab.Tests.Support.BlueprintEditors;

namespace TT_Lab.Tests.Editor;

// The blueprint's edits of a graph's layout and what's around the nodes, each one step of the document's history named after it, which undo
// takes back: frames and notes, arranging, the behaviour's priorities on its node, a body moved by its head's handle. Saving writes the script
// and its layout, a game's graph's layout goes back to the game's, and while the script doesn't parse nothing is edited
[Collection(ProjectCollection.Name)]
public sealed class BlueprintStructureEditTests : IDisposable
{
    private const string Walk =
        "[StartFrom(Idle)]\n" +
        "behaviour COM_WALK {\n" +
        "   state Idle() {\n" +
        "      if IsCollidable() > 0.5 {\n" +
        "         execute Walk;\n" +
        "      }\n" +
        "      else {\n" +
        "         NextKey();\n" +
        "         execute Idle;\n" +
        "      }\n" +
        "   }\n" +
        "\n" +
        "\n" +
        "   state Walk() {\n" +
        "      else {\n" +
        "         execute Idle;\n" +
        "      }\n" +
        "   }\n" +
        "\n" +
        "\n" +
        "   state Done() {\n" +
        "   }\n" +
        "}\n";

    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _ask = BlueprintViewModel.Ask;
    private BlueprintEditors? _editors;

    private BlueprintEditors Editors => _editors ??= new BlueprintEditors();

    public void Dispose()
    {
        BlueprintViewModel.Ask = _ask;
        _editors?.Dispose();
    }

    private (DocumentViewModel Document, BehaviourScriptSession Session, BehaviourEditorView View, BlueprintViewModel Canvas) Show(string script)
    {
        var (document, editor) = Editors.Open(script, BehaviourGraphData.LayoutOf(script));
        return Show(document, editor);
    }

    private (DocumentViewModel Document, BehaviourScriptSession Session, BehaviourEditorView View, BlueprintViewModel Canvas) Show(DocumentViewModel document,
        BehaviourEditorViewModel editor)
    {
        var view = Editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        return (document, editor.Session!, view, editor.Blueprint!);
    }

    private static IReadOnlyList<string> StepNames(UndoHistory history)
    {
        var names = new List<string>();
        for (var entry = history.Current; entry != history.Root; entry = entry.Parent!)
        {
            names.Insert(0, entry.Description);
        }

        return names;
    }

    private static void UndoAll(UndoHistory history)
    {
        while (history.CanUndo)
        {
            history.Undo();
        }
    }

    private void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None) => Editors.Press(key, modifiers);

    private void TypeText(string text)
    {
        Editors.Window.KeyTextInput(text);
        Render();
    }

    private ContextMenu RightClickAt(BehaviourEditorView view, Point place) => Editors.RightClickAt(view, place);

    private ContextMenu RightClick(BehaviourEditorView view, Visual control) => Editors.RightClick(view, control);

    // A node picked by a click on its title
    private void Pick(BehaviourEditorView view, BlueprintNodeViewModel node) => Editors.ClickAt(Editors.NodePlace(view, node));

    private Point EmptyPlace(BehaviourEditorView view, double width = 420, double height = 320) => Editors.EmptyPlace(view, width, height);

    // Frames and notes are the layout's alone: added, renamed, edited and deleted, each a step that leaves the script as it is
    [AvaloniaFact]
    public void FramesAndNotesAreStepsOfTheLayout()
    {
        var (document, session, view, canvas) = Show(Walk);
        var idle = canvas.StateNode("Idle")!;
        // What the canvas shows a little away from the nodes
        ShowArea(view, idle.Bounds.Translate(new Vector(-450, -300)));

        // A game's graph in legacy mode has no layout of the game's under it
        var reset = ItemOf(RightClickAt(view, EmptyPlace(view, 20, 20)), "Reset layout to retail");
        Assert.False(reset.IsEnabled);
        Assert.StartsWith("Legacy mode saves the game's graph in place", ToolTip.GetTip(reset) as string);
        Assert.False(view.Blueprint.ResetLayout.IsVisible);

        var place = EmptyPlace(view);
        Choose(RightClickAt(view, place), "Add frame here");
        var frame = Assert.Single(canvas.Frames);
        Assert.True(frame.IsRenaming);
        WaitFor(() => Containers(view).Any(container => container.DataContext == frame && container.Bounds.Height > 0));
        var frameBox = Within<TextBox>(view, frame, box => box.Name == "RenameBox");
        WaitFor(() => frameBox.IsFocused);
        TypeText("Patrol");
        Press(Key.Enter);
        Assert.Equal("Patrol", frame.Title);
        Assert.Equal("Patrol", Assert.Single(session.Layout!.Groups).Title);

        Pick(view, idle);
        Choose(RightClickAt(view, EmptyPlace(view, 20, 20)), "Frame the picked nodes");
        var around = canvas.Frames.Single(other => other != frame);
        Assert.True(around.Bounds.Contains(idle.Bounds));
        WaitFor(() => Containers(view).Any(container => container.DataContext == around && container.Bounds.Height > 0));
        var aroundBox = Within<TextBox>(view, around, box => box.Name == "RenameBox");
        WaitFor(() => aroundBox.IsFocused);
        Press(Key.Escape);
        Assert.False(around.IsRenaming);

        // Dragged by its title a frame takes the nodes in it along, one step; its thumb resizes it
        var idlePlace = idle.Location;
        Editors.Drag(Within<TextBlock>(view, around, text => text.Name == "Title"), new Vector(50, 40));
        Assert.Equal("Moved Idle and frame Frame", document.History.Current.Description);
        Assert.NotEqual(idlePlace, idle.Location);
        Assert.True(around.Bounds.Contains(idle.Bounds));
        var size = around.Size;
        Editors.Drag(ContainerOf(view, around).GetVisualDescendants().OfType<Control>().Single(control => control.Name == "PART_ResizeThumb"), new Vector(60, 40));
        Assert.Equal("Resized frame Frame", document.History.Current.Description);
        Assert.True(around.Size.Width > size.Width && around.Size.Height > size.Height, $"The frame is {around.Size}, it was {size}");
        Assert.Equal(around.ToGroup(), session.Layout!.Groups.Single(group => group.Id == around.Id));

        Choose(RightClickAt(view, EmptyPlace(view, 240, 100)), "Add note here");
        var note = Assert.Single(canvas.Notes);
        WaitFor(() => Containers(view).Any(container => container.DataContext == note && container.Bounds.Height > 0));
        var noteBox = Within<TextBox>(view, note, box => box.Name == "EditBox");
        WaitFor(() => noteBox.IsFocused);
        TypeText("Watch the gate");
        Press(Key.Enter, RawInputModifiers.Control);
        Assert.Equal("Watch the gate", note.Text);

        // F2 renames the one frame picked
        foreach (var item in canvas.Items)
        {
            item.IsSelected = item == frame;
        }

        view.Blueprint.Focus();
        Press(Key.F2);
        Assert.True(frame.IsRenaming);
        Press(Key.Escape);

        Assert.Equal([
            "Added a frame",
            "Renamed frame Frame to Patrol",
            "Framed Idle",
            "Moved Idle and frame Frame",
            "Resized frame Frame",
            "Added a note",
            "Edited a note"
        ], StepNames(document.History));
        Assert.Equal(Walk, session.Text);

        frame.IsSelected = true;
        note.IsSelected = true;
        view.Blueprint.Focus();
        Press(Key.Delete);
        Assert.Equal("Deleted a frame and a note", document.History.Current.Description);
        Assert.Equal([around], canvas.Frames);
        Assert.Empty(canvas.Notes);
        Assert.Equal(Walk, session.Text);
        Assert.Equal(["Idle", "Walk", "Done"], canvas.Nodes.Where(node => node.Kind == BlueprintNodeKind.State).Select(node => node.Title));

        document.History.Undo();
        Assert.Equal(2, canvas.Frames.Count);
        Assert.Equal("Watch the gate", Assert.Single(canvas.Notes).Text);
        UndoAll(document.History);
        Assert.Empty(canvas.Frames);
        Assert.Empty(canvas.Notes);
        Assert.Equal(BehaviourGraphData.LayoutOf(Walk), session.Layout);
    }

    // A frame's resize thumb is a grip of lines drawn in its bottom right corner, no letter of a font (Nodify's theme writes a "p" of Marlett,
    // a font of Windows, which other systems show as a "p"), and dragged it resizes the frame
    [AvaloniaFact]
    public void AFramesResizeGripIsDrawnInItsCorner()
    {
        var (document, editor) = Editors.Open(Walk, BehaviourGraphData.LayoutOf(Walk) with { Groups = [new BlueprintGroup("frame", "Patrol", -800, -600, 420, 320)] });
        var (_, session, view, canvas) = Show(document, editor);
        var frame = Assert.Single(canvas.Frames);
        ShowArea(view, frame.Bounds);
        var thumb = Within<Thumb>(view, frame, control => control.Name == "PART_ResizeThumb");
        Assert.True(thumb.IsVisible);
        Assert.Empty(thumb.GetVisualDescendants().OfType<TextBlock>());
        var grip = Assert.Single(thumb.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        Assert.True(grip.Data!.Bounds is { Width: > 8, Height: > 8 }, $"The grip is drawn {grip.Data.Bounds}");
        var corner = Editors.WindowBounds(Within<GroupingNode>(view, frame)).BottomRight;
        var drawn = Editors.WindowBounds(grip);
        Assert.InRange(corner.X - drawn.Right, 0, 8);
        Assert.InRange(corner.Y - drawn.Bottom, 0, 8);

        var size = frame.Size;
        Editors.Drag(thumb, new Vector(64, 48));
        Assert.Equal("Resized frame Patrol", document.History.Current.Description);
        Assert.True(frame.Size.Width > size.Width && frame.Size.Height > size.Height, $"The frame is {frame.Size}, it was {size}");
        Assert.Equal(frame.ToGroup(), Assert.Single(session.Layout!.Groups));
    }

    // Saving writes the script into the graph's .lab and its layout into its .blab, what the session has
    [AvaloniaFact]
    public void SavingWritesTheScriptAndItsLayout()
    {
        var project = Editors.Project;
        var mine = new Package("Mine");
        mine.AddDependency(project.Project.GlobalPackagePS2.URI);
        mine.RegenerateUri();
        project.AssetManager.AddAsset(mine);
        project.Project.BasePackage.AddDependency(mine.URI);
        mine.Serialize();
        var graph = Editors.AddGraph("COM_SAVED", Walk, BehaviourGraphData.LayoutOf(Walk), mine);
        graph.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData | SerializationFlags.FixReferences);
        var (document, editor) = Editors.Open(graph);
        var (_, session, view, canvas) = Show(document, editor);

        Choose(RightClickAt(view, EmptyPlace(view)), "Add state here");
        Press(Key.Escape);
        var walk = canvas.StateNode("Walk")!;
        ShowArea(view, walk.Bounds);
        Editors.Drag(Editors.NodePlace(view, walk), Editors.NodePlace(view, walk) + new Vector(60, 90));
        Assert.Equal(["Added state State_3", "Moved Walk"], StepNames(document.History));
        Assert.True(document.IsDirty);

        document.Save();

        Assert.False(document.IsDirty);
        Assert.Equal(session.Text, File.ReadAllText(graph.FullDataPath));
        var layout = BlueprintContinuity.Prune(AgentLabScript.Parse(session.Text), session.Layout!);
        var written = File.ReadAllText(graph.SidecarPath(BlueprintLayoutFile.Extension));
        Assert.Equal(layout, BlueprintLayoutFile.Parse(written));
        Assert.Equal(BlueprintLayoutFile.ToText(layout), written);
        Assert.NotNull(layout.PositionOf("State_3"));
        Assert.Equal(BlueprintViewModel.Round(walk.Location), layout.PositionOf("Walk"));

        // What's read again is what was saved
        graph.UnloadData();
        var read = ((IAsset)graph).GetData<BehaviourGraphData>();
        Assert.Equal(session.Text, read.Graph);
        Assert.Equal(layout, read.Blueprint);
    }

    // A game's graph's layout the project changed goes back to the game's: one step, which saving makes no change of the project's override
    [AvaloniaFact]
    public void ResettingAGamesGraphsLayoutPutsTheGamesBack()
    {
        _editors = new BlueprintEditors(legacy: false);
        var graph = Editors.AddGraph("COM_RETAIL", Walk, BehaviourGraphData.LayoutOf(Walk));
        Editors.Project.WriteRetail();
        var overrides = Editors.Project.Project.Overrides;
        var (document, editor) = Editors.Open(graph);
        var (_, session, view, canvas) = Show(document, editor);
        var walk = canvas.StateNode("Walk")!;
        var place = walk.Location;
        WaitFor(() => view.Blueprint.ResetLayout.IsVisible);
        var menu = RightClickAt(view, EmptyPlace(view, 20, 20));
        Assert.True(ItemOf(menu, "Reset layout to retail").IsEnabled);
        menu.Close();

        ShowArea(view, walk.Bounds);
        Editors.Drag(Editors.NodePlace(view, walk), Editors.NodePlace(view, walk) + new Vector(120, 80));
        document.Save();
        Assert.True(overrides.HasSidecarDelta(graph, BlueprintLayoutFile.Extension));
        Assert.NotEqual(place, walk.Location);

        Editors.Click(view.Blueprint.ResetLayout);

        Assert.Equal(["Moved Walk", "Reset the layout to retail"], StepNames(document.History));
        Assert.Equal(place, walk.Location);
        Assert.Equal(BehaviourGraphData.LayoutOf(Walk), session.Layout);
        Assert.Equal(Walk, session.Text);
        document.Save();
        Assert.False(overrides.HasSidecarDelta(graph));
        Assert.False(overrides.HasProjectOverride(graph));

        document.History.Undo();
        Assert.NotEqual(place, walk.Location);
        document.History.Redo();
        Assert.Equal(place, walk.Location);
    }

    // Arranging lays every node out anew, one step; the behaviour's priorities are pins of its node, typed (a number, nothing to take it off,
    // what isn't one said and left) and picked (the graph's own of 0, 1 or 3), a step each
    [AvaloniaFact]
    public void ArrangingAndThePrioritiesAreAStepEach()
    {
        var scattered = BlueprintLayout.Empty.WithState("Idle", new BlueprintPoint(1200, 800)).WithState("Walk", new BlueprintPoint(-304, 48))
            .WithState("Done", new BlueprintPoint(48, 2000));
        var (document, editor) = Editors.Open(Walk, scattered);
        var (_, session, view, canvas) = Show(document, editor);

        Editors.Click(view.Blueprint.ArrangeButton);
        Assert.Equal(["Arranged the blueprint"], StepNames(document.History));
        var arranged = BehaviourGraphData.LayoutOf(Walk);
        Assert.Equal(arranged.States, session.Layout!.States);
        Assert.Equal(arranged.Nodes, session.Layout.Nodes);
        Assert.Equal(Walk, session.Text);
        var done = arranged.PositionOf("Done")!.Value;
        Assert.Equal(new Point(done.X, done.Y), canvas.StateNode("Done")!.Location);

        var behaviour = canvas.NodeOf(BlueprintNodeKey.Behaviour)!;
        canvas.SetUnfolded(behaviour, true);
        ShowArea(view, behaviour.Bounds);
        var priority = behaviour.PinNamed(BlueprintGraph.Priority)!;
        var box = EditorOf(view, priority).Box!;
        Editors.Click(box);
        TypeText("5");
        Press(Key.Enter);
        Assert.Equal("5", AgentLabScript.Parse(session.Text).Behaviour!.Priority?.Value);
        Assert.Equal("5", EditorOf(view, priority).Box!.Text);

        box = EditorOf(view, priority).Box!;
        box.SelectAll();
        TypeText("high");
        Press(Key.Enter);
        Assert.NotNull(priority.TypedError);
        Assert.Equal("5", AgentLabScript.Parse(session.Text).Behaviour!.Priority?.Value);
        Press(Key.Escape);

        var graphPriority = EditorOf(view, behaviour.PinNamed(BlueprintGraph.GraphPriority)!).ChoiceBox!;
        Assert.Equal(["0", "1", "3"], graphPriority.ItemsSource!.Cast<string>());
        graphPriority.SelectedItem = "3";
        Render();
        Assert.Equal("3", AgentLabScript.Parse(session.Text).Behaviour!.GraphPriority?.Value);

        // Delete typed into the box is the box's: the nodes stay; nothing typed takes the priority off
        box = EditorOf(view, priority).Box!;
        Editors.Click(box);
        box.SelectAll();
        Press(Key.Delete);
        Assert.Equal(string.Empty, box.Text);
        Assert.Equal(3, canvas.Nodes.Count(node => node.Kind == BlueprintNodeKind.State));
        Press(Key.Enter);
        Assert.Null(AgentLabScript.Parse(session.Text).Behaviour!.Priority);

        Assert.Equal(5, StepNames(document.History).Count);
        UndoAll(document.History);
        Assert.Equal(Walk, session.Text);
        Assert.Equal(scattered, session.Layout);
    }

    // A body's head dragged by its handle past another's middle moves the body there, one step; the state stays where it is
    [AvaloniaFact]
    public void ABodysHandleMovesIt()
    {
        var (document, session, view, canvas) = Show(Walk);
        var idle = canvas.StateNode("Idle")!;
        ShowArea(view, idle.Bounds);
        var place = idle.Location;
        var handles = ContainerOf(view, idle).GetVisualDescendants().OfType<TextBlock>().Where(text => text.Classes.Contains("sectionHandle")).ToList();
        Assert.Equal(2, handles.Count);
        var below = Editors.Middle(handles[1]) + new Vector(0, 10);

        Editors.Drag(Editors.Middle(handles[0]), below);

        Assert.Contains("   state Idle() {\n      else {\n         NextKey();\n         execute Idle;\n      }\n      if IsCollidable() > 0.5 {", session.Text);
        Assert.Single(StepNames(document.History));
        Assert.Equal(place, idle.Location);
        Assert.Equal(["Else", "If"], idle.Sections.Select(section => section.Title));
        document.History.Undo();
        Assert.Equal(Walk, session.Text);
    }

    // While the script doesn't parse the canvas edits nothing: its pins' editors are off, its menus say so, Delete and F2 do nothing, and a
    // gesture asked for is refused with the notice saying why
    [AvaloniaFact]
    public void AScriptThatDoesntParseEditsNothing()
    {
        var (document, session, view, canvas) = Show(Walk);
        var broken = Walk.Replace("execute Walk;", "execute Walk");
        Type(document, broken);
        WaitFor(() => canvas.IsReadOnly);
        var steps = StepNames(document.History).Count;
        var walk = canvas.StateNode("Walk")!;
        ShowArea(view, walk.Bounds);

        Assert.All(view.GetVisualDescendants().OfType<PinEditor>(), editor => Assert.False(editor.IsEnabled));
        var menu = RightClickAt(view, EmptyPlace(view, 20, 20));
        var only = Assert.Single(menu.ItemsSource!.Cast<object>());
        Assert.False(((MenuItem)only).IsEnabled);
        Assert.Single(RightClick(view, Within<TextBlock>(view, walk, text => text.Name == "Title")).ItemsSource!.Cast<object>());

        walk.IsSelected = true;
        view.Blueprint.Focus();
        Press(Key.Delete);
        Press(Key.F2);
        Assert.False(walk.IsRenaming);
        Assert.False(canvas.Apply(graph => BlueprintGraphEdits.Delete(graph, [walk.Key])));
        Assert.Equal("The script doesn't parse: the blueprint is read-only until it does", canvas.Notice);
        Assert.Equal(broken, session.Text);
        Assert.Equal(steps, StepNames(document.History).Count);
        Assert.Equal(3, canvas.Nodes.Count(node => node.Kind == BlueprintNodeKind.State));
    }
}
