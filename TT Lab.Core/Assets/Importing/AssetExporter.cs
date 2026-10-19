using System.Threading;
using System.Threading.Tasks;

namespace TT_Lab.Assets.Importing;

// Writes an asset into a file of its extension (a texture's or PSM's picture as a PNG, a plugin's own), registered in AssetExporters. Its ID
// starts with its plugin's ID and a '/', TT Lab's with tt-lab.export.
public abstract class AssetExporter
{
    public abstract string Id { get; }

    public abstract string Name { get; }

    // In lower case, with its dot
    public abstract string Extension { get; }

    public abstract bool AppliesTo(IAsset asset);

    // The asset as it is, the unsaved changes an editor has of it included
    public abstract Task ExportAsync(IAsset asset, string file, CancellationToken cancellationToken);
}
