using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.AssetData.Code;
using TT_Lab.AssetData.Cutscenes;
using TT_Lab.Assets;
using TT_Lab.ViewModels.Editors.PropertyGraph;

namespace TT_Lab.ViewModels.Editors.Cutscenes;

/// <summary>
/// The cutscene editor's edits, each through the document's nodes so the history keeps them: keys of a channel put in, moved, given another
/// interpolation and taken out, clips, actors and shots
/// </summary>
internal static class CutsceneEdits
{
    public static PropertyNode KeysOf(PropertyNode channel) => channel.FindChild($".{nameof(CutsceneChannel.Keys)}")!;

    public static CutsceneChannel ChannelOf(PropertyNode channel) => (CutsceneChannel)channel.GetValue()!;

    /// <summary>
    /// The node of the channel's key at the frame, the last of them when there are several
    /// </summary>
    public static PropertyNode? KeyAt(PropertyNode channel, int frame)
    {
        return KeysOf(channel).Children.LastOrDefault(key => key.GetValue() is CutsceneKey { } value && value.Frame == frame);
    }

    /// <summary>
    /// The channel's key at the frame given the value, a new key there made otherwise: it goes the way the key before it does (the visibility
    /// always steps), in the keys' order of frames
    /// </summary>
    public static PropertyNode SetKey(PropertyNode channel, int frame, float value, bool steps = false)
    {
        if (KeyAt(channel, frame) is { } existing)
        {
            if (((CutsceneKey)existing.GetValue()!).Value != value)
            {
                existing.FindChild($".{nameof(CutsceneKey.Value)}")!.SetValue(value);
            }

            return existing;
        }

        var keys = ChannelOf(channel).Keys;
        var before = keys.Where(key => key.Frame < frame).OrderBy(key => key.Frame).LastOrDefault();
        var interpolation = steps ? CutsceneInterpolation.Constant : before?.Interpolation ?? CutsceneInterpolation.Smooth;
        var index = keys.Count(key => key.Frame < frame);
        return KeysOf(channel).InsertElement(index, new CutsceneKey { Frame = frame, Value = value, Interpolation = interpolation })!;
    }

    public static void RemoveKey(PropertyNode channel, int frame)
    {
        while (KeyAt(channel, frame) is { } key)
        {
            KeysOf(channel).RemoveElement(key);
        }
    }

    public static void SetInterpolation(PropertyNode channel, int frame, CutsceneInterpolation interpolation)
    {
        if (KeyAt(channel, frame) is { } key && ((CutsceneKey)key.GetValue()!).Interpolation != interpolation)
        {
            key.FindChild($".{nameof(CutsceneKey.Interpolation)}")!.SetValue(interpolation);
        }
    }

    public static void SetFrame(PropertyNode key, int frame)
    {
        if (((CutsceneKey)key.GetValue()!).Frame != frame)
        {
            key.FindChild($".{nameof(CutsceneKey.Frame)}")!.SetValue(frame);
        }
    }

    public static void SetValue(PropertyNode key, float value)
    {
        if (((CutsceneKey)key.GetValue()!).Value != value)
        {
            key.FindChild($".{nameof(CutsceneKey.Value)}")!.SetValue(value);
        }
    }

    /// <summary>
    /// The keys of the frame among the channel's but the ones kept, taken out: what a key dropped onto them took the place of
    /// </summary>
    public static void RemoveOthersAt(PropertyNode channel, int frame, IReadOnlyCollection<PropertyNode> kept)
    {
        foreach (var key in KeysOf(channel).Children.Where(key => !kept.Contains(key) && key.GetValue() is CutsceneKey { } value && value.Frame == frame).ToList())
        {
            KeysOf(channel).RemoveElement(key);
        }
    }

    public static void SetInt(PropertyNode owner, string name, int value)
    {
        var node = owner.FindChild($".{name}")!;
        if (node.GetValue() is int current && current == value)
        {
            return;
        }

        node.SetValue(value);
    }

    /// <summary>
    /// What an actor's slot is while the cutscene has no queuing object: none, the object gets the actors' models when it's given
    /// </summary>
    public const int NoSlot = -1;

    /// <summary>
    /// The model slot of the queuing object the OGI plays through: one it has the OGI in (an empty slot 0 aside, the cutscene's own), else a
    /// new one at the end, put in through the queuing object's node so it's a step with the actor; <see cref="NoSlot"/> without a queuing object
    /// </summary>
    public static int SlotFor(PropertyNode? queuingData, LabURI ogi)
    {
        if (queuingData == null || queuingData.GetValue() is not GameObjectData gameObject)
        {
            return NoSlot;
        }

        for (var slot = 0; slot < gameObject.ModelSlots.Count; slot++)
        {
            if (gameObject.ModelSlots[slot].Ogi == ogi)
            {
                return slot;
            }
        }

        var slots = queuingData.FindChild($".{nameof(GameObjectData.ModelSlots)}")!;
        // Slot 0 is kept empty for the queuing object itself: an instance of it draws nothing
        if (gameObject.ModelSlots.Count == 0)
        {
            slots.InsertElement(0, new ModelSlot());
        }

        var index = gameObject.ModelSlots.Count;
        slots.InsertElement(index, new ModelSlot { Ogi = ogi });
        return index;
    }

    /// <summary>
    /// A new actor of the OGI, shown and standing at the queuing instance, a clip of the animation given from the start
    /// </summary>
    public static CutsceneActor NewActor(string name, LabURI ogi, int slot, int frames, AnimationData? animation)
    {
        var actor = new CutsceneActor
        {
            Name = name,
            Ogi = ogi,
            ModelSlot = slot,
            X = CutsceneChannel.Of(0),
            Y = CutsceneChannel.Of(0),
            Z = CutsceneChannel.Of(0),
            TurnX = CutsceneChannel.Of(0),
            TurnY = CutsceneChannel.Of(0),
            TurnZ = CutsceneChannel.Of(0),
            Visible = new CutsceneChannel(new CutsceneKey { Frame = 0, Value = 1, Interpolation = CutsceneInterpolation.Constant }),
        };
        if (animation != null)
        {
            actor.Clips.Add(NewClip(animation, 0, frames));
        }

        return actor;
    }

    /// <summary>
    /// A clip of the animation at the frame, as long as the animation plays at its rate, no longer than the cutscene
    /// </summary>
    public static CutsceneClip NewClip(AnimationData animation, int start, int frames)
    {
        var length = Math.Max(1, Math.Min(CycleOf(animation, 0, 0), Math.Max(frames - start, 1)));
        return new CutsceneClip { Animation = animation.ID, Start = start, Length = length };
    }

    /// <summary>
    /// The timeline's frames one cycle of the animation's trimmed frames lasts, at its rate
    /// </summary>
    public static int CycleOf(AnimationData? animation, int trimStart, int trimEnd, bool kept = false)
    {
        if (animation == null)
        {
            return 1;
        }

        var total = Math.Max((int)animation.TotalFrames, 1);
        var span = Math.Clamp(total - Math.Max(trimStart, 0) - Math.Max(trimEnd, 0), 1, total);
        return Math.Max(1, (int)Math.Round(span * (double)CutsceneData.FramesPerSecond / FramesPerSecondOf(animation, kept)));
    }

    /// <summary>
    /// The rate a clip plays its animation's frames at: the animation's, a kept clip's the game's part rate (<see cref="CutsceneBaker.KeptFramesPerSecond"/>)
    /// </summary>
    public static double FramesPerSecondOf(AnimationData? animation, bool kept) =>
        kept ? CutsceneBaker.KeptFramesPerSecond : animation?.DefaultFPS is > 0 ? animation.DefaultFPS : CutsceneData.FramesPerSecond;

    /// <summary>
    /// A shot cut to at the frame, keyed where the camera is there
    /// </summary>
    public static CutsceneShot NewShot(string name, int start, ShotMoment? camera)
    {
        float Degrees(float radians) => radians * 180.0f / MathF.PI;
        var shot = new CutsceneShot { Name = name, Start = start };
        if (camera == null)
        {
            shot.Y = CutsceneChannel.Of(1.5f);
            shot.Z = CutsceneChannel.Of(-5.0f);
            shot.FieldOfView = CutsceneChannel.Of(CutsceneData.DefaultFieldOfView);
            return shot;
        }

        CutsceneChannel At(float value) => new(new CutsceneKey { Frame = start, Value = value, Interpolation = CutsceneInterpolation.Smooth });
        shot.X = At(camera.Position.x);
        shot.Y = At(camera.Position.y);
        shot.Z = At(camera.Position.z);
        shot.TurnX = At(Degrees(camera.Turns.x));
        shot.TurnY = At(Degrees(camera.Turns.y));
        shot.TurnZ = At(Degrees(camera.Turns.z));
        shot.FieldOfView = At(Degrees(camera.FieldOfView));
        return shot;
    }
}
