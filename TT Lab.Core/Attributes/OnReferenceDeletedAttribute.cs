using System;

namespace TT_Lab.Attributes;

/// <summary>
/// What deleting an asset does to a link to it (<see cref="OnReferenceDeletedAttribute"/>)
/// </summary>
public enum DeletedReferenceAction
{
    /// <summary>
    /// The link gets a placeholder asset of the deleted asset's type in its place, the default
    /// </summary>
    ReplaceWithPlaceholder,
    /// <summary>
    /// The link is emptied (<see cref="Assets.LabURI.Empty"/>)
    /// </summary>
    Clear,
    /// <summary>
    /// The link is taken out of its list; in a list of objects, the object holding the link is taken out
    /// </summary>
    Remove
}

/// <summary>
/// What happens to the property's links (a <see cref="Assets.LabURI"/> or a list of them) to an asset when that asset gets deleted: by
/// default they get replaced with a placeholder of the deleted asset's type, which makes no sense for every link (a note's links of a
/// list are taken out)
/// </summary>
/// <param name="action">What deleting does to the links</param>
[AttributeUsage(AttributeTargets.Property)]
public class OnReferenceDeletedAttribute(DeletedReferenceAction action) : Attribute
{
    /// <summary>
    /// What deleting does to the links
    /// </summary>
    public DeletedReferenceAction Action => action;
}
