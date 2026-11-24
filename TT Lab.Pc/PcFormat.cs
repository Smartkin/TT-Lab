using System;

namespace TT_Lab.Pc;

// What the PC port's files are called and the number of their format (PC_FORMAT.md): the converter's, the ModManager's and the tests' alike
internal static class PcFormat
{
    public const int Number = 2;

    public const string ManifestFile = "manifest.json";
    // What the converter has in the folder in the manifest's place until a conversion is over
    public const string InProgressFile = ".tt-lab-converter";
    public const string PackageFile = "Resources.zip";
    public const string ModsFile = "Mods.zip";
    public const string LevelsFolder = "Levels";
    public const string IndexEntry = "Index.json";
    public const string TablesEntry = "Tables.json";
    public const string ModEntry = "mod.json";

    // Where what a mod changes of the game's assets in some levels alone goes
    public const string SplitFolder = "Mods";

    // Whether a project's package of the name would have its entries where the format has others: a package's are under a folder of its name
    public static bool IsReserved(string package)
    {
        return package.Equals(LevelsFolder, StringComparison.OrdinalIgnoreCase) || package.Equals(SplitFolder, StringComparison.OrdinalIgnoreCase);
    }
}
