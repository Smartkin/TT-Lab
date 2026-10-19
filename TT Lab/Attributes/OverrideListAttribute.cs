using System;

namespace TT_Lab.Attributes;

public enum ListOverride
{
    /// <summary>
    /// The elements are links, a link is its own key
    /// </summary>
    ByUri,
    /// <summary>
    /// The elements are objects told apart by the value of their <see cref="OverrideListAttribute.Key"/> property
    /// </summary>
    ByKey
}

/// <summary>
/// A list of references whose overrides keep what a layer took out and added instead of the whole list, and for
/// <see cref="ListOverride.ByKey"/> lists the changes inside the elements. Lists without it are kept by position
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class OverrideListAttribute(ListOverride kind) : Attribute
{
    public ListOverride Kind => kind;

    /// <summary>
    /// The elements' key property of a <see cref="ListOverride.ByKey"/> list, by its name in the code
    /// </summary>
    public string? Key { get; set; }

    /// <summary>
    /// Whether the order of the elements matters. An unordered list is kept in the order of its keys
    /// </summary>
    public bool Ordered { get; set; } = true;
}
