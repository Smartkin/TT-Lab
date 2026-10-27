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

// The public surface of TT Lab.Core, TT Lab and TwinTech is the plugin API (the plugins design's section 8): a line per type a plugin sees and per
// member of it it sees, in PublicSurface/<assembly>.PublicSurface.txt under the plugin API's numbers, which changing the surface changes
// (UPDATE_SNAPSHOTS=1 writes them again). A type of TT Lab.Core or TT Lab is public when it's an extension point or a plugin meets it through one
// (ExtensionPoints), its members when plugins use them. Once a release ships, the lead copies the snapshots to
// <assembly>.PublicSurface.Shipped.txt: a surface other than the shipped one then needs the plugin API moved on the way its section 3 says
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

    // Against the release's surface: one past its version for any change, every part's oldest for a member of the core or TwinTech removed or
    // changed, the editor part's for one of TT Lab's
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
        var changes = released.Select(surface => (surface.Name, Change: Compare(surface.Lines.Skip(1), Snapshot(surface.Name).Skip(1)))).ToList();

        var expected = ApiAfter(numbers[0], changes);
        Assert.True(expected == (PluginApi.Version, PluginApi.OldestCore, PluginApi.OldestEditor),
            $"The surface changed since the release ({Describe(changes)}): PluginApi has to be Version {expected.Version}, OldestCore {expected.OldestCore}, " +
            $"OldestEditor {expected.OldestEditor}, it's {PluginApi.Version}, {PluginApi.OldestCore}, {PluginApi.OldestEditor}");
    }

    [Fact]
    public void TheBumpRulesAreSectionThrees()
    {
        var shipped = (Version: 4, OldestCore: 2, OldestEditor: 3);
        (string, (bool Added, bool Removed)) Change(string name, bool added, bool removed) => (name, (added, removed));

        Assert.Equal(shipped, ApiAfter(shipped, [Change("TT Lab.Core", false, false), Change("TT Lab", false, false), Change("TwinTech", false, false)]));
        Assert.Equal((5, 2, 3), ApiAfter(shipped, [Change("TT Lab.Core", true, false), Change("TT Lab", true, false), Change("TwinTech", false, false)]));
        Assert.Equal((5, 2, 5), ApiAfter(shipped, [Change("TT Lab.Core", true, false), Change("TT Lab", false, true), Change("TwinTech", false, false)]));
        Assert.Equal((5, 5, 5), ApiAfter(shipped, [Change("TT Lab.Core", false, true), Change("TT Lab", false, false), Change("TwinTech", false, false)]));
        Assert.Equal((5, 5, 5), ApiAfter(shipped, [Change("TT Lab.Core", false, false), Change("TT Lab", true, true), Change("TwinTech", false, true)]));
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

    internal static (int Version, int OldestCore, int OldestEditor) ApiAfter((int Version, int OldestCore, int OldestEditor) shipped,
        IReadOnlyList<(string Name, (bool Added, bool Removed) Change)> changes)
    {
        if (!changes.Any(change => change.Change.Added || change.Change.Removed))
        {
            return shipped;
        }

        var version = shipped.Version + 1;
        var coreBreaks = changes.Any(change => change.Change.Removed && change.Name != "TT Lab");
        var editorBreaks = coreBreaks || changes.Any(change => change.Change.Removed && change.Name == "TT Lab");
        return (version, coreBreaks ? version : shipped.OldestCore, editorBreaks ? version : shipped.OldestEditor);
    }

    // A changed member's line is the old one removed and the new one added
    private static (bool Added, bool Removed) Compare(IEnumerable<string> shipped, IEnumerable<string> now)
    {
        var before = shipped.ToHashSet(StringComparer.Ordinal);
        var after = now.ToHashSet(StringComparer.Ordinal);
        return (after.Except(before).Any(), before.Except(after).Any());
    }

    private static string Describe(IEnumerable<(string Name, (bool Added, bool Removed) Change)> changes) =>
        string.Join(", ", changes.Where(change => change.Change.Added || change.Change.Removed)
            .Select(change => $"{change.Name} {(change.Change.Removed ? "removed or changed members" : "added members")}"));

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
