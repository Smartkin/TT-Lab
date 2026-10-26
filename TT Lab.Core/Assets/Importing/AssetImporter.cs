using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace TT_Lab.Assets.Importing;

// Makes and replaces assets of a type of files of its extensions (TT Lab's pictures, waves and PSM pictures, a plugin's own), registered in
// AssetImporters. Its ID starts with its plugin's ID and a '/' (smartkin.notes/text), TT Lab's with tt-lab.import.
public abstract class AssetImporter
{
    public abstract string Id { get; }

    public abstract string Name { get; }

    // In lower case, with their dot
    public abstract IReadOnlyList<string> Extensions { get; }

    // What it makes and replaces: assets of the type and the types deriving from it
    public abstract Type AssetType { get; }

    public virtual bool CanCreate => false;

    public virtual bool CanReplace => false;

    // The new asset's data of the file: the asset is named, numbered and in its package, and goes into the project once it's made. A file it
    // can't take throws an ImportException saying why
    public virtual Task CreateAsync(ImportCreation creation, CancellationToken cancellationToken)
    {
        throw new NotSupportedException($"{Name} doesn't make assets");
    }

    // The asset's data replaced with the file's, and saved: nothing undoes it. What has the asset's data loaded (an editor) is the caller's to
    // close or show again. A file it can't take throws an ImportException saying why, the asset left as it was
    public virtual Task ReplaceAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        throw new NotSupportedException($"{Name} doesn't replace assets");
    }

    // Whether the file is of one of its extensions
    internal bool Takes(string file) => Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    // Whether it makes or replaces assets of the type
    internal bool Imports(Type assetType) => AssetType.IsAssignableFrom(assetType);
}

// An asset to make of a file
public sealed record ImportCreation(IAsset Asset, string File)
{
    // The folder it's made in, none outside the project's tree
    public Folder? Folder { get; init; }
}

// A file an importer can't take, the message saying why for the user
internal sealed class ImportException(string message, Exception? inner = null) : Exception(message, inner);
