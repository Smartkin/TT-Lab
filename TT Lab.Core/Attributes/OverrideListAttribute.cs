using System;

namespace TT_Lab.Attributes;

/// <summary>
/// How the overrides of a list marked <see cref="OverrideListAttribute"/> tell its elements apart
/// </summary>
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
/// <see cref="ListOverride.ByKey"/> lists the changes inside the elements. Lists without it are kept by position: per element while the
/// length stays, else whole
/// </summary>
/// <remarks>
/// It matters wherever several layers change one list: two mods adding to the same chunk's resources both have their additions. Mark a
/// list of links with <see cref="ListOverride.ByUri"/> when the order of what each layer adds doesn't matter much.
/// </remarks>
/// <param name="kind">How the elements are told apart</param>
[AttributeUsage(AttributeTargets.Property)]
public sealed class OverrideListAttribute(ListOverride kind) : Attribute
{
    /// <summary>
    /// How the elements are told apart
    /// </summary>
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
