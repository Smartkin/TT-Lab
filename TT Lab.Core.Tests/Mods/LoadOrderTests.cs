using TT_Lab.Mods;
using TT_Lab.Mods.Install;
using static TT_Lab.Tests.Mods.PlanMods;

namespace TT_Lab.Tests.Mods;

// The load order: a mod after what it depends on, otherwise the player's order; a move the player makes is fitted to that, saying why
public sealed class LoadOrderTests
{
    // c.three depends on a.one
    private static readonly IReadOnlyList<ModManifest> Mods = [Mod("a.one"), Mod("b.two"), Mod("c.three", dependencies: ["a.one"])];

    private static IReadOnlyList<string> Arranged(IReadOnlyList<string> order) => LoadOrder.Arrange(Mods, order, out _).Select(mod => mod.Id).ToList();

    [Fact]
    public void AModComesAfterItsDependenciesOtherwiseInThePlayersOrder()
    {
        Assert.Equal(["a.one", "c.three", "b.two"], Arranged(["c.three", "a.one", "b.two"]));
        Assert.Equal(["b.two", "a.one", "c.three"], Arranged(["b.two"]));
        Assert.Equal(["a.one", "b.two", "c.three"], Arranged([]));
        Assert.Empty(LoadOrder.Arrange(Mods, [], out var cycle).Except(Mods));
        Assert.Null(cycle);
    }

    [Fact]
    public void AModDroppedAboveADependencySnapsBelowIt()
    {
        var move = LoadOrder.Move(Mods, ["a.one", "b.two", "c.three"], "c.three", 0);

        Assert.Equal(["a.one", "c.three", "b.two"], move.Order);
        Assert.Equal(["c.three depends on a.one, it goes below it"], move.Reasons);
    }

    [Fact]
    public void ADependencyDroppedBelowAModDependingOnItTakesItAlong()
    {
        var move = LoadOrder.Move(Mods, ["a.one", "c.three", "b.two"], "a.one", 2);

        Assert.Equal(["b.two", "a.one", "c.three"], move.Order);
        Assert.Equal(["c.three depends on a.one, it goes below it"], move.Reasons);
    }

    // m.one moved past e.six and y.five, which depend on each other and not on it: no reasons
    [Fact]
    public void AMovePastModsUnrelatedToItTellsNothing()
    {
        IReadOnlyList<ModManifest> mods = [Mod("y.five", dependencies: ["e.six"]), Mod("m.one"), Mod("e.six")];

        var move = LoadOrder.Move(mods, ["y.five", "m.one", "e.six"], "m.one", 2);

        Assert.Equal(["e.six", "y.five", "m.one"], move.Order);
        Assert.Empty(move.Reasons);
    }

    [Fact]
    public void AMoveOfIndependentModsIsTakenAsItIs()
    {
        var move = LoadOrder.Move(Mods, ["a.one", "b.two", "c.three"], "b.two", 0);

        Assert.Equal(["b.two", "a.one", "c.three"], move.Order);
        Assert.Empty(move.Reasons);
        Assert.Equal(["b.two", "a.one", "c.three"], LoadOrder.Move(Mods, ["a.one", "b.two", "c.three"], "b.two", -5).Order);
        Assert.Equal(["a.one", "c.three", "b.two"], LoadOrder.Move(Mods, ["a.one", "b.two", "c.three"], "b.two", 99).Order);
    }

    [Fact]
    public void DisablingAModTakesTheModsDependingOnIt()
    {
        var mods = new List<ModManifest>(Mods) { Mod("d.four", dependencies: ["c.three"]) };

        Assert.Equal(["c.three", "d.four"], LoadOrder.DependentsOf("a.one", mods));
        Assert.Empty(LoadOrder.DependentsOf("b.two", mods));
    }

    [Fact]
    public void ACircleIsNamedInTheOrderItGoes()
    {
        IReadOnlyList<ModManifest> circle = [Mod("a.one", dependencies: ["b.two"]), Mod("b.two", dependencies: ["c.three"]), Mod("c.three", dependencies: ["b.two"]),
            Mod("d.four")];

        Assert.Empty(LoadOrder.Arrange(circle, [], out var cycle));
        Assert.Equal(["b.two", "c.three"], cycle);
        Assert.Contains("b.two and c.three depend on each other in a circle", Assert.Single(LoadOrder.Move(circle, ["d.four"], "d.four", 0).Reasons));
    }
}
