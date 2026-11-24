using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using TT_Lab.Discs;
using TT_Lab.Pc.Tables;

namespace TT_Lab.Converter.Converting;

// The game's executable on the disc, which has the tables assets and scripts refer to by number (Tables.json)
internal static class GameBinary
{
    private const string SystemFile = "SYSTEM.CNF";

    // The tables of the executable of the disc in the folder, none without one
    public static JObject? TablesOf(string? discFolder, List<string> warnings)
    {
        if (FileOf(discFolder) is not { } file)
        {
            warnings.Add("The game's executable isn't there: the package has no Tables.json");
            return null;
        }

        try
        {
            var tables = GameTables.Read(File.ReadAllBytes(file));
            warnings.AddRange(tables.Warnings);
            return tables.ToJson();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            warnings.Add($"The game's tables can't be read off {Path.GetFileName(file)}: {exception.Message}");
            return null;
        }
    }

    // The executable SYSTEM.CNF boots (BOOT2 = cdrom0:\SLES_525.68;1), whatever case the disc's files are in
    private static string? FileOf(string? discFolder)
    {
        if (discFolder == null || !Directory.Exists(discFolder))
        {
            return null;
        }

        var system = Find(discFolder, SystemFile);
        var boot = system == null ? null : File.ReadLines(system).Select(line => line.Split('=', 2)).FirstOrDefault(line => line.Length == 2 && line[0].Trim() == "BOOT2")?[1].Trim();
        if (boot == null)
        {
            return null;
        }

        var name = boot[(boot.LastIndexOfAny(['\\', '/', ':']) + 1)..].Split(';')[0];
        return name.Length == 0 ? null : Find(discFolder, name);
    }

    private static string? Find(string folder, string name)
    {
        return Directory.EnumerateFiles(folder).FirstOrDefault(file => Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase));
    }
}
