using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using TT_Lab.Util;
using GamePlatform = TT_Lab.Project.Project.GamePlatform;

namespace TT_Lab.Discs;

// What a disc's game files are, in one hash: the listing (Util.FileListing) of the files unpacking reads, paths in upper case with '/'
// between their folders: the PS2 disc's archive (Crash6/Crash.BH and Crash.BD), every file under the Xbox disc's Startup, Levels, Extras and
// Language. The same files are the same hash whatever they're read from and whatever their case
internal static class DiscFingerprint
{
    private static readonly string[] Ps2Files = ["Crash6/Crash.BH", "Crash6/Crash.BD"];
    private static readonly string[] XboxFolders = ["STARTUP", "LEVELS", "EXTRAS", "LANGUAGE"];

    public static string Compute(IDiscSource disc, GamePlatform platform, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(disc);
        var files = platform == GamePlatform.PS2
            ? Ps2Files.Select(path => disc.Find(path) ?? throw new InvalidDataException($"{Path.GetFileName(disc.Location)} has no {path}, the PS2 disc's archive")).ToList()
            : disc.Files.Where(file => XboxFolders.Contains(file.Path.Split('/')[0].ToUpperInvariant())).ToList();
        if (files.Count == 0)
        {
            throw new InvalidDataException($"{Path.GetFileName(disc.Location)} has none of the Xbox disc's game files ({string.Join(", ", XboxFolders)})");
        }

        var total = Math.Max(1, files.Sum(file => file.Length));
        var hashed = 0L;
        var listing = new List<(string Path, long Length, string Sha256)>();
        foreach (var file in files)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var stream = disc.Open(file))
            {
                var buffer = new byte[1 << 16];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    hash.AppendData(buffer, 0, read);
                    hashed += read;
                    progress?.Report((double)hashed / total);
                }
            }

            listing.Add((file.Path.ToUpperInvariant(), file.Length, Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant()));
        }

        try
        {
            return FileListing.Sha256(listing);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException($"{Path.GetFileName(disc.Location)}'s game files can't be told apart: {exception.Message}", exception);
        }
    }
}
