using Newtonsoft.Json.Linq;
using TT_Lab.Converter.Converting;
using TT_Lab.Discs;
using TT_Lab.Mods.Install;
using TT_Lab.Pc.Mods;
using TT_Lab.Project;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Converter.Tests;

// A folder the converter wrote is one the ModManager writes Mods.zip into, as far as the conversion went: what says so reads what the converter writes
[Collection(ProjectCollection.Name)]
public sealed class ModsFolderTests : IDisposable
{
    private readonly TestEnvironment _environment = new();

    public void Dispose() => _environment.Dispose();

    private string Mods => Path.Combine(_environment.Output, TestConvertedGame.ModsFile);

    private ConvertRequest Request(string input, bool assets = true, bool keep = false) => new()
    {
        Input = input, Output = _environment.Output, Assets = assets, Music = !assets, Videos = false, KeepUnpacked = keep, DataFolder = _environment.DataFolder
    };

    private string? WhyNot() => ConvertedGame.WhyNot(_environment.Output, out _);

    private static FakeDisc Disc() => new FakeDisc(GamePlatform.PS2).AddText("Startup\\LevelSelect.txt", "\"beach\"\t\"\"\t\"levels\\earth\\hub\\beach\"\r\n").AddChunk("Levels\\Earth\\Hub\\Beach.rm2")
        .AddText("Language\\English\\Text.txt", "Hello~World");

    // The converter's package and the one an install makes over it are made alike: without mods nothing differs, and a conversion made again keeps Mods.zip
    [Fact]
    public async Task AConvertedGameIsWhatAnInstallWithoutModsIs()
    {
        using var release = FakeRelease.Make();
        Assert.True((await new GameConverter().RunAsync(Request(release.Folder, keep: true))).Succeeded);
        Assert.Null(WhyNot());
        var plan = InstallPlan.Resolve(new InstallRequest { Library = ModLibrary.Empty, Disc = new DiscIdentity(release.Detected, release.Record.DiscSha256) });
        var request = new ModInstallRequest { Plan = plan, Disc = release.Folder, Target = new PcTarget(), Output = _environment.Output, DataFolder = _environment.DataFolder };

        var result = await new ModInstaller().RunAsync(request);

        Assert.Equal((Mods, 0), (result.Output, result.LeftOut.Count));
        Assert.Equal(["mod.json"], TestConvertedGame.Entries(Mods));
        var manifest = JObject.Parse(await File.ReadAllTextAsync(Path.Combine(_environment.Output, OutputFolder.ManifestFile)));
        Assert.Equal(manifest["Package"]!["Index"], TestConvertedGame.Json(Mods, "mod.json")["Base"]);

        var made = await File.ReadAllBytesAsync(Mods);
        Assert.True((await new GameConverter().RunAsync(Request(release.Folder, keep: true))).Succeeded);
        Assert.Equal(made, await File.ReadAllBytesAsync(Mods));
        Assert.Null(WhyNot());
    }

    [Fact]
    public async Task AConversionWithoutItsAssetsTakesNoMods()
    {
        using var disc = Disc();
        await new GameConverter().RunAsync(Request(disc.Folder, assets: false));
        Assert.Equal("The conversion into the folder left the game's assets out: convert them too", WhyNot());
    }

    [Fact]
    public async Task ACancelledConversionTakesNoMods()
    {
        using var disc = Disc();
        using var cancel = new CancellationTokenSource();
        var progress = new InlineProgress<ConvertProgress>(report =>
        {
            if (report.Step == ConvertStep.Assets)
            {
                cancel.Cancel();
            }
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new GameConverter().RunAsync(Request(disc.Folder), progress, cancel.Token));
        Assert.Equal("The conversion into the folder didn't finish: convert the game again", WhyNot());
    }

    private async Task ConvertProjectAsync(bool assets = true)
    {
        using var project = new TestProject(legacy: false);
        project.Project.RecordRelease(TestMod.Ps2Pal);
        using (RetailWrites.AllowAll())
        {
            var chunks = new TestChunks(project, GamePlatform.PS2);
            chunks.Make("beach");
            chunks.Saved();
            project.Project.WriteProjectFile();
        }

        await new GameConverter(project.Manager).RunAsync(Request(project.Project.ProjectPath, assets));
    }

    [Fact]
    public async Task AConvertedProjectTakesNoMods()
    {
        await ConvertProjectAsync();
        Assert.Equal("The folder's game was converted from the TT Lab project Test, mods go over the game itself: convert the game's disc", WhyNot());
    }

    // The package is what it was made of, whatever the folder's last conversion made the rest of
    [Fact]
    public async Task AConvertedProjectWithTheDiscsMusicTakesNoMods()
    {
        using var release = FakeRelease.Make();
        await ConvertProjectAsync();
        await new GameConverter().RunAsync(Request(release.Folder, assets: false));
        Assert.Equal("The folder's game was converted from the TT Lab project Test, mods go over the game itself: convert the game's disc", WhyNot());
    }

    [Fact]
    public async Task AConvertedGameWithAProjectsMusicTakesMods()
    {
        using var release = FakeRelease.Make();
        Assert.True((await new GameConverter().RunAsync(Request(release.Folder))).Succeeded);
        await ConvertProjectAsync(assets: false);
        Assert.Null(WhyNot());
    }
}
