using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.Util;
using PluginApiVersions = TT_Lab.Plugins.PluginApi;

namespace TT_Lab.Mods;

// A mod package's manifest.json: what the mod is (its ID, name, version, authors, description and preview), the TT Lab and plugin API it was
// exported with, its packages (<id> and <id>.<package>), the releases of the game it installs on, the mods it depends on, the plugins whose
// core parts it carries, its engine changes and what it has for each version of the game (informational). Read strictly (StrictJson): a key
// this TT Lab doesn't know is refused, a newer format before anything else. Validate tells what's wrong with what was read
public sealed class ModManifest
{
    public const int CurrentFormat = 1;
    public const string FileName = "manifest.json";

    public int Format { get; init; } = CurrentFormat;

    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string Version { get; init; }

    public IReadOnlyList<string> Authors { get; init; } = [];

    public string? Description { get; init; }

    // preview.png when the mod has a picture
    public string? Preview { get; init; }

    // The TT Lab that exported it
    public string TtLab { get; init; } = CurrentTtLab.ToString();

    public int PluginApi { get; init; } = PluginApiVersions.Version;

    public DateTimeOffset Exported { get; init; }

    // The variation the author's new assets end their names in
    public string? NewAssetVariation { get; init; }

    public IReadOnlyList<string> Packages { get; init; } = [];

    public IReadOnlyList<ReleaseRecord> Releases { get; init; } = [];

    public IReadOnlyList<ModDependency> Dependencies { get; init; } = [];

    public IReadOnlyList<ModPlugin> Plugins { get; init; } = [];

    public EngineManifest? Engine { get; init; }

    // By platform (PS2, Xbox), in that order
    public IReadOnlyList<(string Platform, ModContents Contents)> Contents { get; init; } = [];

    // The core's version: the TT Lab of this core
    public static SemVer CurrentTtLab
    {
        get
        {
            var version = typeof(ModManifest).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new SemVer(version.Major, version.Minor, Math.Max(version.Build, 0));
        }
    }

    // Only after Validate found nothing wrong with it
    public SemVer SemanticVersion => SemVer.Parse(Version);

    public static ModManifest Parse(string text)
    {
        var json = StrictJson.Parse(text, FileName);
        var format = json.Int32("Format");
        if (format > CurrentFormat)
        {
            throw new InvalidDataException($"{FileName} is of format {format}, made by a newer TT Lab (this one reads {CurrentFormat})");
        }

        var manifest = new ModManifest
        {
            Format = format,
            Id = json.String("Id"),
            Name = json.String("Name"),
            Version = json.String("Version"),
            Authors = json.Strings("Authors"),
            Description = json.OptionalString("Description"),
            Preview = json.OptionalString("Preview"),
            TtLab = json.String("TtLab"),
            PluginApi = json.Int32("PluginApi"),
            Exported = json.Time("Exported"),
            NewAssetVariation = json.OptionalString("NewAssetVariation"),
            Packages = json.Strings("Packages"),
            Releases = json.Objects("Releases").Select(release => Read(release, entry => new ReleaseRecord(entry.String("Platform"), entry.String("Id"),
                entry.String("Name"), entry.String("Executable"), entry.String("ExecutableSha256"), entry.String("DiscSha256")))).ToList(),
            Dependencies = json.Objects("Dependencies").Select(dependency => Read(dependency, entry => new ModDependency(entry.String("Id"), entry.String("Range")))).ToList(),
            Plugins = json.Objects("Plugins").Select(plugin => Read(plugin, entry => new ModPlugin(entry.String("Id"), entry.String("Version"), entry.Int32("PluginApi"),
                entry.String("Folder"), entry.String("Sha256")))).ToList(),
            Engine = json.OptionalObject("Engine") is { } engine ? EngineManifest.FromJson(engine) : null,
            Contents = json.Map("Contents").Select(platform => (platform.Key, Read(platform.Value, entry => new ModContents(entry.Int32("Overrides"),
                entry.Int32("NewAssets"), entry.Strings("Chunks"))))).ToList()
        };
        json.End();
        return manifest;
    }

    // Read with a bound: a manifest is a few kilobytes, a mod's is anyone's
    public static ModManifest Read(Stream stream, long mostBytes = ModPackage.MostManifestBytes)
    {
        using var bytes = new MemoryStream();
        var buffer = new byte[1 << 14];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (bytes.Length + read > mostBytes)
            {
                throw new InvalidDataException($"{FileName} is longer than {mostBytes} bytes");
            }

            bytes.Write(buffer, 0, read);
        }

        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes.GetBuffer(), 0, (int)bytes.Length);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException($"{FileName} isn't UTF-8 text");
        }

        // A byte order mark some editors put in front isn't JSON
        return Parse(text.TrimStart('﻿'));
    }

    public JObject ToJson()
    {
        var contents = new JObject();
        foreach (var (platform, platformContents) in Contents)
        {
            contents[platform] = new JObject
            {
                ["Overrides"] = platformContents.Overrides,
                ["NewAssets"] = platformContents.NewAssets,
                ["Chunks"] = new JArray(platformContents.Chunks)
            };
        }

        return new JObject
        {
            ["Format"] = Format,
            ["Id"] = Id,
            ["Name"] = Name,
            ["Version"] = Version,
            ["Authors"] = new JArray(Authors),
            ["Description"] = Description,
            ["Preview"] = Preview,
            ["TtLab"] = TtLab,
            ["PluginApi"] = PluginApi,
            ["Exported"] = StrictJson.TimeText(Exported),
            ["NewAssetVariation"] = NewAssetVariation,
            ["Packages"] = new JArray(Packages),
            ["Releases"] = new JArray(Releases.Select(release => new JObject
            {
                ["Platform"] = release.Platform,
                ["Id"] = release.Id,
                ["Name"] = release.Name,
                ["Executable"] = release.Executable,
                ["ExecutableSha256"] = release.ExecutableSha256,
                ["DiscSha256"] = release.DiscSha256
            })),
            ["Dependencies"] = new JArray(Dependencies.Select(dependency => new JObject { ["Id"] = dependency.Id, ["Range"] = dependency.Range })),
            ["Plugins"] = new JArray(Plugins.Select(plugin => new JObject
            {
                ["Id"] = plugin.Id,
                ["Version"] = plugin.Version,
                ["PluginApi"] = plugin.PluginApi,
                ["Folder"] = plugin.Folder,
                ["Sha256"] = plugin.Sha256
            })),
            ["Engine"] = Engine == null ? JValue.CreateNull() : Engine.ToJson(),
            ["Contents"] = contents
        };
    }

    // The same manifest is the same text: indented, a line feed after every line
    public string ToText() => StrictJson.Text(ToJson());

    // UTF-8 without a byte order mark
    public byte[] ToBytes() => StrictJson.Bytes(ToJson());

    // Everything wrong with the manifest as a mod's, none when it's fine
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (Format is < 1 or > CurrentFormat)
        {
            problems.Add($"The manifest is of format {Format}, this TT Lab reads {CurrentFormat}");
        }

        if (ModId.WhyNot(Id) is { } whyNotId)
        {
            problems.Add(whyNotId);
        }

        if (WhyNotText(Name, MostNameLength, false) is { } whyNotName)
        {
            problems.Add($"The mod's name {whyNotName}");
        }

        if (SemVer.WhyNot(Version) is { } whyNotVersion)
        {
            problems.Add($"The mod's version: {whyNotVersion}");
        }

        for (var i = 0; i < Authors.Count; i++)
        {
            if (WhyNotText(Authors[i], MostNameLength, false) is { } whyNotAuthor)
            {
                problems.Add($"Author {i + 1}'s name {whyNotAuthor}");
            }
        }

        if (Description != null && WhyNotText(Description, MostDescriptionLength, true) is { } whyNotDescription)
        {
            problems.Add($"The description {whyNotDescription}");
        }

        if (Preview != null && Preview != ModPackageLayout.PreviewEntry)
        {
            problems.Add($"The preview is {ModPackageLayout.PreviewEntry} or none, not {Preview}");
        }

        if (SemVer.WhyNot(TtLab) is { } whyNotTtLab)
        {
            problems.Add($"The TT Lab it was exported with: {whyNotTtLab}");
        }

        if (PluginApi < 1)
        {
            problems.Add($"The plugin API {PluginApi} isn't one");
        }

        if (NewAssetVariation != null && !(NewAssetVariation.Length is > 0 and <= 10 && NewAssetVariation.All(char.IsAsciiDigit) && uint.TryParse(NewAssetVariation, out _)))
        {
            problems.Add($"The new assets' variation {NewAssetVariation} isn't a number of 32 bits");
        }

        problems.AddRange(PackageProblems());
        problems.AddRange(ReleaseProblems());
        problems.AddRange(DependencyProblems());
        problems.AddRange(PluginProblems());
        if (Engine != null)
        {
            problems.AddRange(Engine.Problems(Id, Releases, Dependencies));
        }

        problems.AddRange(ContentsProblems());
        return problems;
    }

    // Why this TT Lab can't install or use the mod, none when it can: a newer format, a TT Lab of another major version or a newer one, a
    // plugin built for a plugin API it doesn't load
    public string? WhyNotCompatible() => WhyNotCompatible(CurrentTtLab);

    public string? WhyNotCompatible(SemVer ttLab)
    {
        if (Format > CurrentFormat)
        {
            return $"{Name} needs a newer TT Lab: its manifest is of format {Format}";
        }

        if (!SemVer.TryParse(TtLab, out var exportedWith))
        {
            return $"{Name} doesn't say which TT Lab it was exported with";
        }

        if (exportedWith.Major != ttLab.Major)
        {
            return $"{Name} was exported with TT Lab {exportedWith}, which this TT Lab {ttLab} doesn't read mods of";
        }

        if (exportedWith.Core > ttLab.Core)
        {
            return $"{Name} was exported with TT Lab {exportedWith}, a newer one than this TT Lab {ttLab}";
        }

        var plugin = Plugins.FirstOrDefault(plugin => !PluginApiVersions.LoadsCore(plugin.PluginApi));
        return plugin == null
            ? null
            : $"{Name} carries the plugin {plugin.Id} {plugin.Version} of plugin API {plugin.PluginApi}, this TT Lab loads {PluginApiVersions.OldestCore} to {PluginApiVersions.Version}";
    }

    private const int MostNameLength = 100;
    private const int MostDescriptionLength = 20000;

    private static T Read<T>(StrictJson json, Func<StrictJson, T> read)
    {
        var value = read(json);
        json.End();
        return value;
    }

    private static string? WhyNotText(string? text, int mostLength, bool lines)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "is empty";
        }

        if (text.Length > mostLength)
        {
            return $"is longer than {mostLength} characters";
        }

        return text.Any(character => char.IsControl(character) && !(lines && character is '\n' or '\t' or '\r')) ? "has control characters" : null;
    }

    private IEnumerable<string> PackageProblems()
    {
        if (Packages.Count == 0 || Packages[0] != Id)
        {
            yield return $"The mod's first package is {Id}, its own";
        }

        var prefix = Id + ".";
        foreach (var package in Packages.Skip(1))
        {
            if (!package.StartsWith(prefix, StringComparison.Ordinal))
            {
                yield return $"The package {package} isn't the mod's, its packages are {Id} and {prefix}<a package's name>";
            }
            else if (WhyNotPackagePart(package[prefix.Length..]) is { } whyNot)
            {
                yield return $"The package {package}: {whyNot}";
            }
        }

        // Folders on Windows
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in Packages)
        {
            if (!seen.Add(package))
            {
                yield return $"The mod has the package {package} twice";
            }
        }
    }

    // A package's name after the mod's ID: a folder's name on every system
    private static string? WhyNotPackagePart(string name)
    {
        if (name.Length is 0 or > 64)
        {
            return "a package's name has 1 to 64 characters";
        }

        if (!NameRules.IsAscii(name) || name.Any(character => character is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|'))
        {
            return "a package's name is plain ASCII without / \\ : * ? \" < > |";
        }

        return name.StartsWith(' ') || name.EndsWith(' ') || name.EndsWith('.') ? "a package's name doesn't start with a space or end with a space or a dot" : null;
    }

    private IEnumerable<string> ReleaseProblems()
    {
        if (Releases.Count == 0)
        {
            yield return "The mod names no release of the game it installs on";
        }

        for (var i = 0; i < Releases.Count; i++)
        {
            foreach (var problem in Releases[i].Problems($"Release {i + 1}"))
            {
                yield return problem;
            }
        }

        foreach (var platform in Releases.GroupBy(release => release.Platform).Where(group => group.Count() > 1))
        {
            yield return $"The mod names {platform.Count()} releases of the {platform.Key} version, one per version";
        }
    }

    private IEnumerable<string> DependencyProblems()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dependency in Dependencies)
        {
            if (ModId.WhyNot(dependency.Id) is { } whyNotId)
            {
                yield return $"A dependency's ID: {whyNotId}";
            }
            else if (dependency.Id == Id)
            {
                yield return "The mod depends on itself";
            }
            else if (!seen.Add(dependency.Id))
            {
                yield return $"The mod depends on {dependency.Id} twice";
            }

            if (VersionRange.WhyNot(dependency.Range) is { } whyNotRange)
            {
                yield return $"The range of {dependency.Id}: {whyNotRange}";
            }
        }
    }

    private IEnumerable<string> PluginProblems()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var plugin in Plugins)
        {
            if (ModId.WhyNot(plugin.Id) is { } whyNotId)
            {
                yield return $"A plugin's ID: {whyNotId}";
                continue;
            }

            if (!seen.Add(plugin.Id))
            {
                yield return $"The mod carries {plugin.Id} twice";
            }

            if (SemVer.WhyNot(plugin.Version) is { } whyNotVersion)
            {
                yield return $"The version of the plugin {plugin.Id}: {whyNotVersion}";
            }

            if (plugin.PluginApi < 1)
            {
                yield return $"The plugin {plugin.Id}'s plugin API {plugin.PluginApi} isn't one";
            }

            if (plugin.Folder != ModPlugin.FolderOf(plugin.Id))
            {
                yield return $"The plugin {plugin.Id}'s folder is {ModPlugin.FolderOf(plugin.Id)}, not {plugin.Folder}";
            }

            if (!ReleaseRecord.IsSha256(plugin.Sha256))
            {
                yield return $"The plugin {plugin.Id}'s SHA-256 isn't 64 lowercase hex digits";
            }
        }
    }

    private IEnumerable<string> ContentsProblems()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (platform, contents) in Contents)
        {
            if (platform is not ("PS2" or "Xbox") || !seen.Add(platform))
            {
                yield return $"The contents are by version, PS2 and Xbox once each, not {platform}";
            }

            if (contents.Overrides < 0 || contents.NewAssets < 0 || contents.Chunks.Any(string.IsNullOrWhiteSpace))
            {
                yield return $"The contents of {platform} count overrides and new assets and name chunks";
            }
        }
    }
}

// A mod a mod depends on, by its ID and the versions it takes (a VersionRange)
public sealed record ModDependency(string Id, string Range);

// A plugin whose core part a mod carries in its Folder (plugins/<id>), Sha256 the part's (Util.FileListing of plugin.json and the core's files)
public sealed record ModPlugin(string Id, string Version, int PluginApi, string Folder, string Sha256)
{
    public static string FolderOf(string id) => ModPackageLayout.PluginsFolder + id;
}

// What a mod has of a version of the game: its overrides, its new assets and the chunks it changes
public sealed record ModContents(int Overrides, int NewAssets, IReadOnlyList<string> Chunks);
