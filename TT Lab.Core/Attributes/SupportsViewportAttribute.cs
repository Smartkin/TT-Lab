using System;

namespace TT_Lab.Attributes;

/// <summary>
/// The asset type's editor shows a viewport (<see cref="Assets.IAsset.SupportsViewport"/>): what it shows is what TT Lab's viewport object
/// providers make of the asset's data, a plugin's provider registered by its editor part
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class SupportsViewportAttribute : Attribute
{
    /// <summary>
    /// The asset type's editor shows a viewport
    /// </summary>
    public SupportsViewportAttribute()
    {
    }
}