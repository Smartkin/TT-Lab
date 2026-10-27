using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using TT_Lab.Project;
using TT_Lab.Util;

namespace TT_Lab.Assets.Overrides;

/// <summary>
/// What the project's override of an asset has of its own, what the project tree marks it by
/// </summary>
[Flags]
internal enum OverrideKinds
{
    None = 0,
    /// <summary>
    /// Values of its metadata or data
    /// </summary>
    Values = 0x1,
    /// <summary>
    /// A data file of the project's whose bytes aren't the ones it takes the place of
    /// </summary>
    DataFile = 0x2,
    /// <summary>
    /// A chunk's own values of the assets it shares
    /// </summary>
    ChunkValues = 0x4,
    /// <summary>
    /// Changes of its sidecars: a behaviour graph's blueprint layout, an override of its own (decision 10 of the blueprints' plan)
    /// </summary>
    Layout = 0x8,
}

/// <summary>
/// What the project's own overrides of the game's assets have of their own: an override of values, a data file of other bytes than what it
/// takes the place of (an identical one is only what Blender edits, decision 14), a chunk's own values of what it shares
/// </summary>
internal static class OverrideMarks
{
    // Whether a data file is the bytes it took the place of, by its length and write time
    private static readonly ConcurrentDictionary<string, (long Length, DateTime Written, string Sha256)> Hashes = new(AssetFileStamps.PathComparer);

    /// <summary>
    /// What the project's override of the asset has of its own, nothing without one
    /// </summary>
    public static OverrideKinds Of(IAsset asset)
    {
        if (ProjectContext.Current?.Overrides.ProjectOverrideOf(asset) is not { } own)
        {
            return OverrideKinds.None;
        }

        var kinds = OverrideKinds.None;
        var chunkValues = own.Metadata.Set.Keys.Concat(own.Metadata.Unset).Concat(own.Metadata.Lists.Keys).Any(IsChunkValue);
        var otherValues = own.Metadata.Set.Keys.Concat(own.Metadata.Unset).Concat(own.Metadata.Lists.Keys).Any(path => !IsChunkValue(path)) || !own.Data.IsEmpty;
        if (chunkValues)
        {
            kinds |= OverrideKinds.ChunkValues;
        }

        if (otherValues)
        {
            kinds |= OverrideKinds.Values;
        }

        if (own.ReplacementPath is { } replacement && own.Override.Data is { } data && !IsSameBytes(replacement, data.BaseSha256))
        {
            kinds |= OverrideKinds.DataFile;
        }

        if (own.Sidecars.Count > 0)
        {
            kinds |= OverrideKinds.Layout;
        }

        return kinds;
    }

    /// <summary>
    /// What the kinds are in words: "values, data file, chunk's own values and blueprint layout"
    /// </summary>
    public static string Describe(OverrideKinds kinds)
    {
        var parts = new[] { (OverrideKinds.Values, "values"), (OverrideKinds.DataFile, "data file"), (OverrideKinds.ChunkValues, "chunk's own values"), (OverrideKinds.Layout, "blueprint layout") }
            .Where(kind => kinds.HasFlag(kind.Item1)).Select(kind => kind.Item2).ToList();
        return parts.Count <= 1 ? string.Join(string.Empty, parts) : $"{string.Join(", ", parts[..^1])} and {parts[^1]}";
    }

    // The chunk's own values of what it shares are its Overrides list
    private static bool IsChunkValue(string path) => path == nameof(LevelChunk.Overrides) || path.StartsWith($"{nameof(LevelChunk.Overrides)}[", StringComparison.Ordinal);

    // A missing data file isn't the bytes of anything
    private static bool IsSameBytes(string path, string sha256)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            return false;
        }

        if (!Hashes.TryGetValue(path, out var kept) || kept.Length != file.Length || kept.Written != file.LastWriteTimeUtc)
        {
            kept = (file.Length, file.LastWriteTimeUtc, FileListing.Sha256OfFile(path));
            Hashes[path] = kept;
        }

        return string.Equals(kept.Sha256, sha256, StringComparison.OrdinalIgnoreCase);
    }
}
