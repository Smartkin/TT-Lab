using Avalonia.Headless.XUnit;
using TT_Lab.Commands;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Tests.Support;

namespace TT_Lab.Tests.Commands;

// Project > Legacy mode: checked while the project writes the game's packages in place, which the window's title says too; turning it on asks
// first and opens the project again in it, turning it off goes through the project's host (nothing written: without asking)
[Collection(ProjectCollection.Name)]
public sealed class LegacyModeCommandTests : IDisposable
{
    private readonly TestProject _project = new(legacy: false);
    private readonly Func<string, string, IReadOnlyList<string>, Task<int?>> _ask = LegacyCommands.Ask;

    public void Dispose()
    {
        LegacyCommands.Ask = _ask;
        _project.Dispose();
    }

    [AvaloniaFact]
    public async Task LegacyModeIsTurnedOnAfterAskingAndOffAgain()
    {
        _project.WriteRetail();
        RetailManifest.Write(_project.Project, RetailPackages.Names);
        using var shell = new TestShell(_project.Manager, _project.Tree);
        _project.Manager.WorkableProject = true;
        var command = ShellMenus.All.Single(entry => entry.Id == "tt-lab.project.legacy-mode");
        var context = new CommandContext(shell.Shell);
        Assert.Equal("TT Lab - Test", shell.Shell.WindowTitle);
        Assert.False(command.IsChecked!(context));
        Assert.Null(command.WhyDisabled!(context));
        var asked = new List<string>();
        LegacyCommands.Ask = (_, message, _) =>
        {
            asked.Add(message);
            return Task.FromResult<int?>(null);
        };

        await command.Run(context);

        Assert.Contains("Export Mod is off", Assert.Single(asked));
        Assert.False(_project.Manager.OpenedProject!.LegacyMode);

        LegacyCommands.Ask = (_, _, _) => Task.FromResult<int?>(0);
        await command.Run(context);

        Assert.True(_project.Manager.OpenedProject!.LegacyMode);
        Assert.True(command.IsChecked!(context));
        Assert.Equal("TT Lab - Test (legacy)", shell.Shell.WindowTitle);

        // Nothing was written in place meanwhile: off again without a question
        _project.Manager.AskLegacySwitchOff = _ => throw new InvalidOperationException("Nothing to ask about");
        await command.Run(context);

        Assert.False(_project.Manager.OpenedProject!.LegacyMode);
        Assert.Equal("TT Lab - Test", shell.Shell.WindowTitle);
    }
}
