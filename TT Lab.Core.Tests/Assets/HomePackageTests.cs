using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.ServiceProviders;
using TT_Lab.Tests.Support;
using Twinsanity.TwinsanityInterchange.Enumerations;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;
using Path = System.IO.Path;

namespace TT_Lab.Tests.Assets;

// What the project adds to the game's chunks is kept in the project's package (its files and links) and is of the game's package it extends
// (its version, its chunk, what it names and finds by ID). What's kept in the project's package (those, and its overrides of the game's
// assets) also sees the project's package and what that depends on, of its version
[Collection(ProjectCollection.Name)]
public sealed class HomePackageTests : IDisposable
{
    private const string Beach = "levels/earth/hub/beach";

    private readonly TestProject _project = new(legacy: false);

    public void Dispose() => _project.Dispose();

    private TT_Lab.Project.Project Project => _project.Project;

    private AssetManager Assets => _project.AssetManager;

    private Package AddPackage(string name, params Package[] dependencies)
    {
        var package = new Package(name);
        package.RegenerateLinks();
        foreach (var dependency in dependencies)
        {
            package.AddDependency(dependency.URI);
        }

        Assets.AddAsset(package);
        return package;
    }

    // An asset the project added to a chunk of the game's package
    private T AddTo<T>(Package extended, T asset, string name, UInt32 id) where T : SerializableAsset
    {
        asset.Extends = extended.URI;
        return _project.Add(asset, name, id, Project.BasePackage);
    }

    private static ObjectInstance InstanceAt(string chunk) => new() { Chunk = chunk, LayoutID = 0 };

    private LevelChunk AddChunk(Package package) => _project.Add(new LevelChunk { AdditionalPath = Beach }, "beach", 0, package);

    [Fact]
    public void AnAdditionIsOfTheVersionOfThePackageItExtends()
    {
        var added = AddTo(Project.XboxPackage, InstanceAt(Beach), "Crab 0", 0);

        Assert.Equal($"res://Test/XBOX/{Beach}/ObjectInstance/Layout_0/Crab 0", added.URI.ToString());
        // The project's override of the chunk keeps it
        Assert.Equal($"Test/XBOX/{Beach}", Path.GetRelativePath(_project.AssetsPath, added.FullPath).Replace('\\', '/'));
        Assert.Equal($"Test/XBOX/{Beach}/beach.override", Path.GetRelativePath(_project.AssetsPath, added.MetadataFile).Replace('\\', '/'));
        Assert.Equal(Project.XboxPackage.URI, added.HomePackage());
        Assert.Equal(GamePlatform.Xbox, Project.VersionOf(added));
        Assert.Equal("ActionDefinitionsXbox.lab", TT_Lab.Project.Project.GetActionDefinitionsFile(added));
        Assert.Null(AssetVersions.WhyNotUsableBy(Project.XboxPackage.URI, added));
        Assert.NotNull(AssetVersions.WhyNotUsableBy(Project.Ps2Package.URI, added));
        Assert.Contains(added, Assets.GetRelatedAssetsOf<ObjectInstance>(Project.XboxPackage.URI));
        Assert.DoesNotContain(added, Assets.GetRelatedAssetsOf<ObjectInstance>(Project.Ps2Package.URI));

        // What makes it an addition is kept with it
        var read = (ObjectInstance)Activator.CreateInstance(typeof(ObjectInstance))!;
        read.Deserialize(Newtonsoft.Json.JsonConvert.SerializeObject(added));
        Assert.Equal(Project.XboxPackage.URI, read.Extends);
    }

    [Fact]
    public void AChunkOwnsWhatTheProjectAddedToItAndNotTheOtherVersions()
    {
        var ps2Beach = AddChunk(Project.Ps2Package);
        var xboxBeach = AddChunk(Project.XboxPackage);
        var retail = _project.Add(InstanceAt(Beach), "Crab 0", 0, Project.Ps2Package);
        var added = AddTo(Project.Ps2Package, InstanceAt(Beach), "Crab 1", 1);
        var xboxAdded = AddTo(Project.XboxPackage, InstanceAt(Beach), "Crab 2", 2);
        var own = _project.Add(InstanceAt(Beach), "Crab 3", 3, Project.BasePackage);

        Assert.True(ps2Beach.Owns(retail));
        Assert.True(ps2Beach.Owns(added));
        Assert.False(ps2Beach.Owns(xboxAdded));
        Assert.False(ps2Beach.Owns(own));
        Assert.True(xboxBeach.Owns(xboxAdded));
        Assert.False(xboxBeach.Owns(added));
        Assert.Same(ps2Beach, LevelChunk.Owning(added));
        Assert.Same(xboxBeach, LevelChunk.Owning(xboxAdded));
        // Numbered with the game's chunk's instances, apart from the other version's
        Assert.Equal(2U, TwinIdGeneratorServiceProvider.GetGeneratorForChunk<ObjectInstance>(Beach, ps2Beach.HomePackage(), Enums.Layouts.LAYER_1).GenerateTwinId());
    }

    [Fact]
    public void TheGamesScriptsTheProjectOverridesNameGraphsOfThePackagesItDependsOn()
    {
        var mod = AddPackage("Mod", Project.Ps2Package);
        var xboxMod = AddPackage("XboxMod", Project.XboxPackage);
        Project.BasePackage.AddDependency(mod.URI);
        Project.BasePackage.AddDependency(xboxMod.URI);
        var script = _project.Add(new BehaviourGraph(), "COM_CRAB", 0x11, Project.Ps2Package);
        var modGraph = _project.Add(new BehaviourGraph(), "COM_MOD_CRAB", 0x13, mod);
        _project.Add(new BehaviourGraph(), "COM_XBOX_CRAB", 0x15, xboxMod);
        var added = AddTo(Project.Ps2Package, InstanceAt(Beach), "Crab 0", 0);

        Assert.Same(modGraph, Assets.FindByName<BehaviourGraph>(script, "COM_MOD_CRAB"));
        Assert.Same(modGraph, Assets.FindByName<BehaviourGraph>(added, "COM_MOD_CRAB"));
        // Of their own version
        Assert.Null(Assets.FindByName<BehaviourGraph>(script, "COM_XBOX_CRAB"));
        Assert.DoesNotContain(Assets.GetAssetsInScopeOf<BehaviourGraph>(script), graph => graph.InvariantName == "COM_XBOX_CRAB");

        // In legacy mode the game's script without an override is written in place, where it names what its package depends on
        Project.LegacyMode = true;
        Assert.Null(Assets.FindByName<BehaviourGraph>(script, "COM_MOD_CRAB"));
        Assert.Same(modGraph, Assets.FindByName<BehaviourGraph>(added, "COM_MOD_CRAB"));
    }

    // What the project makes has its package's ID as its variation, which the game's assets don't have
    [Fact]
    public void WhatTheProjectMadeIsFoundByTheGamesAssets()
    {
        var variation = Project.BasePackage.ID.ToString();
        var shell = _project.Add(new GameObject { Variation = variation }, "SHELL", 0x40, Project.BasePackage);
        var graph = _project.Add(new BehaviourGraph { Variation = variation }, "COM_SHELL", 0x41, Project.BasePackage);
        var retail = _project.Add(InstanceAt(Beach), "Crab 0", 0, Project.Ps2Package);
        var script = _project.Add(new BehaviourGraph(), "COM_CRAB", 0x11, Project.Ps2Package);

        Assert.Equal(shell.URI, Assets.GetUriByTwinId<GameObject>(retail, 0x40));
        Assert.Same(graph, Assets.FindByName<BehaviourGraph>(script, "COM_SHELL"));
    }

    // A mod's graph of a game graph's name takes the game's one's place in the scripts of what depends on the mod, as it did while the
    // variation of what the project makes made it a variant, in legacy mode too; the game's scripts keep naming the game's graph
    [Fact]
    public void AModsGraphOfAGamesGraphsNameIsTheOneItsDependentsName()
    {
        var variation = Project.BasePackage.ID.ToString();
        var mod = AddPackage("Mod", Project.Ps2Package);
        Project.BasePackage.AddDependency(mod.URI);
        var retail = _project.Add(new BehaviourGraph(), "COM_CRAB", 0x11, Project.Ps2Package);
        var modCrab = _project.Add(new BehaviourGraph { Variation = variation }, "COM_CRAB", 0x13, mod);
        var script = _project.Add(new BehaviourGraph { Variation = variation }, "COM_SCRIPT", 0x15, Project.BasePackage);
        var gameScript = _project.Add(new BehaviourGraph(), "COM_GAME", 0x17, Project.Ps2Package);

        foreach (var legacy in new[] { true, false })
        {
            Project.LegacyMode = legacy;
            Assert.Same(modCrab, Assets.FindByName<BehaviourGraph>(script, "COM_CRAB"));
            Assert.Equal([modCrab], Assets.GetAssetsInScopeOf<BehaviourGraph>(script).Where(graph => graph.InvariantName == "COM_CRAB"));
            Assert.Same(retail, Assets.FindByName<BehaviourGraph>(gameScript, "COM_CRAB"));
        }
    }

    // In legacy mode the game's packages are written in place, what the project makes there too: a graph made there of a game graph's name
    // takes its place in the scripts made there, the game's scripts keep naming the game's own and find what only the project made
    [Fact]
    public void TheGamesScriptsNameTheGamesGraphOfANameTheProjectMadeInItsPackage()
    {
        Project.LegacyMode = true;
        var variation = Project.BasePackage.ID.ToString();
        var retail = _project.Add(new BehaviourGraph(), "COM_CRAB", 0x11, Project.Ps2Package);
        var made = _project.Add(new BehaviourGraph { Variation = variation }, "COM_CRAB", 0x13, Project.Ps2Package);
        var madeOnly = _project.Add(new BehaviourGraph { Variation = variation }, "COM_NEW", 0x15, Project.Ps2Package);
        var gameScript = _project.Add(new BehaviourGraph(), "COM_GAME", 0x17, Project.Ps2Package);
        var madeScript = _project.Add(new BehaviourGraph { Variation = variation }, "COM_MADE", 0x19, Project.Ps2Package);

        Assert.Same(retail, Assets.FindByName<BehaviourGraph>(gameScript, "COM_CRAB"));
        Assert.Same(made, Assets.FindByName<BehaviourGraph>(madeScript, "COM_CRAB"));
        Assert.Same(madeOnly, Assets.FindByName<BehaviourGraph>(gameScript, "COM_NEW"));
    }

    // What's kept in the project's package sees the project's package and what it depends on but the game's packages: the global packages'
    // scripts the project overrides and what it adds to the default chunk name their own graphs and the mods', not the levels'
    [Fact]
    public void TheGlobalPackagesScriptsTheProjectOverridesNameNoLevelsGraph()
    {
        var mod = AddPackage("Mod", Project.Ps2Package);
        Project.BasePackage.AddDependency(mod.URI);
        var script = _project.Add(new BehaviourGraph(), "COM_GLOBAL", 0x11, Project.GlobalPackagePS2);
        _project.Add(new BehaviourGraph(), "COM_LEVEL_ONLY", 0x13, Project.Ps2Package);
        var modGraph = _project.Add(new BehaviourGraph(), "COM_MOD_CRAB", 0x15, mod);
        var added = AddTo(Project.GlobalPackagePS2, InstanceAt("default"), "Crab 0", 0);

        foreach (var requester in new IAsset[] { script, added })
        {
            Assert.Null(Assets.FindByName<BehaviourGraph>(requester, "COM_LEVEL_ONLY"));
            Assert.DoesNotContain(Assets.GetAssetsInScopeOf<BehaviourGraph>(requester), graph => graph.InvariantName == "COM_LEVEL_ONLY");
            Assert.Same(modGraph, Assets.FindByName<BehaviourGraph>(requester, "COM_MOD_CRAB"));
        }
    }

    // A chunk's links take what it lists of its path: what the project added to a game's chunk and not what it took out of it
    [Fact]
    public void AGamesChunksLinksTakeWhatItListsWhatTheProjectAddedIncluded()
    {
        var chunk = AddChunk(Project.Ps2Package);
        var kept = _project.Add(InstanceAt(Beach), "Crab 0", 0, Project.Ps2Package);
        var takenOut = _project.Add(InstanceAt(Beach), "Crab 1", 1, Project.Ps2Package);
        var added = AddTo(Project.Ps2Package, InstanceAt(Beach), "Crab 2", 2);
        chunk.ChunkResources = [kept.URI, added.URI];
        var rule = FieldRule.For(typeof(ObjectInstanceData), typeof(ObjectInstanceData).GetProperty(nameof(ObjectInstanceData.Instances))!);

        var offered = rule.Candidates(HolderContext.Of(kept));
        Assert.Contains(added.URI, offered);
        Assert.Contains(kept.URI, offered);
        Assert.DoesNotContain(takenOut.URI, offered);
        Assert.Equal(offered, rule.Candidates(HolderContext.Of(added)));
        Assert.Equal(LinkChecks.Scope, rule.WhyNot(HolderContext.Of(kept), takenOut.URI)!.Check);
    }

    // The game's assets' values go into the project's overrides, kept in the project's package: that's the package a link's asset has to
    // be of or depend on, never a read-only one. Their version is still their own
    [Fact]
    public void TheGamesAssetsLinksAreKeptByTheProjectsPackage()
    {
        var mod = AddPackage("Mod", Project.Ps2Package);
        var shell = _project.Add(new GameObject(), "SHELL", 0x40, mod);
        var crab = _project.Add(new GameObject(), "CRAB", 0x10, Project.Ps2Package);
        var objects = new FieldRule { Kind = typeof(GameObject) };

        var context = HolderContext.Of(crab);
        Assert.Same(Project.BasePackage, context.KeepingPackage);
        var refusal = objects.WhyNot(context, shell.URI)!;
        Assert.Equal(LinkChecks.Dependency, refusal.Check);
        Assert.Equal("Test doesn't depend on Mod", refusal.Reason);
        Assert.Same(Project.BasePackage, refusal.Keeping);
        Assert.Same(mod, refusal.Dependency);
        Project.BasePackage.AddDependency(mod.URI);
        Assert.Null(objects.WhyNot(context, shell.URI));

        // The project's package is the PS2 version's, an Xbox object's override takes the Xbox version's objects
        var xboxCrab = _project.Add(new GameObject(), "CRAB", 0x10, Project.XboxPackage);
        var xboxShell = _project.Add(new GameObject(), "SHELL", 0x40, Project.XboxPackage);
        Assert.Null(objects.WhyNot(HolderContext.Of(xboxCrab), xboxShell.URI, LinkChecks.Version));
        Assert.Equal(LinkChecks.Version, objects.WhyNot(HolderContext.Of(xboxCrab), shell.URI, LinkChecks.Version)!.Check);

        // In legacy mode the game's object is written in place, its package keeps its links
        Project.LegacyMode = true;
        Assert.Same(Project.Ps2Package, HolderContext.Of(crab).KeepingPackage);
    }
}
