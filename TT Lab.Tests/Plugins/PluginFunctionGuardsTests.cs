using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Instance;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Commands;
using TT_Lab.Plugins;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.Tests.Plugins;

// What a plugin's function a registry calls throws costs only what that function gives, logged once naming the plugin and the function: an
// attribute's applier and the parameter it gives, a linked field's change, a read rule, a command's AppliesTo, header, enabled state and
// check mark (its work's failure is logged every time it runs). TT Lab's own are warned about every time, as before. The plugins are made up
// (a PluginInfo whose entry point the test stands for), so every one has an ID of its own: what was told stays told for the process
[Collection(ProjectCollection.Name)]
public sealed class PluginFunctionGuardsTests : IDisposable
{
    private readonly TestProject _project = new();
    private readonly List<PluginInfo> _plugins = [];
    private readonly List<(string Line, Log.LogType Type)> _lines = [];

    public PluginFunctionGuardsTests()
    {
        Log.LineWritten += Listen;
    }

    public void Dispose()
    {
        Log.LineWritten -= Listen;
        foreach (var plugin in _plugins)
        {
            ExtensionLedger.Revoke(plugin);
        }

        _project.Dispose();
    }

    private void Listen(string line, Log.LogType type)
    {
        lock (_lines)
        {
            _lines.Add((line, type));
        }
    }

    private PluginInfo Plugin(string id)
    {
        var plugin = new PluginInfo(id, "Broken", "1.0.0", 1, string.Empty, PluginSource.Installed);
        _plugins.Add(plugin);
        return plugin;
    }

    // The errors naming the plugin, from its name on (a line starts with its type and time)
    private List<string> Told(PluginInfo plugin)
    {
        lock (_lines)
        {
            return _lines.Where(line => line.Type == Log.LogType.Error && line.Line.Contains(plugin.ToString()))
                .Select(line => line.Line[line.Line.IndexOf(plugin.ToString(), StringComparison.Ordinal)..]).ToList();
        }
    }

    public sealed class Owner
    {
        [Editable] public int Source { get; set; }

        [Editable] public int Follower { get; set; }

        [Editable] public int Shown { get; set; }
    }

    private sealed class Throws : IFieldChange
    {
        public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
        {
            listeningNode.SetValue(1);
            throw new InvalidOperationException("No following today");
        }

        public void Linked(PropertyNode listeningNode, PropertyNode changedNode) => throw new InvalidOperationException("No linking today");
    }

    private sealed class ThrowingFields : LinkedFieldSet<Owner>
    {
        public ThrowingFields()
        {
            Link(nameof(Owner.Follower), nameof(Owner.Source), new Throws());
        }
    }

    private sealed class ThrowingRule : ReadRule<Owner>
    {
        protected override bool IsRead(Owner owner) => throw new InvalidOperationException("No reading today");
    }

    private sealed class AppliedAttribute : EditorParamWrapperBaseAttribute;

    private sealed class CaptionAttribute : EditorParamWrapperBaseAttribute;

    private static PropertyGraph GraphOf(object value)
    {
        var tracker = new PropertyGraphTracker();
        return new PropertyGraph(PropertyGraphBuilder.BuildNode(value, null, "Root", tracker), tracker);
    }

    [AvaloniaFact]
    public void APluginsApplierAndParameterThatThrowLeaveTheEditorAsItWas()
    {
        var path = _project.Add(new AiPath { Chunk = "default", LayoutID = 6 }, "AI Path");
        path.SetData(new AiPathData(path));
        var document = new DocumentViewModel(path);
        document.Initialize();
        var node = document.PropertyGraph.Find("Root.AssetData.Flags")!;
        var editor = EditorDescRegistry.GetDesc(document, node).Construct();
        var plugin = Plugin("tests.brokenapplier");
        using (ExtensionLedger.EnterScope(plugin))
        {
            EditorAttributeAppliers.Register<AppliedAttribute>((_, shown) =>
            {
                shown.Caption = "Half applied";
                throw new InvalidOperationException("No applying today");
            });
            EditorAttributeAppliers.RegisterParameter<CaptionAttribute>("tests.brokenapplier/caption", _ => throw new InvalidOperationException("No caption today"));
        }

        EditorAttributeAppliers.Apply(new AppliedAttribute(), editor);
        EditorAttributeAppliers.Apply(new AppliedAttribute(), editor);
        var metadata = node.Metadata! with { EditorParamWrappers = [new CaptionAttribute()] };
        var parameters = EditorAttributeAppliers.ParametersOf(metadata);
        EditorAttributeAppliers.ParametersOf(metadata);

        // What it did before it threw stays done, the parameter isn't given
        Assert.Equal("Half applied", editor.Caption);
        Assert.Same(metadata.EditorParams, parameters);
        Assert.Equal(["Broken (tests.brokenapplier 1.0.0): what AppliedAttribute does to an editor failed: No applying today",
            "Broken (tests.brokenapplier 1.0.0): the tests.brokenapplier/caption CaptionAttribute gives failed: No caption today"], Told(plugin));
        document.Close();
    }

    [Fact]
    public void APluginsLinkedFieldThatThrowsLeavesTheEditStanding()
    {
        var plugin = Plugin("tests.brokenlink");
        using (ExtensionLedger.EnterScope(plugin))
        {
            LinkedFields.Register(new ThrowingFields());
        }

        var owner = new Owner();
        var graph = GraphOf(owner);
        graph.Find("Root.Source")!.SetValue(5);
        graph.Find("Root.Source")!.SetValue(6);

        // The edit stands, and what the change did before it threw
        Assert.Equal(6, owner.Source);
        Assert.Equal(1, owner.Follower);
        Assert.Equal(["Broken (tests.brokenlink 1.0.0): Throws's Linked failed: No linking today",
            "Broken (tests.brokenlink 1.0.0): Throws's DataChanged failed: No following today"], Told(plugin));

        // Taken back with its plugin
        ExtensionLedger.Revoke(plugin);
        Assert.Empty(DocumentMetadataCache.Get<Owner>().Properties.Single(property => property.PropertyInfo.Name == nameof(Owner.Follower)).FieldReactors);
    }

    [Fact]
    public void APluginsReadRuleThatThrowsLeavesTheFieldAsItWas()
    {
        var plugin = Plugin("tests.brokenrule");
        var graph = GraphOf(new Owner());
        var shown = graph.Find("Root.Shown")!;
        var source = graph.Find("Root.Source")!;
        var rule = new ReadRuleChange(new ThrowingRule(), plugin);

        rule.Linked(shown, source);
        shown.IsReadOnly = true;
        rule.DataChanged(shown, source);

        Assert.True(shown.IsReadOnly);
        Assert.Equal(["Broken (tests.brokenrule 1.0.0): the read rule ThrowingRule failed: No reading today"], Told(plugin));

        // A rule of no plugin's assembly is TT Lab's: what it throws isn't caught
        Assert.Throws<InvalidOperationException>(() => new ReadRuleChange(new ThrowingRule()).DataChanged(shown, source));
    }

    [AvaloniaFact]
    public void APluginsCommandFunctionsThatThrowCostTheirOwnEntry()
    {
        var plugin = Plugin("tests.brokencommand");
        using (ExtensionLedger.EnterScope(plugin))
        {
            AssetCommands.Add(new AssetCommand("tests.brokencommand/hidden", "Never offered")
            {
                AppliesTo = _ => throw new InvalidOperationException("No applying today"),
                Run = _ => Task.CompletedTask,
            });
            AssetCommands.Add(new AssetCommand("tests.brokencommand/gray", "Grayed out")
            {
                HeaderOf = _ => throw new InvalidOperationException("No header today"),
                WhyDisabled = _ => throw new InvalidOperationException("No answer today"),
                IsChecked = _ => throw new InvalidOperationException("No check today"),
                Run = _ => Task.CompletedTask,
            });
            AssetCommands.Add(new AssetCommand("tests.brokencommand/run", "Runs badly") { Run = _ => throw new InvalidOperationException("No running today") });
        }

        // TT Lab's own, warned about every time
        AssetCommands.Add(new AssetCommand("tests.ttlabcommand", "TT Lab's broken one") { AppliesTo = _ => throw new InvalidOperationException("Not today"), Run = _ => Task.CompletedTask });
        try
        {
            var crate = _project.Add(new GameObject(), "Crate");
            crate.SetData(new GameObjectData(crate) { Name = "Crate" });
            var context = new AssetCommandContext(crate, AssetCommandPlaces.ProjectTree);
            for (var i = 0; i < 2; i++)
            {
                var items = AssetCommands.MenuItemsFor(context);
                Assert.DoesNotContain(items, item => Equals(item.Header, "Never offered") || Equals(item.Header, "TT Lab's broken one"));
                var gray = items.Single(item => Equals(item.Header, "Grayed out"));
                Assert.False(gray.IsEnabled);
                Assert.False(gray.IsChecked);
                items.Single(item => Equals(item.Header, "Runs badly")).Command!.Execute(null);
            }

            Assert.Equal([
                "Broken (tests.brokencommand 1.0.0): Never offered's AppliesTo failed: No applying today",
                "Broken (tests.brokencommand 1.0.0): Grayed out's HeaderOf failed: No header today",
                "Broken (tests.brokencommand 1.0.0): Grayed out's WhyDisabled failed: No answer today",
                "Broken (tests.brokencommand 1.0.0): Grayed out's IsChecked failed: No check today",
                "Broken (tests.brokencommand 1.0.0): Runs badly failed: No running today",
                "Broken (tests.brokencommand 1.0.0): Runs badly failed: No running today",
            ], Told(plugin));
            lock (_lines)
            {
                Assert.Equal(2, _lines.Count(line => line.Type == Log.LogType.Warning && line.Line.EndsWith(": Asking whether TT Lab's broken one applies to Crate failed: Not today")));
            }
        }
        finally
        {
            AssetCommands.Remove("tests.ttlabcommand");
        }
    }
}
