using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using TT_Lab.Controls;
using TT_Lab.Hosting;
using TT_Lab.Project;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Services.Hosting;

// TT Lab's dialogues for what the project manager asks and tells while it opens a project. The manager asks from the thread opening the
// project and the dialogues are windows, so they're shown on the UI thread: the questions are answered there, what's told shows once the
// UI gets to it
internal sealed class AvaloniaProjectHost : IProjectHost
{
    // The dialogues, tests give their own
    internal Func<string, Task<bool>> ShowMigrationQuestion { get; init; } = MigrationDialogue.Ask;

    internal Func<RetailDiscsRequest, Task<IReadOnlyDictionary<GamePlatform, string>?>> ShowRetailDiscsQuestion { get; init; } = RetailDiscsDialogue.Ask;

    internal Func<string, string, Task> ShowMessage { get; init; } = ShowMessageDialogue;

    public Task<bool> AskToMigrateAsync(string question) => Dispatcher.UIThread.InvokeAsync(() => ShowMigrationQuestion(question));

    public void TellMigrated(string summary)
    {
        Dispatcher.UIThread.Post(() => ShowMessage("Project migrated", summary));
    }

    public Task<IReadOnlyDictionary<GamePlatform, string>?> AskForRetailDiscsAsync(RetailDiscsRequest request)
    {
        return Dispatcher.UIThread.InvokeAsync(() => ShowRetailDiscsQuestion(request));
    }

    public void ReportError(string title, string message)
    {
        Dispatcher.UIThread.Post(() => ShowMessage(title, message));
    }

    // A notice of its own window that waits for nothing, one at a time: what's told while it's open is in the log
    internal Action<string, string> ShowNotice { get; init; } = ShowNoticeWindow;

    private static MessageDialogue? _notice;

    public void TellRetailFilesChanged(IReadOnlyCollection<string> paths)
    {
        var notice = ProjectManager.RetailFilesChangedNotice(paths);
        Log.WriteLine(notice, Log.LogType.Warning);
        Dispatcher.UIThread.Post(() => ShowNotice("The game's files changed", notice));
    }

    private static void ShowNoticeWindow(string title, string message)
    {
        if (_notice != null || UiUtils.GetMainWindow() is not { } owner)
        {
            return;
        }

        _notice = new MessageDialogue(title, message);
        _notice.Closed += (_, _) => _notice = null;
        _notice.Show(owner);
    }

    internal static Task ShowMessageDialogue(string title, string message) => new MessageDialogue(title, message).ShowDialog(UiUtils.GetMainWindow());

    internal Func<int, Task<LegacySwitchOff>> ShowLegacySwitchOffQuestion { get; init; } = AskLegacySwitchOff;

    internal Func<string, IProgressSession> ShowProgressDialogue { get; init; } = ProgressDialogue.Open;

    public Task<LegacySwitchOff> AskLegacySwitchOffAsync(int written) => Dispatcher.UIThread.InvokeAsync(() => ShowLegacySwitchOffQuestion(written));

    public IProgressSession ShowProgress(string title) => Dispatcher.UIThread.Invoke(() => ShowProgressDialogue(title));

    // Until the Mods window asks for the files (M7b), a project missing its mods says which and doesn't open
    public Task<IReadOnlyList<string>?> AskForModsAsync(MissingModsRequest request)
    {
        var mods = string.Join(", ", request.Missing.Select(mod => $"{mod.Id} {mod.Version}"));
        Dispatcher.UIThread.Post(() => ShowMessage("The project's mods are missing",
            $"{request.ProjectName} depends on mods whose files aren't in its mods folder: {mods}. Extract their packages into {System.IO.Path.Combine(request.ProjectFolder, "mods")} " +
            "(a folder named after each mod's ID) and open it again."));
        return Task.FromResult<IReadOnlyList<string>?>(null);
    }

    private static async Task<LegacySwitchOff> AskLegacySwitchOff(int written)
    {
        var what = written switch
        {
            0 => "Files of the game's packages changed in legacy mode.",
            1 => "The project wrote one of the game's assets in place in legacy mode.",
            _ => $"The project wrote {written} of the game's assets in place in legacy mode."
        };
        var message = $"{what} Switching legacy mode off unpacks the game's packages it changed again from the game's files (the project closes meanwhile).\n\n" +
                      "Make Them Overrides: the changes stay, kept in the project's own package as its overrides of the game's assets; what was made in the game's " +
                      "packages becomes the project's.\n" +
                      "Discard Them: the game's packages are the game's again, what was written or made in them goes.";
        return await ChoiceDialogue.Ask("Switch legacy mode off", message, ["Make Them Overrides", "Discard Them"]) switch
        {
            0 => LegacySwitchOff.Convert,
            1 => LegacySwitchOff.Discard,
            _ => LegacySwitchOff.Cancel
        };
    }
}
