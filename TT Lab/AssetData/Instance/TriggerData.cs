using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using GlmSharp;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Attributes;
using TT_Lab.Attributes.EditorParamWrappers;
using TT_Lab.Extensions;
using TT_Lab.Rendering.Objects;
using TT_Lab.Util;
using TT_Lab.ViewModels;
using TT_Lab.ViewModels.Editors;
using TT_Lab.ViewModels.Editors.PropertyGraph;
using TT_Lab.ViewModels.Interfaces;
using Twinsanity.TwinsanityInterchange.Common;
using Twinsanity.TwinsanityInterchange.Interfaces;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;
using static Twinsanity.TwinsanityInterchange.Enumerations.Enums;
using ObjectInstance = TT_Lab.Assets.Instance.ObjectInstance;
using Trigger = TT_Lab.Assets.Instance.Trigger;

namespace TT_Lab.AssetData.Instance;

[ReferencesAssets]
public class TriggerData : AbstractAssetData
{
    [JsonConstructor]
    internal TriggerData() : base(null)
    {
    }

    // A trigger's and a camera's node keep 35 (TriggerNode::AddInstance doesn't check, more overwrite the node)
    public const int MaxInstances = 35;

    // What the game's triggers have: kind 50 (0 makes a box of the chunk's second reverb), set off by the playable character (every camera
    // and 643 of the 678 triggers of a PS2 disc's levels have its bit alone, none has none: a camera without it is never taken) and checks
    // every 0.3 seconds
    private const UInt32 NewHeader = 0x32;
    private const TriggerActivatorObjects NewActivators = TriggerActivatorObjects.PlayableCharacter;
    private const Single NewCheckInterval = 0.3f;

    public TriggerData(IAsset asset) : base(asset)
    {
        Position = new Vector3(0, 0, 0);
        Rotation = new Vector3(0, 0, 0);
        Scale = new Vector3(1, 1, 1);
        Instances = new List<LabURI>();
        InstancesGrowth = 10;
        ObjectActivatorMask = NewActivators;
        Header = NewHeader;
        CheckInterval = NewCheckInterval;
        DeriveFromHeader();
    }

    public TriggerData(IAsset asset, ITwinTrigger trigger) : this(asset)
    {
        SetTwinItem(trigger);
    }

    public TriggerData(IAsset asset, LabURI package, String? variant, TwinTrigger trigger, Int32? layoutId) : this(asset)
    {
        ObjectActivatorMask = trigger.ObjectActivatorMask;
        Position = new Vector3(trigger.Position.X, trigger.Position.Y, trigger.Position.Z);
        SetGameRotation(trigger.Rotation);
        Scale = new Vector3(trigger.Scale.X, trigger.Scale.Y, trigger.Scale.Z);
        Instances = new(trigger.Instances.Count);
        foreach (var inst in trigger.Instances)
        {
            Instances.Add(AssetManager.Get().GetUriByTwinId<ObjectInstance>(Owner, inst, layoutId));
        }
        Header = trigger.Header;
        DeriveFromHeader();
        CheckInterval = trigger.CheckInterval;
        InstancesGrowth = trigger.InstancesGrowth;
        OnEnterOnce = 0;
        OnEnter = 0;
        OnStay = 0;
        OnExit = 0;
    }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "What sets the trigger off, a bit per type of object. Triggers of the playable character's bit alone (only the player then) or of none (any playable character) are checked by the characters themselves every frame unless they send a message on leaving, the others check their box every check interval for instances of those types")]
    [EditorCaptionIn("Camera", hint: "A camera needs the playable character's bit, which every camera of the game's levels has alone: the characters offer the cameras they're in to the camera controller every frame. Without it the camera checks its box for nothing")]
    [EditorLinkedField(typeof(NotASoundBox), nameof(Kind))]
    public TriggerActivatorObjects ObjectActivatorMask { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "Where the middle of the box is")]
    public Vector3 Position { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The box's turns in degrees, about X, then Y, then Z like an object instance's, which the game keeps as a quaternion")]
    public Vector3 Rotation { get; set; }

    // The quaternion the game has (x, y, z, then w), built while the rotation is still the angles worked out of it: no angles give its
    // bits back
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public Vector4? GameRotation { get; set; }

    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "Half the box's size along each of its axes: it reaches from -scale to scale around its middle")]
    public Vector3 Scale { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "Object instances of the trigger's layout also told the messages the trigger sends, with what set it off as the event's argument. The game finds them by their index among the layout's object instances and keeps 35")]
    [EditorCaptionIn("Camera", hint: "Object instances of the camera's layout: the follow camera frames them with Frames Instances, and each gets a camera event when something enters the box. The game finds them by their index among the layout's object instances and keeps 35. The camera layouts (1 and 4) hold no object instances, only cameras in a layout with some can list them (the game's 5 boss cameras of layout 0)")]
    [EditorParam(UriLinkViewModel.BrowseType, typeof(ObjectInstance))]
    [EditorParam(UriLinkViewModel.BrowseScope, UriLinkViewModel.Scope.Chunk)]
    [EditorParam(DocumentCollectionViewModel.MaxCount, MaxInstances)]
    [OnReferenceDeleted(DeletedReferenceAction.Remove)]
    [OverrideList(ListOverride.ByUri)]
    [EditorLinkedField(typeof(NotASoundBox), nameof(Kind))]
    public List<LabURI> Instances { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Header (raw)", Hint = "The kind byte, the message bits and the polling bit as one word, edited through the fields below")]
    [EditorLinkedField(typeof(Trigger1HeaderController), nameof(OnEnterOnceEnabled))]
    [EditorLinkedField(typeof(Trigger2HeaderController), nameof(OnEnterEnabled))]
    [EditorLinkedField(typeof(Trigger3HeaderController), nameof(OnStayEnabled))]
    [EditorLinkedField(typeof(Trigger4HeaderController), nameof(OnExitEnabled))]
    [EditorLinkedField(typeof(KindHeaderController), nameof(Kind))]
    [EditorLinkedField(typeof(NotPolledHeaderController), nameof(NotPolled))]
    public UInt32 Header { get; set; }

    [Editable(Hint = "The kind the game's tools gave the trigger, 50 on most, nothing reads it but for 0: that makes the trigger a box of its chunk's second reverb instead (the sounds take the chunk's box reverb, which scripts set with SetReverb, while the listener is in one of them; 7 a chunk), which only takes the trigger's position, rotation and scale")]
    [EditorCaptionIn("Camera", "Priority", "Of the cameras the playable character is in, the camera controller takes the one of the highest priority, the one in use on a tie (0 on most of the game's cameras, up to 80)")]
    [EditorLinkedField(typeof(HeaderKindController), nameof(Header))]
    public Byte Kind { get; set; }

    [Editable(Caption = "Not polled", Hint = "The trigger never checks its box itself, only the playable characters' own check sets it off (the player alone unless nothing activates it). No trigger of the game's levels has it")]
    [EditorLinkedField(typeof(HeaderNotPolledController), nameof(Header))]
    [EditorLinkedField(typeof(NotASoundBox), nameof(Kind))]
    public Boolean NotPolled { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable(Caption = "Check interval", Hint = "Seconds between two checks of what's inside the box, 0.3 on nearly every trigger of the game's levels. The triggers the characters check themselves don't use it")]
    [EditorCaptionIn("Camera", hint: "Seconds between two checks of the box, which send what enters it and the camera's instances a camera event (0, every frame, on most cameras of the game's levels). The characters offer the cameras they're in to the camera controller themselves, whatever it says")]
    [EditorLinkedField(typeof(NotASoundBox), nameof(Kind))]
    public Single CheckInterval { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable(Hint = "The instance list's growth step from the tools, 10 everywhere and never read")]
    [EditorHidden]
    public UInt32 InstancesGrowth { get; set; }
    
    [Editable(Hint = "Header bit 11: the first message is sent to what enters the box until anything has been inside it")]
    [EditorLinkedField(typeof(HeaderTrigger1Controller), nameof(Header))]
    [EditorLinkedField(typeof(NotASoundBox), nameof(Kind))]
    [EditorHiddenIn("Camera")]
    public Boolean OnEnterOnceEnabled { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorLinkedField(typeof(Message1Read), nameof(OnEnterOnceEnabled))]
    [EditorLinkedField(typeof(Message1Read), nameof(Kind))]
    [EditorHiddenIn("Camera")]
    public UInt16 OnEnterOnce { get; set; }
    
    [Editable(Hint = "Header bit 8: the second message is sent to what enters the box when the first isn't")]
    [EditorLinkedField(typeof(HeaderTrigger2Controller), nameof(Header))]
    [EditorLinkedField(typeof(NotASoundBox), nameof(Kind))]
    [EditorHiddenIn("Camera")]
    public Boolean OnEnterEnabled { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorLinkedField(typeof(Message2Read), nameof(OnEnterEnabled))]
    [EditorLinkedField(typeof(Message2Read), nameof(Kind))]
    [EditorHiddenIn("Camera")]
    public UInt16 OnEnter { get; set; }
    
    [Editable(Hint = "Header bit 9: the third message is sent to what stays in the box at every check, and to what enters it when neither of the first two is")]
    [EditorLinkedField(typeof(HeaderTrigger3Controller), nameof(Header))]
    [EditorLinkedField(typeof(NotASoundBox), nameof(Kind))]
    [EditorHiddenIn("Camera")]
    public Boolean OnStayEnabled { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorLinkedField(typeof(Message3Read), nameof(OnStayEnabled))]
    [EditorLinkedField(typeof(Message3Read), nameof(Kind))]
    [EditorHiddenIn("Camera")]
    public UInt16 OnStay { get; set; }
    
    [Editable(Hint = "Header bit 10: the fourth message is sent to what leaves the box")]
    [EditorLinkedField(typeof(HeaderTrigger4Controller), nameof(Header))]
    [EditorLinkedField(typeof(NotASoundBox), nameof(Kind))]
    [EditorHiddenIn("Camera")]
    public Boolean OnExitEnabled { get; set; }
    
    [JsonProperty(Required = Required.Always)]
    [Editable]
    [EditorLinkedField(typeof(Message4Read), nameof(OnExitEnabled))]
    [EditorLinkedField(typeof(Message4Read), nameof(Kind))]
    [EditorHiddenIn("Camera")]
    public UInt16 OnExit { get; set; }
    
    // The game turns the box by the quaternion's matrix (MatrixFromRotation, x, y, z, then w): the angles of it, and the quaternion kept
    private void SetGameRotation(Vector4 rotation)
    {
        Rotation = rotation.ToEulerDegrees();
        GameRotation = new Vector4(rotation.X, rotation.Y, rotation.Z, rotation.W);
    }

    // The game's own quaternion while the angles are still the ones worked out of it
    private Vector4 QuaternionOfRotation()
    {
        if (GameRotation != null)
        {
            var angles = GameRotation.ToEulerDegrees();
            if (angles.X == Rotation.X && angles.Y == Rotation.Y && angles.Z == Rotation.Z)
            {
                return new Vector4(GameRotation.X, GameRotation.Y, GameRotation.Z, GameRotation.W);
            }
        }

        return Rotation.ToQuaternion();
    }

    protected override void OnRead() => DeriveFromHeader();

    // Cameras keep their trigger in their own file, which never went through loading the trigger's
    [OnDeserialized]
    private void OnDeserialized(StreamingContext context) => DeriveFromHeader();

    /// <summary>
    /// Sets the header with the fields shown of it
    /// </summary>
    internal void SetHeader(UInt32 header)
    {
        Header = header;
        DeriveFromHeader();
    }

    // The fields the editor shows of the header, which aren't stored: the header is what the game has
    private void DeriveFromHeader()
    {
        OnEnterOnceEnabled = (Header >> 0xB & 0x1) != 0;
        OnEnterEnabled = (Header >> 0x8 & 0x1) != 0;
        OnStayEnabled = (Header >> 0x9 & 0x1) != 0;
        OnExitEnabled = (Header >> 0xA & 0x1) != 0;
        Kind = (Byte)Header;
        NotPolled = (Header >> 0xC & 0x1) != 0;
    }

    protected override void Dispose(Boolean disposing)
    {
        Instances.Clear();
    }

    public override void Import(LabURI package, String? variant, Int32? layoutId)
    {
        var trigger = GetTwinItem<ITwinTrigger>();
        ObjectActivatorMask = trigger.Trigger.ObjectActivatorMask;
        Position = new Vector3(trigger.Trigger.Position.X, trigger.Trigger.Position.Y, trigger.Trigger.Position.Z);
        SetGameRotation(trigger.Trigger.Rotation);
        Scale = new Vector3(trigger.Trigger.Scale.X, trigger.Trigger.Scale.Y, trigger.Trigger.Scale.Z);
        Instances = new List<LabURI>(trigger.Trigger.Instances.Count);
        foreach (var inst in trigger.Trigger.Instances)
        {
            Instances.Add(AssetManager.Get().GetUriByTwinId<ObjectInstance>(Owner, inst, layoutId));
        }
        Header = trigger.Trigger.Header;
        DeriveFromHeader();
        CheckInterval = trigger.Trigger.CheckInterval;
        InstancesGrowth = trigger.Trigger.InstancesGrowth;
        OnEnterOnce = trigger.TriggerMessages[0];
        OnEnter = trigger.TriggerMessages[1];
        OnStay = trigger.TriggerMessages[2];
        OnExit = trigger.TriggerMessages[3];
    }

    public override ITwinItem Export(ITwinItemFactory factory)
    {
        var assetManager = AssetManager.Get();
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        var trigger = new TwinTrigger
        {
            Header = Header,
            ObjectActivatorMask = ObjectActivatorMask,
            CheckInterval = CheckInterval,
            Position = new Vector4(Position.X, Position.Y, Position.Z, 1.0f),
            Rotation = QuaternionOfRotation(),
            Scale = new Vector4(Scale.X, Scale.Y, Scale.Z, 1.0f),
            InstancesGrowth = InstancesGrowth
        };
        CheckCount("instances", Instances.Count, MaxInstances);
        var indexes = LayoutIndexes.Current;
        foreach (var uri in Instances)
        {
            var instance = assetManager.GetAsset(uri);
            trigger.Instances.Add((UInt16)(indexes?.InstanceReference(Owner.LayoutID ?? 0, instance) ?? instance.ExportTwinID));
        }
        trigger.Write(writer);
        writer.Write(OnEnterOnce);
        writer.Write(OnEnter);
        writer.Write(OnStay);
        writer.Write(OnExit);

        writer.Flush();
        ms.Position = 0;
        return factory.GenerateTrigger(ms);
    }

    public override List<ViewportObject> GetViewportObjects(ViewportContext viewportContext, PropertyNode property)
    {
        var visual = BufferGeneration.GetVolumeBuffer(viewportContext.RenderContext).Model!;
        var color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.Orange);
        visual.Diffuse = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * BufferGeneration.VolumeOpacity);
        
        // The cube goes from -1 to 1 before the trigger's scale
        var size = vec3.Ones * 2.0f;
        var offset = -vec3.Ones;
        var editableObject = new EditableObject(viewportContext.RenderContext, visual, Owner.FullDataPath, offset, size);
        color = System.Drawing.Color.FromKnownColor(System.Drawing.KnownColor.Yellow);
        editableObject.SelectedColor = new vec4(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f,  color.A / 255.0f * BufferGeneration.SelectedVolumeOpacity);
        editableObject.UnselectedColor = visual.Diffuse;
        editableObject.SetPosition(Position.ToGlm());
        editableObject.SetRotation(new quat(Rotation.ToRadiansGlm()));
        editableObject.SetScale(Scale.ToGlm());
        editableObject.AddChild(viewportContext.EditingContext.CreateTriggerBillboard());
        
        return [new ViewportObject(editableObject, $"TRIGGER_{property.Path}", property)
        {
            Position = property.Find($"[data].AssetData.{nameof(Position)}"),
            Rotation = property.Find($"[data].AssetData.{nameof(Rotation)}"),
            Scale = property.Find($"[data].AssetData.{nameof(Scale)}"),
            Category = ViewportObjectCategory.Triggers,
        }];
    }

    private class KindHeaderController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            listener.SetValue(listener.GetValue<UInt32>() & 0xFFFFFF00 | linkedViewModel.GetValue<Byte>());
        }
    }

    private class HeaderKindController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            listener.SetValue((Byte)linkedViewModel.GetValue<UInt32>());
        }
    }

    private class NotPolledHeaderController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = listener.GetValue<UInt32>() & ~(1U << 0xC);
            listener.SetValue(linkedViewModel.GetValue<bool>() ? data | 1U << 0xC : data);
        }
    }

    private class HeaderNotPolledController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            listener.SetValue((linkedViewModel.GetValue<UInt32>() >> 0xC & 0x1) != 0);
        }
    }

    // A trigger of kind 0 is a box of its chunk's second reverb, which only takes the trigger's position, rotation and scale
    // (LayoutInstances::RegisterTrigger, SoundBox::Construct); a camera's kind is its priority
    private class NotASoundBox : ReadWhen<TriggerData>
    {
        protected override Boolean IsRead(TriggerData owner) => owner.Kind != 0;

        protected override Boolean IsRead(TriggerData owner, PropertyNode node) => node.Parent?.Target is CameraData || IsRead(owner);
    }

    // A message is only sent with its bit
    private sealed class Message1Read : NotASoundBox
    {
        protected override Boolean IsRead(TriggerData owner) => owner.Kind != 0 && owner.OnEnterOnceEnabled;
    }

    private sealed class Message2Read : NotASoundBox
    {
        protected override Boolean IsRead(TriggerData owner) => owner.Kind != 0 && owner.OnEnterEnabled;
    }

    private sealed class Message3Read : NotASoundBox
    {
        protected override Boolean IsRead(TriggerData owner) => owner.Kind != 0 && owner.OnStayEnabled;
    }

    private sealed class Message4Read : NotASoundBox
    {
        protected override Boolean IsRead(TriggerData owner) => owner.Kind != 0 && owner.OnExitEnabled;
    }

    private class Trigger1HeaderController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = listener.GetValue<UInt32>();
            if (linkedViewModel.GetValue<bool>())
            {
                data |= 1 << 0xB;
            }
            else
            {
                var mask = ~(1 << 0xB);
                data &= (UInt32)mask;
            }
            
            listener.SetValue(data);
        }
    }

    private class HeaderTrigger1Controller : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = linkedViewModel.GetValue<UInt32>();
            listener.SetValue((data >> 0xB & 0x1) != 0);
        }
    }
    
    private class Trigger2HeaderController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = listener.GetValue<UInt32>();
            if (linkedViewModel.GetValue<bool>())
            {
                data |= 1 << 0x8;
            }
            else
            {
                var mask = ~(1 << 0x8);
                data &= (UInt32)mask;
            }
            
            listener.SetValue(data);
        }
    }
    
    private class HeaderTrigger2Controller : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = linkedViewModel.GetValue<UInt32>();
            listener.SetValue((data >> 0x8 & 0x1) != 0);
        }
    }
    
    private class Trigger3HeaderController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = listener.GetValue<UInt32>();
            if (linkedViewModel.GetValue<bool>())
            {
                data |= 1 << 0x9;
            }
            else
            {
                var mask = ~(1 << 0x9);
                data &= (UInt32)mask;
            }
            
            listener.SetValue(data);
        }
    }
    
    private class HeaderTrigger3Controller : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = linkedViewModel.GetValue<UInt32>();
            listener.SetValue((data >> 0x9 & 0x1) != 0);
        }
    }
    
    private class Trigger4HeaderController : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = listener.GetValue<UInt32>();
            if (linkedViewModel.GetValue<bool>())
            {
                data |= 1 << 0xA;
            }
            else
            {
                var mask = ~(1 << 0xA);
                data &= (UInt32)mask;
            }
            
            listener.SetValue(data);
        }
    }
    
    private class HeaderTrigger4Controller : IFieldChange
    {
        public void DataChanged(PropertyNode listener, PropertyNode linkedViewModel)
        {
            var data = linkedViewModel.GetValue<UInt32>();
            listener.SetValue((data >> 0xA & 0x1) != 0);
        }
    }
}