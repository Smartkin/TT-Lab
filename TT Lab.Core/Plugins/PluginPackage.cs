using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using TT_Lab.Util;

namespace TT_Lab.Plugins;

// A plugin to install, a folder or a zip of its plugin.json, core/ and editor/ (at the zip's root or under one top folder), and what it is
// before anything of it is copied: its manifest and the SHA-256 of its core part (CorePartSha256), which consents to a mod's copy of it are
// bound to
internal sealed class PluginPackage
{
    // A plugin is a few assemblies, a zip of more is anyone's
    internal static readonly ExtractionLimits Limits = new(20_000, 2L << 30, 200);

    private PluginPackage(string source, bool isZip, string topFolder, PluginManifest manifest, string corePartSha256)
    {
        Source = source;
        IsZip = isZip;
        TopFolder = topFolder;
        Manifest = manifest;
        CorePartSha256 = corePartSha256;
    }

    public string Source { get; }

    public bool IsZip { get; }

    public PluginManifest Manifest { get; }

    public string CorePartSha256 { get; }

    // The zip's top folder its plugin is in ("notes/"), empty when it's at the root
    internal string TopFolder { get; }

    // Throws an InvalidDataException naming what's wrong: no plugin.json, one that doesn't read or isn't valid
    public static PluginPackage Inspect(string source)
    {
        if (Directory.Exists(source))
        {
            var manifest = Valid(PluginManifest.Read(source), source);
            return new PluginPackage(source, false, string.Empty, manifest, CorePartSha256Of(source, manifest));
        }

        using var zip = ZipFile.OpenRead(source);
        var top = TopFolderOf(zip, source);
        var entry = zip.GetEntry(top + PluginManifest.FileName) ?? throw new InvalidDataException($"{source} has no {PluginManifest.FileName}");
        string text;
        using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
        {
            text = reader.ReadToEnd().TrimStart('﻿');
        }

        var zipManifest = Valid(PluginManifest.Parse(text, $"{source}'s {PluginManifest.FileName}"), source);
        var coreFiles = zip.Entries
            .Where(file => file.FullName.StartsWith(top + PluginManifest.CoreFolder + "/", StringComparison.Ordinal) && !file.FullName.EndsWith('/'))
            .Select(file => (file.FullName[top.Length..], file.Length, HashOf(file)));
        return new PluginPackage(source, true, top, zipManifest, CorePartSha256Of(zipManifest, coreFiles));
    }

    // The SHA-256 of the core part: plugin.json without its editor part (PluginManifest.CorePartBytes) and every file under core/, a
    // Util.FileListing of them, so the order the files were written in doesn't count
    public static string CorePartSha256Of(string folder, PluginManifest manifest)
    {
        var core = Path.Combine(folder, PluginManifest.CoreFolder);
        var files = Directory.Exists(core)
            ? FileListing.OfFolder(core).Select(file => ($"{PluginManifest.CoreFolder}/{file.Path}", file.Length, file.Sha256))
            : [];
        return CorePartSha256Of(manifest, files);
    }

    internal static string CorePartSha256Of(PluginManifest manifest, IEnumerable<(string Path, long Length, string Sha256)> coreFiles)
    {
        var json = manifest.CorePartBytes();
        return FileListing.Sha256(coreFiles.Prepend((PluginManifest.FileName, json.Length, Convert.ToHexString(SHA256.HashData(json)).ToLowerInvariant())));
    }

    // Puts the plugin into the plugins folder, as <id> when no copy of it is loaded and into .pending/<id> otherwise, where the next start
    // takes it from (a loaded plugin's files are kept open on Windows). What's there of the ID already is replaced, and an uninstall
    // waiting for the next start of it is called off
    internal string InstallInto(string root)
    {
        var id = Manifest.Id;
        var loaded = PluginLoader.Find(id) != null;
        var destination = loaded ? Path.Combine(root, PluginCatalog.PendingFolder, id) : Path.Combine(root, id);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var staged = destination + ".installing";
        DeleteTree(staged);
        if (IsZip)
        {
            using var stream = File.OpenRead(Source);
            SafeExtraction.ExtractZip(stream, staged, Limits, LinkPolicy.Refuse, stripSingleTopFolder: TopFolder.Length > 0);
        }
        else
        {
            CopyFolder(Source, staged);
        }

        DeleteTree(destination);
        Directory.Move(staged, destination);
        PluginsFile.Update(root, file => file with { Remove = file.Remove.Where(removed => removed != id).ToList() });
        Log.WriteLine(loaded
            ? $"{Manifest.Name} {Manifest.Version} is installed for the next start of TT Lab, its loaded copy stays until then"
            : $"{Manifest.Name} {Manifest.Version} is installed, it loads at the next start of TT Lab");
        return destination;
    }

    private static PluginManifest Valid(PluginManifest manifest, string source)
    {
        return manifest.WhyInvalid() is { } why ? throw new InvalidDataException($"{source} isn't a plugin TT Lab can install: {why}") : manifest;
    }

    // The plugin's at the zip's root, else in the one folder at its top
    private static string TopFolderOf(ZipArchive zip, string source)
    {
        if (zip.GetEntry(PluginManifest.FileName) != null)
        {
            return string.Empty;
        }

        var tops = zip.Entries.Select(entry => entry.FullName.Replace('\\', '/')).Select(name => name.Split('/')[0]).Distinct(StringComparer.Ordinal).ToList();
        if (tops.Count != 1)
        {
            throw new InvalidDataException($"{source} has no {PluginManifest.FileName} at its root nor one folder at its top holding it");
        }

        return tops[0] + "/";
    }

    private static string HashOf(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return FileListing.Sha256Of(stream);
    }

    // A folder copied file by file, links refused: a plugin's folder of links could lead anywhere
    internal static void CopyFolder(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            if (entry.LinkTarget != null)
            {
                throw new IOException($"{entry.FullName} is a link, a plugin's folder is copied without them");
            }

            var target = Path.Combine(destination, entry.Name);
            if (entry is DirectoryInfo directory)
            {
                CopyFolder(directory.FullName, target);
            }
            else
            {
                File.Copy(entry.FullName, target);
            }
        }
    }

    internal static void DeleteTree(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }
}
