using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Threading;
using TT_Lab.Controls;
using TT_Lab.Hosting;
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

    internal static Task ShowMessageDialogue(string title, string message) => new MessageDialogue(title, message).ShowDialog(UiUtils.GetMainWindow());
}
