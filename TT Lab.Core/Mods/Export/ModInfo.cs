using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkiaSharp;
using TT_Lab.Project;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Mods.Export;

// What the project exports itself as, <project>/mod/mod.json with mod/preview.png next to it (the mods design's decision 3): the mod's ID
// (fixed once it's exported, changing it asks first: players and the mods depending on it see another mod), name, the version it was last
// exported as, authors, description, the ranges it takes of the mods it depends on, the user packages it leaves out and the versions of the
// game it names releases for (none chosen: every version it has something of). Read leniently, a key this TT Lab doesn't know left alone,
// a value of another type refused; written after every export
internal sealed class ModInfo
{
    public const string FolderName = "mod";
    public const string FileName = "mod.json";
    public const string PreviewName = "preview.png";
    public const int CurrentFormat = 1;

    // The preview's largest size, a picture past it scaled down to fit
    public const int MostPreviewWidth = 1280;
    public const int MostPreviewHeight = 720;

    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    // The version to export
    public string Version { get; set; } = "1.0.0";

    // The version it was last exported as, none before the first export: its ID is fixed from then on
    public string? LastVersion { get; set; }

    public List<string> Authors { get; set; } = [];

    public string? Description { get; set; }

    // By the mods' IDs, the versions of them it takes (VersionRange)
    public Dictionary<string, string> Dependencies { get; set; } = new(StringComparer.Ordinal);

    // The user packages left out, by their names
    public List<string> ExcludedPackages { get; set; } = [];

    // The versions of the game it names releases for, none for every version it has something of
    public List<GamePlatform>? Platforms { get; set; }

    // The preview's PNG, none without one
    public byte[]? Preview { get; set; }

    public bool HasBeenExported => LastVersion != null;

    public static string FolderOf(string projectFolder) => Path.Combine(projectFolder, FolderName);

    public static string PathOf(string projectFolder) => Path.Combine(FolderOf(projectFolder), FileName);

    public static string PreviewPathOf(string projectFolder) => Path.Combine(FolderOf(projectFolder), PreviewName);

    // The project's mod.json, none when it has none; an InvalidDataException saying what's wrong with one that doesn't read
    public static ModInfo? Read(string projectFolder)
    {
        var path = PathOf(projectFolder);
        if (!File.Exists(path))
        {
            return null;
        }

        JObject json;
        try
        {
            using var reader = new JsonTextReader(new StringReader(File.ReadAllText(path))) { DateParseHandling = DateParseHandling.None };
            json = JObject.Load(reader);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{path} isn't JSON: {exception.Message}", exception);
        }

        if (json["Format"] is { Type: JTokenType.Integer } format && (long)format > CurrentFormat)
        {
            throw new InvalidDataException($"{path} is of format {format}, made by a newer TT Lab (this one reads {CurrentFormat})");
        }

        var info = new ModInfo
        {
            Id = Text(json, "Id", path) ?? string.Empty,
            Name = Text(json, "Name", path) ?? string.Empty,
            LastVersion = Text(json, "Version", path),
            Authors = Texts(json, "Authors", path),
            Description = Text(json, "Description", path),
            ExcludedPackages = Texts(json, "ExcludedPackages", path)
        };
        info.Version = info.LastVersion is { } last ? NextVersion(last) : "1.0.0";
        if (json["Dependencies"] is { Type: not JTokenType.Null } dependencies)
        {
            if (dependencies is not JObject ranges || ranges.Properties().Any(range => range.Value.Type != JTokenType.String))
            {
                throw new InvalidDataException($"{path}'s Dependencies are the ranges of the mods by their IDs");
            }

            foreach (var range in ranges.Properties())
            {
                info.Dependencies[range.Name] = (string)range.Value!;
            }
        }

        if (json["Platforms"] is { Type: not JTokenType.Null })
        {
            info.Platforms = Texts(json, "Platforms", path)
                .Select(platform => Enum.TryParse<GamePlatform>(platform, false, out var parsed) && Enum.IsDefined(parsed)
                    ? parsed
                    : throw new InvalidDataException($"{path} names the version {platform}, which isn't PS2 or Xbox")).Distinct().ToList();
        }

        var preview = PreviewPathOf(projectFolder);
        if (File.Exists(preview))
        {
            info.Preview = File.ReadAllBytes(preview);
        }

        return info;
    }

    // Written into the project's mod folder, the preview with it (taken away when there's none)
    public void Write(string projectFolder)
    {
        var json = new JObject
        {
            ["Format"] = CurrentFormat,
            ["Id"] = Id,
            ["Name"] = Name,
            ["Version"] = LastVersion,
            ["Authors"] = new JArray(Authors),
            ["Description"] = Description,
            ["Dependencies"] = new JObject(Dependencies.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new JProperty(pair.Key, pair.Value))),
            ["ExcludedPackages"] = new JArray(ExcludedPackages.Order(StringComparer.Ordinal)),
            ["Platforms"] = Platforms == null ? JValue.CreateNull() : new JArray(Platforms.Select(platform => platform.ToString()))
        };
        var folder = FolderOf(projectFolder);
        Directory.CreateDirectory(folder);
        WriteAtomically(PathOf(projectFolder), StrictJson.Bytes(json));
        // The IDs of the project's new graphics are made of their data as the mod names it
        ModNames.Forget();
        var preview = PreviewPathOf(projectFolder);
        if (Preview != null)
        {
            WriteAtomically(preview, Preview);
        }
        else if (File.Exists(preview))
        {
            File.Delete(preview);
        }
    }

    // What a project exports as the first time: an ID of the author's name and the project's, the project's name, 1.0.0, the author, every mod
    // of the project at a caret range of its version, every package in
    public static ModInfo Suggest(IProject project, string? author)
    {
        var info = new ModInfo
        {
            Id = ModId.Suggest(author, project.Name),
            Name = project.Name,
            Authors = string.IsNullOrWhiteSpace(author) ? [] : [author.Trim()]
        };
        foreach (var mod in project.LoadedMods)
        {
            info.Dependencies[mod.Id] = DefaultRange(mod.Manifest.Version);
        }

        return info;
    }

    // The ranges of the project's mods: what mod.json has of the ones it names, ^<version> of the others, none of the mods it doesn't have
    public void FollowMods(IProject project)
    {
        var ranges = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var mod in project.LoadedMods)
        {
            ranges[mod.Id] = Dependencies.TryGetValue(mod.Id, out var range) ? range : DefaultRange(mod.Manifest.Version);
        }

        Dependencies = ranges;
    }

    public static string DefaultRange(string version) => $"^{version}";

    // The version after one exported: its patch number bumped, a pre-release's dropped (1.2.0-beta.1 is followed by 1.2.0)
    public static string NextVersion(string version)
    {
        if (!SemVer.TryParse(version, out var parsed))
        {
            return version;
        }

        if (parsed.IsPrerelease)
        {
            return new SemVer(parsed.Major, parsed.Minor, parsed.Patch).ToString();
        }

        return parsed.Patch == int.MaxValue ? version : new SemVer(parsed.Major, parsed.Minor, parsed.Patch + 1).ToString();
    }

    // A picture (PNG, JPEG or what SkiaSharp decodes) as the preview's PNG, scaled down to fit 1280x720; an InvalidDataException for a file
    // that isn't a picture
    public static byte[] PreviewOf(byte[] picture)
    {
        using var stream = new SKMemoryStream(picture);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("The file isn't a picture TT Lab reads (a PNG or JPEG)");
        using var bitmap = SKBitmap.Decode(codec) ?? throw new InvalidDataException("The picture couldn't be read");
        var scale = Math.Min(1.0, Math.Min((double)MostPreviewWidth / bitmap.Width, (double)MostPreviewHeight / bitmap.Height));
        if (scale >= 1.0)
        {
            return Encode(bitmap);
        }

        var info = new SKImageInfo(Math.Max(1, (int)Math.Round(bitmap.Width * scale)), Math.Max(1, (int)Math.Round(bitmap.Height * scale)), SKColorType.Rgba8888,
            SKAlphaType.Unpremul);
        using var scaled = new SKBitmap(info);
        if (!bitmap.ScalePixels(scaled, SKFilterQuality.High))
        {
            throw new InvalidDataException("The picture couldn't be scaled down");
        }

        return Encode(scaled);
    }

    private static byte[] Encode(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void WriteAtomically(string path, byte[] bytes)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(temporary, bytes);
        try
        {
            File.Move(temporary, path, true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    private static string? Text(JObject json, string key, string path)
    {
        return json[key] switch
        {
            null or { Type: JTokenType.Null } => null,
            JValue { Type: JTokenType.String } value => (string?)value,
            _ => throw new InvalidDataException($"{path}'s {key} is text")
        };
    }

    private static List<string> Texts(JObject json, string key, string path)
    {
        return json[key] switch
        {
            null or { Type: JTokenType.Null } => [],
            JArray array when array.All(item => item.Type == JTokenType.String) => array.Select(item => (string)item!).ToList(),
            _ => throw new InvalidDataException($"{path}'s {key} is a list of text")
        };
    }
}
