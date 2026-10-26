using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TT_Lab.Hosting;
using TT_Lab.Mods;
using TT_Lab.Project;
using TT_Lab.Services.Hosting;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Tests.Editor;

// The project manager asks TT Lab from the thread opening the project, and TT Lab's dialogues are windows, which are made and shown on the
// UI thread: made on the opening's thread they would throw "Call from invalid thread" and the project wouldn't open. The dialogues are the
// test's
public sealed class AvaloniaProjectHostTests
{
    [AvaloniaFact]
    public async Task TheDialoguesAreShownOnTheUiThread()
    {
        var shown = new List<(string What, bool OnTheUiThread)>();
        void Show(string what)
        {
            lock (shown)
            {
                shown.Add((what, Dispatcher.UIThread.CheckAccess()));
            }
        }

        IReadOnlyDictionary<GamePlatform, string> folders = new Dictionary<GamePlatform, string> { [GamePlatform.PS2] = "/discs/Twinsanity" };
        var host = new AvaloniaProjectHost
        {
            ShowMigrationQuestion = question =>
            {
                Show(question);
                return Task.FromResult(true);
            },
            ShowRetailDiscsQuestion = request =>
            {
                Show($"The game's files for {request.Check.ProjectName}");
                return Task.FromResult<IReadOnlyDictionary<GamePlatform, string>?>(folders);
            },
            ShowMessage = (title, message) =>
            {
                Show($"{title}: {message}");
                return Task.CompletedTask;
            },
            ShowMissingModsQuestion = request =>
            {
                Show($"The mods {request.ProjectName} lacks");
                return Task.FromResult<IReadOnlyList<string>?>(["a.first-1.0.0.ttmod"]);
            },
            ShowPluginConsentQuestion = consent =>
            {
                Show($"May {consent.Id} {consent.Version} run?");
                return Task.FromResult(true);
            },
        };
        var request = new RetailDiscsRequest(new RetailAssets.Check("Mod", [new RetailAssets.Version(GamePlatform.PS2, true, true)], null),
            new Dictionary<GamePlatform, string>());
        Assert.False(await Task.Run(() => Dispatcher.UIThread.CheckAccess()));

        Assert.True(await Task.Run(() => host.AskToMigrateAsync("Migrate Mod?")));
        Assert.Same(folders, await Task.Run(() => host.AskForRetailDiscsAsync(request)));
        var mods = new MissingModsRequest("Mod", "/projects/Mod", [new ProjectMod("a.first", "1.0.0", new string('c', 64))]);
        Assert.Equal(["a.first-1.0.0.ttmod"], await Task.Run(() => host.AskForModsAsync(mods)));
        Assert.True(await Task.Run(() => host.AskPluginConsentAsync(new PluginConsent("x.water", "1.0.0", new string('a', 64), ["Mod a.first"]))));
        await Task.Run(() =>
        {
            host.TellMigrated("Mod was migrated");
            host.ReportError("Can't open the project", "Mod.tson couldn't be read");
        });
        for (var waited = 0; waited < 5000 && Shown() < 6; waited += 20)
        {
            await Task.Delay(20);
        }

        lock (shown)
        {
            Assert.Equal(["Migrate Mod?", "The game's files for Mod", "The mods Mod lacks", "May x.water 1.0.0 run?", "Project migrated: Mod was migrated",
                    "Can't open the project: Mod.tson couldn't be read"], shown.Select(dialogue => dialogue.What));
            Assert.All(shown, dialogue => Assert.True(dialogue.OnTheUiThread, dialogue.What));
        }

        int Shown()
        {
            lock (shown)
            {
                return shown.Count;
            }
        }
    }
}
