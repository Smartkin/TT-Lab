using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TT_Lab.Assets.Overrides;
using TT_Lab.Project;

namespace TT_Lab.Assets.Factory;

internal static class AssetDeserializerFactory
{
    // Read with the values of the overrides of the game's assets merged in (AssetFiles.ReadMetadata)
    public static async Task<Dictionary<LabURI, IAsset>> GetAssets(string[] jsonAssets, OverrideStore? store = null)
    {
        var read = new ConcurrentBag<(string File, IReadOnlyList<IAsset> Assets)>();
        var tasks = new Task[jsonAssets.Length];
        var index = 0;
        foreach (var str in jsonAssets)
        {
            tasks[index++] = Task.Factory.StartNew(() =>
            {
                try
                {
                    read.Add((str, AssetFiles.ReadFile(str, store)));
                }
                // An override's values the asset can't take name the override's file, the asset's own reads
                catch (Exception ex) when (ex is not OverrideValuesException)
                {
                    throw new ProjectException($"{str} couldn't be read: {ex.Message}", ex);
                }
            });
        }
        await Task.WhenAll(tasks);
        foreach (var task in tasks)
        {
            task.Dispose();
        }

        // A copy of an asset's file (a file manager's "Copy of") has its URI: the first file by path is kept, whichever got read first.
        // Adding the copy threw while holding the lock every other file waited for, and opening the project never ended
        var assets = new Dictionary<LabURI, (string File, IAsset Asset)>();
        foreach (var (file, asset) in read.SelectMany(file => file.Assets.Select(asset => (file.File, asset))))
        {
            if (!assets.TryGetValue(asset.URI, out var existing))
            {
                assets.Add(asset.URI, (file, asset));
                continue;
            }

            var keepsExisting = string.CompareOrdinal(existing.File, file) <= 0;
            assets[asset.URI] = keepsExisting ? existing : (file, asset);
            Log.WriteLine($"{(keepsExisting ? file : existing.File)} is another file of {asset.URI} ({(keepsExisting ? existing.File : file)}), it's left out", Log.LogType.Warning);
        }

        return assets.ToDictionary(pair => pair.Key, pair => pair.Value.Asset);
    }
}