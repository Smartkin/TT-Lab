using TT_Lab.Discs;
using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using TT_Lab.Pc.Mods;
using TT_Lab.Plugins;
using TT_Lab.Tests.Support;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Pc.Tests;

// What the PC port takes nothing of in an install's mods, as the player is told it
public sealed class LeftOutTests
{
    private static readonly string Hash = new('9', 64);

    internal static ModManifest Mod(string id, EngineManifest? engine = null, IReadOnlyList<ModPlugin>? plugins = null, string? dependency = null) => new()
    {
        Id = id,
        Name = $"Mod {id}",
        Version = "1.0.0",
        Packages = [id],
        Releases = [TestMod.Ps2Pal],
        Dependencies = dependency == null ? [] : [new ModDependency(dependency, ">=0.0.0")],
        Engine = engine,
        Plugins = plugins ?? []
    };

    // Engine changes of PAL 1.01's executable, built on another mod's when told
    internal static EngineManifest Engine(char sourcePatch, EngineBase? basedOn = null) => new()
    {
        BaseCommit = new string('4', 40),
        BaseTreeSha256 = Hash,
        Release = DiscRelease.Ps2Pal101,
        RetailExecutable = new EngineRetailExecutable("SLES_525.68", 2152836, new string('e', 40), TestMod.Ps2Pal.ExecutableSha256),
        Executable = new EngineBuiltExecutable(3005824, Hash),
        SourcePatch = new EngineSourcePatch(EngineManifest.SourcePatchFile, new string(sourcePatch, 64), 7),
        BinaryPatch = new EngineBinaryPatch("engine/SLES_525.68.ttpatch", EngineManifest.BinaryPatchFormat, Hash),
        BasedOn = basedOn
    };

    private static ModPlugin Plugin(string id) => new(id, "1.2.0", 1, ModPlugin.FolderOf(id), Hash);

    private static PluginInfo Info(string id) => new(id, "Its name", "1.2.0", 1, "/plugins", PluginSource.Mod);

    private static InstallPlan Plan(params ModManifest[] mods) => InstallPlan.Resolve(new InstallRequest
    {
        Library = ModLibrary.Of(mods.Select(mod => new LibraryMod($"/library/{mod.Id}.ttmod", mod, null, 1, DateTime.UnixEpoch))),
        Enabled = mods.Select(mod => mod.Id).ToList(),
        Disc = new DiscIdentity(new DetectedRelease(GamePlatform.PS2, DiscRelease.Ps2Pal101, "PS2 PAL 1.01", "SLES_525.68", TestMod.Ps2Pal.ExecutableSha256), TestMod.Ps2Pal.DiscSha256)
    });

    [Fact]
    public void NothingIsLeftOutOfModsOfAssetsAlone()
    {
        Assert.Empty(LeftOut.Of(Plan(Mod("a.one"), Mod("b.two")), [], [], []));
        // Nor of a plugin nothing is told to come of
        Assert.Empty(LeftOut.Of(Plan(Mod("a.one", plugins: [Plugin("x.water")])), [], [], []));
    }

    [Fact]
    public void EngineChangesAreEveryModsOfTheirChain()
    {
        var plan = Plan(Mod("a.base", Engine('1')), Mod("b.top", Engine('2', new EngineBase("a.base", "1.0.0", new string('1', 64))), dependency: "a.base"));
        Assert.Empty(plan.Problems);
        Assert.Equal(["Mod a.base's engine changes: the PC port has its own code", "Mod b.top's engine changes: the PC port has its own code"], LeftOut.Of(plan, [], [], []));
    }

    [Fact]
    public void APluginsBuildStepsAreItsModsChangeOfThePs2Files()
    {
        var plan = Plan(Mod("a.one", plugins: [Plugin("x.water")]), Mod("b.two", plugins: [Plugin("x.water"), Plugin("y.sand")]), Mod("c.three", plugins: [Plugin("z.quiet")]));
        Assert.Equal([
            "What the plugin x.water 1.2.0 that Mod a.one and Mod b.two carry does to the PS2 game's files: the PC port has files of its own",
            "What the plugin y.sand 1.2.0 that Mod b.two carries does to the PS2 game's files: the PC port has files of its own"
        ], LeftOut.Of(plan, [Info("x.water"), Info("y.sand")], [], []));
    }

    // However many assets of it a mod has
    [Fact]
    public void AnAssetTypeOnlyAPluginHasIsToldOnceAMod()
    {
        Assert.Equal([
            "Mod a.one's Bubble assets: the PC port doesn't know them, only the plugin x.water 1.2.0 does",
            "Mod b.two's Bubble assets: the PC port doesn't know them, only the plugin x.water 1.2.0 does",
            "Mod b.two's Dune assets: the PC port doesn't know them"
        ], LeftOut.Of(Plan(), [], [("Mod a.one", "Bubble", Info("x.water")), ("Mod a.one", "Bubble", Info("x.water")), ("Mod b.two", "Bubble", Info("x.water")), ("Mod b.two", "Dune", null)], []));
    }

    // What's only in a model's file until TT Lab reads it
    [Fact]
    public void AModelTtLabHasntReadIsToldOnce()
    {
        Assert.Equal(["What Blender made of Mod a.one's Crab Model: its project wasn't opened in TT Lab since"],
            LeftOut.Of(Plan(Mod("a.one")), [], [], [("Mod a.one", "Crab Model"), ("Mod a.one", "Crab Model")]));
    }
}
