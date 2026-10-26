using System.Collections.Concurrent;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.Tests.Plugins;

// Whose a read rule or a linked field's change is goes by the load context its type is in (ExtensionLedger.PluginHolding): the test plugin's
// read rule its data names ([ReadWhen]) and the change its editor part gives a type of its core part ([EditorLinkedField] through
// ForeignPropertyAttributes), made while no entry point runs and told no owner, are its own: what they throw is logged naming it and leaves
// the field as it was
[Collection(PluginCollection.Name)]
public sealed class PluginRuleOwnersTests(LoadedEditorPlugin plugin)
{
    private static PropertyGraph GraphOf(object value)
    {
        var tracker = new PropertyGraphTracker();
        return new PropertyGraph(PropertyGraphBuilder.BuildNode(value, null, "Root", tracker), tracker);
    }

    private static List<string> ErrorsWhile(Action action)
    {
        var lines = new ConcurrentQueue<string>();
        void Listen(string line, Log.LogType type)
        {
            if (type == Log.LogType.Error)
            {
                lines.Enqueue(line);
            }
        }

        Log.LineWritten += Listen;
        try
        {
            action();
        }
        finally
        {
            Log.LineWritten -= Listen;
        }

        return lines.ToList();
    }

    [Fact]
    public void APluginsReadRuleIsItsOwn()
    {
        var graph = GraphOf(Activator.CreateInstance(plugin.CoreType("TestNoteData"))!);
        var shade = graph.Find("Root.Shade")!;
        var text = graph.Find("Root.Text")!;
        Assert.True(shade.IsReadOnly);
        text.SetValue("Under the palm");
        Assert.False(shade.IsReadOnly);

        var errors = ErrorsWhile(() => text.SetValue("throw"));

        Assert.False(shade.IsReadOnly);
        Assert.Contains(errors, line => line.Contains("Test plugin (tests.core 1.0.0): the read rule ShadeRead failed: The note says throw", StringComparison.Ordinal));
    }

    [Fact]
    public void APluginsLinkedFieldChangeIsItsOwn()
    {
        var graph = GraphOf(Activator.CreateInstance(plugin.CoreType("NoteMark"))!);
        var label = graph.Find("Root.Label")!;
        var stamp = graph.Find("Root.Stamp")!;
        label.SetValue("Crab");
        Assert.Equal(4, stamp.GetValue());

        var errors = ErrorsWhile(() => label.SetValue("throw"));

        // The edit stands, the stamp stays
        Assert.Equal("throw", label.GetValue());
        Assert.Equal(4, stamp.GetValue());
        Assert.Contains(errors, line => line.Contains("Test plugin (tests.core 1.0.0): StampChange's DataChanged failed: The label says throw", StringComparison.Ordinal));
    }
}
