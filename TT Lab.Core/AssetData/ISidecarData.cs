using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TT_Lab.AssetData;

// Data with JSON files of its own next to its data file, its sidecars (a behaviour graph's blueprint layout, .blab): read after the data is
// (AbstractAssetData.Load), the game's assets' with their layers' deltas put in (OverrideStore.EffectiveSidecar), and written after it
// (AbstractAssetData.Save), into the project's override of a game's asset as a delta (OverrideWriter). They never count for the build: not
// in the data's fingerprint, its retail ID or the build cache
internal interface ISidecarData
{
    // With their dots, like the asset's (IAsset.SidecarExtensions)
    IReadOnlyList<string> SidecarExtensions { get; }

    // What the sidecar of the extension is now, none when the data has none of its own: what's there stays as it is
    JObject? WriteSidecar(string extension);

    // The sidecar as its file and layers make it. JSON it can't take is an InvalidDataException or a JsonException, the data then has none
    void ReadSidecar(string extension, JObject sidecar);

    // The type whose properties the sidecar's JSON is of, which tells layers what its lists are kept by (ListRules)
    Type SidecarRoot(string extension);
}

// Sidecars' files: written like the override files, indented with a line feed after every line and at the end, UTF-8 without a byte order
// mark, through a temporary file moved into place, so the same sidecar is always the same bytes
internal static class SidecarFiles
{
    private static readonly UTF8Encoding Utf8 = new(false);

    public static string ToText(JObject sidecar)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        text.NewLine = "\n";
        using (var writer = new JsonTextWriter(text))
        {
            writer.Formatting = Formatting.Indented;
            writer.CloseOutput = false;
            sidecar.WriteTo(writer);
        }

        text.Write('\n');
        return text.ToString();
    }

    // The folder has to be there
    public static void Write(string path, JObject sidecar)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, ToText(sidecar), Utf8);
        try
        {
            File.Move(temporary, path, true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    // None for a file that isn't there. Text that isn't a JSON object is a JsonException, date-like text stays text and a key given twice is
    // a mistake rather than the second one
    public static JObject? Read(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        using var reader = new JsonTextReader(new StringReader(File.ReadAllText(path, Encoding.UTF8)));
        reader.DateParseHandling = DateParseHandling.None;
        reader.FloatParseHandling = FloatParseHandling.Double;
        var json = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        while (reader.Read())
        {
        }

        return json;
    }
}
