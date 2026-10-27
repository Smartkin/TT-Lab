using System;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GlmSharp;
using Microsoft.Extensions.DependencyInjection;
using TT_Lab;
using TT_Lab.Assets.Factory;
using TT_Lab.Commands;
using TT_Lab.Plugins;
using TT_Lab.Util;
using TT_Lab.ViewModels.Editors.Descs;
using TT_Lab.ViewModels.Panels;
using TT_Lab.ViewModels.ResourceTree;
using Twinsanity.TwinsanityInterchange.Common;

namespace TtLab.Samples.Notes;

// The sample plugin's editor part: what it adds to TT Lab's editor, through the registries TT Lab's own entries use. TT Lab finds its viewport
// provider (NoteObjects) in its assembly and registers its view models and views (the panel's, the color editor's) like its own
public sealed class NotesEditor : IEditorPlugin
{
    public const string PanelId = NotesCore.PluginId + "/panel";

    private static readonly Lazy<Bitmap> Icon = new(() => new Bitmap(AssetLoader.Open(new Uri("avares://TtLab.Samples.Notes.Editor/Assets/note.png"))));

    public void Register(EditorPluginContext context)
    {
        // A note's row in the project tree and Chunk Resources, with its icon
        ResourceTreeRows.Register<Note>((note, parent) => new ResourceTreeElementViewModel(note.URI, parent));
        AssetIcons.Register<Note>(_ => Icon.Value);
        // Made in a package's folders (Create Asset) and in a chunk's scene at the cursor (its menu, the Note folder of Chunk Resources)
        AssetCreationEntries.Register(AssetCreationPlace.Normal, "Note", typeof(Note), MakeNote);
        AssetCreationEntries.Register(AssetCreationPlace.Chunk, "Note", typeof(Note), MakeNote, viewportOrder: 100);
        // The editor NoteData.Color names
        EditorDescRegistry.RegisterEditor(NoteData.ColorEditor, typeof(NoteColorEditorDesc));
        ShellMenus.Add(new MenuCommand($"{NotesCore.PluginId}/show", ShellMenus.Tools, "Notes")
        {
            Gesture = new KeyGesture(Key.N, KeyModifiers.Control | KeyModifiers.Alt),
            ToolTip = "The open project's notes, in the Notes panel",
            Run = command =>
            {
                command.ShowPanel(PanelId);
                return Task.CompletedTask;
            },
        });
        AssetCommands.Add(new AssetCommand($"{NotesCore.PluginId}/copy-text", "Copy note text")
        {
            ToolTip = "The note's text on the clipboard",
            AppliesTo = command => command.Asset is Note,
            Run = async command =>
            {
                if (command.MainWindow?.Clipboard is { } clipboard)
                {
                    await clipboard.SetTextAsync(command.Asset.GetData<NoteData>().Text);
                }
            },
        });
        // A panel docked with the Project Tree, shown from the Window menu too. It's TT Lab's container's singleton, made here with the plugin's
        // context (its project events, opening a note's editor): a service the plugin adds stands
        context.Services.AddSingleton(_ => new NotesPanelViewModel(context));
        DockPanels.Register<NotesPanelViewModel>(new DockPanelInfo(PanelId, "Notes", DockArea.Side));
    }

    // A new note where the scene puts it (the cursor). The default chunk has no scenery file to keep notes in, its scene makes none
    private static AssetCreationStatus MakeNote(AssetCreationContext creation)
    {
        if (creation.Chunk is { IsGlobalDefaultChunk: true })
        {
            Log.WriteLine("Notes go into a chunk's scenery file, which the default chunk hasn't", Log.LogType.Warning);
            return AssetCreationStatus.Failed;
        }

        var at = creation.At ?? vec3.Zero;
        creation.Asset.SetData(new NoteData(creation.Asset) { Text = "A new note", Position = new Vector3(at.x, at.y, at.z) });
        return AssetCreationStatus.Success;
    }
}
