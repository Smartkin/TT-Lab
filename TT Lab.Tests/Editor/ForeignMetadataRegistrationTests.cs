using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TT_Lab.AssetData;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Plugins;
using TT_Lab.Tests.Support;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;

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

        public int Charge { get; set; }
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

    private static void Pump()
    {
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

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

    // Its editor parameters too, over its type's (which every property of the type shares): a number range turns down what's past it. Only a
    // foreign list's were read, the others had their type's alone
    [AvaloniaFact]
    public void AForeignPropertyHasTheParametersRegisteredForIt()
    {
        DocumentMetadataCache.Register(typeof(Gadget), true);
        Assert.False(MetadataOf(nameof(Gadget.Charge)).EditorParams.ContainsKey(EditorParams.TextFieldNumberRange));

        ForeignPropertyAttributes.Register(typeof(Gadget), nameof(Gadget.Charge), new EditorParamAttribute(EditorParams.TextFieldNumberRange, new[] { 0, 100 }));

        Assert.Equal(new[] { 0, 100 }, MetadataOf(nameof(Gadget.Charge)).EditorParams[EditorParams.TextFieldNumberRange]);
        Assert.False(DocumentMetadataCache.Get(typeof(int), true).EditorParams.ContainsKey(EditorParams.TextFieldNumberRange));
        var document = Open();
        var gadget = ((Model)document.DocumentModel).Gadget;
        var field = Assert.IsAssignableFrom<TextFieldViewModel>(Editor(document, "Root.Gadget.Charge"));
        var window = new Window { Content = new ContentControl { Content = field }, Width = 600, Height = 200 };
        window.Show();
        Pump();
        field.Text = "500";
        Pump();
        Assert.Equal(0, gadget.Charge);
        Assert.False(field.ValidationContext.IsValid);
        field.Text = "50";
        Pump();
        Assert.Equal(50, gadget.Charge);
        window.Close();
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

    // TT Lab's marks of the bits the game never reads are TT Lab's in the extension ledger: a plugin's registration of one is refused naming
    // TT Lab, the mark stays. A member TT Lab has no mark of is the plugin's to tell
    [AvaloniaFact]
    public void APluginCantTakeTtLabsMarksOfBitsTheGameNeverReads()
    {
        var plugin = new PluginInfo("tests.marks", "Marks", "1.0.0", 1, string.Empty, PluginSource.Installed);
        var unread = Enum.GetName((Enums.SurfaceCollisionFlags)(1U << 12))!;
        var refusals = new List<string>();
        Action<string, Log.LogType> listener = (line, type) =>
        {
            if (type == Log.LogType.Warning && line.Contains(plugin.ToString()))
            {
                refusals.Add(line[line.IndexOf(plugin.ToString(), StringComparison.Ordinal)..]);
            }
        };
        Log.LineWritten += listener;
        try
        {
            using (ExtensionLedger.EnterScope(plugin))
            {
                EnumMembers.Register(typeof(ITwinCamera.CameraFlags), nameof(ITwinCamera.CameraFlags.Unused14), neverRead: false);
                EnumMembers.Register(typeof(Enums.SurfaceCollisionFlags), unread, hint: "Read after all");
                EnumMembers.Register(typeof(Enums.AiPathFlags), nameof(Enums.AiPathFlags.ScriptFlag6), neverRead: true);
            }

            Assert.True(EnumMembers.IsNeverRead(typeof(ITwinCamera.CameraFlags), nameof(ITwinCamera.CameraFlags.Unused14)));
            Assert.True(EnumMembers.IsNeverRead(typeof(Enums.SurfaceCollisionFlags), unread));
            Assert.NotEqual("Read after all", EnumMembers.HintOf(typeof(Enums.SurfaceCollisionFlags), unread));
            Assert.Equal([$"Marks (tests.marks 1.0.0) can't register CameraFlags.Unused14 in EnumMembers: it's TT Lab's",
                $"Marks (tests.marks 1.0.0) can't register SurfaceCollisionFlags.{unread} in EnumMembers: it's TT Lab's"], refusals);
            Assert.True(EnumMembers.IsNeverRead(typeof(Enums.AiPathFlags), nameof(Enums.AiPathFlags.ScriptFlag6)));
        }
        finally
        {
            Log.LineWritten -= listener;
            ExtensionLedger.Revoke(plugin);
        }

        Assert.False(EnumMembers.IsNeverRead(typeof(Enums.AiPathFlags), nameof(Enums.AiPathFlags.ScriptFlag6)));
    }
}
