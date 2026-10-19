using System.Collections.Generic;
using System.Threading.Tasks;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Hosting;

// What the project manager asks and tells the hosting program while it opens a project (TT Lab's dialogues). A manager gets its host when
// it's made, a program without a UI leaves it to the headless one
public interface IProjectHost
{
    // Whether a project an older TT Lab made gets migrated to open it: it doesn't open otherwise
    Task<bool> AskToMigrateAsync(string question);

    // What migrating a project did and left to the user, once it's done
    void TellMigrated(string summary);

    // The folders of the game's files a project without the game's packages gets them unpacked from again, by version: null when none
    // were given, and the project doesn't open
    Task<IReadOnlyDictionary<GamePlatform, string>?> AskForRetailDiscsAsync(RetailDiscsRequest request);

    // Why the project can't open, which the manager has logged already
    void ReportError(string title, string message);

    // Files of the game's packages another program wrote while they're read-only (their data files, by their full paths): what the
    // project shows of the game's assets is no longer the game's, a notice that doesn't wait for an answer
    void TellRetailFilesChanged(IReadOnlyCollection<string> paths);
}

// What a project without the game's packages lacks and needs (Check), and the folders the preferences have the game's files in (Found),
// which aren't enough
public sealed record RetailDiscsRequest(RetailAssets.Check Check, IReadOnlyDictionary<GamePlatform, string> Found);

// A program with nobody to ask: older projects aren't migrated and the game's files aren't asked for, so neither opens. What TT Lab shows
// is in the log already: the manager logs why a project doesn't open, the migration what it did and every note
public sealed class HeadlessProjectHost : IProjectHost
{
    public Task<bool> AskToMigrateAsync(string question) => Task.FromResult(false);

    public void TellMigrated(string summary)
    {
    }

    public Task<IReadOnlyDictionary<GamePlatform, string>?> AskForRetailDiscsAsync(RetailDiscsRequest request)
    {
        return Task.FromResult<IReadOnlyDictionary<GamePlatform, string>?>(null);
    }

    public void ReportError(string title, string message)
    {
    }

    public void TellRetailFilesChanged(IReadOnlyCollection<string> paths)
    {
        Log.WriteLine(ProjectManager.RetailFilesChangedNotice(paths), Log.LogType.Warning);
    }
}
