using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using TT_Lab.AssetData.Code.Behaviour;
using TT_Lab.Blueprints;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors.Behaviour;
using TT_Lab.ViewModels.Editors.Behaviour.Blueprint;
using TT_Lab.Views.Editors.Behaviour;
using static TT_Lab.Tests.Support.BlueprintEditors;

namespace TT_Lab.Tests.Editor;

// The canvas's pointer, the way Unreal's graphs take it: a drag with the right or middle button pans the canvas wherever on it it starts (the
// empty canvas, a node, a pin, a pin's editor, a wire, a frame, a note), a right click without moving opens the menu of what it's on and never
// with a pan, and a text box being typed in keeps its own menu
[Collection(ProjectCollection.Name)]
public sealed class BlueprintPointerTests : IDisposable
{
    private readonly BlueprintEditors _editors = new();

    public void Dispose() => _editors.Dispose();

    // Everything's script with a frame and a note of the layout's, away from its nodes
    private (BehaviourEditorView View, BlueprintViewModel Canvas) Show()
    {
        var script = Everything();
        var layout = BehaviourGraphData.LayoutOf(script) with
        {
            Groups = [new BlueprintGroup("frame", "Patrol", 0, 4000, 420, 320)],
            Comments = [new BlueprintComment("note", "Watch the gate", 600, 4000, 220)]
        };
        var (_, editor) = _editors.Open(script, layout);
        var view = _editors.Show(editor, BehaviourEditorMode.Blueprint, 1600, 1000);
        return (view, editor.Blueprint!);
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
    // panning it alone (Nodify's own pan would move it twice as far), and opens no menu, the canvas's or a text box's
    [AvaloniaFact]
    public void RightAndMiddleDragsPanFromAnywhereOnTheCanvas()
    {
        var (view, canvas) = Show();
        var editor = view.Blueprint.Editor;
        var box = EditorOf(view, Node(canvas, "command:Idle/1/0").PinNamed(BlueprintGraph.ArgumentPin(1))!).Box!;
        foreach (var (where, place) in Places(view, canvas))
        {
            foreach (var button in new[] { MouseButton.Right, MouseButton.Middle })
            {
                var from = place();
                var before = editor.ViewportLocation;
                var by = new Vector(60, 40);
                DragWith(button, from, by);
                AssertPanned(view, before, by, $"A {button} drag from {where}");
                Assert.Null(view.Blueprint.Menu);
                Assert.False(box.ContextFlyout?.IsOpen ?? false, $"A {button} drag from {where} opened the text box's menu");
                Assert.False(box.IsFocused);
            }
        }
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
}
