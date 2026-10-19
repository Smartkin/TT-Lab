using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using TestPlugin.Core;
using TT_Lab.Assets;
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
    public const string Panel = "tests.core/panel";

    public void Register(EditorPluginContext context)
    {
        EditorDescRegistry.RegisterEditor(NoteEditor, typeof(TestNoteEditorDesc));
        ResourceTreeRows.Register<TestNote>((note, parent) => new ResourceTreeElementViewModel(note.URI, parent));
        AssetIcons.Register<TestNote>(_ => NoteIcon.Value);
        ShellMenus.Add(new MenuCommand(HelloCommand, ShellMenus.Tools, "Hello from the test plugin") { Run = _ => Task.CompletedTask });
        DockPanels.Register<TestPanelViewModel>(new DockPanelInfo(Panel, "Test Panel", DockArea.Bottom));
        context.Services.AddSingleton<TestService>();
        // TT Lab's own, which stays TT Lab's
        ShellMenus.Add(new MenuCommand("tt-lab.tools.plugins", ShellMenus.Tools, "Not TT Lab's") { Run = _ => Task.CompletedTask });
    }

    internal static readonly Lazy<Bitmap> NoteIcon = new(() => new Bitmap(AssetLoader.Open(new Uri("avares://TestPlugin.Editor/Assets/note.png"))));
}

public sealed class TestService;

// An editor of a plugin's key
public sealed record TestNoteEditorDesc : EditorDesc;

// What the scene shows of a note: nothing, the provider is what's looked for
public sealed class TestNoteObjects : ViewportObjectProvider<TestNoteData>
{
    public override List<ViewportObject> GetViewportObjects(TestNoteData model, ViewportContext viewportContext, PropertyNode property) => [];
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
        DockPanels.Register<TestPanelViewModel>(new DockPanelInfo($"{id}/panel", "Failed Panel", DockArea.Bottom));
        EnumMembers.Register(typeof(Twinsanity.TwinsanityInterchange.Enumerations.Enums.AiPathFlags),
            nameof(Twinsanity.TwinsanityInterchange.Enumerations.Enums.AiPathFlags.NeedsJump), hint: "Said by a plugin that failed");
        ForeignPropertyAttributes.Register(typeof(Twinsanity.TwinsanityInterchange.Common.Vector2), nameof(Twinsanity.TwinsanityInterchange.Common.Vector2.X),
            new EditableAttribute { Hint = "Said by a plugin that failed" });
        context.Services.AddSingleton<TestService>();
        throw new InvalidOperationException("The editor part gave up");
    }
}
