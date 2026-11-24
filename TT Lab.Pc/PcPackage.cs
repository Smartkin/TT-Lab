using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Newtonsoft.Json.Linq;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.Pc.Packaging;

namespace TT_Lab.Pc;

// What a package is made of: an open project (the game's with or without mods, or a user's), its assets read through the asset API, so what the layers
// put in is in it. Nothing of the project is written
internal sealed record PcPackageSource
{
    public required TT_Lab.Project.Project Project { get; init; }

    // The build's, for the bytecode: one for the whole package
    public required ITwinItemFactory Factory { get; init; }

    // Where the contents are kept until the package is written, deleted with it
    public required string SpoolFile { get; init; }

    public string? ReleaseId { get; init; }

    // Tables.json, what's read of the game's executable, none without it
    public JObject? Tables { get; init; }

    // The package this one goes over: what it has keeps its paths
    public PackageBase? Base { get; init; }
}

// How a package's making goes: what it's doing and how far it got (0 to 1)
internal sealed record PcProgress(string Message, double Fraction);

// A package made and kept in its store until it's written: its entries with Index.json and Tables.json, the levels' files next to it, and what went wrong
internal sealed class PcPackage : IDisposable
{
    public required ContentStore Store { get; init; }

    public required PackageIndex Index { get; init; }

    // Every entry's content by its path, what the package is written with
    public required IReadOnlyDictionary<string, Content> Entries { get; init; }

    // The levels' files by their paths ("earth/hub/beach", "default")
    public required IReadOnlyDictionary<string, Content> Levels { get; init; }

    // How many of each kind it has
    public required IReadOnlyDictionary<string, int> Counts { get; init; }

    // What couldn't be made, each a line: the package is without it
    public required IReadOnlyList<string> Problems { get; init; }

    public required IReadOnlyList<string> Warnings { get; init; }

    // The assets of types the port has no format for, only plugins have such: the package is without them
    public required IReadOnlyList<IAsset> Unknown { get; init; }

    // The models that are files the Blender add-on wrote that TT Lab hasn't read yet: what they're drawn with isn't all there
    public required IReadOnlyList<IAsset> Untaken { get; init; }

    public Content IndexContent => Entries[PcFormat.IndexEntry];

    public void Write(string file, CancellationToken cancel = default) => ResourceZip.Write(file, Store, Entries, cancel);

    public void Write(string file, IEnumerable<KeyValuePair<string, Content>> entries, CancellationToken cancel = default) => ResourceZip.Write(file, Store, entries, cancel);

    public void Dispose() => Store.Dispose();
}
