using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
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

// The canvas's pointer, the way Unreal's graphs take it: a drag with the right or middle button pans the canvas wherever on it it starts (the
// empty canvas, a node, a pin, a pin's editor, a wire, a frame, a note), a right click without moving opens the menu of what it's on and never
// with a pan, and a text box being typed in keeps its own menu. A click anywhere on a node's controls (a combo box, a check box, a button, a
// switch) opens or works them, a press on them never dragging their node
[Collection(ProjectCollection.Name)]
public sealed class BlueprintPointerTests : IDisposable
{
    private readonly Action<IAsset?, ScriptTarget> _open = BlueprintViewModel.Open;
    private readonly BlueprintEditors _editors = new();

    public void Dispose()
    {
        BlueprintViewModel.Open = _open;
        _editors.Dispose();
    }

    // Everything's script with a frame and a note of the layout's, away from its nodes
    private (BehaviourEditorView View, BlueprintViewModel Canvas) Show()
    {
        var (_, _, view, canvas) = Show(false);
        return (view, canvas);
    }

    private (DocumentViewModel Document, BehaviourScriptSession Session, BehaviourEditorView View, BlueprintViewModel Canvas) Show(bool appLook)
    {
        var script = Everything();
        var layout = BehaviourGraphData.LayoutOf(script) with
        {
            Groups = [new BlueprintGroup("frame", "Patrol", 0, 4000, 420, 320)],
            Comments = [new BlueprintComment("note", "Watch the gate", 600, 4000, 220)]
        };
        var (document, editor) = _editors.Open(script, layout);
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000, appLook);
        return (document, editor.Session!, view, editor.Blueprint!);
    }

    private static BlueprintNodeViewModel Node(BlueprintViewModel canvas, string key) => canvas.NodeOf(BlueprintNodeKey.Parse(key)!.Value)!;

    // The items shown at the canvas's top left with their views made
    private static void Reveal(BehaviourEditorView view, params BlueprintItemViewModel[] items)
    {
        ShowArea(view, items.Select(item => item.Bounds).Aggregate((all, bounds) => all.Union(bounds)));
        WaitFor(() => items.OfType<BlueprintNodeViewModel>().All(node => Nodes(view).Single(lazy => lazy.Node == node).IsMade));
        Render();
    }

    // Pressed with the button at the place, moved the given way in two steps (the first past Nodify's threshold) and let go of
    private void DragWith(MouseButton button, Point from, Vector by)
    {
        var held = button == MouseButton.Right ? RawInputModifiers.RightMouseButton : RawInputModifiers.MiddleMouseButton;
        Render();
        _editors.Window.MouseMove(from);
        Render();
        _editors.Window.MouseDown(from, button);
        _editors.Window.MouseMove(from + by / 4, held);
        _editors.Window.MouseMove(from + by, held);
        _editors.Window.MouseUp(from + by, button);
        Render();
    }

    // What the canvas shows moved by as much as the pointer, the content following it
    private static void AssertPanned(BehaviourEditorView view, Point before, Vector by, string what)
    {
        var editor = view.Blueprint.Editor;
        var expected = before - by / editor.ViewportZoom;
        Assert.True(Math.Abs(editor.ViewportLocation.X - expected.X) < 1e-6 && Math.Abs(editor.ViewportLocation.Y - expected.Y) < 1e-6,
            $"{what} moved the canvas to {editor.ViewportLocation}, not {expected}");
    }

    // The places the tests press: the empty canvas, a node's title, a pin's connector and its value's box, a wire, a body's head, a frame's
    // title and a note's text, each shown first
    private Dictionary<string, Func<Point>> Places(BehaviourEditorView view, BlueprintViewModel canvas)
    {
        var animation = Node(canvas, "command:Idle/1/0");
        var idle = canvas.StateNode("Idle")!;
        var walk = canvas.StateNode("Walk")!;
        var blendTime = animation.PinNamed(BlueprintGraph.ArgumentPin(1))!;
        var wire = canvas.Connections.First(connection => connection.To == walk.HeaderInput && connection.From.Node == idle);
        var frame = canvas.Frames[0];
        var note = canvas.Notes[0];
        return new Dictionary<string, Func<Point>>
        {
            ["the canvas"] = () =>
            {
                Reveal(view, idle);
                return _editors.EmptyPlace(view, 80, 60);
            },
            ["a node"] = () =>
            {
                Reveal(view, animation);
                return _editors.NodePlace(view, animation);
            },
            ["a pin"] = () =>
            {
                Reveal(view, animation);
                return _editors.Middle(ConnectorOf(view, blendTime));
            },
            ["a pin's editor"] = () =>
            {
                Reveal(view, animation);
                return _editors.Middle(EditorOf(view, blendTime).Box!);
            },
            ["a wire"] = () =>
            {
                Reveal(view, idle, walk);
                return _editors.WirePoint(view, wire);
            },
            ["a body's head"] = () =>
            {
                Reveal(view, idle);
                return _editors.Middle(Within<TextBlock>(view, idle, text => text.Classes.Contains("sectionTitle")));
            },
            ["a frame"] = () =>
            {
                Reveal(view, frame);
                return _editors.Middle(Within<TextBlock>(view, frame, text => text.Name == "Title"));
            },
            ["a note"] = () =>
            {
                Reveal(view, note);
                return _editors.Middle(Within<TextBlock>(view, note, text => text.Name == "Text"));
            }
        };
    }

    // A drag with the right or the middle button moves what the canvas shows by as much as the pointer moved wherever it starts, the canvas
    // panning it alone (Nodify's own pan would move it twice as far), and opens no menu, the canvas's or a text box's; a box being typed in
    // keeps the focus only when the drag starts in it, the canvas takes it like any press elsewhere
    [AvaloniaFact]
    public void RightAndMiddleDragsPanFromAnywhereOnTheCanvas()
    {
        var (view, canvas) = Show();
        var editor = view.Blueprint.Editor;
        var animation = Node(canvas, "command:Idle/1/0");
        var box = EditorOf(view, animation.PinNamed(BlueprintGraph.ArgumentPin(1))!).Box!;
        foreach (var (where, place) in Places(view, canvas))
        {
            foreach (var button in new[] { MouseButton.Right, MouseButton.Middle })
            {
                // Typed in, its node stays in the canvas wherever the canvas goes
                Reveal(view, animation);
                box.Focus();
                Render();
                Assert.True(box.IsFocused);
                var from = place();
                Assert.True(box.IsFocused);
                var before = editor.ViewportLocation;
                var by = new Vector(60, 40);
                DragWith(button, from, by);
                AssertPanned(view, before, by, $"A {button} drag from {where}");
                Assert.Null(view.Blueprint.Menu);
                Assert.False(box.ContextFlyout?.IsOpen ?? false, $"A {button} drag from {where} opened the text box's menu");
                Assert.True(box.IsFocused == (where == "a pin's editor"), $"A {button} drag from {where} left the box {(box.IsFocused ? "focused" : "unfocused")}");
            }
        }
    }

    // A mouse reports its moves faster than frames come (up to 1000 a second): a pan moves the view once a frame, by every move since, and while
    // it pans the canvas's nodes and wires aren't hit-tested (Avalonia hit-tests every pointer event, the pointer held or not), what's under the
    // pointer is again once the pan ends
    [AvaloniaFact]
    public void APanMovesTheViewOnceAFrame()
    {
        var (view, canvas) = Show();
        var editor = view.Blueprint.Editor;
        var animation = Node(canvas, "command:Idle/1/0");
        Reveal(view, animation);
        var node = Nodes(view).Single(lazy => lazy.Node == animation);
        var from = _editors.NodePlace(view, animation);
        IPointer? pointer = null;
        _editors.Window.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, RoutingStrategies.Tunnel, true);
        var updates = 0;
        editor.ViewportUpdated += (_, _) => updates++;
        var before = editor.ViewportLocation;
        _editors.Window.MouseMove(from);
        Render();
        _editors.Window.MouseDown(from, MouseButton.Right);
        // The moves a mouse reports between two frames, raised with no frame in between: the app's compositor holds the next frame back
        // until it took the last, the tests' takes every frame at once and their input runs the dispatcher's jobs after every event
        var held = new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.Other);
        var at = from;
        for (var i = 0; i < 20; i++)
        {
            at += new Vector(3, 2);
            editor.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, editor, pointer!, _editors.Window, at, 0, held, KeyModifiers.None));
        }

        Assert.Equal(0, updates);
        Render();
        Assert.Equal(1, updates);
        AssertPanned(view, before, at - from, "Twenty moves of a pan in a frame");
        Assert.False(IsOn(node, _editors.NodePlace(view, animation)), "The node was hit-tested while the canvas panned");

        _editors.Window.MouseUp(at, MouseButton.Right);
        Render();
        Assert.Equal(1, updates);
        Assert.Null(view.Blueprint.Menu);
        Assert.True(IsOn(node, _editors.NodePlace(view, animation)), "The node wasn't hit-tested once the pan ended");

        bool IsOn(Visual target, Point place) =>
            _editors.Window.InputHitTest(place) is Visual hit && (hit == target || target.IsVisualAncestorOf(hit));
    }

    // A right click without moving (or moving less than Nodify's threshold) opens the menu of what it's on, picking the node, frame or note it's
    // in, and moves nothing; a middle click does nothing
    [AvaloniaFact]
    public void ARightClickOpensTheMenuOfWhatItsOn()
    {
        var (view, canvas) = Show();
        var editor = view.Blueprint.Editor;
        var animation = Node(canvas, "command:Idle/1/0");
        var idle = canvas.StateNode("Idle")!;
        var box = EditorOf(view, animation.PinNamed(BlueprintGraph.ArgumentPin(1))!).Box!;
        var places = Places(view, canvas);
        var menus = new Dictionary<string, (string Item, BlueprintItemViewModel? Picked)>
        {
            ["the canvas"] = ("Add state here", null),
            ["a node"] = ("Replace with...", animation),
            ["a pin"] = ("Make a constant", animation),
            ["a pin's editor"] = ("Make a constant", animation),
            ["a wire"] = ("Unwire", null),
            ["a body's head"] = ("Move down", idle),
            ["a frame"] = ("Rename frame", canvas.Frames[0]),
            ["a note"] = ("Edit note", canvas.Notes[0])
        };
        foreach (var (where, (item, picked)) in menus)
        {
            canvas.SelectOnly([]);
            var from = places[where]();
            var before = editor.ViewportLocation;
            var menu = _editors.RightClickAt(view, from);
            ItemOf(menu, item);
            Assert.Equal(before, editor.ViewportLocation);
            Assert.False(box.ContextFlyout?.IsOpen ?? false, $"A right click on {where} opened the text box's menu");
            if (picked != null)
            {
                Assert.True(picked.IsSelected, $"A right click on {where} didn't pick {picked}");
                Assert.Single(canvas.Items, other => other.IsSelected);
            }

            menu.Close();
            Render();
        }

        // Moved less than the threshold it's still a click
        var place = places["a node"]();
        var location = editor.ViewportLocation;
        var shown = view.Blueprint.Menu;
        _editors.Window.MouseMove(place);
        Render();
        _editors.Window.MouseDown(place, MouseButton.Right);
        _editors.Window.MouseMove(place + new Vector(5, 3), RawInputModifiers.RightMouseButton);
        _editors.Window.MouseUp(place + new Vector(5, 3), MouseButton.Right);
        Render();
        Assert.NotSame(shown, view.Blueprint.Menu);
        Assert.Equal(location, editor.ViewportLocation);
        view.Blueprint.Menu!.Close();
        Render();

        // A middle click
        shown = view.Blueprint.Menu;
        _editors.ClickAt(places["a node"](), MouseButton.Middle);
        Assert.Same(shown, view.Blueprint.Menu);
    }

    // A mouse switch that bounces lets go of its button for a moment while it's held, the X server handing TT Lab a release and a press: a press
    // of the button coming back within the bounce window (by the events' times) is the same press. A right press that bounced before it moved
    // opens no menu and pans once it moves, a pan that bounced carries on without the threshold again, and a click's menu opens once the window
    // passed without the button coming back. Waited for awaiting: a dispatcher timer only ticks while the dispatcher runs
    [AvaloniaFact]
    public async Task ABouncingButtonIsOnePress()
    {
        var (view, canvas) = Show();
        var blueprint = view.Blueprint;
        blueprint.BounceWindow = BlueprintView.DefaultBounceWindow;
        var editor = blueprint.Editor;
        var animation = Node(canvas, "command:Idle/1/0");
        Reveal(view, animation);
        var from = _editors.NodePlace(view, animation);
        var held = RawInputModifiers.RightMouseButton;

        // Bounced as it was pressed, then dragged
        var before = editor.ViewportLocation;
        _editors.Window.MouseMove(from);
        Render();
        _editors.Window.MouseDown(from, MouseButton.Right);
        _editors.Window.MouseUp(from, MouseButton.Right);
        _editors.Window.MouseDown(from, MouseButton.Right);
        await PastTheWindow();
        Assert.Null(blueprint.Menu);
        _editors.Window.MouseMove(from + new Vector(15, 10), held);
        _editors.Window.MouseMove(from + new Vector(60, 40), held);
        _editors.Window.MouseUp(from + new Vector(60, 40), MouseButton.Right);
        await PastTheWindow();
        AssertPanned(view, before, new Vector(60, 40), "A drag whose press bounced");
        Assert.Null(blueprint.Menu);

        // Bounced in a pan, the pointer moving on while the button was let go of and less than the threshold after it came back
        Reveal(view, animation);
        from = _editors.NodePlace(view, animation);
        before = editor.ViewportLocation;
        _editors.Window.MouseMove(from);
        Render();
        _editors.Window.MouseDown(from, MouseButton.Right);
        _editors.Window.MouseMove(from + new Vector(30, 20), held);
        _editors.Window.MouseUp(from + new Vector(30, 20), MouseButton.Right);
        _editors.Window.MouseMove(from + new Vector(33, 22));
        _editors.Window.MouseDown(from + new Vector(33, 22), MouseButton.Right);
        _editors.Window.MouseMove(from + new Vector(40, 26), held);
        _editors.Window.MouseUp(from + new Vector(40, 26), MouseButton.Right);
        await PastTheWindow();
        AssertPanned(view, before, new Vector(40, 26), "A pan whose button bounced");
        Assert.Null(blueprint.Menu);

        // A click: no menu as it's let go of, the menu of what it's on once the window passed
        Reveal(view, animation);
        from = _editors.NodePlace(view, animation);
        _editors.Window.MouseMove(from);
        Render();
        _editors.Window.MouseDown(from, MouseButton.Right);
        _editors.Window.MouseUp(from, MouseButton.Right);
        Assert.Null(blueprint.Menu);
        for (var waited = 0; blueprint.Menu == null && waited < 250; waited++)
        {
            Render();
            await Task.Delay(20);
        }

        ItemOf(Assert.IsType<ContextMenu>(blueprint.Menu), "Replace with...");
        Assert.True(animation.IsSelected);

        async Task PastTheWindow()
        {
            for (var waited = TimeSpan.Zero; waited < BlueprintView.DefaultBounceWindow * 3; waited += TimeSpan.FromMilliseconds(20))
            {
                Render();
                await Task.Delay(20);
            }

            Render();
        }
    }

    // A pan whose pointer the canvas lost (a dialog opening mid-drag, the system taking the pointer) leaves the pointer alone: the moves go on
    // to what they're over and the next press starts afresh, a node dragging, its release (should it still come) opening nothing
    [AvaloniaFact]
    public void APanThatLostThePointerLeavesTheMovesAlone()
    {
        var (view, canvas) = Show();
        var editor = view.Blueprint.Editor;
        var animation = Node(canvas, "command:Idle/1/0");
        Reveal(view, animation);
        IPointer? pointer = null;
        _editors.Window.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, RoutingStrategies.Tunnel, true);
        var handled = new List<bool>();
        editor.AddHandler(InputElement.PointerMovedEvent, (_, e) => handled.Add(e.Handled), RoutingStrategies.Bubble, true);

        // Lost, its release never coming
        var from = _editors.NodePlace(view, animation);
        LosePan(from);
        var panned = editor.ViewportLocation;
        handled.Clear();
        _editors.Window.MouseMove(from + new Vector(60, 40), RawInputModifiers.RightMouseButton);
        Render();
        Assert.Equal(panned, editor.ViewportLocation);
        Assert.Equal([false], handled);
        var place = animation.Location;
        _editors.Drag(Within<TextBlock>(view, animation, text => text.Name == "Title"), new Vector(64, 48));
        Assert.NotEqual(place, animation.Location);

        // Lost, its release coming
        Reveal(view, animation);
        LosePan(_editors.NodePlace(view, animation));
        _editors.Window.MouseUp(_editors.NodePlace(view, animation), MouseButton.Right);
        Render();
        Assert.Null(view.Blueprint.Menu);
        ItemOf(_editors.RightClickAt(view, _editors.NodePlace(view, animation)), "Replace with...");

        // A right press and a move on the place given, then the canvas loses the pointer
        void LosePan(Point at)
        {
            Render();
            _editors.Window.MouseMove(at);
            Render();
            _editors.Window.MouseDown(at, MouseButton.Right);
            _editors.Window.MouseMove(at + new Vector(30, 20), RawInputModifiers.RightMouseButton);
            Render();
            pointer!.Capture(null);
        }
    }

    // A text box being typed in keeps its own menu (cut, copy, paste) on a right click, and a drag from it still pans, keeping the typing
    [AvaloniaFact]
    public void ATextBoxTypedInKeepsItsOwnMenu()
    {
        var (view, canvas) = Show();
        var editor = view.Blueprint.Editor;
        var animation = Node(canvas, "command:Idle/1/0");
        Reveal(view, animation);
        var box = EditorOf(view, animation.PinNamed(BlueprintGraph.ArgumentPin(1))!).Box!;
        _editors.Click(box);
        Assert.True(box.IsFocused);
        var flyout = Assert.IsAssignableFrom<Avalonia.Controls.Primitives.FlyoutBase>(box.ContextFlyout);

        var before = editor.ViewportLocation;
        _editors.ClickAt(_editors.Middle(box), MouseButton.Right);
        Assert.True(flyout.IsOpen, "A right click on the box typed in didn't open its menu");
        Assert.Null(view.Blueprint.Menu);
        Assert.Equal(before, editor.ViewportLocation);
        flyout.Hide();
        Render();

        // A drag from it pans, the box keeping the focus
        Assert.True(box.IsFocused);
        DragWith(MouseButton.Right, _editors.Middle(box), new Vector(-50, 30));
        AssertPanned(view, before, new Vector(-50, 30), "A right drag from the box typed in");
        Assert.False(flyout.IsOpen);
        Assert.Null(view.Blueprint.Menu);
        Assert.True(box.IsFocused);
    }

    // A click on the middle of a node's controls, in the tests' look and in the app's (the Simple theme's controls, whose combo box has an
    // arrow taking presses of its own): a combo box opens its list (its arrow alone did: Nodify's container took the press and the pointer from
    // it) and a pick there is one step, a check box, a switch to an instance's value, a reference's button and its open button, Show N more,
    // the fold button and Add body act; a press on any of them dragged never moves its node
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClickOnTheMiddleOfANodesControlsWorksThem(bool appLook)
    {
        var look = _editors.AddGraph("COM_LOOK", BehaviourGraphData.Template);
        var opened = new List<ScriptTarget>();
        BlueprintViewModel.Open = (_, target) => opened.Add(target);
        var (document, session, view, canvas) = Show(appLook);
        var packet = Node(canvas, "packet:ControlPacket_0");
        Reveal(view, packet);

        // Show N more, then the fold button
        _editors.Click(Within<Button>(view, packet, button => button.DataContext is BlueprintMoreRowViewModel));
        Assert.True(packet.CanFold, "Show N more didn't unfold the packet");
        Reveal(view, packet);
        _editors.Click(Within<Button>(view, packet, button => button.Name == "Fold"));
        Assert.False(packet.CanFold, "The fold button didn't fold the packet");
        canvas.SetUnfolded(packet, true);
        Reveal(view, packet);
        var steps = Steps(document.History);

        // A setting's combo box opens from its middle and a pick in its list is a step
        var space = EditorOf(view, packet.PinNamed(BlueprintGraph.SettingPin("Space"))!).ChoiceBox!;
        AssertNoDrag(view, packet, space);
        _editors.Click(space);
        WaitFor(() => space.IsDropDownOpen, "A click on the middle of the combo box didn't open its list");
        var item = Assert.IsAssignableFrom<Control>(space.ContainerFromIndex(space.Items.IndexOf("CURRENT_SPACE")));
        ClickInItsWindow(item);
        WaitFor(() => session.Text.Contains("Space = CURRENT_SPACE;"), "The pick in the list wasn't written");
        Assert.Equal(steps + 1, Steps(document.History));
        Assert.False(space.IsDropDownOpen);

        // A setting's check box
        var translates = EditorOf(view, packet.PinNamed(BlueprintGraph.SettingPin("Translates"))!).Check!;
        AssertNoDrag(view, packet, translates);
        _editors.Click(translates);
        Assert.Contains("Translates = true;", session.Text);

        // An instance's float switched to a value
        var speed = EditorOf(view, packet.PinNamed(BlueprintGraph.DataPin("MoveSpeed"))!).PropertySwitch!;
        AssertNoDrag(view, packet, speed);
        _editors.Click(speed);
        Assert.DoesNotContain("InstanceFloat[2]", session.Text);

        // An assigner's combo box
        var assigner = Node(canvas, "assigner:1");
        Reveal(view, assigner);
        var type = EditorOf(view, assigner.PinNamed("AssignType")!).ChoiceBox!;
        AssertNoDrag(view, assigner, type);
        _editors.Click(type);
        WaitFor(() => type.IsDropDownOpen, "A click on the middle of the assigner's combo box didn't open its list");
        type.IsDropDownOpen = false;
        Render();

        // A state's child: its button opens the list, the arrow next to it what it names; Add body
        var idle = canvas.StateNode("Idle")!;
        Reveal(view, idle);
        var child = EditorOf(view, idle.PinNamed(BlueprintGraph.Child)!);
        AssertNoDrag(view, idle, child.ReferenceButton!);
        _editors.Click(child.ReferenceButton!);
        Assert.Same(idle.PinNamed(BlueprintGraph.Child), canvas.Choices?.Pin);
        canvas.CloseChoices();
        Render();
        _editors.Click(child.OpenButton!);
        Assert.Same(look, Assert.Single(opened).Asset);
        var bodies = idle.Sections.Count;
        _editors.Click(Within<Button>(view, idle, button => button.DataContext is BlueprintAddBodyRowViewModel));
        Assert.Equal(bodies + 1, canvas.StateNode("Idle")!.Sections.Count);
    }

    // Pressed in the control's middle, moved and let go of: its node stays where it is
    private void AssertNoDrag(BehaviourEditorView view, BlueprintNodeViewModel node, Control control)
    {
        var place = node.Location;
        var from = _editors.Middle(control);
        Render();
        _editors.Window.MouseMove(from);
        Render();
        _editors.Window.MouseDown(from, MouseButton.Left);
        _editors.Window.MouseMove(from + new Vector(40, 30), RawInputModifiers.LeftMouseButton);
        _editors.Window.MouseMove(from + new Vector(80, 60), RawInputModifiers.LeftMouseButton);
        _editors.Window.MouseUp(from + new Vector(80, 60), MouseButton.Left);
        Render();
        Assert.Equal(place, node.Location);
        if (control is ComboBox { IsDropDownOpen: true } combo)
        {
            combo.IsDropDownOpen = false;
            Render();
        }
    }

    // A click on a control of a popup (a combo box's list), whose window is its own in the headless session
    private static void ClickInItsWindow(Control control)
    {
        Render();
        var root = Assert.IsAssignableFrom<TopLevel>(control.GetVisualRoot());
        var middle = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root)!.Value;
        root.MouseMove(middle);
        Render();
        root.MouseDown(middle, MouseButton.Left);
        root.MouseUp(middle, MouseButton.Left);
        Render();
    }
}
