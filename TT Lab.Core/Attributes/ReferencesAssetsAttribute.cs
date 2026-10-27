using System;

namespace TT_Lab.Attributes;

/// <summary>
/// A class whose <see cref="Assets.LabURI"/> members are links TT Lab follows: an asset's data of it has them as the asset's references
/// (worked out again whenever it's saved with <see cref="Assets.SerializationFlags.FixReferences"/>, what saving an editor does), and
/// deleting what they link to fixes them the way <see cref="OnReferenceDeletedAttribute"/> says. The walk goes into the values the class
/// keeps (lists included) that are of classes marked too: mark the data class and every class of its values holding links
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public class ReferencesAssetsAttribute : Attribute
{
    /// <summary>
    /// The class's links are followed
    /// </summary>
    public ReferencesAssetsAttribute()
    {
    }
}