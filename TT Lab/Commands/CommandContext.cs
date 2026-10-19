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

// What a command is run with: the open project, the asset of the editor last worked in, TT Lab's window and services, opening editors and
// showing panels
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

    public IProject? Project => Shell != null ? Shell.Manager.OpenedProject : Locator.Current.GetService<ProjectManager>()?.OpenedProject;

    // The asset of the editor last worked in, the active one of the panel used last (what Locate in Project Tree picks)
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

    public TopLevel? MainWindow => _window ?? Shell?.GetView() as TopLevel;

    // TT Lab's services, the service locator's
    public IServiceProvider Services { get; } = new LocatorServices();

    public void OpenEditor(IAsset asset)
    {
        Shell?.OpenEditor(asset);
    }

    // Brings a registered panel (DockPanels) to the front, opening it in its default dock when it's closed
    public void ShowPanel(string id)
    {
        (Shell?.DockFactory ?? Locator.Current.GetService<DockFactory>())?.ShowPanel(id);
    }

    private sealed class LocatorServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => Locator.Current.GetService(serviceType);
    }
}

// Where an asset command shows: the project tree's rows, the Chunk Resources panel's rows, the More menu of an asset's header
[Flags]
public enum AssetCommandPlaces
{
    ProjectTree = 0x1,
    ChunkResources = 0x2,
    AssetHeader = 0x4,
    All = ProjectTree | ChunkResources | AssetHeader,
}

// An asset command's context: the asset, where it's shown, and the document showing it (a chunk's for its resources, the asset's for its
// header, none in the project tree)
public sealed class AssetCommandContext : CommandContext
{
    internal AssetCommandContext(IAsset asset, AssetCommandPlaces place, DocumentViewModel? document = null, ResourceTreeElementViewModel? row = null)
    {
        Asset = asset;
        Place = place;
        Document = document;
        Row = row;
    }

    public IAsset Asset { get; }

    public AssetCommandPlaces Place { get; }

    public DocumentViewModel? Document { get; }

    // The project tree's row it's shown on
    internal ResourceTreeElementViewModel? Row { get; }
}

// A property command's context: the editor of the value right clicked, in its document
public sealed class PropertyCommandContext : CommandContext
{
    internal PropertyCommandContext(DocumentNodeViewModel node, string? whyValuesCantBePasted)
    {
        Node = node;
        WhyValuesCantBePasted = whyValuesCantBePasted;
    }

    public DocumentNodeViewModel Node { get; }

    public DocumentViewModel Document => Node.Document;

    public PropertyNode Property => Node.Property;

    // Why the clipboard's values can't be pasted here, read as the menu opened, none when they can
    public string? WhyValuesCantBePasted { get; }
}

// Which of the scene's menus a viewport command is in
[Flags]
public enum ViewportMenuModes
{
    // Making the chunk's instances and its own resources
    Instances = 0x1,
    // The scenery mode's placed meshes
    SceneryMeshes = 0x2,
    // The scenery mode's collision triangles
    SceneryCollision = 0x4,
}

// A viewport command's context: the chunk's scene right clicked, its cursor and selection, and placing what's made, one step to undo each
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

    public DocumentViewModel Document { get; }

    public LevelChunk Chunk { get; }

    public ViewportMenuModes Mode { get; }

    // Whether the right click put the cursor on the collision (or a placed mesh in the scenery mode)
    public bool IsCursorPlaced { get; }

    // Where what's made goes: the cursor, in front of the camera while the cursor has no place
    public vec3 Cursor => Viewport.NewResourcePosition();

    public IReadOnlyList<ViewportObject> Selection => Viewport.SelectedObjects;

    // Puts an instance made for the chunk (its asset not among the chunk's resources yet) into it, moved to the place when one is given,
    // selected, one step to undo
    public void Place(IAsset instance, vec3? at, string description)
    {
        Viewport.PlaceInstances([(instance, at)], description);
    }

    // Puts an element at the end of a list of the chunk's resource of the type (the list's path under the resource's asset, like
    // "AssetData.Links"), shown and selected, one step to undo. None when the chunk has no such resource
    public PropertyNode? AddElement(Type resourceType, string listPath, object element, string description)
    {
        return Viewport.CreateElement(resourceType, listPath, element, description);
    }

    // What changes until it's disposed is one step to undo
    public IDisposable BeginStep(string description)
    {
        return Document.History.BeginGroup(description);
    }
}
