using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Disposables.Fluent;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using GlmSharp;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TT_Lab.AssetData.Instance.Scenery;
using TT_Lab.Assets;
using TT_Lab.Assets.Instance;
using TT_Lab.Extensions;
using TT_Lab.Project.Prefabs;
using TT_Lab.Rendering;
using TT_Lab.Rendering.Objects;
using TT_Lab.Util;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.ViewModels;

// Prefabs: what the selection can be saved as, and placing one at the cursor or where it got dropped. The Prefabs panel drives it
public partial class ViewportViewModel
{
    private const string PrefabsHint = "Select an instance, or a part of a resource like a chunk link or an emitter, to save it as a prefab";

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _prefabDefaultName = string.Empty;

    [Reactive(SetModifier = AccessModifier.Private)]
    private bool _canSavePrefab;

    [Reactive(SetModifier = AccessModifier.Private)]
    private string _prefabHint = PrefabsHint;

    // The prefab dragged over the scene, and the one the render thread shows where letting it go places it
    private PrefabPreview? _prefabPreview;
    private PrefabPreview? _shownPrefabPreview;
    // Scenery prefabs' meshes read for the preview by their model file, kept while they're in the project (render thread)
    private readonly Dictionary<string, List<SceneryPlacement>> _previewSceneries = [];

    private void InitPrefabs()
    {
        this.WhenAnyValue(x => x.SelectedObject, x => x.SelectionCount).Subscribe(_ => FollowPrefabSource(SelectedObject)).DisposeWith(_closeDisposables);
    }

    private void FollowPrefabSource(ViewportObject? selected)
    {
        if (selected == null)
        {
            CanSavePrefab = false;
            PrefabHint = PrefabsHint;
            return;
        }

        if (selected == _trianglePivot)
        {
            CanSavePrefab = false;
            PrefabHint = "Collision triangles aren't saved as prefabs, the scenery's meshes are";
            return;
        }

        if (IsSceneryMode)
        {
            var placements = SelectedPlacements();
            CanSavePrefab = placements.Count > 0;
            PrefabDefaultName = placements.Count == 1 ? placements[0].Placement.Description : $"Scenery of {placements.Count}";
            PrefabHint = placements.Count == 0
                ? "Select the scenery's meshes to save them as a prefab"
                : "The meshes are saved with their materials' links, placed around the cursor in any chunk's scenery the way they stand to each other";
            return;
        }

        if (SelectionCount > 1)
        {
            var members = GroupMembers();
            CanSavePrefab = members != null;
            PrefabDefaultName = $"Group of {SelectionCount}";
            PrefabHint = members == null
                ? "Only instances can be saved together, take the parts of resources out of the selection"
                : $"The {members.Count} instances are saved together, placed around the cursor the way they stand to each other";
            return;
        }

        if (!PrefabPlacement.TryGetSource(selected.Property, selected.DuplicatedElement, out var source, out var reason))
        {
            CanSavePrefab = false;
            PrefabHint = reason;
            return;
        }

        CanSavePrefab = true;
        PrefabDefaultName = source.DefaultName;
        PrefabHint = source.Kind == PrefabKind.Instance
            ? "Everything of it but its links to the chunk's instances, positions and paths is kept"
            : $"Saved as a part to put into any chunk's {PrefabLibrary.Describe(source.Asset.GetType()).ToLowerInvariant()}";
    }

    /// <summary>
    /// Saves the selection as a prefab of the project into the folder under the name, or the selection's own name when it's empty
    /// </summary>
    internal async Task<bool> SavePrefabAsync(string name, string folder = "")
    {
        var library = PrefabLibrary.ForOpenedProject();
        if (library == null || SelectedObject is not { } selected)
        {
            return false;
        }

        name = name.Trim();
        try
        {
            Prefab prefab;
            if (IsSceneryMode)
            {
                var placements = SelectedPlacements();
                if (placements.Count == 0 || FindScenery() is not { } scenery)
                {
                    return false;
                }

                var origin = placements[0].Placement.Matrix.ToSystem().Translation;
                prefab = library.CaptureScenery(scenery.Asset, placements.Select(entry => entry.Placement).ToList(), origin,
                    name.Length == 0 ? PrefabDefaultName : name);
            }
            else if (SelectionCount > 1)
            {
                if (GroupMembers() is not { } members)
                {
                    return false;
                }

                prefab = library.CaptureGroup(members, name.Length == 0 ? $"Group of {members.Count}" : name);
            }
            else
            {
                if (!PrefabPlacement.TryGetSource(selected.Property, selected.DuplicatedElement, out var source, out _))
                {
                    return false;
                }

                prefab = library.Capture(source, name.Length == 0 ? source.DefaultName : name);
            }

            prefab.Folder = folder;
            using var preview = await RenderPrefabPreviewAsync();
            library.Save(prefab, preview != null ? PngOf(preview) : null);
            Log.WriteLine($"Saved prefab {prefab.Name}", Log.LogType.Info);
            return true;
        }
        catch (Exception e)
        {
            Log.WriteLine($"Prefab {name} couldn't be saved: {e.Message}", Log.LogType.Error);
            return false;
        }
    }

    // The selected instances with where they are, none when something selected isn't an instance of a layout
    private List<(SerializableInstance Asset, vec3 Position)>? GroupMembers()
    {
        var members = new List<(SerializableInstance, vec3)>();
        foreach (var viewportObject in SelectedObjects)
        {
            if (viewportObject.DuplicatedElement != null || viewportObject.Property.Find("[data]")?.GetValue() is not SerializableInstance { LayoutID: not null } asset)
            {
                return null;
            }

            if (members.Any(member => member.Item1 == asset))
            {
                continue;
            }

            members.Add((asset, viewportObject.Render.WorldTransform.Column3.xyz));
        }

        return members;
    }

    // A picture of the selection on its own, rendered on the render thread between two frames: the rest of the scene hidden, the
    // camera at a three quarter view framing it. None when the scene isn't rendering
    internal Task<Bitmap?> RenderPrefabPreviewAsync()
    {
        var context = _renderContext;
        var renderer = _renderer;
        var scene = _scene;
        if (context == null || renderer == null || scene == null || !_renderInit || SelectedObject == null)
        {
            return Task.FromResult<Bitmap?>(null);
        }

        var properties = SelectedObjects.Select(viewportObject => viewportObject.Property).ToHashSet();
        var elements = SelectedObjects.Where(viewportObject => viewportObject.DuplicatedElement != null).Select(viewportObject => viewportObject.DuplicatedElement!.Path).ToList();
        bool IsShown(ViewportObject viewportObject) => properties.Contains(viewportObject.Property) && (elements.Count == 0 || elements.Any(path => IsOfElement(viewportObject, path)));
        var completion = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.QueueRenderAction(() =>
        {
            try
            {
                completion.TrySetResult(PreviewRender.Render(context, renderer, scene, _viewportObjects, IsShown, PreviewImage.Size));
            }
            catch (Exception e)
            {
                Log.WriteLine($"Couldn't take a picture of the selection: {e.Message}", Log.LogType.Warning);
                completion.TrySetResult(null);
            }
        });
        // A viewport that isn't rendering only gets to the picture once it does
        return Task.WhenAny(completion.Task, Task.Delay(PreviewTimeout)).ContinueWith(_ => completion.Task.IsCompletedSuccessfully ? completion.Task.Result : null);
    }

    private static readonly TimeSpan PreviewTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The picture as the PNG the prefab keeps next to its file
    /// </summary>
    internal static byte[] PngOf(Bitmap picture)
    {
        using var png = new MemoryStream();
        picture.Save(png);
        // Avalonia encodes a snapshot of the pixels without holding on to the bitmap, which the caller may have let go of (see
        // PreviewImage.Scale)
        GC.KeepAlive(picture);
        return png.ToArray();
    }

    /// <summary>
    /// Whether the prefab can go into the chunk the viewport shows
    /// </summary>
    internal bool CanPlacePrefab(Prefab prefab)
    {
        return IsChunkViewport && _document?.DocumentModel is LevelChunk chunk && PrefabLibrary.ForOpenedProject() is { } library
               && PrefabPlacement.CanPlace(library, prefab, chunk, _document, out _);
    }

    /// <summary>
    /// Places the prefab where the ray through the viewport point hits the chunk's collision, or at the cursor when it hits nothing
    /// </summary>
    internal bool PlacePrefabAt(Prefab prefab, float x, float y)
    {
        HidePrefabPreview();
        if (_editingContext != null && TryHitCollision(x, y, out var hit))
        {
            _editingContext.SetCursorCoordinates(hit);
        }

        return PlacePrefab(prefab);
    }

    // Where a prefab let go of at the viewport point goes: where the ray hits the collision, else the cursor, in front of the camera
    // without one
    private vec3 PrefabDropPoint(float x, float y) => TryHitCollision(x, y, out var hit) ? hit : NewResourcePosition();

    /// <summary>
    /// Shows the prefab dragged over the viewport point where letting it go there places it
    /// </summary>
    internal void ShowPrefabPreview(Prefab prefab, float x, float y)
    {
        var context = _renderContext;
        if (context == null || !_renderInit)
        {
            return;
        }

        var at = PrefabDropPoint(x, y);
        if (_prefabPreview is { } shown && ReferenceEquals(shown.Prefab, prefab))
        {
            context.QueueRenderAction(() => shown.MoveTo(at));
            return;
        }

        HidePrefabPreview();
        var preview = new PrefabPreview(prefab, PrefabPreview.PartsOf(prefab));
        _prefabPreview = preview;
        context.QueueRenderAction(() =>
        {
            if (!_renderInit || _renderContext != context || _scene == null)
            {
                return;
            }

            preview.Show(context, _scene, at, prefab.Kind == PrefabKind.Scenery ? PreviewScenery(prefab) : []);
            _shownPrefabPreview = preview;
        });
    }

    /// <summary>
    /// Takes the dragged prefab's preview away, it left the viewport or got let go of
    /// </summary>
    internal void HidePrefabPreview()
    {
        if (_prefabPreview is not { } preview)
        {
            return;
        }

        _prefabPreview = null;
        _renderContext?.QueueRenderAction(() =>
        {
            if (_shownPrefabPreview == preview)
            {
                _shownPrefabPreview = null;
            }

            if (_scene != null)
            {
                preview.Remove(_scene);
            }
        });
    }

    // Read the first time the prefab is dragged over the scene and again once its file or its meshes changed. One that doesn't read
    // shows where it goes all the same
    private List<SceneryPlacement> PreviewScenery(Prefab prefab)
    {
        var key = prefab.ModelPath is { } path && File.Exists(path) ? $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}" : null;
        var assetManager = AssetManager.Get();
        if (key != null && _previewSceneries.TryGetValue(key, out var placements) && placements.All(placement => assetManager.DoesAssetExist(placement.Model)))
        {
            return placements;
        }

        try
        {
            placements = PrefabPreview.ReadScenery(prefab);
        }
        catch (Exception e)
        {
            Log.WriteLine($"Prefab {prefab.Name}'s meshes couldn't be read for its preview: {e.Message}", Log.LogType.Debug);
            return [];
        }

        if (key != null)
        {
            _previewSceneries[key] = placements;
        }

        return placements;
    }

    private void DrawPrefabPreview(PrimitiveRenderer renderer, FrameCamera camera)
    {
        _shownPrefabPreview?.Draw(renderer, camera);
    }

    /// <summary>
    /// Places the prefab at the cursor, selected and shown in the inspector, as one step to undo
    /// </summary>
    internal bool PlacePrefab(Prefab prefab)
    {
        var library = PrefabLibrary.ForOpenedProject();
        if (library == null || _document?.DocumentModel is not LevelChunk chunk || _renderContext == null || _editingContext == null)
        {
            return false;
        }

        if (!PrefabPlacement.CanPlace(library, prefab, chunk, _document, out var reason))
        {
            Log.WriteLine($"Prefab {prefab.Name} can't be placed here: {reason}", Log.LogType.Warning);
            return false;
        }

        try
        {
            // Where everything of it goes, what dragging it over the scene showed
            var at = NewResourcePosition();
            switch (prefab.Kind)
            {
                case PrefabKind.Instance:
                    PlaceInstances([(library.PlaceInstance(prefab, chunk), at)], $"Placed {prefab.Name}");
                    break;
                case PrefabKind.Group:
                    PlaceInstances(library.PlaceGroup(prefab, chunk).Select(placed => ((IAsset)placed.Instance, (vec3?)(at + placed.Offset))).ToList(), $"Placed {prefab.Name}");
                    break;
                case PrefabKind.Scenery:
                    if (FindScenery() is not { } scenery)
                    {
                        return false;
                    }

                    // The meshes are edited in the scenery mode
                    SetEditMode(ViewportEditMode.Scenery);
                    SetSceneryTarget(false);
                    InsertPlacements(library.PlaceScenery(prefab, scenery.Data, new System.Numerics.Vector3(at.x, at.y, at.z)), $"Placed {prefab.Name}");
                    break;
                default:
                    PlaceElement(prefab);
                    break;
            }
        }
        catch (Exception e)
        {
            Log.WriteLine($"Prefab {prefab.Name} couldn't be placed: {e.Message}", Log.LogType.Error);
            return false;
        }

        return true;
    }

    // The element goes into its list and the resource's objects get made again, the ones standing for it are moved to the cursor
    // and the first of them selected, one step to undo
    private void PlaceElement(Prefab prefab)
    {
        var placing = _document!.History.BeginGroup($"Placed {prefab.Name}");
        PropertyNode element;
        _isPlacingElement = true;
        try
        {
            element = PrefabPlacement.PlaceElement(prefab, _document);
        }
        catch
        {
            placing.Dispose();
            throw;
        }
        finally
        {
            _isPlacingElement = false;
        }

        ShowPlacedElement(element, placing);
    }

    /// <summary>
    /// The data node of the chunk's resource of the asset type (its links, its particles), none when the chunk has no such resource
    /// </summary>
    internal PropertyNode? FindResourceData(Type assetType)
    {
        return _document?.PropertyGraph.Root.Find(nameof(LevelChunk.ChunkResources))?.Children
            .Select(resource => resource.Find("[data]"))
            .FirstOrDefault(data => data?.GetValue()?.GetType() == assetType);
    }

    /// <summary>
    /// Puts a new element at the end of a list of one of the chunk's resources (a link, an emitter) and shows it at the cursor, selected,
    /// as one step to undo. The node of the element, none when the chunk has no such resource
    /// </summary>
    internal PropertyNode? CreateElement(Type resourceAssetType, string listPath, object element, string description)
    {
        var list = FindResourceData(resourceAssetType)?.Find(listPath);
        if (list == null || _document == null)
        {
            Log.WriteLine($"The chunk has no {PrefabLibrary.Describe(resourceAssetType).ToLowerInvariant()} to put it into", Log.LogType.Warning);
            return null;
        }

        if (list.IsFull)
        {
            Log.WriteLine($"{list.Name} has {list.MaxElements}, as many as the game takes", Log.LogType.Warning);
            return null;
        }

        var placing = _document.History.BeginGroup(description);
        var count = (list.GetValue() as System.Collections.IList)?.Count ?? list.Children.Count;
        PropertyNode? node;
        _isPlacingElement = true;
        try
        {
            node = list.InsertElement(count, element);
        }
        finally
        {
            _isPlacingElement = false;
        }

        if (node == null)
        {
            placing.Dispose();
            return null;
        }

        ShowPlacedElement(node, placing);
        return node;
    }

    // Makes the resource's objects again with the element among them, moves the element's objects that have a position to the cursor
    // and selects the first of them. The group ends once they're there
    private void ShowPlacedElement(PropertyNode element, IDisposable placing)
    {
        var resource = _document!.PropertyGraph.Find(element.Path[..element.Path.IndexOf("[data]", StringComparison.Ordinal)]);
        if (resource == null)
        {
            placing.Dispose();
            return;
        }

        var elementPath = element.Path;
        var cursorCoords = NewResourcePosition();
        RebuildViewportObjects(resource, viewportObject => IsOfElement(viewportObject, elementPath) && viewportObject.Render.IsSelectable, true, viewportObjects =>
        {
            using (placing)
            {
                foreach (var viewportObject in viewportObjects.Where(viewportObject => IsOfElement(viewportObject, elementPath) && viewportObject.Position != null
                                                                                     && viewportObject.PositionConverter == null))
                {
                    viewportObject.Render.SetPosition(cursorCoords);
                    viewportObject.Position!.SetValue(ViewportObject.PositionValue(viewportObject.Position, cursorCoords));
                }
            }
        });
    }

    // The objects of an element are named after the paths of its properties
    private static bool IsOfElement(ViewportObject viewportObject, string elementPath)
    {
        var name = viewportObject.DocumentName;
        return name.EndsWith(elementPath, StringComparison.Ordinal) || name.Contains($"{elementPath}.", StringComparison.Ordinal) || name.Contains($"{elementPath}[", StringComparison.Ordinal);
    }
}
