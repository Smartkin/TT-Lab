using System.ComponentModel;
using System.Globalization;
using Avalonia.Headless.XUnit;
using TT_Lab.AssetData;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;

namespace TT_Lab.Tests.Editor;

// What a plugin tells of types it can't give attributes (another assembly's) is in the metadata and the editors made after it: the attributes
// of a foreign type's properties, an enum member's hint and whether the game reads it
[Collection(ProjectCollection.Name)]
public sealed class ForeignMetadataRegistrationTests : IDisposable
{
    private readonly TestProject _project = new();

    public void Dispose() => _project.Dispose();

    // A type of another assembly, shown with every property like TwinTech's
    private sealed class Gadget
    {
        public int Power { get; set; }

        public float Range { get; set; }
    }

    [Flags]
    private enum Switches : uint
    {
        [Description("Lights the lamp")]
        Lamp = 0x1,
        Bell = 0x2,
        Spare = 0x4,
    }

    private sealed class Model : IDocumentModel
    {
        public string DocumentName => "Gadgets";

        [Editable]
        public Gadget Gadget { get; set; } = new();

        [Editable]
        public Switches Switches { get; set; }
    }

    private static DocumentViewModel Open()
    {
        var document = new DocumentViewModel(new Model());
        document.Initialize();
        return document;
    }

    private static DocumentNodeViewModel Editor(DocumentViewModel document, string path) =>
        EditorDescRegistry.GetDesc(document, document.PropertyGraph.Find(path)!).Construct();

    private static PropertyMetadata MetadataOf(string property) =>
        DocumentMetadataCache.Get(typeof(Gadget)).Properties.Single(metadata => metadata.PropertyInfo.Name == property);

    [AvaloniaFact]
    public void AForeignPropertyHasTheAttributesRegisteredForIt()
    {
        DocumentMetadataCache.Register(typeof(Gadget), true);
        Assert.Null(MetadataOf(nameof(Gadget.Power)).Editable);

        ForeignPropertyAttributes.Register(typeof(Gadget), nameof(Gadget.Power), new EditableAttribute { Caption = "Strength", Hint = "How hard it hits" },
            new EditorReadOnlyAttribute());

        var power = MetadataOf(nameof(Gadget.Power));
        Assert.Equal(("Strength", "How hard it hits"), (power.Editable?.Caption, power.Editable?.Hint));
        Assert.Contains(power.EditorParamWrappers, wrapper => wrapper is EditorReadOnlyAttribute);
        Assert.Null(MetadataOf(nameof(Gadget.Range)).Editable);
        var editor = Editor(Open(), "Root.Gadget.Power");
        Assert.Equal(("Strength", "How hard it hits", true), (editor.Caption, editor.Hint, editor.IsReadOnly));

        // Registered again the property has the last ones, TT Lab's own stay
        ForeignPropertyAttributes.Register(typeof(Gadget), nameof(Gadget.Power), new EditableAttribute { Hint = "Watts" });
        editor = Editor(Open(), "Root.Gadget.Power");
        Assert.Equal(("Power", "Watts", false), (editor.Caption, editor.Hint, editor.IsReadOnly));
        Assert.Contains(ForeignPropertyAttributes.Of(typeof(BossCamera).GetProperty(nameof(BossCamera.WorldToArena))!), attribute => attribute is EditorReadOnlyAttribute);
        Assert.Throws<ArgumentException>(() => ForeignPropertyAttributes.Register(typeof(Gadget), "Weight", new EditableAttribute()));
    }

    [AvaloniaFact]
    public void AnEnumMemberHasTheHintAndMarkRegisteredForIt()
    {
        Assert.Equal("Lights the lamp", EnumMembers.HintOf(typeof(Switches), nameof(Switches.Lamp)));
        Assert.Null(EnumMembers.HintOf(typeof(Switches), nameof(Switches.Bell)));
        Assert.False(EnumMembers.IsNeverRead(typeof(Switches), nameof(Switches.Spare)));

        EnumMembers.Register(typeof(Switches), nameof(Switches.Lamp), hint: "Lights the lamp over the door");
        EnumMembers.Register(typeof(Switches), nameof(Switches.Bell), hint: "Rings the bell");
        EnumMembers.Register(typeof(Switches), nameof(Switches.Spare), neverRead: true);

        // Over its description
        Assert.Equal("Lights the lamp over the door", EnumMembers.HintOf(typeof(Switches), nameof(Switches.Lamp)));
        Assert.Equal("Rings the bell", EnumMembers.HintConverter.Convert(Switches.Bell, typeof(string), null, CultureInfo.InvariantCulture));
        Assert.True(EnumMembers.IsNeverRead(typeof(Switches), nameof(Switches.Spare)));
        var flags = Assert.IsType<FlagsFieldViewModel>(Editor(Open(), "Root.Switches"));
        flags.Activator.Activate();
        flags.IsExpanded = true;
        Assert.Equal([nameof(Switches.Lamp), nameof(Switches.Bell)], flags.Nodes.Select(node => node.Property.Name));
        Assert.Equal(["Lights the lamp over the door", "Rings the bell"], flags.Nodes.Select(node => node.Hint));

        // What isn't given stays as it was
        EnumMembers.Register(typeof(Switches), nameof(Switches.Bell), neverRead: true);
        Assert.Equal("Rings the bell", EnumMembers.HintOf(typeof(Switches), nameof(Switches.Bell)));
        Assert.True(EnumMembers.IsNeverRead(typeof(Switches), nameof(Switches.Bell)));
        EnumMembers.Register(typeof(Switches), nameof(Switches.Bell), neverRead: false);
        Assert.False(EnumMembers.IsNeverRead(typeof(Switches), nameof(Switches.Bell)));
        Assert.Throws<ArgumentException>(() => EnumMembers.Register(typeof(Switches), "Horn", hint: "Honks"));
        Assert.Throws<ArgumentException>(() => EnumMembers.Register(typeof(Switches), nameof(Switches.Bell)));
    }
}
