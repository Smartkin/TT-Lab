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

/// <summary>
/// Whether the game reads a property, by the object it's a property of (its owner): the inspector grays the property out while it doesn't.
/// A property names its rule with <see cref="ReadWhenAttribute"/>, once per field the rule goes by
/// </summary>
/// <remarks>
/// A rule is made once with its constructor taking no parameters and shared by every document: it keeps no state. It's asked on the UI
/// thread whenever the property's editor is made and whenever a field it's linked to changes; what it throws is logged once (naming the
/// plugin) and leaves the property as it was.
/// </remarks>
/// <example>
/// The test plugin's rule, a note's shade read while it has text:
/// <code>
/// public sealed class ShadeRead : ReadRule&lt;TestNoteData&gt;
/// {
///     protected override bool IsRead(TestNoteData owner) => owner.Text.Length > 0;
/// }
///
/// [JsonProperty]
/// [Editable]
/// [ReadWhen(typeof(ShadeRead), nameof(Text))]
/// public int Shade { get; set; }
/// </code>
/// </example>
/// <typeparam name="TOwner">The class whose properties the rule is of</typeparam>
public abstract class ReadRule<TOwner> : IReadRule where TOwner : class
{
    /// <summary>
    /// A rule, made once by TT Lab with the constructor taking no parameters of the class a <see cref="ReadWhenAttribute"/> names
    /// </summary>
    protected ReadRule()
    {
    }

    /// <summary>
    /// The owner's type, <typeparamref name="TOwner"/>
    /// </summary>
    public Type OwnerType => typeof(TOwner);

    /// <summary>
    /// Whether the game reads the property of this owner
    /// </summary>
    protected abstract Boolean IsRead(TOwner owner);

    /// <summary>
    /// Whether the game reads the property of this owner in what it's in, for rules that depend on it (a camera's trigger is no sound box
    /// whatever its kind); <see cref="IsRead(TOwner)"/> by default
    /// </summary>
    /// <param name="owner">The property's owner</param>
    /// <param name="container">What the owner is a value of, null at the document's top</param>
    // What the owner is in can matter too: a camera's trigger is no sound box whatever its kind
    protected virtual Boolean IsRead(TOwner owner, object? container) => IsRead(owner);

    Boolean IReadRule.IsRead(object owner, object? container) => IsRead((TOwner)owner, container);
}

/// <summary>
/// The rule (a <see cref="ReadRule{TOwner}"/>) says whether the game reads the property, asked again whenever the linked field (its path
/// from the property's owner) changes: one attribute per field the rule goes by
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
public sealed class ReadWhenAttribute : Attribute
{
    /// <summary>
    /// The property is read by the rule's word, asked again when the field changes
    /// </summary>
    /// <param name="rule">The rule's type, a <see cref="ReadRule{TOwner}"/> of the property's owner with a constructor taking no parameters</param>
    /// <param name="linkedField">The field the rule goes by, its path from the property's owner (<c>nameof(Text)</c>, <c>Trigger.Header</c>)</param>
    public ReadWhenAttribute(Type rule, string linkedField)
    {
        Debug.Assert(typeof(IReadRule).IsAssignableFrom(rule) && !rule.IsAbstract, $"{rule.Name} isn't a read rule");
        Rule = rule;
        LinkedField = linkedField;
    }

    /// <summary>
    /// The rule's type
    /// </summary>
    public Type Rule { get; }

    /// <summary>
    /// The field the rule goes by, its path from the property's owner
    /// </summary>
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
