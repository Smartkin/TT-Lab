using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TT_Lab.Mods;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Hosting;

// What the project manager asks and tells the hosting program while it opens a project (TT Lab's dialogues). A manager gets its host when
// it's made, a program without a UI leaves it to the headless one
internal interface IProjectHost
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

    // Switching legacy mode off: what becomes of what the project wrote of the game's packages in place (that many of the game's assets,
    // none when only their files changed): the project's overrides, discarded, or legacy mode stays on
    Task<LegacySwitchOff> AskLegacySwitchOffAsync(int written);

    // Shows how a long operation goes until it's disposed, its steps and a way to cancel it (the session's token)
    IProgressSession ShowProgress(string title);

    // The mod packages (.ttmod files) of the mods a project depends on whose files aren't in its mods folder (a project shared without them):
    // the files given, null when none were and the project doesn't open. A file of another version of a mod than the project lists is taken
    // as an update, the host's to confirm before it gives it
    Task<IReadOnlyList<string>?> AskForModsAsync(MissingModsRequest request);

    // Whether the core part of a plugin mods carry may run on this computer (the plugin's ID and version, the SHA-256 of the part, the mods
    // carrying it): a plugin runs code with TT Lab's rights. An answer allowing it is remembered for that part, one that doesn't keeps the
    // project from opening (or the mods from being added), asked again the next time
    Task<bool> AskPluginConsentAsync(PluginConsent consent);
}

// The mods a project depends on whose files its mods folder doesn't have, in the order of its file, and the project's folder
internal sealed record MissingModsRequest(string ProjectName, string ProjectFolder, IReadOnlyList<ProjectMod> Missing);

// What switching legacy mode off makes of what the project wrote of the game's packages in place
internal enum LegacySwitchOff
{
    // The project's overrides of the game's assets, the game's packages unpacked again
    Convert,
    // Gone, the game's packages unpacked again
    Discard,
    // Legacy mode stays on
    Cancel
}

// A long operation shown while it goes, from any thread
internal interface IProgressSession : IDisposable
{
    // What it's doing now and how far it got (0 to 1, none when it can't tell)
    void Report(string step, double? fraction = null);

    // Cancelled when the user gives up on it
    CancellationToken CancellationToken { get; }
}

// What a project without the game's packages lacks and needs (Check), and the folders the preferences have the game's files in (Found),
// which aren't enough
internal sealed record RetailDiscsRequest(RetailAssets.Check Check, IReadOnlyDictionary<GamePlatform, string> Found);

// A program with nobody to ask: older projects aren't migrated, the game's files and missing mods aren't asked for and the plugins mods carry
// don't run but where a consent is remembered, so none of them opens. What TT Lab shows is in the log already: the manager logs why a project
// doesn't open, the migration what it did and every note
internal sealed class HeadlessProjectHost : IProjectHost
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

    public Task<LegacySwitchOff> AskLegacySwitchOffAsync(int written) => Task.FromResult(LegacySwitchOff.Cancel);

    public IProgressSession ShowProgress(string title) => new LoggedProgress(title);

    public Task<IReadOnlyList<string>?> AskForModsAsync(MissingModsRequest request) => Task.FromResult<IReadOnlyList<string>?>(null);

    public Task<bool> AskPluginConsentAsync(PluginConsent consent) => Task.FromResult(false);
}

// A long operation's steps in the log, nothing cancels it
internal sealed class LoggedProgress(string title) : IProgressSession
{
    private string? _step;

    public CancellationToken CancellationToken => CancellationToken.None;

    public void Report(string step, double? fraction = null)
    {
        if (step == _step)
        {
            return;
        }

        _step = step;
        Log.WriteLine($"{title}: {step}");
    }

    public void Dispose()
    {
    }
}
