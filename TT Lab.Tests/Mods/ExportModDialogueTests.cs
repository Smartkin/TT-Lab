using System.Reactive.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SkiaSharp;
using TT_Lab.Commands;
using TT_Lab.Controls;
using TT_Lab.Mods;
using TT_Lab.Mods.Export;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Mods;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Mods;

// Build > Export Mod...: off in legacy mode with the reason, the first export's ID suggested of the author and the project and kept from then
// on (changed only after asking), the version after the last one suggested, problems keeping Export off until they're fixed, and the export
// writing the mod package and mod/mod.json as a busy operation of the project
[Collection(ProjectCollection.Name)]
public sealed class ExportModDialogueTests : IDisposable
{
    private readonly TestProject _project = new(legacy: false);
    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _ask = ExportModViewModel.Ask;
    private readonly Action<string> _showInFolder = ExportModViewModel.ShowInFolder;
    private readonly Func<ExportModViewModel, Task> _showDialogue = ExportModCommands.ShowDialogue;
    private readonly TimeSpan _delay = ExportModViewModel.CheckDelay;
    private readonly string _author = Preferences.GetPreference<string>(UiPreferences.ModAuthor);
    private readonly List<string> _asked = [];
    private readonly List<string> _shown = [];
    private readonly List<ExportModViewModel> _dialogues = [];
    private int? _answer;

    public ExportModDialogueTests()
    {
        _project.Project.RecordRelease(TestMod.Ps2Pal);
        _project.WriteRetail();
        RetailManifest.Write(_project.Project, RetailPackages.Names);
        UseAuthor();
        ExportModViewModel.CheckDelay = TimeSpan.FromMilliseconds(20);
        ExportModViewModel.Ask = (_, question, _) =>
        {
            _asked.Add(question);
            return Task.FromResult(_answer);
        };
        ExportModViewModel.ShowInFolder = _shown.Add;
    }

    public void Dispose()
    {
        foreach (var dialogue in _dialogues)
        {
            dialogue.Closed();
        }

        ExportModViewModel.Ask = _ask;
        ExportModViewModel.ShowInFolder = _showInFolder;
        ExportModViewModel.CheckDelay = _delay;
        ExportModCommands.ShowDialogue = _showDialogue;
        Preferences.SetPreference(UiPreferences.ModAuthor, _author);
        _project.Dispose();
    }

    private string ProjectPath => _project.Project.ProjectPath;

    // The author the first export's ID is suggested of; a shell made reads the preferences' file again, so it's set once one is made too
    private static void UseAuthor() => Preferences.SetPreference(UiPreferences.ModAuthor, "Smartkin");

    private ExportModViewModel Open()
    {
        var dialogue = new ExportModViewModel(_project.Manager);
        _dialogues.Add(dialogue);
        return dialogue;
    }

    // A 1600x900 picture, which the preview scales down to 1280x720
    private string WidePicture()
    {
        var path = Path.Combine(ProjectPath, "wide.png");
        using var bitmap = new SKBitmap(1600, 900);
        bitmap.Erase(new SKColor(0x30, 0x60, 0xC0));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [AvaloniaFact]
    public void ExportModIsOffInLegacyModeWithTheReason()
    {
        using var shell = new TestShell(_project.Manager, _project.Tree);
        _project.Manager.WorkableProject = true;
        var command = ShellMenus.All.Single(entry => entry.Id == "tt-lab.build.export-mod");
        var context = new CommandContext(shell.Shell);
        Assert.Null(command.WhyDisabled!(context));

        _project.Project.LegacyMode = true;
        Assert.Contains("legacy mode", command.WhyDisabled!(context));

        _project.Project.LegacyMode = false;
        _project.Manager.WorkableProject = false;
        Assert.Equal("The project is busy", command.WhyDisabled!(context));
    }

    [AvaloniaFact]
    public async Task TheFirstExportSuggestsTheIdAndKeepsItAndTheNextSuggestsTheVersionAfterIt()
    {
        using var shell = new TestShell(_project.Manager, _project.Tree);
        UseAuthor();
        _project.Manager.WorkableProject = true;
        var command = ShellMenus.All.Single(entry => entry.Id == "tt-lab.build.export-mod");
        var picture = WidePicture();
        ExportModViewModel? first = null;
        ExportModCommands.ShowDialogue = async dialogue =>
        {
            first = dialogue;
            _dialogues.Add(dialogue);
            await dialogue.CheckNowAsync();
            Assert.Equal("smartkin.test", dialogue.Id);
            Assert.False(dialogue.IsIdReadOnly);
            Assert.Equal("Test", dialogue.Name);
            Assert.Equal("1.0.0", dialogue.Version);
            Assert.Equal("Smartkin", dialogue.Authors);
            Assert.Equal("Not exported yet", dialogue.LastVersionText);
            Assert.Equal(Path.Combine(ProjectPath, "build", "mods", "smartkin.test-1.0.0.ttmod"), dialogue.Output);
            Assert.True(dialogue.CanExport, string.Join("; ", dialogue.Errors));

            // The first export's ID follows the first author until it's typed, the output follows the ID
            dialogue.Authors = "Someone Else, Smartkin";
            Assert.Equal("someone-else.test", dialogue.Id);
            Assert.EndsWith("someone-else.test-1.0.0.ttmod", dialogue.Output);
            dialogue.Id = "smartkin.beach";
            dialogue.Authors = "Smartkin";
            Assert.Equal("smartkin.beach", dialogue.Id);
            dialogue.Name = "Beach Remix";
            dialogue.Description = "Crabs everywhere";
            dialogue.PickPicture = () => Task.FromResult<string?>(picture);
            await dialogue.PickPreviewCommand.Execute();
            Assert.Null(dialogue.PreviewProblem);
            Assert.NotNull(dialogue.PreviewImage);

            await dialogue.ExportCommand.Execute();
        };

        await command.Run(new CommandContext(shell.Shell));

        Assert.NotNull(first?.Choice);
        var output = Path.Combine(ProjectPath, "build", "mods", "smartkin.beach-1.0.0.ttmod");
        Assert.Equal(output, first!.Choice!.Output);
        using (var package = ModPackage.Open(output))
        {
            Assert.Equal("smartkin.beach", package.Manifest.Id);
            Assert.Equal("Beach Remix", package.Manifest.Name);
            Assert.Equal("1.0.0", package.Manifest.Version);
            Assert.Equal(["Smartkin"], package.Manifest.Authors);
            Assert.Equal("Crabs everywhere", package.Manifest.Description);
            Assert.Equal(ModPackageLayout.PreviewEntry, package.Manifest.Preview);
            using var preview = SKBitmap.Decode(package.ReadEntry(ModPackageLayout.PreviewEntry, 16 << 20));
            Assert.Equal((1280, 720), (preview.Width, preview.Height));
        }

        var info = ModInfo.Read(ProjectPath)!;
        Assert.Equal("smartkin.beach", info.Id);
        Assert.Equal("1.0.0", info.LastVersion);
        Assert.Equal("1.0.1", info.Version);
        Assert.NotNull(info.Preview);
        Assert.True(File.Exists(ModInfo.PreviewPathOf(ProjectPath)));
        Assert.Contains($"is exported into {output}", Assert.Single(_asked));
        Assert.Empty(_shown);
        Assert.Equal("Smartkin", Preferences.GetPreference<string>(UiPreferences.ModAuthor));
        Assert.True(_project.Manager.WorkableProject);

        var again = Open();
        await again.CheckNowAsync();
        Assert.Equal("smartkin.beach", again.Id);
        Assert.True(again.IsIdReadOnly);
        Assert.Equal("1.0.1", again.Version);
        Assert.StartsWith("Last exported as 1.0.0", again.LastVersionText);
        Assert.Equal("Beach Remix", again.Name);
        Assert.NotNull(again.PreviewImage);
        Assert.True(again.CanExport, string.Join("; ", again.Errors));

        // Changing the ID asks first
        _answer = null;
        await again.ChangeIdCommand.Execute();
        Assert.True(again.IsIdReadOnly);
        Assert.Contains("smartkin.beach", _asked.Last());
        _answer = 0;
        await again.ChangeIdCommand.Execute();
        Assert.False(again.IsIdReadOnly);

        // Shown in the file manager when it's asked for
        var result = await ExportModViewModel.RunAsync(_project.Manager, (await ChoiceOfAsync(again)).Plan, Path.Combine(ProjectPath, "elsewhere", "beach.ttmod"));
        Assert.NotNull(result);
        Assert.Equal([result!.Path], _shown);
        Assert.Equal("1.0.1", ModInfo.Read(ProjectPath)!.LastVersion);
    }

    private static async Task<ModExportChoice> ChoiceOfAsync(ExportModViewModel dialogue)
    {
        await dialogue.CheckNowAsync();
        await dialogue.ExportCommand.Execute();
        return dialogue.Choice!;
    }

    [AvaloniaFact]
    public async Task ProblemsKeepExportOffUntilTheyreFixed()
    {
        var dialogue = Open();
        await dialogue.CheckNowAsync();
        Assert.True(dialogue.CanExport, string.Join("; ", dialogue.Errors));

        dialogue.Version = "one";
        Assert.False(dialogue.CanExport);
        await dialogue.CheckNowAsync();
        Assert.False(dialogue.CanExport);
        Assert.Contains(dialogue.Errors, error => error.Contains("one"));
        Assert.Contains("keeps the mod from being exported", dialogue.CheckStatus);
        await dialogue.ExportCommand.Execute();
        Assert.Null(dialogue.Choice);

        dialogue.Version = "1.2.0";
        await dialogue.CheckNowAsync();
        Assert.True(dialogue.CanExport, string.Join("; ", dialogue.Errors));
        Assert.Empty(dialogue.Errors);

        // A version unticked names no release of the game
        var ps2 = Assert.Single(dialogue.Platforms);
        Assert.True(ps2.IsIncluded);
        ps2.IsIncluded = false;
        await dialogue.CheckNowAsync();
        Assert.False(dialogue.CanExport);
        Assert.Contains(dialogue.Errors, error => error.Contains("names no version of the game"));
        ps2.IsIncluded = true;
        await dialogue.CheckNowAsync();
        Assert.True(dialogue.CanExport);

        // Where it goes is a whole path to a .ttmod
        dialogue.Output = "beach.zip";
        Assert.False(dialogue.CanExport);
        Assert.NotNull(dialogue.OutputProblem);
        dialogue.Output = Path.Combine(ProjectPath, "beach.zip");
        Assert.Contains(".ttmod", dialogue.OutputProblem);
        dialogue.Output = Path.Combine(ProjectPath, "beach.ttmod");
        Assert.Null(dialogue.OutputProblem);
        Assert.True(dialogue.CanExport);

        // An edit's checks take the first check of the game's packages as it is, Check again makes it again
        _project.Project.LegacyMode = true;
        dialogue.Name = "Beach";
        await dialogue.CheckNowAsync();
        Assert.True(dialogue.CanExport);
        dialogue.CheckAgain();
        await dialogue.CheckNowAsync();
        Assert.False(dialogue.CanExport);
        Assert.Contains(dialogue.Errors, error => error.Contains("legacy mode"));
        _project.Project.LegacyMode = false;
    }

    [AvaloniaFact]
    public async Task TheDialogueShowsTheChecks()
    {
        var dialogue = Open();
        var window = new ExportModDialogue { DataContext = dialogue };
        window.Show();
        await dialogue.CheckNowAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.StartsWith("Ready to export", window.FindControl<TextBlock>("CheckStatus")!.Text);
        Assert.Equal("smartkin.test", window.FindControl<TextBox>("IdBox")!.Text);
        Assert.Contains("No engine sources", dialogue.Engine.Single());
        window.Close();
    }
}
