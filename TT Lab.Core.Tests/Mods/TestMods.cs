using System.IO.Compression;
using Newtonsoft.Json.Linq;
using TT_Lab.Mods;

namespace TT_Lab.Tests.Mods;

// Made-up mods: a manifest with every section and the package of it
internal static class TestMods
{
    public const string Id = "smartkin.beach-remix";

    public static string Hash(char digit) => new(digit, 64);

    public static ModManifest Manifest(bool withEngine = true)
    {
        return new ModManifest
        {
            Id = Id,
            Name = "Beach Remix",
            Version = "1.2.0",
            Authors = ["Smartkin"],
            Description = "The beach, remixed.\nTwo lines.",
            Preview = ModPackageLayout.PreviewEntry,
            TtLab = "2.0.0",
            PluginApi = 1,
            Exported = new DateTimeOffset(2026, 10, 19, 12, 0, 0, TimeSpan.Zero),
            NewAssetVariation = "3735928559",
            Packages = [Id, Id + ".Objects"],
            Releases = [new ReleaseRecord("PS2", "ps2-pal-1.01", "PS2 PAL 1.01", "SLES_525.68", Hash('a'), Hash('b'))],
            Dependencies = [new ModDependency("someone.crates", "^1.0.0")],
            Plugins = [new ModPlugin("someone.water", "1.1.0", 1, "plugins/someone.water", Hash('c'))],
            Engine = withEngine ? Engine() : null,
            Contents = [("PS2", new ModContents(12, 40, ["levels\\earth\\hub\\beach"]))]
        };
    }

    public static EngineManifest Engine()
    {
        return new EngineManifest
        {
            BaseCommit = new string('4', 40),
            BaseTreeSha256 = Hash('d'),
            ContractVersion = 1,
            Release = "ps2-pal-1.01",
            RetailExecutable = new EngineRetailExecutable("SLES_525.68", 2152836, new string('e', 40), Hash('e')),
            Executable = new EngineBuiltExecutable(3005824, Hash('f')),
            SourcePatch = new EngineSourcePatch(EngineManifest.SourcePatchFile, Hash('1'), 7),
            BinaryPatch = new EngineBinaryPatch("engine/SLES_525.68.ttpatch", EngineManifest.BinaryPatchFormat, Hash('2')),
            AgentLab = new EngineFile(EngineManifest.AgentLabFile, Hash('3')),
            BasedOn = new EngineBase("someone.crates", "1.0.0", Hash('5'))
        };
    }

    // Every file the manifest needs, with made-up content
    public static Dictionary<string, byte[]> Files(ModManifest manifest)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in ModPackageLayout.RequiredEntries(manifest).Where(entry => entry != ModPackageLayout.ManifestEntry))
        {
            files[entry] = entry == ModPackageLayout.PreviewEntry ? [0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3, 4] : System.Text.Encoding.UTF8.GetBytes($"content of {entry}");
        }

        files[$"assets/{Id}/levels/beach/Beach.json"] = "{}"u8.ToArray();
        return files;
    }

    public static MemoryStream Package(ModManifest manifest, IReadOnlyDictionary<string, byte[]>? files = null)
    {
        var stream = new MemoryStream();
        using (var writer = new ModPackageWriter(stream, manifest, leaveOpen: true))
        {
            foreach (var (entry, content) in files ?? Files(manifest))
            {
                writer.Add(entry, content);
            }

            writer.Finish();
        }

        stream.Position = 0;
        return stream;
    }

    // A zip of the entries as they are, past the writer's checks: what anyone can make
    public static MemoryStream RawZip(IEnumerable<(string Entry, byte[] Content)> entries)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (entry, content) in entries)
            {
                using var file = zip.CreateEntry(entry).Open();
                file.Write(content);
            }
        }

        stream.Position = 0;
        return stream;
    }

    public static IEnumerable<(string Entry, byte[] Content)> Entries(ModManifest manifest, IReadOnlyDictionary<string, byte[]>? files = null)
    {
        yield return (ModPackageLayout.ManifestEntry, manifest.ToBytes());
        foreach (var (entry, content) in files ?? Files(manifest))
        {
            yield return (entry, content);
        }
    }

    // The manifest's JSON changed, read back
    public static ModManifest Changed(Action<JObject> change, ModManifest? manifest = null)
    {
        var json = (manifest ?? Manifest()).ToJson();
        change(json);
        return ModManifest.Parse(json.ToString());
    }
}
