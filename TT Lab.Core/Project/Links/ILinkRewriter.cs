using System;
using System.Collections.Generic;

namespace TT_Lab.Project.Links;

/// <summary>
/// A link of a holder's file and what's written in its place: where the extractor found it (<see cref="ILinkExtractor.Locate"/>) and the URI
/// that replaces it
/// </summary>
/// <param name="Location">Where the link is, as the extractor located it</param>
/// <param name="Written">The URI written in its place</param>
public sealed record LinkRewrite(LinkLocation Location, string Written);

/// <summary>
/// What writes the links of a format TT Lab can't write itself (a plugin's): an extractor implementing it lets replacing an asset everywhere,
/// moving and duplicating assets and a mod's export (which names the project's packages after the mod) write its holders' files. TT Lab writes
/// what it gives back (through the journal of what it's doing, which takes it back when something fails). The links of an extractor without it
/// are left as they are: "&lt;plugin&gt; can't rewrite its files"
/// </summary>
/// <remarks>
/// Both functions are pure: they get the file's bytes and give the new bytes, they never write a file themselves. Called on the thread doing
/// the replace, move or export.
/// </remarks>
public interface ILinkRewriter
{
    /// <summary>
    /// The file with the links at the places given written as the URIs given, the rest of it as it is
    /// </summary>
    /// <param name="holder">What keeps the links</param>
    /// <param name="file">The file's full path</param>
    /// <param name="content">The file as it is now</param>
    /// <param name="links">Where each link is, as the extractor found it, and the URI written in its place</param>
    byte[] Rewrite(LinkHolder holder, string file, byte[] content, IReadOnlyList<LinkRewrite> links);

    /// <summary>
    /// The file with every link of a URI the map gives another written as that one, none when it has no such link
    /// </summary>
    /// <param name="holder">What keeps the links (a duplicate's original)</param>
    /// <param name="file">The file's full path</param>
    /// <param name="content">The file as it is now</param>
    /// <param name="map">The URI that takes the place of one, none for a URI that stays</param>
    byte[]? Remap(LinkHolder holder, string file, byte[] content, Func<string, string?> map);
}
