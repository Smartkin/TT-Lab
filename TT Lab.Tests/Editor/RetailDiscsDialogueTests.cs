using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TT_Lab.Controls;
using TT_Lab.Discs;
using TT_Lab.Hosting;
using TT_Lab.Mods;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Editor;

// Asked for the game's files of a project shared without the game's packages, the dialogue says which release the project was made from and
// only takes a folder of that release's files
public sealed class RetailDiscsDialogueTests : IDisposable
{
    private readonly List<FakeDisc> _discs = [];

    public void Dispose()
    {
        foreach (var disc in _discs)
        {
            disc.Dispose();
        }
    }

    private string Disc(string release)
    {
        var disc = new FakeDisc(GamePlatform.PS2, release);
        _discs.Add(disc);
        return disc.Folder;
    }

    [AvaloniaFact]
    public void TheDialogueAsksForTheReleaseTheProjectWasMadeFrom()
    {
        var pal = new ReleaseRecord("PS2", DiscRelease.Ps2Pal101, "PS2 PAL 1.01", "SLES_525.68", new string('a', 64), new string('b', 64));
        var request = new RetailDiscsRequest(new RetailAssets.Check("Mod",
            [new RetailAssets.Version(GamePlatform.PS2, true, true, pal), new RetailAssets.Version(GamePlatform.Xbox, true, false)], null), new Dictionary<GamePlatform, string>());

        var dialogue = new RetailDiscsDialogue(request);

        Assert.Contains("It was made from PS2 PAL 1.01", dialogue.Message.Text);
        var row = (StackPanel)dialogue.Versions.Children[0];
        Assert.Contains("of PS2 PAL 1.01 (SLES_525.68), the release the project was made from", ((TextBlock)row.Children[0]).Text);
        // The Xbox version has no release of the project's, any of its game files do
        Assert.DoesNotContain("the release the project was made from", ((TextBlock)((StackPanel)dialogue.Versions.Children[1]).Children[0]).Text);
        var folder = ((DockPanel)row.Children[1]).Children.OfType<TextBox>().Single();
        var status = (TextBlock)row.Children[2];
        var unpack = (Button)dialogue.Answers.Children[0];
        Assert.False(unpack.IsEnabled);

        folder.Text = Disc(DiscRelease.Ps2Ntsc100);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("are PS2 NTSC 1.00's, the project was made from PS2 PAL 1.01's", status.Text);
        Assert.False(unpack.IsEnabled);

        folder.Text = Disc(DiscRelease.Ps2Pal101);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("The game's files of PS2 PAL 1.01 are there.", status.Text);
        Assert.True(unpack.IsEnabled);
    }
}
