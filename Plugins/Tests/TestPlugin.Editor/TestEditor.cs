using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GlmSharp;
using Microsoft.Extensions.DependencyInjection;
using TestPlugin.Core;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using TT_Lab.Commands;
using TT_Lab.Plugins;
using TT_Lab.Rendering.Providers;
using TT_Lab.Util;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.ViewModels.Panels;
using TT_Lab.ViewModels.ResourceTree;

namespace TestPlugin.Editor;

// The test plugin's editor part: what an editor part adds to TT Lab, and one thing TT Lab has already, which it can't take
public sealed class TestEditor : IEditorPlugin
{
    public const string NoteEditor = "tests.core/note";
    public const string HelloCommand = "tests.core/hello";
    public const string DescribeCommand = "tests.core/describe";
    public const string MarkCommand = "tests.core/mark";
    public const string ShoutCommand = "tests.core/shout";
    public const string Panel = "tests.core/panel";

    // What its commands were run with and whether Hello can run, for the tests
    public static int Hellos { get; set; }

    public static bool HelloAllowed { get; set; } = true;

    public static List<(IAsset Asset, AssetCommandPlaces Place)> Described { get; } = [];

    public static List<vec3> Marked { get; } = [];

    // The projects its context told it of
    public static int ProjectsOpened { get; private set; }

    public static int ProjectsClosed { get; private set; }

    public void Register(EditorPluginContext context)
    {
        context.ProjectOpened += _ => ProjectsOpened++;
        context.ProjectClosing += _ => ProjectsClosed++;
        EditorDescRegistry.RegisterEditor(NoteEditor, typeof(TestNoteEditorDesc));
        // What its core part's attribute does to an editor, what TT Lab's own do to theirs
        EditorAttributeAppliers.Register<NoteRemarkAttribute>((remark, editor) =>
        {
            editor.Caption = remark.Caption;
            if (remark.Hint != null)
            {
                editor.Hint = remark.Hint;
            }

            if (remark.Hidden)
            {
                editor.IsVisible = false;
            }
        });
        ResourceTreeRows.Register<TestNote>((note, parent) => new ResourceTreeElementViewModel(note.URI, parent));
        AssetIcons.Register<TestNote>(_ => NoteIcon.Value);
        ShellMenus.Add(new MenuCommand(HelloCommand, ShellMenus.Tools, "Hello from the test plugin")
        {
            Gesture = new KeyGesture(Key.H, KeyModifiers.Control | KeyModifiers.Alt),
            WhyDisabled = _ => HelloAllowed ? null : "Not now",
            Run = _ =>
            {
                Hellos++;
                return Task.CompletedTask;
            },
        });
        AssetCommands.Add(new AssetCommand(DescribeCommand, "Describe (test plugin)")
        {
            AppliesTo = command => command.Asset is not Package,
            Run = command =>
            {
                Described.Add((command.Asset, command.Place));
                return Task.CompletedTask;
            },
        });
        ViewportCommands.Add(new ViewportCommand(MarkCommand, "Mark the cursor (test plugin)")
        {
            Run = command =>
            {
                Marked.Add(command.Cursor);
                return Task.CompletedTask;
            },
        });
        PropertyCommands.Add(new PropertyCommand(ShoutCommand, "Shout")
        {
            AppliesTo = command => command.Property.GetValue() is string,
            Run = command =>
            {
                command.Property.SetValue(((string)command.Property.GetValue()!).ToUpperInvariant());
                return Task.CompletedTask;
            },
        });
        // Its notes are made in a package's folders and in a chunk's scene, at the cursor
        AssetCreationEntries.Register(AssetCreationPlace.Normal, "Test Note", typeof(TestNote), MakeNote);
        AssetCreationEntries.Register(AssetCreationPlace.Chunk, "Test Note", typeof(TestNote), MakeNote, viewportOrder: 75);
        DockPanels.Register<TestPanelViewModel>(new DockPanelInfo(Panel, "Test Panel", DockArea.Bottom));
        // The core part's mark is shown with every property, its stamp following its label through a change of the editor part's
        DocumentMetadataCache.Register(typeof(NoteMark), true);
        ForeignPropertyAttributes.Register(typeof(NoteMark), nameof(NoteMark.Stamp), new EditorLinkedFieldAttribute(typeof(StampChange), nameof(NoteMark.Label)));
        context.Services.AddSingleton<TestService>();
        // TT Lab's own, which stays TT Lab's
        ShellMenus.Add(new MenuCommand("tt-lab.tools.plugins", ShellMenus.Tools, "Not TT Lab's") { Run = _ => Task.CompletedTask });
    }

    private static AssetCreationStatus MakeNote(AssetCreationContext creation)
    {
        creation.Asset.SetData(new TestNoteData(creation.Asset) { Text = "A new note" });
        return AssetCreationStatus.Success;
    }

    internal static readonly Lazy<Bitmap> NoteIcon = new(() => new Bitmap(AssetLoader.Open(new Uri("avares://TestPlugin.Editor/Assets/note.png"))));
}

public sealed class TestService;

// An editor of a plugin's key, a model's showing its property's name above it like a field's (TT Lab's flags do too)
public sealed record TestNoteEditorDesc : EditorDesc
{
    protected override void Finish(DocumentNodeViewModel editor)
    {
        editor.IsCaptionVisible = true;
        editor.Orientation = Avalonia.Controls.Dock.Top;
    }
}

// What the scene shows of a note: a marker of its color (ViewportVisuals) where the chunk's origin is
public sealed class TestNoteObjects : ViewportObjectProvider<TestNoteData>
{
    public override List<ViewportObject> GetViewportObjects(TestNoteData model, ViewportContext viewportContext, PropertyNode property)
    {
        var marker = ViewportVisuals.Marker(viewportContext, model.GetOwner().FullDataPath, System.Drawing.Color.FromArgb(unchecked((int)0xFF000000) | model.Color));
        return [new ViewportObject(marker, property.Path, property) { Category = ViewportObjectCategory.Other }];
    }
}

// A note's color follows its text
public sealed class TestNoteFields : LinkedFieldSet<TestNoteData>
{
    public TestNoteFields()
    {
        Link(nameof(TestNoteData.Color), nameof(TestNoteData.Text), new NothingChanges());
    }

    private sealed class NothingChanges : IFieldChange
    {
        public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
        {
        }
    }
}

// The label's length, a label saying "throw" makes it throw: what a plugin's linked field change throwing costs
public sealed class StampChange : IFieldChange
{
    public void DataChanged(PropertyNode listeningNode, PropertyNode changedNode)
    {
        var label = (string?)changedNode.GetValue() ?? string.Empty;
        if (label == "throw")
        {
            throw new InvalidOperationException("The label says throw");
        }

        listeningNode.SetValue(label.Length);
    }
}

// Registers in every registry under its plugin's ID, then fails: everything it registered is taken back
public sealed class ThrowingEditor : IEditorPlugin
{
    public void Register(EditorPluginContext context)
    {
        var id = context.Plugin.Id;
        EditorDescRegistry.RegisterEditor($"{id}/note", typeof(TestNoteEditorDesc));
        ResourceTreeRows.Register<TestNote>((note, parent) => new ResourceTreeElementViewModel(note.URI, parent));
        AssetIcons.Register<TestNote>(_ => TestEditor.NoteIcon.Value);
        AssetCreationEntries.Register(AssetCreationPlace.Normal, "Test Note", typeof(TestNote), _ => TT_Lab.Assets.Factory.AssetCreationStatus.Success);
        ShellMenus.Add(new MenuCommand($"{id}/hello", ShellMenus.Tools, "Hello before failing") { Run = _ => Task.CompletedTask });
        AssetCommands.Add(new AssetCommand($"{id}/describe", "Describe before failing") { Run = _ => Task.CompletedTask });
        ViewportCommands.Add(new ViewportCommand($"{id}/mark", "Mark before failing") { Run = _ => Task.CompletedTask });
        PropertyCommands.Add(new PropertyCommand($"{id}/shout", "Shout before failing") { Run = _ => Task.CompletedTask });
        DockPanels.Register<TestPanelViewModel>(new DockPanelInfo($"{id}/panel", "Failed Panel", DockArea.Bottom));
        EnumMembers.Register(typeof(Twinsanity.TwinsanityInterchange.Enumerations.Enums.AiPathFlags),
            nameof(Twinsanity.TwinsanityInterchange.Enumerations.Enums.AiPathFlags.NeedsJump), hint: "Said by a plugin that failed");
        ForeignPropertyAttributes.Register(typeof(Twinsanity.TwinsanityInterchange.Common.Vector2), nameof(Twinsanity.TwinsanityInterchange.Common.Vector2.X),
            new EditableAttribute { Hint = "Said by a plugin that failed" });
        context.Services.AddSingleton<TestService>();
        throw new InvalidOperationException("The editor part gave up");
    }
}
