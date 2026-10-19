using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Threading;
using TT_Lab.Controls;
using TT_Lab.Hosting;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Services.Hosting;

// TT Lab's dialogues for what the project manager asks and tells while it opens a project, on the UI thread: the questions are answered
// there, what's told shows once the UI gets to it
internal sealed class AvaloniaProjectHost : IProjectHost
{
    public Task<bool> AskToMigrateAsync(string question) => Dispatcher.UIThread.InvokeAsync(() => MigrationDialogue.Ask(question));

    public void TellMigrated(string summary)
    {
        Dispatcher.UIThread.Post(() => new MessageDialogue("Project migrated", summary).ShowDialog(UiUtils.GetMainWindow()));
    }

    public Task<IReadOnlyDictionary<GamePlatform, string>?> AskForRetailDiscsAsync(RetailDiscsRequest request)
    {
        return Dispatcher.UIThread.InvokeAsync(() => RetailDiscsDialogue.Ask(request));
    }

    public void ReportError(string title, string message)
    {
        Dispatcher.UIThread.Post(() => new MessageDialogue(title, message).ShowDialog(UiUtils.GetMainWindow()));
    }
}
