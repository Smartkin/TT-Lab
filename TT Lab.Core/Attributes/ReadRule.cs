using System;
using System.Diagnostics;
using Twinsanity.TwinsanityInterchange.Common.CameraSubtypes;
using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;

namespace TT_Lab.Attributes;

// Whether the game reads a field, by the field's owner (the object it's a property of) and what the owner is in: the editor grays the
// field out while it doesn't ([ReadWhen])
internal interface IReadRule
{
    Type OwnerType { get; }

    Boolean IsRead(object owner, object? container);
}

public abstract class ReadRule<TOwner> : IReadRule where TOwner : class
{
    public Type OwnerType => typeof(TOwner);

    protected abstract Boolean IsRead(TOwner owner);

    // What the owner is in can matter too: a camera's trigger is no sound box whatever its kind
    protected virtual Boolean IsRead(TOwner owner, object? container) => IsRead(owner);

    Boolean IReadRule.IsRead(object owner, object? container) => IsRead((TOwner)owner, container);
}

// The rule says whether the game reads the property, asked again whenever the linked field (its path from the property's owner) changes:
// one attribute per field the rule goes by
[AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
public sealed class ReadWhenAttribute : Attribute
{
    public ReadWhenAttribute(Type rule, string linkedField)
    {
        Debug.Assert(typeof(IReadRule).IsAssignableFrom(rule) && !rule.IsAbstract, $"{rule.Name} isn't a read rule");
        Rule = rule;
        LinkedField = linkedField;
    }

    public Type Rule { get; }
    public string LinkedField { get; }
}

// The camera rig's followers only take the rate with AtRate (CameraRig's FollowSubtype)
internal sealed class FollowRateRead : ReadRule<CameraSubBase>
{
    protected override Boolean IsRead(CameraSubBase owner) => ((UInt32)owner.Follow & 3) == (UInt32)CameraSubBase.FollowMode.AtRate;
}

// A spline only takes the subtype's offset with TakesOffset (CameraSplineCamera::Read)
internal sealed class SplineOffsetRead : ReadRule<CameraSpline>
{
    protected override Boolean IsRead(CameraSpline owner) => (owner.SplineFlags & ITwinCamera.SplineCameraFlags.TakesOffset) != 0;
}

// The boss camera's curves are only read with Uses Distance Curves (BossCameraAt)
internal sealed class BossCurvesRead : ReadRule<BossCamera>
{
    protected override Boolean IsRead(BossCamera owner) => owner.UsesDistanceCurves;
}
