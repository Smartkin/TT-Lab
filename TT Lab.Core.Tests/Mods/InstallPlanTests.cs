using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using static TT_Lab.Tests.Mods.PlanMods;

namespace TT_Lab.Tests.Mods;

// What an install takes of the library, worked out from the manifests alone: the versions, the dependencies the enabled mods bring, the load
// order, the disc's release, the engine chain and the plugins
public sealed class InstallPlanTests
{
    private static IEnumerable<string> Ids(InstallPlan plan) => plan.Mods.Select(mod => mod.Id);

    private static string Problems(InstallPlan plan) => string.Join("\n", plan.Problems.Select(problem => problem.Message));

    [Fact]
    public void DependenciesComeFirstThenThePlayersOrder()
    {
        var library = Library(Mod("a.one", dependencies: ["b.two ^1.0.0"]), Mod("b.two"), Mod("c.three"), Mod("d.four"));

        var plan = Plan(library, ["a.one", "b.two", "c.three", "d.four"], ["c.three", "a.one", "d.four", "b.two"]);

        Assert.Empty(plan.Problems);
        // a.one, which the player put above b.two, goes right below it: the dependency stays where the player has it
        Assert.Equal(["c.three", "d.four", "b.two", "a.one"], Ids(plan));
        Assert.Empty(plan.Pulled);
        Assert.True(plan.CanInstall);
        // Mods the player's order doesn't have go after, by ID
        Assert.Equal(["c.three", "b.two", "a.one", "d.four"], Ids(Plan(library, ["a.one", "b.two", "c.three", "d.four"], ["c.three"])));
    }

    [Fact]
    public void EnablingAModPullsItsDependencies()
    {
        var library = Library(Mod("a.one", dependencies: ["b.two ^1.0.0"]), Mod("b.two", dependencies: ["c.three"]), Mod("c.three"), Mod("d.four"));

        var plan = Plan(library, ["a.one"]);

        Assert.Empty(plan.Problems);
        Assert.Equal(["c.three", "b.two", "a.one"], Ids(plan));
        Assert.Equal(["c.three", "b.two"], plan.Pulled);
        Assert.False(plan.Find("a.one")!.Pulled);
    }

    [Fact]
    public void AMissingDependencyIsNamed()
    {
        var plan = Plan(Library(Mod("a.one", dependencies: ["z.gone ^1.0.0"])), ["a.one", "y.removed"]);

        Assert.Contains("The library has no z.gone: a.one needs ^1.0.0 of it", Problems(plan));
        Assert.Equal(["a.one", "z.gone"], plan.Problems.Single(problem => problem.Message.Contains("z.gone")).Mods.Order());
        Assert.Contains("y.removed is enabled, but the library doesn't have it any more", Problems(plan));
        Assert.False(plan.CanInstall);
        Assert.Equal(plan.Problems[0].Message, plan.WhyNotReady);
    }

    [Fact]
    public void RangesNoVersionSatisfiesAreNamed()
    {
        var library = Library(Mod("a.one", dependencies: ["b.two ^1.0.0"]), Mod("c.three", dependencies: ["b.two ^2.0.0"]), Mod("b.two", "1.2.0"), Mod("b.two", "2.1.0"));

        var plan = Plan(library, ["a.one", "c.three"]);

        var problem = Assert.Single(plan.Problems);
        Assert.Equal("No version of b.two is what every mod depending on it takes: a.one needs ^1.0.0 and c.three needs ^2.0.0, the library has 2.1.0, 1.2.0", problem.Message);
        Assert.Equal(["b.two", "a.one", "c.three"], problem.Mods);
        Assert.Equal(["b.two", "a.one", "c.three"], plan.ProblemsOf("b.two").Single().Mods);
    }

    [Fact]
    public void TheNewestVersionEveryDependentTakesIsPicked()
    {
        var library = Library(Mod("a.one", dependencies: ["b.two ^1.0.0"]), Mod("b.two", "1.0.0"), Mod("b.two", "1.5.0"), Mod("b.two", "2.0.0"));

        Assert.Equal("1.5.0", Plan(library, ["a.one"]).Find("b.two")!.Version.ToString());
        Assert.Equal("2.0.0", Plan(library, ["b.two"]).Find("b.two")!.Version.ToString());
        // A pinned version is the one taken
        var pinned = Plan(library, ["a.one"], pinned: new Dictionary<string, string> { ["b.two"] = "1.0.0" });
        Assert.Empty(pinned.Problems);
        Assert.Equal("1.0.0", pinned.Find("b.two")!.Version.ToString());
        var wrong = Plan(library, ["a.one"], pinned: new Dictionary<string, string> { ["b.two"] = "2.0.0" });
        Assert.Equal("b.two is pinned to 2.0.0, but a.one needs ^1.0.0", Assert.Single(wrong.Problems).Message);
        var missing = Plan(library, ["b.two"], pinned: new Dictionary<string, string> { ["b.two"] = "3.0.0" });
        Assert.Contains("b.two is pinned to 3.0.0, which isn't in the library", Assert.Single(missing.Problems).Message);
    }

    // A dependent's version decides what it depends on: the versions are chosen again until they settle
    [Fact]
    public void TheVersionsSettleWhenAChoiceChangesTheDependencies()
    {
        var library = Library(Mod("a.one", dependencies: ["b.two ^1.0.0"]), Mod("b.two", "1.0.0", ["c.three ^1.0.0"]), Mod("b.two", "2.0.0", ["c.three ^2.0.0"]),
            Mod("c.three", "1.1.0"), Mod("c.three", "2.0.0"));

        var plan = Plan(library, ["a.one"]);

        Assert.Empty(plan.Problems);
        Assert.Equal(["c.three 1.1.0", "b.two 1.0.0", "a.one 1.0.0"], plan.Mods.Select(mod => $"{mod.Id} {mod.Version}"));
    }

    [Fact]
    public void ACycleIsNamed()
    {
        var plan = Plan(Library(Mod("a.one", dependencies: ["b.two"]), Mod("b.two", dependencies: ["c.three"]), Mod("c.three", dependencies: ["a.one"])), ["a.one"]);

        var problem = Assert.Single(plan.Problems);
        Assert.Equal("a.one, b.two and c.three depend on each other in a circle, so none of them can come after the others", problem.Message);
        Assert.Equal(["a.one", "b.two", "c.three"], problem.Mods);
    }

    [Fact]
    public void AReleaseMismatchNamesTheNeededRelease()
    {
        var ntsc = new ReleaseRecord("PS2", DiscRelease.Ps2Ntsc100, "PS2 NTSC 1.00", "SLUS_209.09", TestMods.Hash('e'), TestMods.Hash('f'));
        var library = Library(Mod("a.one"), Mod("b.two"), Mod("x.box", releases: [XboxPal]));

        Assert.Equal("a.one needs PS2 PAL 1.01, the disc is PS2 NTSC 1.00", Assert.Single(Plan(library, ["a.one"], disc: Disc(ntsc)).Problems).Message);
        Assert.Equal("x.box has nothing of the PS2 version, the disc is PS2 PAL 1.01: it installs on Xbox PAL", Assert.Single(Plan(library, ["x.box"]).Problems).Message);
        // The release's own executable and game files
        Assert.Contains("The disc's SLES_525.68 isn't PS2 PAL 1.01's", Assert.Single(Plan(library, ["a.one"], disc: Disc(executableSha256: TestMods.Hash('7'))).Problems).Message);
        Assert.Equal("The disc's game files differ from the release a.one was made from, PS2 PAL 1.01 (a modified disc or a bad dump)",
            Assert.Single(Plan(library, ["a.one"], disc: Disc(fingerprint: TestMods.Hash('7'))).Problems).Message);
        var both = Assert.Single(Plan(library, ["a.one", "b.two"], disc: Disc(fingerprint: TestMods.Hash('7'))).Problems);
        Assert.Equal("The disc's game files differ from the release a.one and b.two were made from, PS2 PAL 1.01 (a modified disc or a bad dump)", both.Message);
        Assert.Equal(["a.one", "b.two"], both.Mods);
        // Until the files are worked out only the release is known
        var checking = Plan(library, ["a.one"], disc: Disc(fingerprint: null));
        Assert.Empty(checking.Problems);
        Assert.False(checking.CanInstall);
        Assert.Equal("The disc's game files are being checked", checking.WhyNotReady);
        var noDisc = InstallPlan.Resolve(new InstallRequest { Library = library, Enabled = ["a.one"], TtLab = TtLab });
        Assert.Equal("Choose the game's disc to install the mods on", noDisc.WhyNotReady);
    }

    [Theory]
    [InlineData("2.1.0", "a newer one than this TT Lab 2.0.0")]
    [InlineData("3.0.0", "which this TT Lab 2.0.0 doesn't read mods of")]
    [InlineData("1.9.0", "which this TT Lab 2.0.0 doesn't read mods of")]
    public void AModOfANewerTtLabOrAnotherMajorIsRefused(string ttLab, string why)
    {
        var library = Library(Mod("a.one", ttLab: ttLab));

        Assert.Contains($"a.one can't be installed: a.one was exported with TT Lab {ttLab}, {why}", Assert.Single(Plan(library, ["a.one"]).Problems).Message);
        // An older version this TT Lab installs is taken instead
        var older = Plan(Library(Mod("a.one", "1.0.0"), Mod("a.one", "1.1.0", ttLab: ttLab)), ["a.one"]);
        Assert.Empty(older.Problems);
        Assert.Equal("1.0.0", older.Find("a.one")!.Version.ToString());
    }

    [Fact]
    public void TheNewestPluginVersionIsChosen()
    {
        var library = Library(Mod("a.one", plugins: [Plugin("x.water", "1.0.0"), Plugin("x.fire", "2.0.0")]), Mod("b.two", plugins: [Plugin("x.water", "1.2.0")]),
            Mod("c.three", plugins: [Plugin("x.water", "1.2.0", '8')]));

        var plan = Plan(library, ["a.one", "b.two"], ["b.two", "a.one"]);

        Assert.Equal(["x.fire 2.0.0 a.one", "x.water 1.2.0 b.two"], plan.Plugins.Select(plugin => $"{plugin.Id} {plugin.Version} {plugin.Carrier}"));
        Assert.Empty(plan.Warnings);
        // The same version of other parts: the last in the load order's, told
        var differing = Plan(library, ["a.one", "b.two", "c.three"], ["c.three", "a.one", "b.two"]);
        var water = differing.Plugins.Single(plugin => plugin.Id == "x.water");
        Assert.Equal("b.two", water.Carrier);
        Assert.Equal(["c.three", "b.two"], water.CarriedBy);
        Assert.Contains("c.three and b.two carry other parts of the plugin x.water 1.2.0: b.two's is used", Assert.Single(differing.Warnings).Message);
    }

    // The version of a mod an engine is built on is the one taken, the newest that fits would make the chain refuse it
    [Fact]
    public void AnEngineTakesTheVersionItsBuiltOn()
    {
        var older = Mod("a.one", "1.0.0", engine: Engine('1'));
        var newer = Mod("a.one", "1.1.0", engine: Engine('5'));
        var b = Mod("b.two", dependencies: ["a.one ^1.0.0"], engine: Engine('2', new EngineBase("a.one", "1.0.0", TestMods.Hash('1'))));

        var plan = Plan(Library(older, newer, b), ["b.two"]);

        Assert.Empty(plan.Problems);
        Assert.Equal(["a.one 1.0.0", "b.two 1.0.0"], plan.Mods.Select(mod => $"{mod.Id} {mod.Version}"));
        Assert.Equal(["a.one", "b.two"], plan.Engine.Chain.Select(mod => mod.Id));
        // Without the version it's built on the plan says so
        Assert.Contains("b.two's engine changes are built on its 1.0.0", Problems(Plan(Library(newer, b), ["b.two"])));
    }

    // Versions that depend on each other's other versions never settle: told, naming the mods
    [Fact]
    public void VersionsThatNeverSettleAreNamed()
    {
        var library = Library(Mod("a.one", "2.0.0", dependencies: ["b.two ^1.0.0"]), Mod("a.one", "1.0.0", dependencies: ["b.two ^2.0.0"]),
            Mod("b.two", "2.0.0", dependencies: ["a.one ^1.0.0"]), Mod("b.two", "1.0.0", dependencies: ["a.one ^2.0.0"]));

        var plan = Plan(library, ["a.one", "b.two"]);

        var problem = plan.Problems.Single(problem => problem.Message.Contains("settle"));
        Assert.Equal("No versions of a.one and b.two settle: each choice of one changes which versions of the others the mods depending on them take", problem.Message);
        Assert.Equal(["a.one", "b.two"], problem.Mods);
    }

    // Mods carrying plugins install (the player allowed to run them first), but not mods carrying another major of a plugin: an install loads
    // its newest version, which runs nothing of an older major
    [Fact]
    public void ModsCarryingPluginsInstallButNotOfAnotherMajor()
    {
        var library = Library(Mod("a.one", plugins: [Plugin("x.water", "1.0.0")]), Mod("b.two", plugins: [Plugin("x.water", "1.4.0")]), Mod("c.three", plugins: [Plugin("x.water", "2.0.0")]));

        var plan = Plan(library, ["a.one", "b.two"]);

        Assert.Empty(plan.Problems);
        Assert.Equal("x.water 1.4.0 b.two", plan.Plugins.Select(plugin => $"{plugin.Id} {plugin.Version} {plugin.Carrier}").Single());
        var majors = Plan(library, ["a.one", "b.two", "c.three"]);
        var problem = Assert.Single(majors.Problems);
        Assert.Equal("a.one carries 1.0.0 and b.two carries 1.4.0 of the plugin x.water, and c.three 2.0.0: an install loads one version of a plugin, the newest, which " +
                     "doesn't run what an older major's mods need", problem.Message);
        Assert.Equal(["a.one", "b.two", "c.three"], problem.Mods.Order());
    }

    [Fact]
    public void TheEngineChainIsChecked()
    {
        var a = Mod("a.one", engine: Engine('1'));
        var b = Mod("b.two", dependencies: ["a.one ^1.0.0"], engine: Engine('2', new EngineBase("a.one", "1.0.0", TestMods.Hash('1'))));

        var plan = Plan(Library(a, b), ["b.two"]);
        Assert.Empty(plan.Problems);
        Assert.Equal("b.two", plan.Engine.Mod!.Id);
        Assert.Equal(["a.one", "b.two"], plan.Engine.Chain.Select(mod => mod.Id));

        var independent = Mod("c.three", engine: Engine('3'));
        var refused = Plan(Library(a, independent), ["a.one", "c.three"]);
        Assert.Contains("a.one and c.three both change the game's engine and neither is built on the other", Assert.Single(refused.Problems).Message);
        Assert.Equal(["a.one", "c.three"], refused.Problems[0].Mods);
        // An engine of another release or on an Xbox disc; one adding AgentLab definitions installs, its commands the install's
        Assert.Contains("a.one's engine changes install on PS2 NTSC 1.00, the disc is PS2 PAL 1.01",
            Assert.Single(Plan(Library(Mod("a.one", engine: Engine('1', release: DiscRelease.Ps2Ntsc100))), ["a.one"]).Problems).Message);
        var withCommands = Plan(Library(Mod("a.one", engine: Engine('1', agentLab: true))), ["a.one"]);
        Assert.Empty(withCommands.Problems);
        Assert.Equal("a.one", withCommands.Engine.Mod?.Id);
        var onXbox = Plan(Library(Mod("a.one", releases: [Pal, XboxPal], engine: Engine('1'))), ["a.one"], disc: Disc(XboxPal));
        Assert.Empty(onXbox.Problems);
        Assert.Contains("a.one's engine changes are the PS2 version's, an image of the Xbox version leaves them out", Assert.Single(onXbox.Warnings).Message);
    }

    [Fact]
    public void NoModsIsTheGameAsItIs()
    {
        var plan = Plan(Library(Mod("a.one")), []);

        Assert.Empty(plan.Mods);
        Assert.Empty(plan.Problems);
        Assert.Equal("No mods are enabled: the image is the game as it is", Assert.Single(plan.Warnings).Message);
        Assert.Same(EngineChoice.None, plan.Engine);
    }
}
