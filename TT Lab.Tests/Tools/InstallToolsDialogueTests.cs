using System.Reactive.Linq;
using System.Reactive.Threading.Tasks;
using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TT_Lab.Controls;
using TT_Lab.Tests.Support;
using TT_Lab.Tools.Install;
using TT_Lab.Util;
using TT_Lab.ViewModels;

namespace TT_Lab.Tests.Tools;

// Tools > Install the tools, with made-up tools served by the tests' network
public sealed class InstallToolsDialogueTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "TT Lab Tests", Guid.NewGuid().ToString("N"));
    private readonly FakeHttp _http = new();

    public void Dispose()
    {
        _http.Dispose();
        ToolFolders.DeleteTree(_folder);
    }

    private PinnedArchiveComponent Tool(string id, bool held = false)
    {
        var archive = TestArchives.TarGz(TestArchives.Folder("tool/"), TestArchives.Text("tool/run", id)).ToArray();
        var url = $"https://example.test/{id}.tar.gz";
        if (held)
        {
            _http.ServeHeld(url, archive, 10);
        }
        else
        {
            _http.Serve(url, archive);
        }

        return new PinnedArchiveComponent(id, id, $"The {id} tool", "v1", new PinnedAsset($"{id}.tar.gz", url, archive.Length,
            Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant()), $"{id}/v1") { StripSingleTopFolder = true, DiskEstimate = 3 << 20 };
    }

    private ToolInstallContext Context(IProgress<ToolInstallProgress>? progress, IReadOnlySet<string> reinstall)
    {
        return new ToolInstallContext(Path.Combine(_folder, "user"), Path.Combine(_folder, "exe"), _http, progress) { Reinstall = reinstall, RetryDelay = TimeSpan.Zero };
    }

    [AvaloniaFact]
    public async Task TheDialogueListsTheToolsWithTheirStatesAndInstallsTheTickedOnes()
    {
        var missing = Tool("toolchain");
        var installed = Tool("uv");
        using (var context = Context(null, new HashSet<string>()))
        {
            await ToolsInstaller.InstallAsync([installed], context, CancellationToken.None);
        }

        var viewModel = new InstallToolsViewModel([missing, installed, new OwnTool()], Context);
        var dialogue = new InstallToolsDialogue { DataContext = viewModel };
        dialogue.Show();
        Dispatcher.UIThread.RunJobs();

        var texts = dialogue.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToList();
        Assert.Contains("toolchain", texts);
        Assert.Contains("The uv tool", texts);
        Assert.Equal(["Not installed", "Installed", "Your own"], viewModel.Rows.Select(row => row.StateText));
        Assert.Contains("Your own", texts);
        Assert.Contains("v1", texts);
        Assert.Contains("/home/me/ps2dev", texts);
        Assert.Contains(texts, text => text != null && text.EndsWith("on disk") && text.Contains("3 MB on disk"));
        var boxes = dialogue.GetVisualDescendants().OfType<CheckBox>().ToList();
        Assert.Equal([true, false, false], boxes.Select(box => box.IsChecked == true));
        Assert.Equal([true, true, false], boxes.Select(box => box.IsEnabled));
        Assert.Equal("Close", dialogue.FindControl<Button>("CancelButton")!.Content);

        await viewModel.InstallCommand.Execute();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Installed", "Installed", "Your own"], viewModel.Rows.Select(row => row.StateText));
        Assert.Contains("toolchain is installed.", viewModel.Summary);
        Assert.Equal(1, _http.RequestsOf("https://example.test/toolchain.tar.gz"));
        Assert.Equal(1, _http.RequestsOf("https://example.test/uv.tar.gz"));
        Assert.False(viewModel.IsInstalling);
        // What installed is unticked: Install again installs nothing again
        Assert.All(viewModel.Rows, row => Assert.False(row.IsSelected));
        await viewModel.InstallCommand.Execute();
        Assert.Equal("Tick what to install.", viewModel.Summary);
        Assert.Equal(1, _http.RequestsOf("https://example.test/toolchain.tar.gz"));

        // An installed tool ticked is installed again
        viewModel.Rows[1].IsSelected = true;
        viewModel.Rows[0].IsSelected = false;
        await viewModel.InstallCommand.Execute();
        Assert.Equal(2, _http.RequestsOf("https://example.test/uv.tar.gz"));
        Assert.Contains("uv is installed.", viewModel.Summary);

        // Close closes it
        dialogue.FindControl<Button>("CancelButton")!.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(dialogue.IsVisible);
    }

    [AvaloniaFact]
    public async Task CancelStopsTheInstallAndLeavesNothing()
    {
        var viewModel = new InstallToolsViewModel([Tool("toolchain", held: true)], Context);
        var dialogue = new InstallToolsDialogue { DataContext = viewModel };
        dialogue.Show();
        Dispatcher.UIThread.RunJobs();

        var install = viewModel.InstallCommand.Execute().ToTask();
        await TestEditors.WaitUntil(() => _http.Held.IsCompleted);
        Dispatcher.UIThread.RunJobs();
        Assert.True(viewModel.IsInstalling);
        Assert.Equal("Cancel", viewModel.CancelText);
        Assert.Contains("toolchain: Downloading toolchain.tar.gz", viewModel.Step);

        dialogue.FindControl<Button>("CancelButton")!.Command!.Execute(null);
        await install;

        Assert.Contains("toolchain wasn't installed: cancelled.", viewModel.Summary);
        Assert.Equal(ToolOutcome.Cancelled, viewModel.Report!.Results.Single().Outcome);
        Assert.Equal("Not installed", viewModel.Rows.Single().StateText);
        Assert.Empty(Directory.GetFiles(Path.Combine(_folder, "user", ToolInstallContext.DownloadsFolder)));
        Assert.True(dialogue.IsVisible);
        dialogue.Close();
    }

    // A failed install stays ticked and Install tries it again alone; what installed with it isn't installed again
    [AvaloniaFact]
    public async Task OnlyWhatDidntInstallStaysTicked()
    {
        var failing = Tool("toolchain");
        var working = Tool("uv");
        _http.FailNext("https://example.test/toolchain.tar.gz", 3);
        var viewModel = new InstallToolsViewModel([failing, working], Context);
        Assert.All(viewModel.Rows, row => Assert.True(row.IsSelected));

        await viewModel.InstallCommand.Execute();

        Assert.Equal([true, false], viewModel.Rows.Select(row => row.IsSelected));
        Assert.Equal(["Not installed", "Installed"], viewModel.Rows.Select(row => row.StateText));
        await viewModel.InstallCommand.Execute();
        Assert.All(viewModel.Rows, row => Assert.False(row.IsSelected));
        Assert.Equal(["Installed", "Installed"], viewModel.Rows.Select(row => row.StateText));
        Assert.Equal(1, _http.RequestsOf("https://example.test/uv.tar.gz"));
        Assert.Equal(4, _http.RequestsOf("https://example.test/toolchain.tar.gz"));
    }

    // A tool writing into something of the user's own is offered unticked, and a state can say more than its word
    [AvaloniaFact]
    public void ToolsAskedFirstStartUntickedAndLabelsShow()
    {
        var viewModel = new InstallToolsViewModel([new StatusTool("dlls", new ToolStatus(ToolState.Missing, "Into your own toolchain") { AskFirst = true }),
            new StatusTool("uv", new ToolStatus(ToolState.Overridden, "Your own Python runs them") { Label = "Not needed" })], Context);

        Assert.False(viewModel.Rows[0].IsSelected);
        Assert.True(viewModel.Rows[0].IsEnabled);
        Assert.Equal("Not installed", viewModel.Rows[0].StateText);
        Assert.Equal("Not needed", viewModel.Rows[1].StateText);
        Assert.False(viewModel.Rows[1].IsEnabled);
    }

    // The engine's components as Install the tools lists them, through the fake engine
    [AvaloniaFact]
    public async Task TheEnginesToolsInstallThroughTheDialogue()
    {
        using var engine = new FakeEngine();
        var viewModel = new InstallToolsViewModel(engine.Components, (progress, reinstall) => engine.Context(progress, reinstall));
        Assert.Equal(["Engine sources", "PS2 toolchain", "uv", "Python", "The decomp's Python packages"], viewModel.Rows.Select(row => row.Name));
        Assert.All(viewModel.Rows, row => Assert.True(row.IsSelected));

        await viewModel.InstallCommand.Execute();

        Assert.True(viewModel.Report!.Succeeded, viewModel.Summary);
        Assert.All(viewModel.Rows, row => Assert.Equal("Installed", row.StateText));
        Assert.All(viewModel.Rows, row => Assert.False(row.IsSelected));
        Assert.True((await TT_Lab.Tools.Engine.EngineTools.ResolveAsync()).IsReady);
    }

    [AvaloniaFact]
    public void TheMenuOpensTheDialogue()
    {
        var command = TT_Lab.Commands.ShellMenus.All.Single(command => command.Id == "tt-lab.tools.install-the-tools");

        Assert.Equal("Install the tools...", command.Header);
        Assert.Equal(TT_Lab.Commands.ShellMenus.Tools, command.Menu);
    }

    // A tool of a given status, never installed
    private sealed class StatusTool(string id, ToolStatus status) : ToolComponent
    {
        public override string Id => id;
        public override string Name => id;
        public override string Description => id;
        public override string Pin => "v1";
        public override ToolRoot Root => ToolRoot.User;

        public override ToolStatus Status(ToolInstallContext context) => status;

        public override Task<ToolOutcome> InstallAsync(ToolInstallContext context, CancellationToken cancellationToken) => throw new InvalidOperationException("Never installed");
    }

    // A tool the user points TT Lab at
    private sealed class OwnTool : ToolComponent
    {
        public override string Id => "own";
        public override string Name => "own";
        public override string Description => "The user's own";
        public override string Pin => "v1";
        public override ToolRoot Root => ToolRoot.User;

        public override ToolStatus Status(ToolInstallContext context) => new(ToolState.Overridden, "/home/me/ps2dev");

        public override Task<ToolOutcome> InstallAsync(ToolInstallContext context, CancellationToken cancellationToken) => throw new InvalidOperationException("Never installed");
    }
}
