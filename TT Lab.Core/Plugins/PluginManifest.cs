using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.Mods;
using PluginApiVersions = TT_Lab.Plugins.PluginApi;

namespace TT_Lab.Plugins;

// A plugin part's assembly (a path inside its part's folder, '/' between folders) and its entry type
internal sealed record PluginPart(string Assembly, string Entry);

// A plugin's plugin.json: its ID (a mod ID's grammar, author.name), name, version (semver), the plugin API it was built against, who made
// it, and its parts: a core part of the core alone and an editor part of TT Lab's, at least one. Read strictly (a key this TT Lab doesn't
// know is refused) and written the same bytes for the same manifest. WhyInvalid tells what's wrong with what was read
internal sealed class PluginManifest
{
    public const int CurrentFormat = 1;
    public const string FileName = "plugin.json";
    public const string CoreFolder = "core";
    public const string EditorFolder = "editor";

    public int Format { get; init; } = CurrentFormat;

    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string Version { get; init; }

    public int PluginApi { get; init; } = PluginApiVersions.Version;

    public IReadOnlyList<string> Authors { get; init; } = [];

    public string? Description { get; init; }

    public string? Website { get; init; }

    public PluginPart? Core { get; init; }

    public PluginPart? Editor { get; init; }

    // Only after WhyInvalid found nothing wrong with it
    public SemVer SemanticVersion => SemVer.Parse(Version);

    public static PluginManifest Parse(string text, string where = FileName)
    {
        var json = StrictJson.Parse(text, where);
        var format = json.Int32("Format");
        if (format > CurrentFormat)
        {
            throw new InvalidDataException($"{where} is of format {format}, made for a newer TT Lab (this one reads {CurrentFormat})");
        }

        var manifest = new PluginManifest
        {
            Format = format,
            Id = json.String("Id"),
            Name = json.String("Name"),
            Version = json.String("Version"),
            PluginApi = json.Int32("PluginApi"),
            Authors = json.Strings("Authors"),
            Description = json.OptionalString("Description"),
            Website = json.OptionalString("Website"),
            Core = json.OptionalObject("Core") is { } core ? ReadPart(core) : null,
            Editor = json.OptionalObject("Editor") is { } editor ? ReadPart(editor) : null,
        };
        json.End();
        return manifest;
    }

    // The manifest of a plugin's folder, read strictly (an InvalidDataException naming what's wrong)
    public static PluginManifest Read(string folder)
    {
        var file = Path.Combine(folder, FileName);
        if (!File.Exists(file))
        {
            throw new InvalidDataException($"{folder} has no {FileName}");
        }

        return Parse(File.ReadAllText(file, Encoding.UTF8).TrimStart('﻿'), file);
    }

    private static PluginPart ReadPart(StrictJson json)
    {
        var part = new PluginPart(json.String("Assembly"), json.String("Entry"));
        json.End();
        return part;
    }

    // What's wrong with the manifest, naming the field, none when nothing is
    public string? WhyInvalid()
    {
        if (Format != CurrentFormat)
        {
            return $"its Format is {Format}, a plugin of this TT Lab has {CurrentFormat}";
        }

        if (!ModId.IsValid(Id))
        {
            return $"its Id {Id} isn't a plugin ID: the author's name and the plugin's with one dot between them, lowercase letters, digits, '-' and '_' (smartkin.notes)";
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            return "its Name is empty";
        }

        if (SemVer.WhyNot(Version) is { } whyNotVersion)
        {
            return $"its Version: {whyNotVersion}";
        }

        if (PluginApi < 1)
        {
            return $"its PluginApi is {PluginApi}, the plugin API starts at 1";
        }

        if (Core == null && Editor == null)
        {
            return "it has no part: give it a Core, an Editor or both";
        }

        return WhyInvalid(Core, nameof(Core), CoreFolder) ?? WhyInvalid(Editor, nameof(Editor), EditorFolder);
    }

    private static string? WhyInvalid(PluginPart? part, string name, string folder)
    {
        if (part == null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(part.Entry))
        {
            return $"its {name}'s Entry is empty";
        }

        var path = part.Assembly;
        if (path.Contains('\\') || Path.IsPathRooted(path) || path.Split('/').Any(segment => segment is "" or "." or ".."))
        {
            return $"its {name}'s Assembly {path} isn't a path in its folder: relative, '/' between folders, no '..'";
        }

        if (!path.StartsWith(folder + "/", StringComparison.Ordinal))
        {
            return $"its {name}'s Assembly {path} isn't in its {folder}/ folder";
        }

        return path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? null : $"its {name}'s Assembly {path} isn't a .dll";
    }

    public JObject ToJson()
    {
        var json = new JObject
        {
            ["Format"] = Format,
            ["Id"] = Id,
            ["Name"] = Name,
            ["Version"] = Version,
            ["PluginApi"] = PluginApi,
            ["Authors"] = new JArray(Authors),
            ["Description"] = Description,
            ["Website"] = Website,
        };
        if (Core != null)
        {
            json["Core"] = PartJson(Core);
        }

        if (Editor != null)
        {
            json["Editor"] = PartJson(Editor);
        }

        return json;
    }

    public byte[] ToBytes() => StrictJson.Bytes(ToJson());

    // The plugin.json a core part is carried with (in a mod) and hashed by: the manifest without its editor part, every key in ordinal order
    public byte[] CorePartBytes()
    {
        var json = ToJson();
        json.Remove("Editor");
        return StrictJson.Bytes(Sorted(json));
    }

    private static JObject PartJson(PluginPart part) => new() { ["Assembly"] = part.Assembly, ["Entry"] = part.Entry };

    private static JObject Sorted(JObject json)
    {
        var sorted = new JObject();
        foreach (var property in json.Properties().OrderBy(property => property.Name, StringComparer.Ordinal))
        {
            sorted[property.Name] = property.Value is JObject inner ? Sorted(inner) : property.Value.DeepClone();
        }

        return sorted;
    }
}
