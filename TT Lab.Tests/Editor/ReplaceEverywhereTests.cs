using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Graphics;
using TT_Lab.Assets.Replace;
using TT_Lab.Commands;
using TT_Lab.Controls;
using TT_Lab.Project.Links;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.ResourceTree;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Editor;

// Replace everywhere asks what replaces the asset (only what can: its kind, its version's) and in which links, ticking what can take it and
// saying why the rest can't; Shift and a click ticks every link written the same way. Edit > Undo Replace takes the last replace back while
// nothing changed what it wrote
[Collection(ProjectCollection.Name)]
public sealed class ReplaceEverywhereTests : IDisposable
{
    private static readonly LinkIndexOptions Fast = new()
    {
        Debounce = TimeSpan.FromMilliseconds(20),
        MostDelay = TimeSpan.FromMilliseconds(200),
        PersistDelay = TimeSpan.FromMilliseconds(200),
    };

    private readonly TestProject _project = new();
    private readonly Func<LabURI, Task<ReplaceEverywhereChoice?>> _ask = ReplaceEverywhereCommands.Ask;
    private readonly Func<string, string, Task> _tell = ReplaceEverywhereCommands.Tell;
    private LinkIndex? _index;
    private UInt32 _nextId = 0x100;

    public void Dispose()
    {
        ReplaceEverywhereCommands.Ask = _ask;
        ReplaceEverywhereCommands.Tell = _tell;
        _index?.Stop();
        _project.Dispose();
    }

    private Package Ps2 => _project.Project.Ps2Package;

    private GameObject AddObject(string name, Package? package = null, params LabURI[] slots)
    {
        var gameObject = _project.Add(new GameObject(), name, _nextId++, package ?? Ps2);
        var data = new GameObjectData(gameObject) { Name = name };
        data.ObjectSlots.AddRange(slots);
        gameObject.SetData(data);
        gameObject.Serialize(SerializationFlags.SaveData | SerializationFlags.FixReferences);
        return gameObject;
    }

    // In the global package's folder of game objects, with a row of the project tree
    private GameObject AddInTree(string name, params LabURI[] slots)
    {
        var folder = _project.GetFolder(_project.Project.GlobalPackagePS2, "GameObject");
        var gameObject = (GameObject)AssetFactory.CreateAsset(typeof(GameObject), folder, name, string.Empty, TwinIdGeneratorServiceProvider.GetGenerator<GameObject>(), created =>
        {
            var data = new GameObjectData(created) { Name = name };
            data.ObjectSlots.AddRange(slots);
            created.SetData(data);
            return AssetCreationStatus.Success;
        })!;
        gameObject.Serialize(SerializationFlags.SaveData | SerializationFlags.FixReferences);
        return gameObject;
    }

    private async Task StartIndex()
    {
        _project.Manager.WorkableProject = true;
        _index = LinkIndex.Start(_project.Manager, _project.Project, Fast);
        await _index.Ready.WaitAsync(TimeSpan.FromSeconds(30));
    }

    // Every link the replacement can go into is ticked, the others aren't and say why; Shift and a click on a link ticks every link written
    // the same way, Replace answers with the plan and the links ticked
    [AvaloniaFact]
    public async Task TheDialoguesTreeTicksWhatCanTakeTheReplacement()
    {
        var wumpa = AddObject("Wumpa");
        var apple = AddObject("Apple");
        AddObject("Crate", null, wumpa.URI, wumpa.URI);
        AddObject("Xbox Crate", _project.Project.XboxPackage, wumpa.URI);
        await StartIndex();

        var dialogue = new ReplaceEverywhereDialogue(wumpa.URI);
        dialogue.Show();
        try
        {
            var replace = dialogue.Answers.Children.OfType<Button>().Single(button => (string?)button.Content == "Replace");
            Assert.False(replace.IsEnabled);
            await dialogue.PickAsync(apple.URI);
            Pump();

            var root = dialogue.Tree!;
            Assert.Equal(["Crate", "Xbox Crate"], root.Children.Select(holder => holder.Caption));
            var links = root.Children[0].Children;
            Assert.Equal(["Object Slots › 0", "Object Slots › 1"], links.Select(link => link.Caption));
            Assert.All(links, link => Assert.Equal((true, true, "→ Apple"), (link.IsChecked == true, link.IsEnabled, link.Target)));
            var other = Assert.Single(root.Children[1].Children);
            Assert.False(other.IsEnabled);
            Assert.False(other.IsChecked);
            Assert.Contains("version", other.Reason);
            Assert.True(root.IsChecked);
            Assert.True(replace.IsEnabled);

            // What can't take it can't be ticked
            other.IsChecked = true;
            Assert.False(other.IsChecked);
            root.IsChecked = false;
            Assert.All(links, link => Assert.False(link.IsChecked));
            Assert.False(replace.IsEnabled);

            Click(dialogue, links[1], RawInputModifiers.Shift);
            Assert.All(links, link => Assert.True(link.IsChecked));
            Assert.False(other.IsChecked);
            Click(dialogue, links[0], RawInputModifiers.None);
            Assert.False(links[0].IsChecked);
            Assert.True(links[1].IsChecked);

            replace.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var answer = dialogue.Answered!;
            Assert.Equal(apple.URI, answer.Plan.Replacement);
            Assert.Equal(["ObjectSlots[1]"], answer.Ticked.Select(usage => usage.Usage.Location.Path));
        }
        finally
        {
            dialogue.Close();
        }
    }

    // The picker offers what can replace the asset: the assets of its type, of its version for what only its version uses, a command
    // sequence with every pack it has
    [AvaloniaFact]
    public void ThePickerOffersOnlyWhatCanReplaceTheAsset()
    {
        var wumpa = AddObject("Wumpa");
        var apple = AddObject("Apple");
        AddObject("Xbox Apple", _project.Project.XboxPackage);
        var texture = _project.Add(new Texture(), "Picture", _nextId++, Ps2);
        var sequence = AddSequence("Sequence", 5, 6);
        var both = AddSequence("Both", 5, 6, 7);
        var one = AddSequence("One", 5);

        var dialogue = new ReplaceEverywhereDialogue(wumpa.URI);
        // Not the Xbox's apple, nor the picture
        Assert.Equal([apple.URI], dialogue.Candidates);
        Assert.Equal([both.URI], new ReplaceEverywhereDialogue(sequence.URI).Candidates);
        Assert.Contains(sequence.URI, new ReplaceEverywhereDialogue(one.URI).Candidates);

        var alone = new ReplaceEverywhereDialogue(texture.URI);
        alone.Show();
        Assert.Empty(alone.Candidates);
        Assert.False(alone.Pick.IsEnabled);
        Assert.Equal(["Close"], alone.Answers.Children.OfType<Button>().Select(button => (string?)button.Content));
        alone.Close();
    }

    private BehaviourCommandsSequence AddSequence(string name, params UInt32[] packs)
    {
        var sequence = _project.Add(new BehaviourCommandsSequence(), name, _nextId++, Ps2);
        foreach (var key in packs)
        {
            sequence.BehaviourGraphLinks[key] = new LabURI($"{Ps2.URI}/{nameof(BehaviourGraph)}/{key}/{sequence.ID}");
            _project.AssetManager.TryAddAsset(sequence.BehaviourGraphLinks[key], sequence);
        }

        return sequence;
    }

    // Replace everywhere from the tree's row writes what's picked and ticked; Edit > Undo Replace is there once something was replaced, gone
    // once a file it wrote changes and after it's undone
    [AvaloniaFact]
    public async Task UndoReplaceIsOfferedWhileTheLastReplaceCanBeUndone()
    {
        var global = _project.Project.GlobalPackagePS2;
        _project.BuildProjectTree(Path.Combine(global.Name, "GameObject"));
        var wumpa = AddInTree("Wumpa");
        var apple = AddInTree("Apple");
        var crate = AddInTree("Crate", wumpa.URI);
        await StartIndex();
        var undo = ShellMenus.All.Single(command => command.Id == ReplaceEverywhereCommands.UndoId);
        var context = new CommandContext();
        Assert.Equal(ShellMenus.Edit, undo.Menu);
        Assert.Equal("Nothing was replaced", undo.WhyDisabled!(context));
        var told = new List<string>();
        ReplaceEverywhereCommands.Tell = (_, message) =>
        {
            told.Add(message);
            return Task.CompletedTask;
        };
        ReplaceEverywhereCommands.Ask = async target =>
        {
            var plan = await ReplacePlan.MakeAsync(target, apple.URI);
            return new ReplaceEverywhereChoice(plan, plan.Allowed.ToList());
        };

        var row = wumpa.GetResourceTreeElement();
        await row.CreateContextMenuAction();
        row.MenuOptions.Single(option => Equals(option.Header, "Replace everywhere...")).Command!.Execute(null);
        await WaitUntil(() => undo.WhyDisabled(context) == null);
        Assert.Equal([apple.URI], SlotsOf(crate));
        Assert.Equal("Undo Replace of Wumpa", undo.HeaderOf!(context));

        File.AppendAllText(crate.FullDataPath, " ");
        Assert.Contains(Path.GetFileName(crate.FullDataPath), undo.WhyDisabled(context));
        File.WriteAllText(crate.FullDataPath, File.ReadAllText(crate.FullDataPath)[..^1]);
        Assert.Null(undo.WhyDisabled(context));

        await undo.Run(context);
        Assert.Equal([wumpa.URI], SlotsOf(crate));
        Assert.Equal("Nothing was replaced", undo.WhyDisabled(context));
        Assert.Empty(told);
    }

    private static List<LabURI> SlotsOf(GameObject gameObject) => JObject.Parse(File.ReadAllText(gameObject.FullDataPath))["ObjectSlots"]!.Select(slot => new LabURI((string)slot["_uri"]!)).ToList();

    private static void Pump()
    {
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    // Clicks go by what the compositor got last
    private static void Click(Window window, LinkChoice choice, RawInputModifiers modifiers)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        var target = window.GetVisualDescendants().OfType<CheckBox>().First(box => box.DataContext == choice);
        var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left, modifiers);
        window.MouseUp(point, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        Assert.True(condition());
    }
}
