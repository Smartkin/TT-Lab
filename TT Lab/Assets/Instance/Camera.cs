using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using TT_Lab.AssetData;
using TT_Lab.AssetData.Instance;
using TT_Lab.ViewModels.Editors.Instance;
using TT_Lab.ViewModels.ResourceTree;
using Twinsanity.TwinsanityInterchange.Enumerations;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;

namespace TT_Lab.Assets.Instance
{
    public class Camera : SerializableInstance
    {
        public override UInt32 Section => Constants.LAYOUT_CAMERAS_SECTION;
        public override String IconPath => "Camera.png";

        public Camera(LabURI package, UInt32 id, String name, String chunk, Int32 layId, ITwinCamera camera) : base(package, id, name, chunk, layId)
        {
            AssetData = new CameraData(this, camera);
            Parameters = new Dictionary<string, object?>
            {
                ["CameraLookAtType"] = null,
                ["CameraPositioningType"] = null
            };
        }

        public Camera()
        {
            Parameters = new Dictionary<string, object?>
            {
                ["CameraLookAtType"] = null,
                ["CameraPositioningType"] = null
            };
        }

        public override Type GetEditorType()
        {
            return typeof(CameraViewModel);
        }

        public override void Deserialize(String json)
        {
            base.Deserialize(json);
            if (Parameters["CameraLookAtType"] != null)
            {
                Parameters["CameraLookAtType"] = Type.GetType((string)Parameters["CameraLookAtType"]!, false);
            }
            if (Parameters["CameraPositioningType"] != null)
            {
                Parameters["CameraPositioningType"] = Type.GetType((string)Parameters["CameraPositioningType"]!, false);
            }
        }

        public override void Serialize(SerializationFlags serializationFlags = SerializationFlags.None)
        {
            if (AssetData != null)
            {
                var camData = (CameraData)AssetData;
                // None once the subtype got taken away
                Parameters["CameraLookAtType"] = camData.CameraLookAt?.GetType();
                Parameters["CameraPositioningType"] = camData.CameraPositioning?.GetType();
            }
            
            base.Serialize(serializationFlags);
        }

        public override AbstractAssetData GetData()
        {
            if (!IsLoaded || AssetData.Disposed)
            {
                AssetData = new CameraData(this, (Type?)Parameters["CameraLookAtType"], (Type?)Parameters["CameraPositioningType"]);
                AssetData.Load(DataLoadPath);
            }
            return AssetData;
        }

        protected override ResourceTreeElementViewModel CreateResourceTreeElement(ResourceTreeElementViewModel? parent = null)
        {
            return new InstanceElementGenericViewModel<Camera>(URI, parent);
        }
    }
}
