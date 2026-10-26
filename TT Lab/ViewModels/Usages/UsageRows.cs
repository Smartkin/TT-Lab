using System.Collections.Generic;
using Avalonia.Media.Imaging;
using TT_Lab.Assets;
using TT_Lab.Project.Links;

namespace TT_Lab.ViewModels.Usages;

// What keeps links to what's looked for: an asset, a prefab or a build profile, with where it keeps them
internal sealed class UsageHolderRow
{
    // The holder's key in the link index: an asset's URI, file: and a file's path in the project's folder
    public required string Key { get; init; }

    // The asset holding the links, none for a file
    public IAsset? Asset { get; init; }

    public required string Caption { get; init; }

    public string? Detail { get; init; }

    public Bitmap? Icon { get; init; }

    public List<UsageRow> Locations { get; } = [];

    public bool IsExpanded { get; set; } = true;

    public string Count => Locations.Count == 1 ? "1 link" : $"{Locations.Count} links";
}

// A link of a holder to what's looked for: where it is, captioned the way the inspector names it
internal sealed class UsageRow
{
    public required UsageHolderRow Holder { get; init; }

    public required LinkUsage Usage { get; init; }

    public required string Caption { get; init; }

    // How it's written when it isn't the URI of what's looked for: a behaviour pack's alias, a name
    public string? Detail { get; init; }
}
