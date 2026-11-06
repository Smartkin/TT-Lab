using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Overrides;
using Twinsanity.AgentLab.Syntax;

namespace TT_Lab.Project.Links;

/// <summary>
/// How a link is written in its holder
/// </summary>
[Flags]
internal enum LinkFlags
{
    None = 0,

    /// <summary>
    /// Through one of a command sequence's pack aliases (objects' behaviour slots link those), the link's target is the sequence
    /// </summary>
    PackAlias = 0x1,

    /// <summary>
    /// As a name the holder's scope finds the target by (a state's child behaviour), not as a URI
    /// </summary>
    Name = 0x2,
}

/// <summary>
/// What keeps links: an asset of the project (its metadata and its data file), or a file of the project that isn't an asset (a prefab, a
/// build profile). Its key is the asset's URI, or <c>file:</c> and the file's path in the project's folder
/// </summary>
public sealed class LinkHolder
{
    internal const string FilePrefix = "file:";

    private LinkHolder(string key, IAsset? asset, string? file, string projectPath, OverrideStore? overrides = null)
    {
        Key = key;
        Asset = asset;
        File = file;
        ProjectPath = projectPath;
        // Only the game's assets are layered, whatever the project's mode: an override applies in legacy mode too
        if (asset != null && overrides != null && PackageAccess.IsLayered(asset) && overrides.Layers.LastOrDefault(layer => layer.IsWritable) is { } own)
        {
            Overrides = overrides;
            // The store's scan finds an override in a folder of its place named in another case (Startup and startup), so one pulled into
            // it while TT Lab was closed is read again. Not looked up in the file system: most of the game's assets have no override, and
            // DirectoryCase looks for a folder that isn't there again at every lookup, every holder of a kept index's opening
            OverrideFile = overrides.ProjectOverrideOf(asset)?.FilePath ?? OverrideStore.PathOf(own, asset);
        }
    }

    /// <param name="overrides">The project's overrides, which a game's asset is read with</param>
    internal static LinkHolder Of(IAsset asset, string projectPath, OverrideStore? overrides = null) => new(asset.URI.ToString(), asset, null, projectPath, overrides);

    internal static LinkHolder OfFile(string relativePath, string projectPath)
    {
        var file = NormalizePath(relativePath);
        return new LinkHolder(FilePrefix + file, null, file, projectPath);
    }

    internal static bool IsFileKey(string key) => key.StartsWith(FilePrefix, StringComparison.Ordinal);

    // The asset a holder's key names, none for a file's or one the project hasn't got
    internal static IAsset? AssetOf(string key)
    {
        var assets = AssetManager.Get();
        return !IsFileKey(key) && assets.DoesAssetExist(new LabURI(key)) ? assets.GetAsset(new LabURI(key)) : null;
    }

    internal static string KeyOf(IAsset asset) => asset.URI.ToString();

    internal static string KeyOfFile(string relativePath) => FilePrefix + NormalizePath(relativePath);

    // Paths in the project's folder as the index keeps them, the same on every system
    internal static string NormalizePath(string relativePath) => relativePath.Replace('\\', '/');

    /// <summary>
    /// The holder's key in the index: an asset's URI, or <c>file:</c> and the file's path in the project's folder
    /// </summary>
    public string Key { get; }

    /// <summary>
    /// The asset holding the links, none for a file
    /// </summary>
    public IAsset? Asset { get; }

    /// <summary>
    /// The file's path in the project's folder ('/' between folders), none for an asset
    /// </summary>
    public string? File { get; }

    /// <summary>
    /// The project's folder, a full path
    /// </summary>
    public string ProjectPath { get; }

    /// <summary>
    /// The asset's metadata file or the file itself
    /// </summary>
    public string PrimaryFile => Asset != null ? Asset.MetadataFile : FullPathOf(File!);

    /// <summary>
    /// The asset's data file, none for a file. A game's asset's is its override's data file when it has one, an asset a chunk's file keeps
    /// (a layout's instances, the chunk's links and particles) has that file
    /// </summary>
    public string? DataFile => Asset?.FullDataPath;

    /// <summary>
    /// For a game's asset, the project's override of it where the store found it, else where it goes (<see cref="OverrideStore.PathOf"/>):
    /// the asset in memory and its data are read with its overrides' values. None for anything else
    /// </summary>
    internal string? OverrideFile { get; }

    /// <summary>
    /// The overrides a game's asset is read with, none for anything else
    /// </summary>
    internal OverrideStore? Overrides { get; }

    /// <summary>
    /// The full path of a path in the project's folder ('/' or the system's separator between folders)
    /// </summary>
    public string FullPathOf(string relativePath) => System.IO.Path.Combine(ProjectPath, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>
    /// The file's path in the project's folder, none for a file outside of it
    /// </summary>
    public string? RelativePathOf(string fullPath) => RelativeTo(ProjectPath, fullPath);

    internal static string? RelativeTo(string projectPath, string fullPath)
    {
        var relative = System.IO.Path.GetRelativePath(projectPath, System.IO.Path.GetFullPath(fullPath));
        return relative == ".." || relative.StartsWith($"..{System.IO.Path.DirectorySeparatorChar}", StringComparison.Ordinal) || System.IO.Path.IsPathRooted(relative)
            ? null
            : NormalizePath(relative);
    }

    /// <summary>
    /// The holder's <see cref="Key"/>
    /// </summary>
    public override string ToString() => Key;
}

/// <summary>
/// Where a holder keeps a link, read from it again when it's asked for
/// </summary>
/// <param name="Kind">The extractor that found it</param>
/// <param name="File">The file it's in, by its path in the project's folder: an asset's metadata file for what's taken from the asset itself</param>
/// <param name="Path">Its JSON path: in the asset's metadata, a JSON file, or a model file's JSON. A link object (<c>{"_uri": ...}</c>) is at the
/// object's path</param>
/// <param name="Span">Where its text is in the file: the URI's string with its quotes, the name, in a model file its JSON's text, for an asset a
/// chunk's file keeps in its data's text. None for what's taken from the asset itself</param>
/// <param name="Text">The URI or name as it's written</param>
/// <param name="IsName">A name the holder's scope finds the target by</param>
public sealed record LinkLocation(string Kind, string? File, string? Path, TextSpan? Span, string Text, bool IsName = false)
{
    /// <summary>
    /// What the link names of its target besides the target, the name the index keeps it by: a particle system of the default chunk's
    /// particles by its name, or <c>#</c> and its index for one written as its number. None for a link to an asset itself
    /// </summary>
    public string? SubKey { get; init; }

    /// <summary>
    /// The span is within the string at the path of the file's JSON, not the file's text: a reference in an object's command pack, of its
    /// data or of a chunk's own values
    /// </summary>
    public bool InString { get; init; }

    /// <summary>
    /// What the place of a script's reference refers to: its kind, the values the game reads as none and any and whether it masks an object's
    /// ID, which values a name can compile to there. None for a link of anything but a script's reference
    /// </summary>
    public Twinsanity.AgentLab.AgentLabReferenceSpec? Spec { get; init; }
}

/// <summary>
/// What an extractor finds in a holder: the links as written, the names and the files it read them from
/// </summary>
public sealed class LinkSink
{
    private readonly LinkHolder _holder;
    internal readonly List<(string Raw, string Kind)> Links = [];
    internal readonly List<(string Name, string Kind)> Names = [];
    internal readonly List<LinkStamp> Stamps = [];
    internal bool IsPartial;

    internal LinkSink(LinkHolder holder)
    {
        _holder = holder;
    }

    internal string Kind { get; set; } = string.Empty;

    /// <summary>
    /// A link of the extractor's kind to the asset of the URI, the URI the way the holder writes it (a URI nothing has included)
    /// </summary>
    public void Link(string uri)
    {
        Links.Add((uri, Kind));
    }

    /// <summary>
    /// A link of another kind than the extractor's, one of the kinds TT Lab's own extractors give besides their own (what a script's
    /// references name); a plugin's extractor gives its own kind
    /// </summary>
    public void Link(string uri, string kind)
    {
        Links.Add((uri, kind));
    }

    /// <summary>
    /// A name the extractor's <see cref="ILinkExtractor.ResolveName(LinkHolder, string, string, LinkNameCache)"/> finds the target of from
    /// the holder
    /// </summary>
    internal void Name(string name)
    {
        Names.Add((name, Kind));
    }

    /// <summary>
    /// A name of one of the kinds the extractor gives besides its own (<see cref="ILinkExtractor.SourceKinds"/>), which the extractor
    /// registered for the kind or giving it first resolves
    /// </summary>
    internal void Name(string name, string kind)
    {
        Names.Add((name, kind));
    }

    /// <summary>
    /// The holder's links are only some of what it has: a script that doesn't parse has its children and URIs alone, its commands'
    /// references aren't known
    /// </summary>
    public void Partial()
    {
        IsPartial = true;
    }

    /// <summary>
    /// A value the links are read with besides the files (the definitions a script is read with): when it's another, the holder is read
    /// again (<see cref="LinkStamp.RegisterValue"/> says what it is now)
    /// </summary>
    internal void Value(string name, string value)
    {
        var stamp = LinkStamp.OfValue(name, value);
        if (!Stamps.Exists(existing => existing.Key == stamp.Key))
        {
            Stamps.Add(stamp);
        }
    }

    /// <summary>
    /// A file the links are read from, told before it's read: when it changes, the holder is read again. One that isn't there counts too,
    /// the holder is read again once it is
    /// </summary>
    public void File(string fullPath)
    {
        var stamp = LinkStamp.Of(_holder, fullPath);
        if (stamp is { } found && !Stamps.Exists(existing => existing.Key == found.Key))
        {
            Stamps.Add(found);
        }
    }
}

/// <summary>
/// What an extractor keeps of the names it resolved for a batch of holders (a behaviour scope's graphs), let go of after it
/// </summary>
internal sealed class LinkNameCache
{
    private readonly Dictionary<object, object> _entries = new();

    public T GetOrAdd<T>(object key, Func<T> make) where T : class
    {
        if (_entries.TryGetValue(key, out var found))
        {
            return (T)found;
        }

        var made = make();
        _entries[key] = made;
        return made;
    }
}

/// <summary>
/// Reads one kind of links out of holders (<see cref="LinkExtractors.Register"/>): what's in an asset's metadata, its JSON data, its model
/// file's JSON, its script, a prefab's or a build profile's file. The project's link index asks every extractor about every holder, and
/// what it finds is what Find usages lists and what replacing, moving, deleting and a mod's export follow
/// </summary>
/// <remarks>
/// <para>
/// A plugin's asset type whose data is kept as JSON the default way needs no extractor: TT Lab's <see cref="LinkExtractors.Data"/> reads
/// every <c>res://</c> string of a <c>.data</c> file. Data of a format of its own needs one to have its links found, and one that also
/// implements <see cref="ILinkRewriter"/> to have them rewritten.
/// </para>
/// <para>
/// The index runs extractors on a thread of its own, below the normal priority, and whatever thread asks for usages: they read files and
/// the holder's asset (never its loaded data, which an editor may be changing) and keep no state between calls. A change of a plugin owning
/// an extractor (another version or build of it) makes the index again whole.
/// </para>
/// </remarks>
/// <example>
/// The test plugin's list of links, a line <c>link &lt;URI&gt;</c> each, in a <c>.links</c> data file:
/// <code>
/// public sealed class LinkListExtractor(string kind) : ILinkExtractor, ILinkRewriter
/// {
///     public bool Reads(LinkHolder holder) => holder.Asset is TestLinkList;
///
///     public void Extract(LinkHolder holder, LinkSink sink)
///     {
///         sink.File(holder.DataFile!);
///         if (File.Exists(holder.DataFile))
///         {
///             foreach (var (_, _, uri) in LinkListFormat.Links(File.ReadAllText(holder.DataFile)))
///             {
///                 sink.Link(uri);
///             }
///         }
///     }
///
///     public IEnumerable&lt;LinkLocation&gt; Locate(LinkHolder holder) =>
///         LinkListFormat.Links(File.ReadAllText(holder.DataFile!))
///             .Select(link => new LinkLocation(kind, holder.RelativePathOf(holder.DataFile!), null, TextSpan.FromBounds(link.Start, link.End), link.Uri))
///             .ToList();
///
///     // ILinkRewriter's Rewrite and Remap write the file again with the URIs given
/// }
/// </code>
/// </example>
public interface ILinkExtractor
{
    /// <summary>
    /// Whether the holder keeps links of the extractor's kind: quick, by the holder's asset's type or file
    /// </summary>
    bool Reads(LinkHolder holder);

    /// <summary>
    /// The holder's links (<see cref="LinkSink.Link(string)"/>), each file read told to the sink before it's read
    /// (<see cref="LinkSink.File"/>): the index reads the holder again when one of them changes. Called for the holders it
    /// <see cref="Reads"/>
    /// </summary>
    void Extract(LinkHolder holder, LinkSink sink);

    /// <summary>
    /// Where the holder keeps every link the extractor reads, read again from the holder: for Find usages, and what Replace everywhere hands
    /// an <see cref="ILinkRewriter"/> back. A location's <see cref="LinkLocation.Kind"/> is the extractor's kind, its file the holder's file
    /// by its path in the project's folder (<see cref="LinkHolder.RelativePathOf"/>), its span where the URI's text is in the file
    /// </summary>
    IEnumerable<LinkLocation> Locate(LinkHolder holder);

    /// <summary>
    /// The holders of the kind that are files of the project, not assets: their paths in the project's folder
    /// </summary>
    internal IEnumerable<string> FileHolders(string projectPath) => [];

    /// <summary>
    /// The kinds of the links and names the extractor gives besides its own, the kind of what's written where (a script's references by what
    /// they name): it resolves their names unless an extractor registered for the kind or registered before it gives the kind too
    /// </summary>
    internal IReadOnlyCollection<string> SourceKinds => [];

    /// <summary>
    /// The URI of what a name the extractor gave finds from the holder, none when nothing does or several do
    /// </summary>
    internal string? ResolveName(LinkHolder holder, string name, LinkNameCache cache) => null;

    /// <summary>
    /// The URI of what a name of the kind (the extractor's own or one of its <see cref="SourceKinds"/>) finds from the holder, none when
    /// nothing does or several do
    /// </summary>
    internal string? ResolveName(LinkHolder holder, string name, string kind, LinkNameCache cache) => ResolveName(holder, name, cache);

    /// <summary>
    /// The names an asset can be found by, whose targets change when it's added, taken out or saved (a behaviour graph's)
    /// </summary>
    internal IEnumerable<string> NamesOf(IAsset asset) => [];
}

/// <summary>
/// A file a holder's links were read from as it was then: its length and when it was written, -1 for a file that wasn't there. Or a value they
/// were read with (<see cref="LinkSink.Value"/>): its key "$" and the value's name, its length -2 and a hash of the value in its ticks
/// </summary>
/// <param name="Key">"@" the holder's primary file (an asset's metadata, the file itself), "#" an asset's data file, "%" the project's override
/// of a game's asset, there or not (<see cref="LinkHolder.OverrideFile"/>), "$" and a value's name, else the path in the project's folder</param>
internal readonly record struct LinkStamp(string Key, long Length, long Ticks)
{
    public const string Primary = "@";
    public const string Data = "#";
    public const string Override = "%";
    public const string ValuePrefix = "$";
    private const long ValueLength = -2;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Func<LinkHolder, string?>> Values = new(StringComparer.Ordinal);

    /// <summary>
    /// What a value of the name is now for a holder (none: the holder has none), which a stamp of it holds while it's the same
    /// </summary>
    public static void RegisterValue(string name, Func<LinkHolder, string?> current)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(current);
        Values[name] = current;
    }

    public static LinkStamp OfValue(string name, string? value) => new(ValuePrefix + name, ValueLength, HashOf(value));

    public bool IsValue => Key.StartsWith(ValuePrefix, StringComparison.Ordinal);

    // The first 8 bytes of the value's SHA-256, 0 for none
    private static long HashOf(string? value)
    {
        if (value == null)
        {
            return 0;
        }

        return BitConverter.ToInt64(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)), 0);
    }

    public static LinkStamp? Of(LinkHolder holder, string fullPath)
    {
        var key = KeyOf(holder, fullPath);
        if (key == null)
        {
            return null;
        }

        var (length, ticks) = Read(fullPath);
        return new LinkStamp(key, length, ticks);
    }

    // The file's key for the holder, none for a file outside the project
    private static string? KeyOf(LinkHolder holder, string fullPath)
    {
        var full = System.IO.Path.GetFullPath(fullPath);
        if (SamePath(full, holder.PrimaryFile))
        {
            return Primary;
        }

        if (holder.DataFile is { } data && SamePath(full, data))
        {
            return Data;
        }

        return holder.OverrideFile is { } own && SamePath(full, own) ? Override : holder.RelativePathOf(full);
    }

    private static bool SamePath(string first, string second)
    {
        return string.Equals(first, System.IO.Path.GetFullPath(second), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    public string FullPathFor(LinkHolder holder) => Key switch
    {
        Primary => holder.PrimaryFile,
        Data => holder.DataFile ?? string.Empty,
        Override => holder.OverrideFile ?? string.Empty,
        _ => holder.FullPathOf(Key)
    };

    public static (long Length, long Ticks) Read(string fullPath)
    {
        try
        {
            var file = new FileInfo(fullPath);
            return file.Exists ? (file.Length, file.LastWriteTimeUtc.Ticks) : (-1, 0);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (-1, 0);
        }
    }

    /// <summary>
    /// Whether the file is still as it was, a value still the same
    /// </summary>
    public bool Holds(LinkHolder holder)
    {
        if (IsValue)
        {
            return Values.TryGetValue(Key[ValuePrefix.Length..], out var current) && Length == ValueLength && HashOf(current(holder)) == Ticks;
        }

        var path = FullPathFor(holder);
        if (path.Length == 0)
        {
            return Length < 0;
        }

        var (length, ticks) = Read(path);
        return length == Length && ticks == Ticks;
    }
}
