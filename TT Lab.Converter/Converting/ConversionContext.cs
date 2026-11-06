using System;
using System.Collections.Concurrent;
using TT_Lab.Assets;
using TT_Lab.Assets.Factory;
using TT_Lab.AssetData.Graphics.TlModel;

namespace TT_Lab.Converter.Converting;

// What the writers of a conversion share: where the files go, the build's factory (one for the whole conversion, its compiles are shared the
// way a build's chunks share them), the index and what went wrong
internal sealed class ConversionContext(OutputFolder output, ITwinItemFactory factory, bool isProject)
{
    public OutputFolder Output { get; } = output;

    public ITwinItemFactory Factory { get; } = factory;

    public ConvertIndex Index { get; } = new();

    public ConcurrentQueue<string> Warnings { get; } = new();

    public void Warn(string warning)
    {
        Log.WriteLine(warning, Log.LogType.Warning);
        Warnings.Enqueue(warning);
    }

    // A model file the add-on wrote that TT Lab hasn't read keeps what Blender made in itself rather than by URIs, and only TT Lab can read it:
    // reading it writes the project, which a conversion never does
    public void CheckTaken(IAsset asset)
    {
        if (!isProject || !asset.FullDataPath.EndsWith(".tlm", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (TlmFile.ReadJson(asset.FullDataPath)["exported_by"] != null)
        {
            Warn($"{asset.URI} is a file the Blender add-on wrote that TT Lab hasn't read yet: open the project in TT Lab first, its materials aren't the project's until then");
        }
    }
}
