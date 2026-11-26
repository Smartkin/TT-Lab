using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TT_Lab.Assets;
using TT_Lab.Assets.Code;
using TT_Lab.Assets.Overrides;
using TT_Lab.Attributes;
using TT_Lab.Controls;
using TT_Lab.Project.Links;
using TT_Lab.ViewModels.Editors.Descs;

namespace TT_Lab.ViewModels.Usages;

// Where a holder keeps a link, the way the inspector names it: an asset's metadata and data by their properties' captions down to the link
// (LinkPlaces), a chunk's own values by the asset they're of, a script's or command pack's reference by its line and what it names (the line's
// text its detail), files by their JSON
internal static class UsageCaptions
{
    private const string Between = " › ";
    // So much of a script's line its detail shows
    private const int LongestLine = 120;

    public static string Of(LinkUsage usage, IAsset? holder, ScriptLines? scripts = null)
    {
        var location = usage.Location;
        return location.Kind switch
        {
            LinkExtractors.Metadata when holder != null => Metadata(holder, location.Path),
            LinkExtractors.Data when holder != null => Of(AssetFiles.DataTypeOf(holder), location.Path),
            LinkExtractors.Model => $"Model file{Between}{Of(null, location.Path)}",
            var kind when LinkExtractors.IsScriptKind(kind) => Script(usage, holder, scripts ?? new ScriptLines()),
            _ => Of(null, location.Path) is { Length: > 0 } path ? path : location.Text,
        };
    }

    // A JSON path of a document of the type, by its properties' captions, elements by their indexes and keys by what they are (an asset's
    // name for its URI)
    public static string Of(Type? root, string? path)
    {
        var parts = LinkPlaces.Walk(root, path).Select(Caption).ToList();
        return string.Join(Between, parts);
    }

    private static string Caption(LinkPathStep step)
    {
        if (step.IsElement)
        {
            return step.Name;
        }

        if (step.Property?.GetCustomAttribute<EditableAttribute>()?.Caption is { Length: > 0 } caption)
        {
            return caption;
        }

        if (step.IsKey && step.Name.StartsWith(AssetLinks.UriPrefix, StringComparison.Ordinal))
        {
            return NameOf(new LabURI(step.Name));
        }

        return EditorDesc.ToSpacedWords(step.Property?.Name ?? step.Name);
    }

    // A chunk's own values of an asset it shares by the asset and the value's place in it
    private static string Metadata(IAsset holder, string? path)
    {
        if (holder is not LevelChunk chunk || path == null || LinkPlaces.ChunkValueOf(chunk, path) is not var (overridden, within))
        {
            return Of(holder.GetType(), path);
        }

        var assets = AssetManager.Get();
        var value = assets.DoesAssetExist(overridden) ? OfDocument(assets.GetAsset(overridden), within) : Of(null, within);
        return $"Own values of {NameOf(overridden)}{Between}{value}";
    }

    // A path of an asset's chunk document: its metadata, its data under AssetData
    private static string OfDocument(IAsset asset, string path)
    {
        if (!AssetOverrides.IsDataPath(path))
        {
            return Of(asset.GetType(), path);
        }

        var data = path.Length == AssetOverrides.DataProperty.Length ? string.Empty : path[(AssetOverrides.DataProperty.Length + 1)..];
        return Of(AssetFiles.DataTypeOf(asset), data);
    }

    // A script's reference by where its script is (an object's command pack, a chunk's own value of one), the line it's on there and what it
    // names as it's written
    private static string Script(LinkUsage usage, IAsset? holder, ScriptLines scripts)
    {
        var location = usage.Location;
        var parts = new List<string>();
        if (location.InString && holder != null)
        {
            parts.Add(holder is LevelChunk ? Metadata(holder, location.Path) : Of(AssetFiles.DataTypeOf(holder), location.Path));
        }

        if (scripts.LineOf(holder, location) is { } line)
        {
            parts.Add($"Line {line.Number}");
        }

        parts.Add(WhatScriptNames(location));
        return string.Join(Between, parts);
    }

    // What a reference names and how: a name or a number as it's written, a URI by saying so
    private static string WhatScriptNames(LinkLocation location)
    {
        var noun = LinkExtractors.ReferenceKindOf(location.Kind) switch
        {
            Twinsanity.AgentLab.AgentLabReferenceKind.Behaviour => "State's behaviour",
            Twinsanity.AgentLab.AgentLabReferenceKind.Object => "Object",
            Twinsanity.AgentLab.AgentLabReferenceKind.CollisionSurface => "Collision surface",
            Twinsanity.AgentLab.AgentLabReferenceKind.ParticleSystem => "Particle system",
            Twinsanity.AgentLab.AgentLabReferenceKind.Cutscene => "Cutscene",
            _ => "Asset"
        };
        if (!location.IsName)
        {
            return $"{noun} by its URI";
        }

        return location.SubKey is { } key && key.StartsWith(ScriptLinks.IndexPrefix, StringComparison.Ordinal) ? $"{noun} {location.Text}, by its index" : $"{noun} {location.Text}";
    }

    public static string NameOf(LabURI uri)
    {
        var assets = AssetManager.Get();
        return assets.DoesAssetExist(uri) ? assets.GetAsset(uri).Alias : uri.ToString();
    }

    // How the link is written when it isn't what's looked for's URI, a script's line as it's written
    public static string? DetailOf(LinkUsage usage, IAsset? holder = null, ScriptLines? scripts = null)
    {
        if (LinkExtractors.IsScriptKind(usage.Location.Kind) && (scripts ?? new ScriptLines()).LineOf(holder, usage.Location) is { } line)
        {
            return line.Text.Length > LongestLine ? $"{line.Text[..LongestLine]}…" : line.Text;
        }

        if (usage.Flags.HasFlag(LinkFlags.PackAlias))
        {
            return "through a behaviour pack of it";
        }

        return usage.Flags.HasFlag(LinkFlags.Name) ? $"by its name {usage.Location.Text}" : null;
    }

    // An asset by its kind and package, a chunk's resource by its chunk; a file by its folder
    public static (string Caption, string? Detail) HolderOf(string key, IAsset? asset)
    {
        if (asset == null)
        {
            var file = key.StartsWith(LinkHolder.FilePrefix, StringComparison.Ordinal) ? key[LinkHolder.FilePrefix.Length..] : key;
            var kind = file.StartsWith("profiles/", StringComparison.Ordinal) ? "Build profile" : file.StartsWith("prefabs/", StringComparison.Ordinal) ? "Prefab" : "File";
            return (Path.GetFileNameWithoutExtension(file), $"{kind}, {file}");
        }

        var where = LevelChunk.Owning(asset) is { } chunk ? $"in {chunk.Alias}" : asset.Package.GetPackageName();
        return (asset.Alias, $"{ReplaceLinksDialogue.KindName(asset.GetType())}, {where}");
    }
}

// The scripts of holders the usages read for their references' lines, each read once: a script's file, an object's command pack, a chunk's own
// value of one (ScriptHolders)
internal sealed class ScriptLines
{
    private readonly Dictionary<(IAsset Holder, string? Path, bool InString), string?> _texts = new();

    // The line of the script the reference is on (from 1) and its text without its indent, none when its script can't be read
    public (int Number, string Text)? LineOf(IAsset? holder, LinkLocation location)
    {
        if (holder == null || location.Span is not { } span || TextOf(holder, location) is not { } text)
        {
            return null;
        }

        var start = Math.Min(span.Start, text.Length);
        var number = 1 + text.AsSpan(0, start).Count('\n');
        var lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var lineEnd = text.IndexOf('\n', start);
        return (number, text[lineStart..(lineEnd < 0 ? text.Length : lineEnd)].Trim());
    }

    private string? TextOf(IAsset holder, LinkLocation location)
    {
        var key = (holder, location.InString ? location.Path : null, location.InString);
        if (_texts.TryGetValue(key, out var known))
        {
            return known;
        }

        string? text;
        try
        {
            text = location.InString
                ? ScriptHolders.Read(holder, AssetLinks.SharedReading).FirstOrDefault(script => script.Path == location.Path)?.Text
                : AssetLinks.ReadText(holder.FullDataPath, AssetLinks.SharedReading).Text;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            text = null;
        }

        _texts[key] = text;
        return text;
    }
}
