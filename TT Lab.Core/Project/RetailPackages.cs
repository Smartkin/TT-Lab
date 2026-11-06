using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Project;

/// <summary>
/// The game's packages every project has, each version's global package (the default chunk and the startup's files) and its own (the
/// levels), named the same in every project: TT Lab 1.x named them after the project, and the same asset of the game had another URI in
/// every project
/// </summary>
internal static class RetailPackages
{
    public const string GlobalPs2 = "Global PS2";
    public const string Ps2 = "PS2";
    public const string GlobalXbox = "Global XBOX";
    public const string Xbox = "XBOX";

    public static IReadOnlyList<string> Names { get; } = [GlobalPs2, Ps2, GlobalXbox, Xbox];

    public static string NameOf(GamePlatform platform, bool global) => (platform, global) switch
    {
        (GamePlatform.Xbox, true) => GlobalXbox,
        (GamePlatform.Xbox, false) => Xbox,
        (_, true) => GlobalPs2,
        _ => Ps2
    };

    public static LabURI UriOf(GamePlatform platform, bool global) => new($"res://{NameOf(platform, global)}");

    /// <summary>
    /// Whether the URI is one of the game's packages' or an asset's in one
    /// </summary>
    public static bool IsRetail(LabURI? uri) => Platform(uri) != null;

    /// <summary>
    /// Whether the URI is one of the game's global packages' or an asset's in one
    /// </summary>
    public static bool IsGlobal(LabURI? uri) => uri?.GetPackageName() is GlobalPs2 or GlobalXbox;

    /// <summary>
    /// The version of the game whose package the URI is or is in, null for the project's own packages
    /// </summary>
    public static GamePlatform? Platform(LabURI? uri) => uri?.GetPackageName() switch
    {
        GlobalPs2 or Ps2 => GamePlatform.PS2,
        GlobalXbox or Xbox => GamePlatform.Xbox,
        _ => null
    };

    /// <summary>
    /// Why a package of the project, the project's own one included, can't be named so, null when it can: the game's packages' names are
    /// taken in any case, whatever the project has of the game's packages (a project shared without them gets them unpacked again)
    /// </summary>
    public static string? WhyNotPackageName(string name)
    {
        // Windows drops the dots and spaces at a folder name's end, "PS2." would be the PS2 package's folder there
        var folder = name.Trim().TrimEnd('.', ' ');
        var retail = Names.FirstOrDefault(retail => retail.Equals(folder, StringComparison.OrdinalIgnoreCase));
        return retail == null ? null : $"{retail} is one of the game's packages";
    }
}
