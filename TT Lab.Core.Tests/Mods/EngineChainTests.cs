using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using static TT_Lab.Tests.Mods.PlanMods;

namespace TT_Lab.Tests.Mods;

// An install takes one engine patch: the enabled engine mods are one chain, each built on the one before, and the last one's is used
public sealed class EngineChainTests
{
    private static readonly ModManifest Base = Mod("a.one", engine: Engine('1'));

    private static EngineBase On(ModManifest mod) => new(mod.Id, mod.Version, mod.Engine!.SourcePatch.Sha256);

    private static ModManifest BuiltOn(string id, EngineBase basedOn, char sourcePatch = '2', string commit = "4") =>
        Mod(id, dependencies: [$"{basedOn.Id} >=0.0.0"], engine: Engine(sourcePatch, basedOn, commit));

    [Fact]
    public void WithoutEngineModsTheDiscsOwnExecutableIsUsed()
    {
        var choice = EngineChain.Choose([Mod("a.one"), Mod("b.two")]);

        Assert.Same(EngineChoice.None, choice);
        Assert.Null(choice.Mod);
        Assert.False(choice.IsRefused);
    }

    [Fact]
    public void OneEngineModIsUsed()
    {
        var choice = EngineChain.Choose([Mod("z.plain"), Base]);

        Assert.Same(Base, choice.Mod);
        Assert.Equal([Base], choice.Chain);
    }

    [Fact]
    public void AChainOfEngineModsUsesTheLastOne()
    {
        var second = BuiltOn("b.two", On(Base));
        var third = BuiltOn("c.three", On(second), '3');

        var choice = EngineChain.Choose([Base, Mod("z.plain"), second, third]);

        Assert.Same(third, choice.Mod);
        Assert.Equal([Base, second, third], choice.Chain);
    }

    [Fact]
    public void EngineModsNotOnOneChainAreRefusedNamingTwo()
    {
        var independent = Mod("c.three", engine: Engine('3'));
        var refused = EngineChain.Choose([Base, independent]);
        Assert.True(refused.IsRefused);
        Assert.Null(refused.Mod);
        Assert.Equal(["a.one", "c.three"], refused.Mods);
        Assert.Contains("a.one and c.three both change the game's engine and neither is built on the other", refused.Refusal);

        // Two built on the same one
        var left = BuiltOn("b.left", On(Base));
        var right = BuiltOn("c.right", On(Base), '3');
        var siblings = EngineChain.Choose([Base, left, right]);
        Assert.Equal(["b.left", "c.right"], siblings.Mods);
    }

    [Fact]
    public void AChainOfAnotherVersionOrOtherChangesIsRefused()
    {
        var second = BuiltOn("b.two", On(Base));
        var newer = Mod("a.one", "1.1.0", engine: Engine('1'));
        var version = EngineChain.Choose([newer, second]);
        Assert.Equal("b.two's engine changes are built on a.one 1.0.0's, a.one 1.1.0 is installed with it: install the version it's built on, or a version of b.two built on 1.1.0",
            version.Refusal);
        Assert.Equal(["b.two", "a.one"], version.Mods);

        var otherChanges = EngineChain.Choose([Mod("a.one", engine: Engine('7')), second]);
        Assert.Contains("built on other engine changes of a.one 1.0.0 than the ones it has", otherChanges.Refusal);

        var otherCommit = EngineChain.Choose([Base, BuiltOn("b.two", On(Base), commit: "5")]);
        Assert.Contains("b.two's engine changes and a.one's are made on other commits of the decomp (5555555555 and 4444444444)", otherCommit.Refusal);

        var noEngine = EngineChain.Choose([Mod("a.one"), second]);
        Assert.Equal("b.two's engine changes are built on a.one 1.0.0's, which has none", noEngine.Refusal);

        var missing = EngineChain.Choose([second]);
        Assert.Equal("b.two's engine changes are built on a.one 1.0.0's, which isn't installed with it", missing.Refusal);
    }
}
