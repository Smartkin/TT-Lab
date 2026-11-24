using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TT_Lab.Discs;
using TT_Lab.Pc.Packaging;

namespace TT_Lab.Pc.Mods;

// The folder the converter converted the game into, which mods go over: the game itself, all of its assets and in this format, by what the folder's
// manifest.json says and the package next to it
internal sealed class ConvertedGame
{
    private const string ProjectKind = "project";
    private const string DoneState = "Done";
    private const string FailedState = "Failed";

    private const string NotConverted = $"The folder's {PcFormat.ManifestFile} isn't a converted game's: choose the folder the game was converted into";

    private readonly string? _releaseId;
    private readonly string? _releaseName;

    private ConvertedGame(string packageFile, string? releaseId, string? releaseName)
    {
        PackageFile = packageFile;
        _releaseId = releaseId;
        _releaseName = releaseName;
    }

    public string PackageFile { get; }

    // Why mods can't go into the folder, told the player, none when they can: its game then
    public static string? WhyNot(string folder, out ConvertedGame? game)
    {
        game = null;
        if (!Directory.Exists(folder))
        {
            return "The folder isn't there: choose the folder the game was converted into";
        }

        var file = Path.Combine(folder, PcFormat.ManifestFile);
        if (!File.Exists(file))
        {
            return File.Exists(Path.Combine(folder, PcFormat.InProgressFile))
                ? "The conversion into the folder didn't finish: convert the game again"
                : "No game was converted into the folder: convert the game's disc into it with TT Lab Converter first";
        }

        try
        {
            return WhyNotManifest(JObject.Parse(File.ReadAllText(file)), folder, out game);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or FormatException or OverflowException or InvalidCastException)
        {
            return NotConverted;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"The folder's {PcFormat.ManifestFile} can't be read: {exception.Message}";
        }
    }

    private static string? WhyNotManifest(JObject manifest, string folder, out ConvertedGame? game)
    {
        game = null;
        // Other programs' folders have files of the name too
        if (manifest["Converter"] == null || manifest["Source"] is not JObject || manifest["Steps"] is not JObject steps || (int?)manifest["Format"] is not { } format)
        {
            return NotConverted;
        }

        if (format != PcFormat.Number)
        {
            return $"The folder's game was converted by another version of TT Lab Converter (format {format}, mods go into format {PcFormat.Number}): convert the game again with this version's";
        }

        var assets = (string?)(steps["Assets"] as JObject)?["State"];
        if (assets != DoneState)
        {
            return assets == FailedState
                ? "Not all of the game's assets were converted into the folder: convert the game again"
                : "The conversion into the folder left the game's assets out: convert them too";
        }

        // What the package was made of: the folder's last conversion can be another's that left the assets as they were
        if (manifest["Package"] is not JObject package || package["Source"] is not JObject source)
        {
            return NotConverted;
        }

        if ((string?)source["Kind"] == ProjectKind)
        {
            return $"The folder's game was converted from the TT Lab project {(string?)source["Project"]}, mods go over the game itself: convert the game's disc";
        }

        var file = Path.Combine(folder, PcFormat.PackageFile);
        if (WhyNotPackage(file, (string?)package["Index"]) is { } why)
        {
            return why;
        }

        game = new ConvertedGame(file, (string?)source["ReleaseId"], (string?)source["ReleaseName"]);
        return null;
    }

    private static string? WhyNotPackage(string file, string? index)
    {
        if (!File.Exists(file))
        {
            return $"The folder has no {PcFormat.PackageFile}: convert the game again";
        }

        try
        {
            return PackageBase.HashOfIndex(file) == index ? null : $"The folder's {PcFormat.PackageFile} isn't the one its {PcFormat.ManifestFile} tells of: convert the game again";
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return $"The folder's {PcFormat.PackageFile} can't be read ({exception.Message}): convert the game again";
        }
    }

    // Why mods of the disc's release can't go over the game, none when they can
    public string? WhyNotOf(DetectedRelease disc)
    {
        return _releaseId == disc.Id
            ? null
            : $"The folder's game is {_releaseName ?? _releaseId ?? "of no known release"}, the disc the mods are installed on is {disc.Name}: choose the folder that disc was converted into";
    }
}
