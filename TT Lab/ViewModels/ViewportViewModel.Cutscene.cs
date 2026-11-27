using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Threading;
using GlmSharp;
using ReactiveUI;
using TT_Lab.Rendering.Providers;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.ViewModels;

// What a cutscene's editor does with its viewport: objects it keeps up to date itself (its actors and camera), the scene made again for
// another preview chunk, and looking through the cutscene's camera with the game's lens
internal partial class ViewportViewModel
{
    private sealed record LookingThrough(mat4 View, float FieldOfView);

    // Written on the UI thread, taken on the render thread whole
    private volatile LookingThrough? _lookThrough;
    private mat4? _viewBeforeLookingThrough;
    private bool _wasLookingThrough;
    private Rect? _gameFrame;

    /// <summary>
    /// The game's 4:3 frame while the camera looks through a cutscene's, as fractions of the viewport (the rest is dimmed), none otherwise
    /// </summary>
    public Rect? GameFrame
    {
        get => _gameFrame;
        private set => this.RaiseAndSetIfChanged(ref _gameFrame, value);
    }

    internal bool IsLookingThrough => _lookThrough != null;

    /// <summary>
    /// The viewport's size in the render's pixels
    /// </summary>
    internal vec2 ViewportPixels => new(ViewportSize.x, ViewportSize.y);

    /// <summary>
    /// Shows what a camera of the transform (looking down its -Z) shows with the field of view (radians, from the viewport's top to its
    /// bottom), the game's frame in it; flying the camera waits until it's stopped
    /// </summary>
    internal void LookThrough(mat4 view, float fieldOfView, Rect gameFrame)
    {
        _lookThrough = new LookingThrough(view, fieldOfView);
        GameFrame = gameFrame;
    }

    /// <summary>
    /// The camera flies again from where it was before looking through
    /// </summary>
    internal void StopLookingThrough()
    {
        _lookThrough = null;
        GameFrame = null;
    }

    // On the render thread, before the frame: the camera looking through, or put back once it doesn't any more
    private bool ApplyLookThrough()
    {
        var camera = _scene?.Camera;
        if (camera == null)
        {
            return false;
        }

        var looking = _lookThrough;
        if (looking == null)
        {
            if (_wasLookingThrough)
            {
                _wasLookingThrough = false;
                camera.SetFieldOfView(null);
                if (_viewBeforeLookingThrough is { } before)
                {
                    camera.LocalTransform = before;
                }

                ShowEditorVisuals();
            }

            return false;
        }

        if (!_wasLookingThrough)
        {
            _wasLookingThrough = true;
            _viewBeforeLookingThrough = camera.LocalTransform;
        }

        HideEditorVisuals();

        camera.SetFieldOfView(looking.FieldOfView);
        camera.LocalTransform = looking.View;
        return true;
    }

    // What the game draws: the rest (trigger boxes, positions, paths, cameras, icons, hulls, the gizmo, the cursor and the grids) is the
    // editor's, left out while looking through a cutscene's camera the way a prefab's picture leaves it out (PreviewRender)
    private static readonly HashSet<ViewportObjectCategory> GameCategories =
    [
        ViewportObjectCategory.Scenery, ViewportObjectCategory.DynamicScenery, ViewportObjectCategory.Skydome, ViewportObjectCategory.LinkedScenery,
        ViewportObjectCategory.Instances, ViewportObjectCategory.Particles,
    ];

    private readonly List<Rendering.Renderable> _hiddenWhileLooking = [];
    private readonly List<Rendering.Objects.OGI> _hullsHiddenWhileLooking = [];
    private bool? _editorPrimitivesBeforeLooking;

    // On the render thread every frame while looking through: what got made meanwhile is left out too
    private void HideEditorVisuals()
    {
        if (_renderer != null && _editorPrimitivesBeforeLooking == null)
        {
            _editorPrimitivesBeforeLooking = _renderer.DrawEditorPrimitives;
            _renderer.DrawEditorPrimitives = false;
        }

        foreach (var viewportObject in _viewportObjects)
        {
            if (!GameCategories.Contains(viewportObject.Category))
            {
                Hide(viewportObject.Render);
                continue;
            }

            HideEditorParts(viewportObject.Render);
        }
    }

    private void Hide(Rendering.Renderable renderable)
    {
        if (renderable.IsVisible)
        {
            renderable.IsVisible = false;
            _hiddenWhileLooking.Add(renderable);
        }
    }

    // A game object's icons and its model's collision hulls are the editor's
    private void HideEditorParts(Rendering.Renderable renderable)
    {
        foreach (var child in renderable.Children)
        {
            if (child is Rendering.Scene.Billboard)
            {
                Hide(child);
                continue;
            }

            if (child is Rendering.Objects.OGI { ShowHulls: true } model)
            {
                model.ShowHulls = false;
                _hullsHiddenWhileLooking.Add(model);
            }

            HideEditorParts(child);
        }
    }

    private void ShowEditorVisuals()
    {
        if (_renderer != null && _editorPrimitivesBeforeLooking is { } drawn)
        {
            _renderer.DrawEditorPrimitives = drawn;
        }

        _editorPrimitivesBeforeLooking = null;
        foreach (var renderable in _hiddenWhileLooking)
        {
            renderable.IsVisible = true;
        }

        foreach (var model in _hullsHiddenWhileLooking)
        {
            model.ShowHulls = true;
        }

        _hiddenWhileLooking.Clear();
        _hullsHiddenWhileLooking.Clear();
    }

    /// <summary>
    /// Where the camera is, the way it flies (looking down its -Z); while it looks through a cutscene's camera, where it flew before
    /// </summary>
    internal mat4? FlyingCamera => _wasLookingThrough ? _viewBeforeLookingThrough : _scene?.Camera.LocalTransform;

    /// <summary>
    /// Where something new goes: the cursor, else in front of the camera
    /// </summary>
    internal vec3 CursorPosition => NewResourcePosition();

    /// <summary>
    /// Makes objects an editor keeps up to date itself and puts them into the scene, on the render thread once the scene is built; made gets
    /// them on the UI thread, none when the scene is gone
    /// </summary>
    internal void AddKeptObjects(Func<ViewportContext, IReadOnlyList<ViewportObject>> make, Action<IReadOnlyList<ViewportObject>> made)
    {
        var renderContext = _renderContext;
        if (renderContext == null || _editingContext == null || _renderer == null)
        {
            made([]);
            return;
        }

        renderContext.QueueRenderAction(() =>
        {
            if (!_renderInit || _renderContext != renderContext)
            {
                Dispatcher.UIThread.Post(() => made([]));
                return;
            }

            var objects = make(new ViewportContext(renderContext, _editingContext!, _renderer!));
            AddViewportObjects(objects);
            Dispatcher.UIThread.Post(() => made(objects));
        });
    }

    /// <summary>
    /// Takes objects out of the scene, deselecting them
    /// </summary>
    internal void RemoveKeptObjects(IReadOnlyList<ViewportObject> objects)
    {
        if (objects.Count == 0)
        {
            return;
        }

        if (SelectedObjects.Any(objects.Contains))
        {
            _editingContext?.Deselect();
            SelectedObject = null;
            RaiseSelectionChanged();
        }

        _renderContext?.QueueRenderAction(() => RemoveViewportObjects(objects));
    }

    /// <summary>
    /// Makes the whole scene again of the document (a cutscene shown in another chunk), then tells the UI thread
    /// </summary>
    internal void RebuildScene(Action rebuilt)
    {
        var renderContext = _renderContext;
        if (renderContext == null || _document == null)
        {
            return;
        }

        _editingContext?.Deselect();
        SelectedObject = null;
        RaiseSelectionChanged();
        renderContext.QueueRenderAction(() =>
        {
            if (!_renderInit || _renderContext != renderContext || _document == null)
            {
                return;
            }

            RemoveViewportObjects(_viewportObjects.ToList());
            var viewportContext = new ViewportContext(renderContext, _editingContext!, _renderer!);
            AddViewportObjects(ViewportObjectProviders.Of(_document.DocumentModel, viewportContext, _document.PropertyGraph.Root));
            Dispatcher.UIThread.Post(rebuilt);
        });
    }

    /// <summary>
    /// Whether the scene is built and shown
    /// </summary>
    internal bool IsSceneReady => _renderInit;

    /// <summary>
    /// The scene got built, raised on the UI thread
    /// </summary>
    internal event Action? SceneReady;

    private void TellSceneReady() => Dispatcher.UIThread.Post(() => SceneReady?.Invoke());
}
