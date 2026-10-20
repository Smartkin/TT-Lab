using System.Collections.Generic;
using Avalonia.Media.Imaging;
using TT_Lab.Assets;
using TT_Lab.Project.Links;

namespace TT_Lab.ViewModels.Usages;

/// <summary>
/// What keeps links to what's looked for: an asset, a prefab or a build profile, with where it keeps them
/// </summary>
public sealed class UsageHolderRow
{
    /// <summary>
    /// The holder's key in the link index: an asset's URI, <c>file:</c> and a file's path in the project's folder
    /// </summary>
    public required string Key { get; init; }

    /// <summary>
    /// The asset holding the links, none for a file
    /// </summary>
    public IAsset? Asset { get; init; }

    public required string Caption { get; init; }

    public string? Detail { get; init; }

    public Bitmap? Icon { get; init; }

    public List<UsageRow> Locations { get; } = [];

    public bool IsExpanded { get; set; } = true;

    public string Count => Locations.Count == 1 ? "1 link" : $"{Locations.Count} links";
}

/// <summary>
/// A link of a holder to what's looked for: where it is, captioned the way the inspector names it
/// </summary>
public sealed class UsageRow
{
    public required UsageHolderRow Holder { get; init; }

    public required LinkUsage Usage { get; init; }

    public required string Caption { get; init; }

    /// <summary>
    /// How it's written when it isn't the URI of what's looked for: a behaviour pack's alias, a name
    /// </summary>
    public string? Detail { get; init; }
}
