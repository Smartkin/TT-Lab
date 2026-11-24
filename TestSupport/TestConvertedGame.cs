using System.IO.Compression;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using TT_Lab.Discs;

namespace TT_Lab.Tests.Support;

/// <summary>
/// A folder the converter converted the game's disc into, as far as mods go into one: the package (Resources.zip) and the manifest.json a
/// conversion that ended leaves
/// </summary>
public static class TestConvertedGame
{
    public const string PackageFile = "Resources.zip";
    public const string ManifestFile = "manifest.json";
    public const string ModsFile = "Mods.zip";

    /// <summary>
    /// The folder with a package of nothing but its index, converted from PAL 1.01's disc unless another release is given
    /// </summary>
    public static string Make(string folder, string releaseId = DiscRelease.Ps2Pal101, Action<JObject>? change = null)
    {
        Directory.CreateDirectory(folder);
        var index = new JObject { ["Format"] = 2, ["Release"] = releaseId, ["Entries"] = new JObject(), ["Levels"] = new JObject() };
        using (var zip = ZipFile.Open(Path.Combine(folder, PackageFile), ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("Index.json").Open());
            writer.Write(index.ToString());
        }

        WriteManifest(folder, releaseId, change);
        return folder;
    }

    /// <summary>
    /// The manifest of the package that's in the folder, changed the way a test has it
    /// </summary>
    public static void WriteManifest(string folder, string releaseId = DiscRelease.Ps2Pal101, Action<JObject>? change = null)
    {
        var source = new JObject { ["Kind"] = "disc", ["ReleaseId"] = releaseId, ["ReleaseName"] = DiscRelease.NameOf(releaseId) };
        var manifest = new JObject
        {
            ["Format"] = 2,
            ["Converter"] = "2.0.0",
            ["Source"] = source,
            ["Package"] = new JObject { ["File"] = PackageFile, ["Index"] = HashOf(Read(Path.Combine(folder, PackageFile), "Index.json")), ["Source"] = source.DeepClone() },
            ["Languages"] = new JArray(),
            ["Counts"] = new JObject(),
            ["Steps"] = new JObject { ["Assets"] = Step("Done"), ["Music"] = Step("Skipped"), ["Videos"] = Step("Failed") },
            ["Warnings"] = new JArray(),
            ["Folders"] = new JArray("Levels", PackageFile)
        };
        change?.Invoke(manifest);
        File.WriteAllText(Path.Combine(folder, ManifestFile), manifest.ToString());
    }

    /// <summary>
    /// The entries of a ZIP file by their paths in the order it has them
    /// </summary>
    public static List<string> Entries(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        return zip.Entries.Select(entry => entry.FullName).ToList();
    }

    public static byte[] Read(string file, string entry)
    {
        using var zip = ZipFile.OpenRead(file);
        using var stream = (zip.GetEntry(entry) ?? throw new FileNotFoundException($"{file} has no {entry}")).Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    public static JObject Json(string file, string entry) => JObject.Parse(System.Text.Encoding.UTF8.GetString(Read(file, entry)));

    public static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static JObject Step(string state) => new() { ["State"] = state, ["Message"] = state, ["Count"] = 0 };
}
