using System.Globalization;
using System.Linq;
using System.Text;

namespace TT_Lab.Mods;

// A mod's ID, author.name: lowercase ASCII letters, digits, '-' and '_', one dot, 1 to 32 characters on either side. The export names the
// mod's packages after it (<id> and <id>.<package>), and one dot keeps two mods' packages apart. Plugins are named the same way
public static class ModId
{
    public const int MostPartLength = 32;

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
        }

        return null;
    }

    // An ID of the author's name and the mod's (a project's): accents taken off, lowercase, '-' for whatever else, runs of them one, none at
    // either end; a part left with nothing is "author" or "mod"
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

        return suggested.Length == 0 ? fallback : suggested;
    }

    private static bool IsIdCharacter(char character) => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_';
}
