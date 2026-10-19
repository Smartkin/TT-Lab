using System.Collections.Generic;
using GlmSharp;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Instance;
using TT_Lab.Assets;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Objects;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;

namespace TT_Lab.Rendering.Providers;

// An object instance drawn with its object's model where it stands, turned like it, a box for an object without a model
internal sealed class ObjectInstanceDataObjects : ViewportObjectProvider<ObjectInstanceData>
{
    public override List<ViewportObject> GetViewportObjects(ObjectInstanceData data, ViewportContext viewportContext, PropertyNode property)
    {
        var model = ModelOf(data, property);
        var editableObject = CreateVisual(viewportContext.RenderContext, model, data.GetOwner().FullDataPath);
        editableObject.SetPosition(data.Position.ToGlm());
        editableObject.SetRotation(new quat(data.Rotation.ToRadiansGlm()));
        var objectProperty = property.Find($"[data].AssetData.{nameof(ObjectInstanceData.ObjectId)}");
        return [new ViewportObject(editableObject, $"INSTANCE_{property.Path}", property)
        {
            Position = property.Find($"[data].AssetData.{nameof(ObjectInstanceData.Position)}"),
            Rotation = property.Find($"[data].AssetData.{nameof(ObjectInstanceData.Rotation)}"),
            Category = ViewportObjectCategory.Instances,
            // The object gives the instance its model, wherever the object changes (through another instance's link, in its own editor).
            // Another model is easier to make from scratch
            RenderDependencies = objectProperty == null ? [] : [objectProperty],
            Refresh = () => ModelOf(data, property) == model,
            Draws = uri => uri == model,
        }];
    }

    /// <summary>
    /// What an instance drawn with the model looks like in a viewport, at the origin: the model, a box without one
    /// </summary>
    internal static EditableObject CreateVisual(RenderContext context, LabURI model, string name)
    {
        Renderable visual;
        vec3 size;
        vec3 offset;
        if (model == LabURI.Empty)
        {
            visual = context.MeshService.GetMesh(LabURI.Box).Model!;
            visual.Scale(vec3.Ones * 0.5f);
            size = vec3.Ones;
            offset = -vec3.Ones * 0.5f;
        }
        else
        {
            var ogiData = AssetManager.Get().GetAssetData<OGIData>(model);
            visual = new OGI(context, context.SkeletonManager, context.MeshService, ogiData);
            (offset, size) = ogiData.GetBounds();
        }

        var editableObject = new EditableObject(context, visual, name, offset, size);
        editableObject.Init();
        return editableObject;
    }

    /// <summary>
    /// The model the instance's object draws it with, in a chunk's document the chunk's version of the object
    /// </summary>
    internal static LabURI ModelOf(ObjectInstanceData data, PropertyNode property)
    {
        if (property.Find($"[data].AssetData.{nameof(ObjectInstanceData.ObjectId)}[data]")?.Target is IAsset objectAsset)
        {
            return ObjectInstanceData.ModelOf(objectAsset.GetData<GameObjectData>());
        }

        var assetManager = AssetManager.Get();
        return data.ObjectId == LabURI.Empty || !assetManager.DoesAssetExist(data.ObjectId) ? LabURI.Empty : ObjectInstanceData.ModelOf(assetManager.GetAssetData<GameObjectData>(data.ObjectId));
    }
}
