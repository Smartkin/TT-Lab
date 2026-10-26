using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TT_Lab.Mods;

// A mod's ID, author.name: lowercase ASCII letters, digits, '-' and '_', one dot, 1 to 32 characters on either side, neither of them a name
// Windows keeps for a device. The export names the mod's packages after it (<id> and <id>.<package>), and one dot keeps two mods' packages
// apart. Plugins are named the same way
internal static class ModId
{
    public const int MostPartLength = 32;

    // Windows opens the device for a file or folder of one of these names, whatever follows a dot (con.beach is con): a mod of one
    // opened everywhere and couldn't be extracted on Windows
    private static readonly string[] DeviceNames =
    [
        "con", "prn", "aux", "nul",
        "com0", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt0", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"
    ];

    public static bool IsValid(string? id) => WhyNot(id) == null;

    public static string? WhyNot(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return "An ID can't be empty, it's the author's name and the mod's with a dot between them (smartkin.beach-remix)";
        }

        var parts = id.Split('.');
        if (parts.Length != 2)
        {
            return $"{id} isn't an ID: it's the author's name and the mod's with one dot between them (smartkin.beach-remix)";
        }

        foreach (var part in parts)
        {
            if (part.Length is 0 or > MostPartLength)
            {
                return $"{id} isn't an ID: the author's name and the mod's have 1 to {MostPartLength} characters each";
            }

            if (!part.All(IsIdCharacter))
            {
                return $"{id} isn't an ID: it can only have lowercase letters, digits, '-' and '_' besides its dot";
            }

            if (IsDeviceName(part))
            {
                return $"{id} isn't an ID: {part} is the name of a device on Windows, which no folder can have";
            }
        }

        return null;
    }

    private static bool IsDeviceName(string part) => Array.IndexOf(DeviceNames, part) >= 0;

    // An ID of the author's name and the mod's (a project's): accents taken off, lowercase, '-' for whatever else, runs of them one, none at
    // either end; a part left with nothing is "author" or "mod", a device's name gets it after a '-' (con-author)
    public static string Suggest(string? author, string? name)
    {
        return $"{Part(author, "author")}.{Part(name, "mod")}";
    }

    private static string Part(string? text, string fallback)
    {
        var part = new StringBuilder();
        foreach (var character in (text ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            var lower = char.ToLowerInvariant(character);
            var kept = IsIdCharacter(lower) ? lower : '-';
            if (kept != '-' || part.Length > 0 && part[^1] != '-')
            {
                part.Append(kept);
            }
        }

        var suggested = part.ToString().TrimEnd('-');
        if (suggested.Length > MostPartLength)
        {
            suggested = suggested[..MostPartLength].TrimEnd('-');
        }

        if (suggested.Length == 0)
        {
            return fallback;
        }

        return IsDeviceName(suggested) ? $"{suggested}-{fallback}" : suggested;
    }

    private static bool IsIdCharacter(char character) => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_';
}
