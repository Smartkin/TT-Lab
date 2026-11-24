using System.IO.Compression;
using System.Text;
using Newtonsoft.Json.Linq;
using TT_Lab.Pc;

namespace TT_Lab.Converter.Tests;

// What a conversion wrote, read back: its package's entries and its levels
internal static class TestOutput
{
    public static string Package(string output) => Path.Combine(output, PcFormat.PackageFile);

    public static List<string> Entries(string output)
    {
        using var zip = ZipFile.OpenRead(Package(output));
        return zip.Entries.Select(entry => entry.FullName).ToList();
    }

    public static byte[] Entry(string output, string path)
    {
        using var zip = ZipFile.OpenRead(Package(output));
        using var stream = (zip.GetEntry(path) ?? throw new FileNotFoundException(path)).Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    public static JObject Json(string output, string path) => JObject.Parse(Encoding.UTF8.GetString(Entry(output, path)));

    public static JObject Index(string output) => Json(output, PcFormat.IndexEntry);

    public static string LevelFile(string output, string level) => Path.Combine(output, PcFormat.LevelsFolder, level.Replace('/', Path.DirectorySeparatorChar) + ".json");

    public static JObject Level(string output, string level) => JObject.Parse(File.ReadAllText(LevelFile(output, level)));
}
