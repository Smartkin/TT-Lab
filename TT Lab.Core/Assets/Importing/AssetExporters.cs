using System;
using System.Collections.Generic;
using System.Linq;
using TT_Lab.Assets.Raw;
using TT_Lab.Plugins;

namespace TT_Lab.Assets.Importing;

/// <summary>
/// The exporters (<see cref="AssetExporter"/>): TT Lab's textures' and PSMs' pictures as PNGs and raw items' bytes, then the plugins' in the
/// order they're registered
/// </summary>
public static class AssetExporters
{
    private static readonly object Lock = new();
    private static volatile AssetExporter[] _exporters = [];

    static AssetExporters()
    {
        ExtensionLedger.AddRegistry(nameof(AssetExporters), id => Remove((string)id));
        using var ttLab = ExtensionLedger.AsTtLab();
        Register(new TextureExporter());
        Register(new PsmExporter());
        Register(new RawItemExporter());
    }

    internal static IReadOnlyList<AssetExporter> All => _exporters;

    /// <summary>
    /// Adds an exporter, owned by the plugin registering it (call it from its core part's entry point); an ID registered again is the
    /// last exporter's, in the first one's place. A plugin can't take TT Lab's IDs or another plugin's: that's refused with a warning naming
    /// both. Safe from any thread
    /// </summary>
    /// <exception cref="ArgumentException">The exporter has no ID, or its extension has no dot</exception>
    public static void Register(AssetExporter exporter)
    {
        ArgumentNullException.ThrowIfNull(exporter);
        ArgumentException.ThrowIfNullOrWhiteSpace(exporter.Id, nameof(exporter));
        if (string.IsNullOrEmpty(exporter.Extension) || exporter.Extension[0] != '.')
        {
            throw new ArgumentException($"{exporter.Id} has to name the extension of its files, with its dot", nameof(exporter));
        }

        if (!ExtensionLedger.Claim(nameof(AssetExporters), exporter.Id, ExtensionLedger.OwnerOf(exporter), exporter.Name, idKey: true))
        {
            return;
        }

        lock (Lock)
        {
            var exporters = _exporters.ToList();
            var index = exporters.FindIndex(registered => registered.Id == exporter.Id);
            if (index >= 0)
            {
                exporters[index] = exporter;
            }
            else
            {
                exporters.Add(exporter);
            }

            _exporters = exporters.ToArray();
        }
    }

    internal static bool Remove(string id)
    {
        ExtensionLedger.Release(nameof(AssetExporters), id);
        lock (Lock)
        {
            var exporters = _exporters.Where(exporter => exporter.Id != id).ToArray();
            var removed = exporters.Length != _exporters.Length;
            _exporters = exporters;
            return removed;
        }
    }

    internal static AssetExporter? Find(string id) => _exporters.FirstOrDefault(exporter => exporter.Id == id);

    // The exporters that write the asset, an exporter throwing on it logged and left out
    internal static IReadOnlyList<AssetExporter> For(IAsset asset)
    {
        return _exporters.Where(exporter => PluginCallbacks.Call(ExtensionLedger.OwnerOfKey(nameof(AssetExporters), exporter.Id), $"{exporter.Name}'s AppliesTo",
            () => exporter.AppliesTo(asset), () => false)).ToList();
    }
}
