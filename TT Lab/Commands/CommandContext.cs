using System;
using System.Collections.Generic;
using Avalonia.Controls;
using GlmSharp;
using Splat;
using TT_Lab.Assets;
using TT_Lab.Project;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;
using TT_Lab.ViewModels.ResourceTree;

namespace TT_Lab.Commands;

/// <summary>
/// What a command is run with: the open project, the asset of the editor last worked in, TT Lab's window and services, opening editors and
/// showing panels. Commands get one on the UI thread, read what they need as they run
/// </summary>
public class CommandContext
{
    private readonly TopLevel? _window;

    // The shell whose menus run it, TT Lab's shell otherwise
    internal CommandContext(ShellViewModel? shell = null, TopLevel? window = null)
    {
        Shell = shell ?? Locator.Current.GetService<ILabManager>() as ShellViewModel;
        _window = window;
    }

    internal ShellViewModel? Shell { get; }

    /// <summary>
    /// The open project, null while none is
    /// </summary>
    public IProject? Project => Shell != null ? Shell.Manager.OpenedProject : Locator.Current.GetService<ProjectManager>()?.OpenedProject;

    /// <summary>
    /// The asset of the editor last worked in, the active one of the panel used last (what Locate in Project Tree picks), null without one
    /// </summary>
    public IAsset? ActiveAsset
    {
        get
        {
            if (Shell == null || EditorsViewerViewModel.CurrentEditor(Shell.EditorsViewModel.ScenesEditorsViewModel, Shell.EditorsViewModel.ResourcesEditorsViewModel) is not { } editor)
            {
                return null;
            }

            var assets = AssetManager.Get();
            return assets.DoesAssetExist(editor.EditableResource) ? assets.GetAsset(editor.EditableResource) : null;
        }
    }

    /// <summary>
    /// The window the command was run from, TT Lab's main window otherwise: what dialogues are shown over, its clipboard and storage
    /// provider. Null in a TT Lab without windows
    /// </summary>
    public TopLevel? MainWindow => _window ?? Shell?.GetView() as TopLevel;

    /// <summary>
    /// TT Lab's services (its container's, a plugin's panels and the services its editor part added among them)
    /// </summary>
    public IServiceProvider Services { get; } = new LocatorServices();

    /// <summary>
    /// Opens the asset where TT Lab edits it, like a double click in the project tree: its own tab, or a level chunk's resource in its
    /// chunk's scene
    /// </summary>
    public void OpenEditor(IAsset asset)
    {
        Shell?.OpenEditor(asset);
    }

    /// <summary>
    /// Brings a registered panel (<see cref="ViewModels.Panels.DockPanels"/>) to the front, opening it in its default dock when it's closed
    /// </summary>
    /// <param name="id">The panel's ID, its <see cref="ViewModels.Panels.DockPanelInfo.Id"/></param>
    public void ShowPanel(string id)
    {
        (Shell?.DockFactory ?? Locator.Current.GetService<DockFactory>())?.ShowPanel(id);
    }

    private sealed class LocatorServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => Locator.Current.GetService(serviceType);
    }
}

/// <summary>
/// Where an asset command shows (<see cref="AssetCommand.Places"/>)
/// </summary>
[Flags]
public enum AssetCommandPlaces
{
    /// <summary>
    /// The project tree's rows
    /// </summary>
    ProjectTree = 0x1,
    /// <summary>
    /// The Chunk Resources panel's rows
    /// </summary>
    ChunkResources = 0x2,
    /// <summary>
    /// The More menu of an asset's header, in its tab and the Inspector
    /// </summary>
    AssetHeader = 0x4,
    /// <summary>
    /// Everywhere
    /// </summary>
    All = ProjectTree | ChunkResources | AssetHeader,
}

/// <summary>
/// An asset command's context: the asset, where it's shown, and the document showing it
/// </summary>
public sealed class AssetCommandContext : CommandContext
{
    internal AssetCommandContext(IAsset asset, AssetCommandPlaces place, DocumentViewModel? document = null, ResourceTreeElementViewModel? row = null)
    {
        Asset = asset;
        Place = place;
        Document = document;
        Row = row;
    }

    /// <summary>
    /// The asset whose menu it is (a chunk's folder's row's is its chunk)
    /// </summary>
    public IAsset Asset { get; }

    /// <summary>
    /// Where the menu is, one of the places
    /// </summary>
    public AssetCommandPlaces Place { get; }

    /// <summary>
    /// The document showing the asset: a chunk's for its resources, the asset's own for its header, none in the project tree
    /// </summary>
    public DocumentViewModel? Document { get; }

    // The project tree's row it's shown on
    internal ResourceTreeElementViewModel? Row { get; }
}

/// <summary>
/// A property command's context: the editor of the value right clicked, in its document
/// </summary>
public sealed class PropertyCommandContext : CommandContext
{
    internal PropertyCommandContext(DocumentNodeViewModel node, string? whyValuesCantBePasted)
    {
        Node = node;
        WhyValuesCantBePasted = whyValuesCantBePasted;
    }

    /// <summary>
    /// The editor right clicked
    /// </summary>
    public DocumentNodeViewModel Node { get; }

    /// <summary>
    /// The document the editor is in, whose history an edit goes into
    /// </summary>
    public DocumentViewModel Document => Node.Document;

    /// <summary>
    /// The value right clicked: set it through the node (<see cref="PropertyNode.SetValue"/>) and it's a step of the document's history
    /// </summary>
    public PropertyNode Property => Node.Property;

    /// <summary>
    /// Why the clipboard's values can't be pasted here, read as the menu opened, none when they can
    /// </summary>
    public string? WhyValuesCantBePasted { get; }
}

/// <summary>
/// Which of a chunk's scene's menus a viewport command is in (<see cref="ViewportCommand.Modes"/>)
/// </summary>
[Flags]
public enum ViewportMenuModes
{
    /// <summary>
    /// The instances mode's, which makes the chunk's instances and its own resources
    /// </summary>
    Instances = 0x1,
    /// <summary>
    /// The scenery mode's of its placed meshes
    /// </summary>
    SceneryMeshes = 0x2,
    /// <summary>
    /// The scenery mode's of its collision triangles
    /// </summary>
    SceneryCollision = 0x4,
}

/// <summary>
/// A viewport command's context: the chunk's scene right clicked, its cursor and selection, and placing what's made, one step to undo each
/// </summary>
public sealed class ViewportMenuContext : CommandContext
{
    internal ViewportMenuContext(ViewportViewModel viewport, DocumentViewModel document, LevelChunk chunk, bool isCursorPlaced, ViewportMenuModes mode)
    {
        Viewport = viewport;
        Document = document;
        Chunk = chunk;
        IsCursorPlaced = isCursorPlaced;
        Mode = mode;
    }

    internal ViewportViewModel Viewport { get; }

    /// <summary>
    /// The chunk's document, whose history the scene's edits go into
    /// </summary>
    public DocumentViewModel Document { get; }

    /// <summary>
    /// The chunk whose scene it is
    /// </summary>
    public LevelChunk Chunk { get; }

    /// <summary>
    /// The menu's mode, one of the modes
    /// </summary>
    public ViewportMenuModes Mode { get; }

    /// <summary>
    /// Whether the right click put the cursor on the collision (or a placed mesh in the scenery mode)
    /// </summary>
    public bool IsCursorPlaced { get; }

    /// <summary>
    /// Where what's made goes, in the game's space: the cursor, in front of the camera while the cursor has no place
    /// </summary>
    public vec3 Cursor => Viewport.NewResourcePosition();

    /// <summary>
    /// What's selected in the scene, the object with the gizmo first
    /// </summary>
    public IReadOnlyList<ViewportObject> Selection => Viewport.SelectedObjects;

    /// <summary>
    /// Puts an instance made for the chunk (its asset not among the chunk's resources yet) into it, moved to the place when one is given,
    /// selected, one step to undo
    /// </summary>
    /// <param name="instance">The instance's asset, made for the chunk</param>
    /// <param name="at">Where it goes, where it is when null</param>
    /// <param name="description">The history step's name</param>
    public void Place(IAsset instance, vec3? at, string description)
    {
        Viewport.PlaceInstances([(instance, at)], description);
    }

    /// <summary>
    /// Puts an element at the end of a list of the chunk's resource of the type, shown and selected, one step to undo
    /// </summary>
    /// <param name="resourceType">The type of the chunk's resource the list is of (the chunk's links, its particles)</param>
    /// <param name="listPath">The list's path under the resource's asset, like <c>AssetData.Links</c></param>
    /// <param name="element">The element, of the list's element type</param>
    /// <param name="description">The history step's name</param>
    /// <returns>The element's node, none when the chunk has no such resource</returns>
    public PropertyNode? AddElement(Type resourceType, string listPath, object element, string description)
    {
        return Viewport.CreateElement(resourceType, listPath, element, description);
    }

    /// <summary>
    /// What changes in the chunk's document until the result is disposed is one step to undo
    /// </summary>
    /// <param name="description">The step's name</param>
    public IDisposable BeginStep(string description)
    {
        return Document.History.BeginGroup(description);
    }
}
