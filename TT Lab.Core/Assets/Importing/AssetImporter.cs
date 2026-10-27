using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace TT_Lab.Assets.Importing;

/// <summary>
/// Makes and replaces assets of a type of files of its extensions (TT Lab's pictures, waves and PSM pictures, a plugin's own format),
/// registered in <see cref="AssetImporters"/>: a folder's Import... makes assets of what its Create Asset makes of a file an importer that
/// <see cref="CanCreate"/> takes, and Replace from file... on an asset gives it a file's data through one that <see cref="CanReplace"/>
/// </summary>
/// <example>
/// The sample plugin's notes of text files:
/// <code>
/// public sealed class NoteTextImporter : AssetImporter
/// {
///     public override string Id => "smartkin.notes/text";
///     public override string Name => "Note text";
///     public override IReadOnlyList&lt;string&gt; Extensions { get; } = [".txt"];
///     public override Type AssetType => typeof(Note);
///     public override bool CanCreate => true;
///     public override bool CanReplace => true;
///
///     public override async Task CreateAsync(ImportCreation creation, CancellationToken cancellationToken)
///     {
///         creation.Asset.SetData(new NoteData(creation.Asset) { Text = await File.ReadAllTextAsync(creation.File, cancellationToken) });
///     }
///
///     public override async Task ReplaceAsync(IAsset asset, string file, CancellationToken cancellationToken)
///     {
///         asset.GetData&lt;NoteData&gt;().Text = await File.ReadAllTextAsync(file, cancellationToken);
///         asset.Serialize(SerializationFlags.SaveData | SerializationFlags.PreserveData);
///     }
/// }
/// </code>
/// </example>
public abstract class AssetImporter
{
    /// <summary>
    /// An importer, which the plugin registers with <see cref="AssetImporters.Register"/>
    /// </summary>
    protected AssetImporter()
    {
    }

    /// <summary>
    /// The importer's ID, its plugin's ID and a '/' first (<c>smartkin.notes/text</c>); TT Lab's start with <c>tt-lab.import.</c>
    /// </summary>
    public abstract string Id { get; }

    /// <summary>
    /// What it reads, as the file dialogue names the kind of file (<c>Note text</c>)
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// The extensions of the files it reads, in lower case with their dot (<c>.txt</c>); a file's is compared ignoring case
    /// </summary>
    public abstract IReadOnlyList<string> Extensions { get; }

    /// <summary>
    /// What it makes and replaces: assets of the type and of the types deriving from it
    /// </summary>
    public abstract Type AssetType { get; }

    /// <summary>
    /// Whether it makes new assets of files (<see cref="CreateAsync"/>), false by default
    /// </summary>
    public virtual bool CanCreate => false;

    /// <summary>
    /// Whether it replaces an asset's data with a file's (<see cref="ReplaceAsync"/>), false by default
    /// </summary>
    public virtual bool CanReplace => false;

    /// <summary>
    /// Gives a new asset the data of the file (<see cref="IAsset.SetData"/>): the asset is named after the file, numbered and in its package,
    /// and goes into the project once this returns. Started on the UI thread, await what takes long
    /// </summary>
    /// <remarks>
    /// A file it can't take throws an exception saying why for the user (TT Lab logs it and makes nothing).
    /// </remarks>
    /// <param name="creation">The new asset and the file</param>
    /// <param name="cancellationToken">Never cancelled by TT Lab's commands</param>
    public virtual Task CreateAsync(ImportCreation creation, CancellationToken cancellationToken)
    {
        throw new NotSupportedException($"{Name} doesn't make assets");
    }

    /// <summary>
    /// Replaces the asset's data with the file's and saves it (<see cref="IAsset.Serialize"/> with
    /// <see cref="SerializationFlags.SaveData"/>): nothing undoes it. TT Lab closes the editors showing the asset first and opens the one it
    /// was replaced from again after. Started on the UI thread, await what takes long
    /// </summary>
    /// <remarks>
    /// A file it can't take throws an exception saying why for the user, the asset left as it was.
    /// </remarks>
    /// <param name="asset">The asset, of <see cref="AssetType"/> or a type deriving from it</param>
    /// <param name="file">The file's full path, of one of its extensions</param>
    /// <param name="cancellationToken">Never cancelled by TT Lab's commands</param>
    public virtual Task ReplaceAsync(IAsset asset, string file, CancellationToken cancellationToken)
    {
        throw new NotSupportedException($"{Name} doesn't replace assets");
    }

    // Whether the file is of one of its extensions
    internal bool Takes(string file) => Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    // Whether it makes or replaces assets of the type
    internal bool Imports(Type assetType) => AssetType.IsAssignableFrom(assetType);
}

/// <summary>
/// An asset to make of a file (<see cref="AssetImporter.CreateAsync"/>)
/// </summary>
/// <param name="Asset">The new asset, without data yet</param>
/// <param name="File">The file's full path</param>
public sealed record ImportCreation(IAsset Asset, string File)
{
    /// <summary>
    /// The folder it's made in, none outside the project's tree
    /// </summary>
    public Folder? Folder { get; init; }
}

// A file an importer can't take, the message saying why for the user
internal sealed class ImportException(string message, Exception? inner = null) : Exception(message, inner);
