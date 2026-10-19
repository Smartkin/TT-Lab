using System.Reflection;
using TT_Lab.Attributes;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.Tests.Editor;

// Data names its editors by keys, which the editor's registry maps to its editor descs: a key nothing maps falls back to the editor of the
// value's type without an error, so every key has to have its editor, and every editor attributes give has to have a key
public class EditorKeysTests
{
    private const string PluginKey = "Tests.PluginsTextEditor";

    private static List<(string Name, string Key)> Keys()
    {
        return typeof(EditorKeys).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => (field.Name, (string)field.GetRawConstantValue()!))
            .ToList();
    }

    [Fact]
    public void EveryKeyHasItsEditor()
    {
        var keys = Keys();
        Assert.NotEmpty(keys);
        Assert.Equal(keys.Count, keys.Select(key => key.Key).Distinct().Count());
        foreach (var (name, key) in keys)
        {
            Assert.Equal(name, key);
            var desc = EditorDescRegistry.TypeOf(key);
            Assert.NotNull(desc);
            // Its desc's name without "EditorDesc"
            Assert.Equal($"{key}EditorDesc", desc.Name);
            Assert.True(desc.IsAssignableTo(typeof(EditorDesc)));
        }
    }

    // Every editor the metadata gives, by a key or by the desc's type data still names, has a key: data can name all of them by key
    [Fact]
    public void EveryEditorTheAttributesGiveHasAKey()
    {
        var keyed = Keys().Select(key => EditorDescRegistry.TypeOf(key.Key)!).ToHashSet();
        var given = new HashSet<Type>();
        foreach (var (type, searchesAll) in EditorMetadataSnapshotTests.CoveredTypes())
        {
            var metadata = new DocumentMetadata(type, searchesAll);
            foreach (var each in metadata.Properties.Prepend<EditorMetadata>(metadata))
            {
                if (each.EditorDescType != null)
                {
                    given.Add(each.EditorDescType);
                }

                if (each.EditorParams.TryGetValue(EditorParams.ElementEditor, out var element))
                {
                    given.Add(element as Type ?? EditorDescRegistry.TypeOf((string)element)!);
                }
            }
        }

        Assert.NotEmpty(given);
        Assert.Subset(keyed, given);
    }

    [Fact]
    public void AnUnknownKeyHasNoEditor()
    {
        Assert.Null(EditorDescRegistry.TypeOf(null));
        Assert.Null(EditorDescRegistry.TypeOf("Tests.NoSuchEditor"));
        Assert.Null(Assert.Single(new DocumentMetadata(typeof(UnknownKeyData)).Properties).EditorDescType);
    }

    [Fact]
    public void AnEditorKeyAndAnOrientationAreTheEditorsDescAndSide()
    {
        var property = Assert.Single(new DocumentMetadata(typeof(KeyedData)).Properties);
        Assert.Equal(typeof(AngleEditorDesc), property.EditorDescType);
        Assert.Equal(Avalonia.Controls.Dock.Top, EditorDesc.OrientationOf(property.Editable));
        Assert.Equal(Avalonia.Controls.Dock.Left, EditorDesc.OrientationOf(new EditableAttribute()));
        Assert.Equal(Avalonia.Controls.Dock.Left, EditorDesc.OrientationOf(null));
        Assert.Equal(Avalonia.Controls.Dock.Bottom, EditorDesc.OrientationOf(new EditableAttribute { Orientation = EditorOrientation.Bottom }));
        Assert.Equal(Avalonia.Controls.Dock.Right, EditorDesc.OrientationOf(new EditableAttribute { Orientation = EditorOrientation.Right }));
        // The Avalonia orientation the attributes still give goes first while it isn't the default
        Assert.Equal(Avalonia.Controls.Dock.Top, EditorDesc.OrientationOf(new EditableAttribute { EditorOrientation = Avalonia.Controls.Dock.Top, Orientation = EditorOrientation.Bottom }));
    }

    // A plugin's key registered once metadata was made: the metadata is made again with it
    [Fact]
    public void AKeyRegisteredLaterIsInTheMetadataMadeAfter()
    {
        Assert.Null(Assert.Single(DocumentMetadataCache.Get(typeof(PluginData)).Properties).EditorDescType);

        EditorDescRegistry.RegisterEditor(PluginKey, typeof(TextEditorDesc));

        Assert.Equal(typeof(TextEditorDesc), EditorDescRegistry.TypeOf(PluginKey));
        Assert.Equal(typeof(TextEditorDesc), Assert.Single(DocumentMetadataCache.Get(typeof(PluginData)).Properties).EditorDescType);
        // The foreign types are made again with every property
        Assert.NotEmpty(DocumentMetadataCache.Get(typeof(Twinsanity.TwinsanityInterchange.Common.Vector4)).Properties);
        Assert.Throws<ArgumentException>(() => EditorDescRegistry.RegisterEditor("Tests.NotAnEditor", typeof(string)));
        Assert.Throws<ArgumentException>(() => EditorDescRegistry.RegisterEditor("Tests.AbstractEditor", typeof(EditorDesc)));
    }

    private sealed class UnknownKeyData
    {
        [Editable(Editor = "Tests.NoSuchEditor")]
        public int Value { get; set; }
    }

    private sealed class KeyedData
    {
        [Editable(Editor = EditorKeys.Angle, Orientation = EditorOrientation.Top)]
        public int Angle { get; set; }
    }

    private sealed class PluginData
    {
        [Editable(Editor = PluginKey)]
        public string Text { get; set; } = string.Empty;
    }
}
