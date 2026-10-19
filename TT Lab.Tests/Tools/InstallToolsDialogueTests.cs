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

    [AvaloniaFact]
    public void TheMenuOpensTheDialogue()
    {
        var command = TT_Lab.Commands.ShellMenus.All.Single(command => command.Id == "tt-lab.tools.install-the-tools");

        Assert.Equal("Install the tools...", command.Header);
        Assert.Equal(TT_Lab.Commands.ShellMenus.Tools, command.Menu);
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
