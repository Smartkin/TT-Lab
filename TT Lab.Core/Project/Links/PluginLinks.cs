using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.Plugins;

namespace TT_Lab.Project.Links;

// The links of the kinds plugins registered (formats of their own): which of a holder's files keep them, written anew through the extractors'
// rewriters (ILinkRewriter), and what a plugin without one leaves as it is. TT Lab's own kinds it writes itself
internal static class PluginLinks
{
    // Whether a plugin registered the kind
    public static bool IsPlugins(string kind) => ExtensionLedger.OwnerOfKey(nameof(LinkExtractors), kind) != null;

    // Why the links of the kind aren't written: its plugin has no rewriter
    public static string CantRewrite(string kind) => $"{ExtensionLedger.OwnerOfKey(nameof(LinkExtractors), kind)?.Name ?? kind} can't rewrite its files";

    // The rewriter of a plugin's kind, none for TT Lab's kinds and an extractor without one
    public static ILinkRewriter? RewriterOf(string kind) => IsPlugins(kind) ? LinkExtractors.Of(kind) as ILinkRewriter : null;

    // The plugins' extractors reading the holder with their kinds, one failing to tell passed over
    public static List<(string Kind, ILinkExtractor Extractor)> ExtractorsOf(LinkHolder holder)
    {
        var extractors = new List<(string Kind, ILinkExtractor Extractor)>();
        foreach (var (kind, extractor) in LinkExtractors.All.Where(entry => IsPlugins(entry.Key)))
        {
            try
            {
                if (extractor.Reads(holder))
                {
                    extractors.Add((kind, extractor));
                }
            }
            catch (Exception exception)
            {
                Log.WriteLine($"{kind} couldn't tell whether it reads {holder.Key}: {exception.Message}", Log.LogType.Debug);
            }
        }

        return extractors;
    }

    // Where the plugin's extractor finds the holder's links, none when it fails to tell
    public static IReadOnlyList<LinkLocation> Locate(string kind, ILinkExtractor extractor, LinkHolder holder)
    {
        try
        {
            return extractor.Locate(holder).ToList();
        }
        catch (Exception exception)
        {
            Log.WriteLine($"{kind} couldn't tell where {holder.Key} keeps its links: {exception.Message}", Log.LogType.Warning);
            return [];
        }
    }

    // The holder's files the plugins' extractors find links in, by their full paths
    public static HashSet<string> FilesOf(LinkHolder holder)
    {
        var files = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var (kind, extractor) in ExtractorsOf(holder))
        {
            files.UnionWith(Locate(kind, extractor, holder).Where(location => location.File != null).Select(location => Path.GetFullPath(holder.FullPathOf(location.File!))));
        }

        return files;
    }

    // The holder's files keeping links the map renames, written anew by their plugins, each file's new content handed to write. What a plugin
    // without a rewriter keeps of the map's URIs is said, a line each
    public static List<string> Remap(LinkHolder holder, Func<string, string?> map, Action<string, byte[]> write)
    {
        var left = new List<string>();
        foreach (var (kind, extractor) in ExtractorsOf(holder))
        {
            var renamed = Locate(kind, extractor, holder).Where(location => location.File != null && map(location.Text) != null).ToList();
            if (renamed.Count == 0)
            {
                continue;
            }

            if (extractor is not ILinkRewriter rewriter)
            {
                left.Add($"{CantRewrite(kind)}: {holder.Asset?.Alias ?? holder.Key} keeps its links to {string.Join(", ", renamed.Select(location => location.Text).Distinct())}");
                continue;
            }

            foreach (var path in renamed.Select(location => holder.FullPathOf(location.File!)).Distinct())
            {
                if (rewriter.Remap(holder, path, File.ReadAllBytes(path), map) is { } content)
                {
                    write(path, content);
                }
            }
        }

        return left;
    }

    // What the plugins without a rewriter keep of the holder's links the map renames, a line each
    public static List<string> Unwritable(LinkHolder holder, Func<string, string?> map)
    {
        var left = new List<string>();
        foreach (var (kind, extractor) in ExtractorsOf(holder).Where(entry => entry.Extractor is not ILinkRewriter))
        {
            var renamed = Locate(kind, extractor, holder).Where(location => map(location.Text) != null).Select(location => location.Text).Distinct().ToList();
            if (renamed.Count > 0)
            {
                left.Add($"{CantRewrite(kind)}: {holder.Asset?.Alias ?? holder.Key} keeps its links to {string.Join(", ", renamed)}");
            }
        }

        return left;
    }

    // A file of the holder (or a copy of it) with the links its plugins' rewriters rename, none when none renames any
    public static byte[]? RemapFile(LinkHolder holder, string path, byte[] content, Func<string, string?> map)
    {
        byte[]? remapped = null;
        foreach (var (_, extractor) in ExtractorsOf(holder))
        {
            if (extractor is ILinkRewriter rewriter && rewriter.Remap(holder, path, remapped ?? content, map) is { } renamed)
            {
                remapped = renamed;
            }
        }

        return remapped;
    }
}
