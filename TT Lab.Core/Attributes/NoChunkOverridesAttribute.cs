using System;

namespace TT_Lab.Attributes;

/// <summary>
/// Data chunks don't get values of their own of, like an object's name, which the game never reads (it only goes by objects' IDs): a chunk's
/// view of a shared asset leaves it out, and an edit of it is the asset's, every chunk's
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class NoChunkOverridesAttribute : Attribute
{
    /// <summary>
    /// The property has no chunk's own values
    /// </summary>
    public NoChunkOverridesAttribute()
    {
    }
}
