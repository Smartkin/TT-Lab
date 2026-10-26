using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace TT_Lab.Discs;

// A file of a disc: its path from the disc's root, '/' between its folders, in the disc's case, and its length
internal sealed record DiscEntry(string Path, long Length);

// The files of a game's disc, of an image of it or of a folder they were copied into (DiscSource.Open), found whatever their case
internal interface IDiscSource : IDisposable
{
    // The image's or the folder's path
    string Location { get; }

    // What it is: an ISO 9660 image, an XDVDFS image, a folder
    string Kind { get; }

    // Every file, in the ordinal order of their paths
    IReadOnlyList<DiscEntry> Files { get; }

    // The file at the path ('/' or '\' between its folders) whatever its case, the one of the exact case first; none when the disc has none
    DiscEntry? Find(string path);

    // Reads the file's bytes
    Stream Open(DiscEntry file);

    // Copies every file into a folder that isn't there yet, made once they're all in: nothing is left of a failed or cancelled one
    void ExtractTo(string destination, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
}
