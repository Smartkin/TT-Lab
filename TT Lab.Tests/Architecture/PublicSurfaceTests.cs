using System.Reflection;
using System.Text.RegularExpressions;
using TT_Lab.AssetData;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Assets.Importing;
using TT_Lab.Assets.Raw;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Commands;
using TT_Lab.Plugins;
using TT_Lab.Project;
using TT_Lab.Project.Build;
using TT_Lab.Project.Links;
using TT_Lab.Rendering.Providers;
using TT_Lab.Util;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.ViewModels.Panels;
using TT_Lab.ViewModels.ResourceTree;
using TT_Lab.Views.Editors;
using Twinsanity.TwinsanityInterchange.Interfaces;

namespace TT_Lab.Tests.Architecture;

// The public surface of TT Lab.Core, TT Lab and TwinTech is the plugin API (the plugins design's section 8): a line per type a plugin sees, per
// member of it it sees and per type it can derive from or implement, in PublicSurface/<assembly>.PublicSurface.txt under the plugin API's
// numbers, which changing the surface changes (UPDATE_SNAPSHOTS=1 writes them again). A type of TT Lab.Core or TT Lab is public when it's an
// extension point or a plugin meets it through one (ExtensionPoints), its members when plugins use them. Once a release ships, the lead copies
// the snapshots to <assembly>.PublicSurface.Shipped.txt: a surface other than the shipped one then needs the plugin API moved on at least the
// way its section 3 says
public sealed class PublicSurfaceTests
{
    private const string Folder = "PublicSurface";
    private static readonly Regex Header = new(@"^# Plugin API (\d+), oldest core part (\d+), oldest editor part (\d+)$");

    // Where a plugin starts from: the parts' entries and contexts, every registry, what plugins derive from and implement, the attributes and
    // keys data uses, and the asset model's and the project's ways in. The rest of the surface is what these lead to
    private static readonly Type[] ExtensionPoints =
    [
        // The core part's
        typeof(ICorePlugin), typeof(PluginApi), typeof(ProjectContext), typeof(AssetManager), typeof(Log), typeof(TypeKeys), typeof(EmbeddedFiles),
        typeof(BuildSteps), typeof(BuildStep), typeof(ChunkSlots), typeof(AssetImporters), typeof(AssetImporter), typeof(AssetExporters),
        typeof(AssetExporter), typeof(RawItemFormats), typeof(RawItemFormat), typeof(LinkExtractors), typeof(ILinkExtractor), typeof(ILinkRewriter),
        typeof(SerializableAsset), typeof(AbstractAssetData), typeof(Project.Project), typeof(ReadRule<>),
        typeof(EditableAttribute), typeof(EditorParamAttribute), typeof(EditorKeys), typeof(EditorParams), typeof(LinkScope), typeof(ReadWhenAttribute),
        typeof(ReferencesAssetsAttribute), typeof(OnReferenceDeletedAttribute), typeof(SupportsViewportAttribute), typeof(OverrideListAttribute),
        typeof(NoChunkOverridesAttribute), typeof(TypeKeyAliasAttribute), typeof(EditorParamWrapperBaseAttribute), typeof(EditorCaptionInAttribute),
        typeof(EditorCollectionItemPrefixAttribute), typeof(EditorHiddenAttribute), typeof(EditorHiddenInAttribute), typeof(EditorHiddenWhenAttribute),
        typeof(EditorReadOnlyAttribute),
        // The editor part's
        typeof(IEditorPlugin), typeof(ShellMenus), typeof(AssetCommands), typeof(ViewportCommands), typeof(PropertyCommands), typeof(DockPanels),
        typeof(ViewportVisuals), typeof(ViewportObjectProviders), typeof(ViewportObjectProvider<>), typeof(ResourceTreeRows), typeof(AssetIcons),
        typeof(AssetCreationEntries), typeof(EditorDescRegistry), typeof(EditorDesc), typeof(EditorAttributeAppliers), typeof(DocumentDataViewModel<>),
        typeof(DocumentBaseView<>), typeof(LinkedFieldSet<>), typeof(ForeignPropertyAttributes), typeof(EnumMembers), typeof(DocumentMetadataCache),
        typeof(IFieldChange), typeof(EditorLinkedFieldAttribute), typeof(IPositionConverter), typeof(IRotationConverter), typeof(ITransformConverter),
        typeof(IViewportTransformTarget),
    ];

    private static readonly (string Name, Assembly Assembly)[] Surfaces =
    [
        ("TT Lab.Core", typeof(ProjectContext).Assembly),
        ("TT Lab", typeof(ShellMenus).Assembly),
        ("TwinTech", typeof(ITwinItem).Assembly),
    ];

    // Plugins/API.md's surfaces, the plugin API's own (TwinTech counts as the core's, its formats are public as a whole), with who may use them
    private static readonly (string Name, Assembly Assembly, string Part)[] ReferenceSurfaces =
    [
        ("TT Lab.Core", typeof(ProjectContext).Assembly, "core and editor parts"),
        ("TT Lab", typeof(ShellMenus).Assembly, "editor parts only"),
    ];

    public static TheoryData<string> Assemblies => new(Surfaces.Select(surface => surface.Name));

    [Theory]
    [MemberData(nameof(Assemblies))]
    public void ThePublicSurfaceIsTheSnapshots(string name)
    {
        var lines = Snapshot(name);
        var path = PathOf($"{name}.PublicSurface.txt");
        if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1")
        {
            File.WriteAllText(path, string.Join("\n", lines) + "\n");
        }

        var expected = Read(path);
        if (expected.SequenceEqual(lines))
        {
            return;
        }

        var missing = expected.Except(lines).ToList();
        var added = lines.Except(expected).ToList();
        Assert.Fail($"{name}'s public surface isn't the snapshot's ({Folder}/{name}.PublicSurface.txt, UPDATE_SNAPSHOTS=1 writes it again; the plugin API is " +
                    $"what's public, see the plugins design's section 8)\nOnly in the snapshot ({missing.Count}):\n{string.Join("\n", missing.Take(30))}\n" +
                    $"Only now ({added.Count}):\n{string.Join("\n", added.Take(30))}");
    }

    // Plugins/API.md is what the surfaces and their documentation make: every public type and member with its summary, which the compiler's
    // documentation of TT Lab.Core and TT Lab has for every one (CS1591 an error), so a summary not found is this test's own failing
    [Fact]
    public void TheApiReferenceIsTheSurfacesWithTheirSummaries()
    {
        var text = ApiReference.Of(ReferenceSurfaces, (PluginApi.Version, PluginApi.OldestCore, PluginApi.OldestEditor), out var undocumented);
        Assert.True(undocumented.Count == 0, $"No summary found of {undocumented.Count} lines of the surfaces:\n{string.Join("\n", undocumented.Take(30))}");

        var path = RepositoryPath("Plugins", "API.md");
        if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1")
        {
            File.WriteAllText(path, text);
        }

        var expected = Read(path);
        var lines = text.TrimEnd('\n').Split('\n').ToList();
        var first = expected.Zip(lines).TakeWhile(pair => pair.First == pair.Second).Count();
        Assert.True(expected.SequenceEqual(lines), $"Plugins/API.md isn't what the public surface and its documentation make (UPDATE_SNAPSHOTS=1 writes it again): " +
                                                   $"line {first + 1} is\n{expected.ElementAtOrDefault(first)}\nand would be\n{lines.ElementAtOrDefault(first)}");
    }

    // Against the release's surface: one past its version for any change, every part's oldest for a change of the core's or TwinTech's that breaks
    // the plugins built before (a member removed or changed, an abstract one added to a type they derive from, a type they derived from that
    // they can't any more), the editor part's for one of TT Lab's; at least those, since an update of a framework the editor part builds
    // against can move its oldest without a line changing
    [Fact]
    public void ThePluginApiFollowsTheShippedSurface()
    {
        var shipped = Surfaces.Select(surface => (surface.Name, Path: PathOf($"{surface.Name}.PublicSurface.Shipped.txt"))).ToList();
        var present = shipped.Where(surface => File.Exists(surface.Path)).ToList();
        if (present.Count == 0)
        {
            // No release shipped yet
            return;
        }

        Assert.True(present.Count == shipped.Count, $"The shipped surfaces are all three or none: {string.Join(", ", shipped.Where(surface => !File.Exists(surface.Path)).Select(surface => surface.Name))} missing");
        var released = present.Select(surface => (surface.Name, Lines: Read(surface.Path))).ToList();
        var numbers = released.Select(surface => ApiOf(surface.Lines[0], surface.Name)).Distinct().ToList();
        Assert.True(numbers.Count == 1, "The shipped surfaces say different plugin APIs");
        var changes = ChangesSince(released);

        var least = ApiAfter(numbers[0], changes);
        var why = WhyNotFollowing(numbers[0], least, (PluginApi.Version, PluginApi.OldestCore, PluginApi.OldestEditor));
        Assert.True(why == null, $"Since the release ({Describe(changes)}) PluginApi needs at least Version {least.Version}, OldestCore {least.OldestCore}, " +
                                 $"OldestEditor {least.OldestEditor}, it's {PluginApi.Version}, {PluginApi.OldestCore}, {PluginApi.OldestEditor}: {why}");
    }

    // The check on the real surfaces, the snapshots standing in for the release: unchanged, they demand nothing; BuildStep's Id added since a
    // release that let plugins derive from BuildStep breaks them, since one that didn't it's an addition; IAsset's members only TT Lab sees
    // added since a release that let plugins implement it took its derivation line away
    [Fact]
    public void TheRealSurfacesChangedSinceAReleaseDemandWhatTheyBreak()
    {
        var snapshots = Surfaces.Select(surface => (surface.Name, Lines: Read(PathOf($"{surface.Name}.PublicSurface.txt")))).ToList();
        List<(string Name, List<string> Lines)> Released(Func<List<string>, IEnumerable<string>> core) =>
            snapshots.Select(surface => (surface.Name, surface.Name == "TT Lab.Core" ? core(surface.Lines).ToList() : surface.Lines)).ToList();
        var api = (PluginApi.Version, PluginApi.OldestCore, PluginApi.OldestEditor);
        var next = PluginApi.Version + 1;
        const string id = "public abstract string TT_Lab.Project.Build.BuildStep.Id { get; }";
        var derivesFromBuildSteps = PublicSurface.DerivationLine(typeof(BuildStep));
        var core = snapshots.Single(surface => surface.Name == "TT Lab.Core").Lines;
        Assert.Contains(id, core);
        Assert.Contains(derivesFromBuildSteps, core);

        Assert.Equal(api, ApiAfter(api, ChangesSince(Released(lines => lines))));
        Assert.Equal((next, next, next), ApiAfter(api, ChangesSince(Released(lines => lines.Where(line => line != id)))));
        Assert.Equal((next, PluginApi.OldestCore, PluginApi.OldestEditor),
            ApiAfter(api, ChangesSince(Released(lines => lines.Where(line => line != id && line != derivesFromBuildSteps)))));
        Assert.Equal((next, next, next), ApiAfter(api, ChangesSince(Released(lines => lines.Append(PublicSurface.DerivationLine(typeof(IAsset)))))));
    }

    [Fact]
    public void TheBumpRulesAreSectionThrees()
    {
        var shipped = (Version: 4, OldestCore: 2, OldestEditor: 3);
        (string, SurfaceChange) Change(string name, bool added, bool breaks) =>
            (name, new SurfaceChange(added ? ["added"] : [], [], breaks ? ["added abstract"] : []));
        (string, SurfaceChange) Removal(string name) => (name, new SurfaceChange([], ["removed"], []));

        Assert.Equal(shipped, ApiAfter(shipped, [Change("TT Lab.Core", false, false), Change("TT Lab", false, false), Change("TwinTech", false, false)]));
        Assert.Equal((5, 2, 3), ApiAfter(shipped, [Change("TT Lab.Core", true, false), Change("TT Lab", true, false), Change("TwinTech", false, false)]));
        Assert.Equal((5, 2, 5), ApiAfter(shipped, [Change("TT Lab.Core", true, false), Removal("TT Lab"), Change("TwinTech", false, false)]));
        Assert.Equal((5, 2, 5), ApiAfter(shipped, [Change("TT Lab.Core", true, false), Change("TT Lab", true, true), Change("TwinTech", false, false)]));
        Assert.Equal((5, 5, 5), ApiAfter(shipped, [Removal("TT Lab.Core"), Change("TT Lab", false, false), Change("TwinTech", false, false)]));
        Assert.Equal((5, 5, 5), ApiAfter(shipped, [Change("TT Lab.Core", false, false), Change("TT Lab", true, false), Change("TwinTech", true, true)]));
        Assert.Equal((5, 5, 5), ApiAfter(shipped, [Change("TT Lab.Core", true, true), Removal("TT Lab"), Removal("TwinTech")]));
    }

    // What the changes demand is the least the plugin API can be: each number at least that, the version at most one past the release's, an
    // oldest the release's or moved to the new version (a framework update that isn't binary compatible moves the editor part's without a line
    // changing, never without the version), the editor part's never below the core's (editor parts build against the core too)
    [Fact]
    public void ThePluginApiIsAtLeastWhatTheChangesDemand()
    {
        var shipped = (Version: 4, OldestCore: 2, OldestEditor: 3);

        Assert.Null(WhyNotFollowing(shipped, shipped, shipped));
        Assert.Null(WhyNotFollowing(shipped, shipped, (5, 2, 5)));
        Assert.Null(WhyNotFollowing(shipped, shipped, (5, 2, 3)));
        Assert.Null(WhyNotFollowing(shipped, (5, 2, 3), (5, 2, 5)));
        Assert.Null(WhyNotFollowing(shipped, (5, 2, 5), (5, 5, 5)));
        Assert.Contains("Version", WhyNotFollowing(shipped, (5, 2, 3), shipped));
        Assert.Contains("OldestEditor", WhyNotFollowing(shipped, (5, 2, 5), (5, 2, 3)));
        Assert.Contains("OldestCore", WhyNotFollowing(shipped, (5, 5, 5), (5, 2, 5)));
        Assert.Contains("one past", WhyNotFollowing(shipped, shipped, (6, 2, 3)));
        Assert.Contains("OldestEditor", WhyNotFollowing(shipped, shipped, (4, 2, 4)));
        Assert.Contains("OldestEditor", WhyNotFollowing(shipped, shipped, (5, 2, 4)));
        Assert.Contains("below", WhyNotFollowing(shipped, shipped, (5, 5, 3)));
    }

    // An abstract member added to a type plugins derive from, or a member without a body added to an interface they implement, breaks them like a
    // removed member; other additions don't, nor members added to a type they can't derive from or to a type the release didn't have
    [Fact]
    public void NewAbstractMembersOfTypesPluginsDeriveFromBreakThem()
    {
        Type[] types = [typeof(DerivedByPlugins), typeof(IImplementedByPlugins), typeof(MadeByTtLabAlone), typeof(IImplementedByTtLabAlone)];
        var now = types.SelectMany(PublicSurface.EntriesOf).ToList();
        Assert.Equal(new[] { PublicSurface.DerivationLine(typeof(DerivedByPlugins)), PublicSurface.DerivationLine(typeof(IImplementedByPlugins)) },
            now.Where(entry => entry.IsDerivation).Select(entry => entry.Line));
        SurfaceChange Against(List<string> release) => Compare(release, now, DerivableAt(release, types));
        SurfaceChange Adding(Type type, string member) => Against(now.Where(entry => entry.Type != type || entry.Member?.Name != member).Select(entry => entry.Line).ToList());

        var breaking = new[]
        {
            Adding(typeof(DerivedByPlugins), nameof(DerivedByPlugins.Abstract)), Adding(typeof(DerivedByPlugins), nameof(DerivedByPlugins.AbstractProperty)),
            Adding(typeof(DerivedByPlugins), nameof(DerivedByPlugins.AbstractEvent)), Adding(typeof(IImplementedByPlugins), nameof(IImplementedByPlugins.WithoutBody)),
            Adding(typeof(IImplementedByPlugins), nameof(IImplementedByPlugins.Property)), Adding(typeof(IImplementedByPlugins), "StaticAbstract"),
        };
        Assert.All(breaking, change => Assert.True(change is { Changed: true, Breaks: true, Removed.Count: 0, BreakingAdditions.Count: 1 }, string.Join("\n", change.Added)));
        var harmless = new[]
        {
            Adding(typeof(DerivedByPlugins), nameof(DerivedByPlugins.Virtual)), Adding(typeof(IImplementedByPlugins), nameof(IImplementedByPlugins.WithBody)),
            Adding(typeof(MadeByTtLabAlone), nameof(MadeByTtLabAlone.Abstract)), Adding(typeof(IImplementedByTtLabAlone), nameof(IImplementedByTtLabAlone.Visible)),
        };
        Assert.All(harmless, change => Assert.True(change is { Changed: true, Breaks: false, Added.Count: 1 }, string.Join("\n", change.Added)));

        var newType = Against(now.Where(entry => entry.Type != typeof(DerivedByPlugins)).Select(entry => entry.Line).ToList());
        Assert.True(newType is { Changed: true, Breaks: false } && newType.Added.Count == now.Count(entry => entry.Type == typeof(DerivedByPlugins)));
        var madeAbstract = Against(now.Select(entry => entry.Type == typeof(DerivedByPlugins) && entry.Member?.Name == nameof(DerivedByPlugins.Abstract)
            ? entry.Line.Replace(" abstract ", " virtual ") : entry.Line).ToList());
        Assert.True(madeAbstract is { Breaks: true, Removed.Count: 1 });

        // Judged by what the release let plugins do: a type they couldn't derive from then (its constructor TT Lab's alone) can get abstract
        // members along with the constructor they call
        var madeDerivable = Against(now.Where(entry => entry.Type != typeof(DerivedByPlugins) || entry.IsDeclaration ||
                                                       entry.Member is { Name: nameof(DerivedByPlugins.Virtual) }).Select(entry => entry.Line).ToList());
        Assert.True(madeDerivable is { Changed: true, Breaks: false } && madeDerivable.Added.Contains(PublicSurface.DerivationLine(typeof(DerivedByPlugins))));
    }

    // An abstract member only TT Lab sees (internal, private protected, an interface's internal one, its own or inherited) takes away the
    // derivation line of a type plugins derived from or implemented, which breaks them like a removed member, and so does a member they see
    // added with it, though they can't derive from the type now
    [Fact]
    public void AnAbstractMemberOnlyTtLabSeesBreaksWhatDerives()
    {
        Type[] types =
        [
            typeof(GotAnAbstractMemberOnlyTtLabSees), typeof(GotAPrivateProtectedAbstractMember), typeof(IImplementedByTtLabAlone),
            typeof(InheritsAnAbstractMemberOnlyTtLabSees), typeof(InheritsAPrivateProtectedAbstractMember),
        ];
        foreach (var type in types)
        {
            var now = PublicSurface.EntriesOf(type);
            Assert.DoesNotContain(now, entry => entry.IsDerivation);
            List<string> release = [..now.Select(entry => entry.Line), PublicSurface.DerivationLine(type)];
            var change = Compare(release, now, DerivableAt(release, [type]));
            Assert.True(change is { Breaks: true, Added.Count: 0 } && change.Removed.SequenceEqual([PublicSurface.DerivationLine(type)]), type.Name);
        }

        var both = PublicSurface.EntriesOf(typeof(GotAnAbstractMemberOnlyTtLabSees));
        List<string> before = [..both.Where(entry => entry.Member?.Name != nameof(GotAnAbstractMemberOnlyTtLabSees.Visible)).Select(entry => entry.Line),
            PublicSurface.DerivationLine(typeof(GotAnAbstractMemberOnlyTtLabSees))];
        var addedBoth = Compare(before, both, DerivableAt(before, [typeof(GotAnAbstractMemberOnlyTtLabSees)]));
        Assert.True(addedBoth is { Breaks: true, Removed.Count: 1, BreakingAdditions.Count: 1 } && addedBoth.BreakingAdditions[0].EndsWith(".Visible()"),
            string.Join("\n", addedBoth.BreakingAdditions));
    }

    // An abstract member added to a base class plugins can't derive from is one more of a class deriving from it that they can, unless that
    // class overrides it
    [Fact]
    public void AbstractMembersInheritedByTypesPluginsDeriveFromBreakThem()
    {
        Type[] types = [typeof(MadeByTtLabAlone), typeof(LeavesItsBasesMember), typeof(OverridesItsBasesMember)];
        var now = types.SelectMany(PublicSurface.EntriesOf).ToList();
        Assert.Equal(2, now.Count(entry => entry.IsDerivation));
        var release = now.Where(entry => entry.Member?.Name != nameof(MadeByTtLabAlone.Abstract)).Select(entry => entry.Line).ToList();

        var leaving = Compare(release, now, [typeof(LeavesItsBasesMember)]);
        Assert.True(leaving is { Breaks: true, BreakingAdditions.Count: 1 } && leaving.BreakingAdditions[0].Contains("MadeByTtLabAlone.Abstract()"),
            string.Join("\n", leaving.BreakingAdditions));
        Assert.True(Compare(release, now, [typeof(OverridesItsBasesMember)]) is { Changed: true, Breaks: false });
        Assert.True(Compare(release, now, DerivableAt(release, types)) is { Breaks: true, BreakingAdditions.Count: 1 });
    }

    // Made-up types of NewAbstractMembersOfTypesPluginsDeriveFromBreakThem: what plugins derive from and implement, and what they can't (a
    // constructor or a member only TT Lab sees)
    public abstract class DerivedByPlugins
    {
        protected DerivedByPlugins()
        {
        }

        public abstract int AbstractProperty { get; }

        public abstract event Action? AbstractEvent;

        public abstract void Abstract();

        public virtual void Virtual()
        {
        }
    }

    public interface IImplementedByPlugins
    {
        int Property { get; }

        static abstract void StaticAbstract();

        void WithoutBody();

        void WithBody()
        {
        }
    }

    public abstract class MadeByTtLabAlone
    {
        internal MadeByTtLabAlone()
        {
        }

        public abstract void Abstract();
    }

    public interface IImplementedByTtLabAlone
    {
        internal void Hidden();

        void Visible();
    }

    // Made-up types of AnAbstractMemberOnlyTtLabSeesBreaksWhatDerives and AbstractMembersInheritedByTypesPluginsDeriveFromBreakThem
    public abstract class GotAnAbstractMemberOnlyTtLabSees
    {
        protected GotAnAbstractMemberOnlyTtLabSees()
        {
        }

        public abstract void Visible();

        internal abstract void Hidden();
    }

    public abstract class GotAPrivateProtectedAbstractMember
    {
        protected GotAPrivateProtectedAbstractMember()
        {
        }

        private protected abstract void Hidden();
    }

    public abstract class InheritsAnAbstractMemberOnlyTtLabSees : GotAnAbstractMemberOnlyTtLabSees
    {
        protected InheritsAnAbstractMemberOnlyTtLabSees()
        {
        }
    }

    public abstract class InheritsAPrivateProtectedAbstractMember : GotAPrivateProtectedAbstractMember
    {
        protected InheritsAPrivateProtectedAbstractMember()
        {
        }
    }

    public abstract class LeavesItsBasesMember : MadeByTtLabAlone
    {
        protected LeavesItsBasesMember()
        {
        }
    }

    public class OverridesItsBasesMember : MadeByTtLabAlone
    {
        public override void Abstract()
        {
        }
    }

    // The rule of the plugins design's section 8, the list of public types it gives: what's public of TT Lab.Core and TT Lab is an extension point
    // or met through one, and every extension point is public
    [Fact]
    public void EveryPublicTypeIsAnExtensionPointOrMetThroughOne()
    {
        var ours = Surfaces.Take(2).Select(surface => surface.Assembly).ToHashSet();
        Assert.All(ExtensionPoints, type => Assert.True(PublicSurface.IsSeen(type), $"{type} is an extension point, it's public"));
        var met = new HashSet<Type>();
        var pending = new Stack<Type>(ExtensionPoints);
        while (pending.TryPop(out var type))
        {
            if (!met.Add(type))
            {
                continue;
            }

            for (var outer = type.DeclaringType; outer != null; outer = outer.DeclaringType)
            {
                pending.Push(outer);
            }

            foreach (var next in PublicSurface.TypesMetThrough(type).Where(next => ours.Contains(next.Assembly)))
            {
                pending.Push(next);
            }
        }

        var unmet = ours.SelectMany(PublicSurface.SeenTypes).Where(type => !met.Contains(type)).Select(PublicSurface.NameOf).Order(StringComparer.Ordinal).ToList();
        Assert.True(unmet.Count == 0, $"Public types no extension point leads to, internal by the plugins design's section 8 (or an extension point " +
                                      $"of PublicSurfaceTests.ExtensionPoints): {string.Join(", ", unmet)}");
    }

    private static List<string> Snapshot(string name)
    {
        var assembly = Surfaces.Single(surface => surface.Name == name).Assembly;
        return [$"# Plugin API {PluginApi.Version}, oldest core part {PluginApi.OldestCore}, oldest editor part {PluginApi.OldestEditor}", ..PublicSurface.Of(assembly)];
    }

    private static List<SurfaceEntry> EntriesOf(string name) => PublicSurface.Entries(Surfaces.Single(surface => surface.Name == name).Assembly);

    // What changed of each surface since the release, its lines the plugin API's line first
    private static List<(string Name, SurfaceChange Change)> ChangesSince(IReadOnlyList<(string Name, List<string> Lines)> released)
    {
        var derivable = DerivableAt(released.SelectMany(surface => surface.Lines), Surfaces.SelectMany(surface => PublicSurface.SeenTypes(surface.Assembly)));
        return released.Select(surface => (surface.Name, Compare(surface.Lines.Skip(1), EntriesOf(surface.Name), derivable))).ToList();
    }

    // The least plugin API the changes since the release demand
    internal static (int Version, int OldestCore, int OldestEditor) ApiAfter((int Version, int OldestCore, int OldestEditor) shipped,
        IReadOnlyList<(string Name, SurfaceChange Change)> changes)
    {
        if (!changes.Any(change => change.Change.Changed))
        {
            return shipped;
        }

        var version = shipped.Version + 1;
        var coreBreaks = changes.Any(change => change.Change.Breaks && change.Name != "TT Lab");
        var editorBreaks = coreBreaks || changes.Any(change => change.Change.Breaks && change.Name == "TT Lab");
        return (version, coreBreaks ? version : shipped.OldestCore, editorBreaks ? version : shipped.OldestEditor);
    }

    // Why the plugin API doesn't follow from the release's and the least the changes demand, none when it does
    internal static string? WhyNotFollowing((int Version, int OldestCore, int OldestEditor) shipped, (int Version, int OldestCore, int OldestEditor) least,
        (int Version, int OldestCore, int OldestEditor) actual)
    {
        var problems = new List<string>();
        if (actual.Version < least.Version)
        {
            problems.Add($"Version is at least {least.Version}");
        }

        if (actual.Version > shipped.Version + 1)
        {
            problems.Add($"Version goes one past the release's {shipped.Version} at most");
        }

        foreach (var (name, released, demanded, now) in new[]
                 {
                     (nameof(PluginApi.OldestCore), shipped.OldestCore, least.OldestCore, actual.OldestCore),
                     (nameof(PluginApi.OldestEditor), shipped.OldestEditor, least.OldestEditor, actual.OldestEditor),
                 })
        {
            if (now < demanded)
            {
                problems.Add($"{name} is at least {demanded}");
            }
            else if (now != released && (now != actual.Version || actual.Version != shipped.Version + 1))
            {
                problems.Add($"{name} stays the release's {released} or moves to the new version, {shipped.Version + 1}");
            }
        }

        if (actual.OldestEditor < actual.OldestCore)
        {
            problems.Add("OldestEditor is never below OldestCore, editor parts build against the core too");
        }

        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    // A changed member's line is the old one removed and the new one added. An added member breaks the plugins built before when a type the
    // release let them derive from or implement (of any of the surfaces, DerivableAt) leaves it to them (PublicSurface.LeavesToPlugins): its
    // own type or one inheriting it. A type that let them and doesn't any more lost its derivation line, a removed line
    private static SurfaceChange Compare(IEnumerable<string> shipped, IReadOnlyList<SurfaceEntry> now, IReadOnlyCollection<Type> derivableAtRelease)
    {
        var before = shipped.ToHashSet(StringComparer.Ordinal);
        var after = now.Select(entry => entry.Line).ToHashSet(StringComparer.Ordinal);
        var added = now.Where(entry => !before.Contains(entry.Line)).ToList();
        var breaking = added.Where(entry => entry.Member != null && derivableAtRelease.Any(type => PublicSurface.LeavesToPlugins(type, entry.Type, entry.Member)));
        return new SurfaceChange(added.Select(entry => entry.Line).ToList(), before.Except(after).Order(StringComparer.Ordinal).ToList(),
            breaking.Select(entry => entry.Line).ToList());
    }

    // The types the release let plugins derive from or implement, of those there are now: the ones whose derivation lines it shipped
    private static List<Type> DerivableAt(IEnumerable<string> shipped, IEnumerable<Type> types)
    {
        var lines = shipped.ToHashSet(StringComparer.Ordinal);
        return types.Where(type => lines.Contains(PublicSurface.DerivationLine(type))).ToList();
    }

    private static string Describe(IEnumerable<(string Name, SurfaceChange Change)> changes)
    {
        static string Lines(int count) => count == 1 ? "1 line" : $"{count} lines";
        var described = changes.Where(change => change.Change.Changed).Select(change =>
            $"{change.Name}: {Lines(change.Change.Added.Count)} added, {change.Change.Removed.Count} removed or changed" +
            (change.Change.BreakingAdditions.Count == 0 ? string.Empty
                : $", breaking what derives from their types: {string.Join("; ", change.Change.BreakingAdditions.Take(5))}")).ToList();
        return described.Count == 0 ? "no line changed" : string.Join(", ", described);
    }

    private static (int Version, int OldestCore, int OldestEditor) ApiOf(string header, string name)
    {
        var match = Header.Match(header);
        Assert.True(match.Success, $"{name}'s shipped surface has no plugin API line first");
        return (int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value));
    }

    private static List<string> Read(string path) => File.ReadAllText(path).ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').ToList();

    private static string PathOf(string file) => RepositoryPath("TT Lab.Tests", "Architecture", Folder, file);

    private static string RepositoryPath(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "TT Lab.sln")))
        {
            directory = directory.Parent;
        }

        return Path.Combine([directory!.FullName, ..parts]);
    }
}

// What changed of a surface since the release: lines added and removed (a changed line is both), and the added lines that break the plugins
// built before (an abstract member a type they derive from leaves to them, an interface member without a body)
internal sealed record SurfaceChange(IReadOnlyList<string> Added, IReadOnlyList<string> Removed, IReadOnlyList<string> BreakingAdditions)
{
    public bool Changed => Added.Count > 0 || Removed.Count > 0;

    public bool Breaks => Removed.Count > 0 || BreakingAdditions.Count > 0;
}
