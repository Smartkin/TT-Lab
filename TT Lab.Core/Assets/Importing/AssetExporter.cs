using System.Threading;
using System.Threading.Tasks;

namespace TT_Lab.Assets.Importing;

/// <summary>
/// Writes an asset into a file of its extension (a texture's or PSM's picture as a PNG, a plugin's own format), registered in
/// <see cref="AssetExporters"/>: Export as... on an asset's rows and header offers the exporters that apply to it
/// </summary>
/// <example>
/// The sample plugin's note as a text file:
/// <code>
/// public sealed class NoteTextExporter : AssetExporter
/// {
///     public override string Id => "smartkin.notes/text";
///     public override string Name => "Note text";
///     public override string Extension => ".txt";
///     public override bool AppliesTo(IAsset asset) => asset is Note;
///
///     public override Task ExportAsync(IAsset asset, string file, CancellationToken cancellationToken) =>
///         File.WriteAllTextAsync(file, asset.GetData&lt;NoteData&gt;().Text, cancellationToken);
/// }
/// </code>
/// </example>
public abstract class AssetExporter
{
    /// <summary>
    /// An exporter, which the plugin registers with <see cref="AssetExporters.Register"/>
    /// </summary>
    protected AssetExporter()
    {
    }

    /// <summary>
    /// The exporter's ID, its plugin's ID and a '/' first (<c>smartkin.notes/text</c>); TT Lab's start with <c>tt-lab.export.</c>
    /// </summary>
    public abstract string Id { get; }

    /// <summary>
    /// What it writes, as the file dialogue names the kind of file (<c>Note text</c>)
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// The extension of its files, in lower case with its dot (<c>.txt</c>)
    /// </summary>
    public abstract string Extension { get; }

    /// <summary>
    /// Whether it writes the asset, asked as an asset's menu opens on the UI thread: keep it quick (a type check). What it throws is logged
    /// once and taken for no
    /// </summary>
    public abstract bool AppliesTo(IAsset asset);

    /// <summary>
    /// Writes the asset into the file the user picked, the asset as it is (the unsaved changes an editor has of it included). Started on the
    /// UI thread: await what takes long. What it throws is logged naming the plugin, and the file may be left half written
    /// </summary>
    /// <param name="asset">The asset, one <see cref="AppliesTo"/> took</param>
    /// <param name="file">The file's full path, of the exporter's extension</param>
    /// <param name="cancellationToken">Never cancelled by TT Lab's commands</param>
    public abstract Task ExportAsync(IAsset asset, string file, CancellationToken cancellationToken);
}
