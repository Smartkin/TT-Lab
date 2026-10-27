using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets.Raw;
using TT_Lab.Plugins;

namespace TT_Lab.Assets.Importing;

/// <summary>
/// The importers (<see cref="AssetImporter"/>): TT Lab's pictures as textures, waves as sound effects, pictures as PSMs' pictures and files
/// as raw items' bytes, then the plugins' in the order they're registered
/// </summary>
public static class AssetImporters
{
    private static readonly object Lock = new();
    private static volatile AssetImporter[] _importers = [];

    static AssetImporters()
    {
        ExtensionLedger.AddRegistry(nameof(AssetImporters), id => Remove((string)id));
        using var ttLab = ExtensionLedger.AsTtLab();
        Register(new TextureImporter());
        Register(new SoundEffectImporter());
        Register(new PsmImporter());
        Register(new RawItemImporter());
    }

    internal static IReadOnlyList<AssetImporter> All => _importers;

    /// <summary>
    /// Adds an importer, owned by the plugin registering it (call it from its core part's entry point); an ID registered again is the
    /// last importer's, in the first one's place. A plugin can't take TT Lab's IDs or another plugin's: that's refused with a warning naming
    /// both. Safe from any thread
    /// </summary>
    /// <exception cref="ArgumentException">The importer has no ID or type, or no extensions each with its dot</exception>
    public static void Register(AssetImporter importer)
    {
        ArgumentNullException.ThrowIfNull(importer);
        ArgumentException.ThrowIfNullOrWhiteSpace(importer.Id, nameof(importer));
        ArgumentNullException.ThrowIfNull(importer.AssetType, nameof(importer));
        if (importer.Extensions is not { Count: > 0 } extensions || extensions.Any(extension => string.IsNullOrEmpty(extension) || extension[0] != '.'))
        {
            throw new ArgumentException($"{importer.Id} has to name the extensions of its files, each with its dot", nameof(importer));
        }

        if (!ExtensionLedger.Claim(nameof(AssetImporters), importer.Id, ExtensionLedger.OwnerOf(importer), importer.Name, idKey: true))
        {
            return;
        }

        lock (Lock)
        {
            var importers = _importers.ToList();
            var index = importers.FindIndex(registered => registered.Id == importer.Id);
            if (index >= 0)
            {
                importers[index] = importer;
            }
            else
            {
                importers.Add(importer);
            }

            _importers = importers.ToArray();
        }
    }

    internal static bool Remove(string id)
    {
        ExtensionLedger.Release(nameof(AssetImporters), id);
        lock (Lock)
        {
            var importers = _importers.Where(importer => importer.Id != id).ToArray();
            var removed = importers.Length != _importers.Length;
            _importers = importers;
            return removed;
        }
    }

    internal static AssetImporter? Find(string id) => _importers.FirstOrDefault(importer => importer.Id == id);

    // The importers taking the file by its extension that make or replace assets of the type (a language's sound effects are sound effects)
    internal static IReadOnlyList<AssetImporter> For(string file, Type assetType)
    {
        return _importers.Where(importer => importer.Takes(file) && importer.Imports(assetType)).ToList();
    }

    // Every importer taking the file by its extension
    internal static IReadOnlyList<AssetImporter> For(string file) => _importers.Where(importer => importer.Takes(file)).ToList();

    // The importers of assets of the type, whatever their files
    internal static IReadOnlyList<AssetImporter> Of(Type assetType) => _importers.Where(importer => importer.Imports(assetType)).ToList();
}
