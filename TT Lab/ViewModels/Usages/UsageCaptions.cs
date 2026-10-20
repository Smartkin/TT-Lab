using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using TT_Lab.Attributes;
using TT_Lab.Controls;
using TT_Lab.Project.Links;
using TT_Lab.ViewModels.Editors.Descs;

namespace TT_Lab.ViewModels.Usages;

/// <summary>
/// Where a holder keeps a link, the way the inspector names it: an asset's metadata and data by their properties' captions down to the link
/// (<see cref="LinkPlaces"/>), a chunk's own values by the asset they're of, a script by its line, files by their JSON
/// </summary>
internal static class UsageCaptions
{
    private const string Between = " › ";

    public static string Of(LinkUsage usage, IAsset? holder)
    {
        var location = usage.Location;
        return location.Kind switch
        {
            LinkExtractors.Metadata when holder != null => Metadata(holder, location.Path),
            LinkExtractors.Data when holder != null => Of(AssetFiles.DataTypeOf(holder), location.Path),
            LinkExtractors.Model => $"Model file{Between}{Of(null, location.Path)}",
            LinkExtractors.Script => Script(usage, holder),
            _ => Of(null, location.Path) is { Length: > 0 } path ? path : location.Text,
        };
    }

    /// <summary>
    /// A JSON path of a document of the type, by its properties' captions, elements by their indexes and keys by what they are (an asset's
    /// name for its URI)
    /// </summary>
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
        if (holder is not LevelChunk chunk || path == null)
        {
            return Of(holder.GetType(), path);
        }

        var segments = AssetOverrides.Segments(path);
        if (segments is not [".Overrides", var index, ".Values", var key, ..] || !JsonPaths.IsIndex(index, out var place) || place >= chunk.Overrides.Count)
        {
            return Of(holder.GetType(), path);
        }

        var overridden = chunk.Overrides[place].Asset;
        var within = segments.Skip(4).Aggregate(key[1..], JsonPaths.Append);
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

    // The line of the script the reference is on, its file read once more
    private static string Script(LinkUsage usage, IAsset? holder)
    {
        var what = usage.Location.IsName ? $"State's behaviour {usage.Location.Text}" : "Behaviour by its URI";
        if (holder == null || usage.Location.Span is not { } span)
        {
            return what;
        }

        try
        {
            var text = AssetLinks.ReadText(holder.FullDataPath, AssetLinks.SharedReading).Text;
            var line = 1 + text.AsSpan(0, Math.Min(span.Start, text.Length)).Count('\n');
            return $"Line {line}{Between}{what}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return what;
        }
    }

    public static string NameOf(LabURI uri)
    {
        var assets = AssetManager.Get();
        return assets.DoesAssetExist(uri) ? assets.GetAsset(uri).Alias : uri.ToString();
    }

    // How the link is written when it isn't what's looked for's URI
    public static string? DetailOf(LinkUsage usage)
    {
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
