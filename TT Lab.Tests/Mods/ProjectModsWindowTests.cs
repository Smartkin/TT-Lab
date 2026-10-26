using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Newtonsoft.Json.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Controls;
using TT_Lab.Hosting;
using TT_Lab.Mods;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Mods;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Mods;

// Project > Mods...: the window adds, orders and removes the project's mods (each change reopening the project), lists why a change is
// refused and what the mods do to each other; the question a shared project missing mods asks checks every package given
[Collection(ProjectCollection.Name)]
public sealed class ProjectModsWindowTests : IDisposable
{
    private readonly TestProject _project = new(legacy: false);
    private readonly string _elsewhere = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _ask = ProjectModsViewModel.Ask;
    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _askToUpdate = MissingModsDialogue.AskToUpdate;
    private readonly List<string> _asked = [];

    public ProjectModsWindowTests()
    {
        _project.Project.RecordRelease(TestMod.Ps2Pal);
        ProjectModsViewModel.Ask = Answer;
        MissingModsDialogue.AskToUpdate = Answer;
    }

    public void Dispose()
    {
        ProjectModsViewModel.Ask = _ask;
        MissingModsDialogue.AskToUpdate = _askToUpdate;
        _project.Dispose();
        if (Directory.Exists(_elsewhere))
        {
            Directory.Delete(_elsewhere, true);
        }
    }

    private Task<int?> Answer(string title, string question, IReadOnlyList<string> answers)
    {
        _asked.Add(question);
        return Task.FromResult<int?>(0);
    }

    private TT_Lab.Project.Project Opened => (TT_Lab.Project.Project)_project.Manager.OpenedProject!;

    private GameObject AddCrab()
    {
        var crab = _project.Add(new GameObject(), "Crab", 0x10, _project.Project.Ps2Package);
        crab.SetData(new GameObjectData(crab) { Name = "CRAB", ExitPointCount = 2, IntProperties = [0, 255] });
        return crab;
    }

    private static OverrideDelta ExitPoints(int count)
    {
        var delta = new OverrideDelta();
        delta.Set["AssetData.ExitPointCount"] = JToken.FromObject(count);
        return delta;
    }

    private string Pack(TestMod mod) => mod.PackAndTakeOut(Path.Combine(_elsewhere, $"{mod.Id}-{mod.Version}.ttmod"));

    private async Task OpenAgainAsync()
    {
        var folder = _project.Manager.OpenedProject!.ProjectPath;
        _project.Manager.CloseProject();
        Assert.True(await _project.Manager.OpenProjectAsync(folder));
    }

    // An object of a mod, of the ID another mod's has
    private void AddClam(TestMod mod)
    {
        var clam = _project.Add(new GameObject(), $"Clam of {mod.Id}", 0x600, mod.Package());
        clam.SetData(new GameObjectData(clam) { Name = "CLAM", IntProperties = [0, 255] });
    }

    [AvaloniaFact]
    public async Task TheWindowAddsOrdersAndRemovesModsAndListsWhatTheyDoToEachOther()
    {
        var crab = AddCrab();
        var firstMod = new TestMod(_project, "a.first").Override(crab.URI, typeof(GameObject), ExitPoints(4));
        AddClam(firstMod);
        var first = Pack(firstMod);
        var secondMod = new TestMod(_project, "b.second").Override(crab.URI, typeof(GameObject), ExitPoints(5));
        AddClam(secondMod);
        var second = Pack(secondMod);
        await OpenAgainAsync();
        var window = new ProjectModsViewModel(_project.Manager) { PickPackages = () => Task.FromResult<IReadOnlyList<string>>([first, second]) };
        Assert.Empty(window.Rows);
        Assert.Equal("The project has no mods", window.Summary);

        await window.AddAsync();

        Assert.Equal(["a.first", "b.second"], window.Rows.Select(row => row.Id));
        Assert.Equal("Added 2 mods: the project opened again with it", window.Summary);
        Assert.Equal("Mod a.first 1.0.0", window.Rows[0].Title);
        Assert.Contains("for PS2 PAL 1.01", window.Rows[0].Details);
        Assert.Equal(["a.first", "b.second"], Opened.Mods.Select(mod => mod.Id));

        await window.FindConflictsAsync();
        Assert.Equal([new ModConflictRow("Set by two", "Mod b.second sets AssetData.ExitPointCount of Crab, which Mod a.first set to another value: Mod b.second's applies"),
            new ModConflictRow("New ID", "Mod b.second's object Clam of b.second is built with the ID 1: Mod a.first's Clam of a.first has its ID 600")], window.Conflicts);
        Assert.Empty(window.Blocking);

        window.Selected = window.Rows[1];
        window.Move(-1);
        Assert.Equal(["b.second", "a.first"], window.Rows.Select(row => row.Id));
        Assert.True(window.IsOrderChanged);
        Assert.Equal("b.second", window.Selected?.Id);
        await window.ApplyOrderAsync();
        Assert.False(window.IsOrderChanged);
        Assert.Equal(["b.second", "a.first"], Opened.Mods.Select(mod => mod.Id));
        await window.FindConflictsAsync();
        Assert.EndsWith("Mod a.first's applies", window.Conflicts[0].Description);
        Assert.Equal("Mod a.first's object Clam of a.first is built with the ID 1: Mod b.second's Clam of b.second has its ID 600", window.Conflicts[1].Description);

        window.Selected = window.Rows.Single(row => row.Id == "a.first");
        await window.RemoveAsync();
        Assert.Equal("Remove Mod a.first from the project?", _asked.Single());
        Assert.Equal(["b.second"], window.Rows.Select(row => row.Id));
        Assert.Equal("Removed Mod a.first: the project opened again with it", window.Summary);
        Assert.Equal(["b.second"], Opened.Mods.Select(mod => mod.Id));
    }

    [AvaloniaFact]
    public async Task ARefusedChangeListsWhy()
    {
        var package = Pack(new TestMod(_project, "b.second") { Dependencies = [new ModDependency("a.first", "^1.0.0")] });
        await OpenAgainAsync();
        var window = new ProjectModsViewModel(_project.Manager) { PickPackages = () => Task.FromResult<IReadOnlyList<string>>([package]) };

        await window.AddAsync();

        Assert.Contains(window.Problems, problem => problem.Contains("a.first ^1.0.0"));
        Assert.StartsWith("Nothing changed", window.Summary);
        Assert.Empty(window.Rows);
        Assert.Empty(Opened.Mods);
    }

    [AvaloniaFact]
    public void TheDialogueShowsTheProjectsMods()
    {
        var window = new ProjectModsDialogue { DataContext = new ProjectModsViewModel(_project.Manager) };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("The project has no mods", window.FindControl<TextBlock>("Summary")!.Text);
        Assert.NotNull(window.FindControl<ListBox>("Mods"));
        window.Close();
    }

    // Every package given is checked to be its mod's; another version than the project lists is confirmed as an update before it's used
    [AvaloniaFact]
    public async Task TheMissingModsQuestionChecksEveryPackageGiven()
    {
        var first = new TestMod(_project, "a.first");
        var firstPackage = Pack(first);
        var update = Pack(new TestMod(_project, "a.first") { Version = "1.1.0" });
        var other = Pack(new TestMod(_project, "c.other"));
        var question = new MissingModsViewModel(new MissingModsRequest("Test", _project.Project.ProjectPath,
            [new ProjectMod("a.first", "1.0.0", new string('c', 64))]));
        var row = Assert.Single(question.Rows);
        Assert.False(question.CanUse);
        Assert.Equal("Not given", row.Status);

        // A package is read off the UI thread, it's hashed whole
        row.Path = other;
        Assert.Equal("Reading the package...", row.Status);
        await row.Checked;
        Assert.Equal("It's Mod c.other (c.other), not a.first", row.Status);
        Assert.False(question.CanUse);
        row.Path = firstPackage;
        await row.Checked;
        Assert.Equal("The package of Mod a.first 1.0.0", row.Status);
        Assert.True(question.CanUse);
        Assert.False(row.IsUpdate);
        Assert.Equal([firstPackage], await MissingModsDialogue.ConfirmAsync(question));
        Assert.Empty(_asked);

        row.Path = update;
        await row.Checked;
        Assert.True(row.IsUpdate);
        Assert.Equal("Mod a.first 1.1.0, taken as an update of 1.0.0, which the project lists", row.Status);
        Assert.Equal([update], await MissingModsDialogue.ConfirmAsync(question));
        Assert.Contains("Mod a.first: 1.1.0 in place of 1.0.0", _asked.Single());
    }
}
