using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.Mods;
using TT_Lab.Pc.Documents;
using TT_Lab.Pc.Packaging;

namespace TT_Lab.Pc.Mods;

// What Mods.zip has: of a package made over the converted game's the entries and the whole levels that differ from it, and mod.json, which says of which
// mods and over which game they are
internal static class ModsPackage
{
    // Its entries by their paths, mod.json kept in the package's store with the others
    public static Dictionary<string, Content> EntriesOf(PcPackage package, PackageBase over, IEnumerable<ModManifest> mods, IReadOnlyList<string> leftOut)
    {
        var changed = new PackageIndex { ReleaseId = package.Index.ReleaseId };
        changed.Entries.AddRange(package.Index.Entries.Where(entry => over.HashOf(entry.Path) != entry.Content.Hash));
        changed.Levels.AddRange(package.Index.Levels.Where(level => over.HashOfLevel(level.Path) != level.Content.Hash));
        var entries = changed.Entries.ToDictionary(entry => entry.Path, entry => entry.Content, StringComparer.Ordinal);
        foreach (var level in changed.Levels)
        {
            entries[$"{PcFormat.LevelsFolder}/{level.Path}{PcKinds.JsonExtension}"] = level.Content;
        }

        entries[PcFormat.ModEntry] = package.Store.Add(JsonDocuments.Bytes(ToJson(changed, over, mods, leftOut)), true);
        return entries;
    }

    // The index of what it has, and between its release and its entries what they're made over and of
    private static JObject ToJson(PackageIndex changed, PackageBase over, IEnumerable<ModManifest> mods, IReadOnlyList<string> leftOut)
    {
        var index = changed.ToJson();
        return new JObject
        {
            ["Format"] = index["Format"],
            ["Release"] = index["Release"],
            ["Base"] = over.IndexHash,
            ["Mods"] = new JArray(mods.Select(mod => new JObject { ["Id"] = mod.Id, ["Name"] = mod.Name, ["Version"] = mod.Version })),
            ["LeftOut"] = new JArray(leftOut),
            ["Entries"] = index["Entries"],
            ["Levels"] = index["Levels"]
        };
    }
}
